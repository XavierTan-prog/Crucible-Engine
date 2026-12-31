/*************************************************************************
  \file       UISystem.cpp
  \brief      See UISystem.h.
*************************************************************************/
#include "UI/UISystem.h"

#include "ECS/Components/Components.h"
#include "ECS/Systems/EventBus/EventWriter.h"   // ctx.events.EmitEngine (SystemContext only forward-declares it)
#include "Input/InputSystem.h"
#include "Input/InputRebind.h"   // IsCapturingKeys / IsCapturingMouse: Escape and the mouse belong to a rebind while it listens
#include "UI/UIEvents.h"
#include "AssetPipe/Assetmanager.h"
#include "Diagnostics/Logger.h"
#include "ECS/World.h"
#include "ECS/HierarchyTransformSystem.h"   // WorldCanvasSystem runs after it (canvas world matrices)
#include "Graphics/RenderSystem.h"
#include "Resources/ResourceManager.h"
#include "Scene/SceneManager.h"
#include "Text/TextBuilder.h"   // the glyph quads, effects and layout cache shared with world text
#include "Text/TextLayout.h"

#include <algorithm>
#include <cmath>
#include <limits>
#include <span>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <utility>

namespace Crucible {

	namespace {

		// A UI component switched off (World::SetComponentEnabled) - or one whose required
		// component is - counts as missing: not laid out, drawn or clickable. Its data is kept.
		template <typename T>
		const T* ReadActive(World& world, Entity entity) {
			return world.IsComponentActive<T>(entity) ? world.Read<T>(entity) : nullptr;
		}

		// 2D transforms as 3x3 matrices (column vectors, translation in the last column).
		glm::mat3 Translate(Math::vec2 t) { glm::mat3 m(1.0f); m[2] = glm::vec3(t, 1.0f); return m; }

		// Counter-clockwise ON SCREEN by `degrees`. Screen y points down, so this is the usual
		// rotation matrix with the angle negated: +90 turns "right" into "up".
		glm::mat3 RotateOnScreen(float degrees) {
			const float a = glm::radians(degrees), c = std::cos(a), s = std::sin(a);
			glm::mat3 m(1.0f);
			m[0][0] = c;  m[0][1] = -s;   // where the x axis goes
			m[1][0] = s;  m[1][1] = c;    // where the y axis goes
			return m;
		}

		// The overlap of two boxes (min x, min y, max x, max y). Empty when max <= min.
		Math::vec4 Overlap(const Math::vec4& a, const Math::vec4& b) {
			return { std::max(a.x, b.x), std::max(a.y, b.y), std::min(a.z, b.z), std::min(a.w, b.w) };
		}
		bool IsEmpty(const Math::vec4& box) { return !(box.z > box.x) || !(box.w > box.y); }

		// What stays the same for every element of a canvas.
		struct LayoutContext {
			float                        scale;           // reference -> screen pixels
			std::vector<UI::LayoutItem>& out;
			bool                         writeComputed;
			std::span<const Entity>      unclipped;       // scroll views whose content isn't cut (editing)
		};

		void LayoutScrollView(World& world, UI::LayoutItem item, const UIScrollView& scroll, const LayoutContext& ctx);

		// One element and everything under it. Returns early for an entity without a UIRect:
		// its subtree is not part of the UI (see the file header). parentRect is in the parent's
		// own space, and parentToScreen maps that space to the screen. clip: LayoutItem::clip.
		void LayoutNode(World& world, Entity entity, const Math::vec4& parentRect, const glm::mat3& parentToScreen,
		                const Math::vec4& clip, const LayoutContext& ctx) {
			const float scale = ctx.scale;
			const UIRect* rect = ReadActive<UIRect>(world, entity);   // switched off: hidden, with its subtree
			if (rect == nullptr) { return; }

			const Math::vec2 parentMin(parentRect.x, parentRect.y);
			const Math::vec2 parentSize(parentRect.z - parentRect.x, parentRect.w - parentRect.y);

			// The anchor box inside the parent. Anchors together: a point, so size is the size.
			// Anchors apart: the box stretches with the parent and size is added on top.
			const Math::vec2 anchorMin = parentMin + parentSize * rect->anchorMin;
			const Math::vec2 anchorMax = parentMin + parentSize * rect->anchorMax;
			const Math::vec2 size      = (anchorMax - anchorMin) + rect->size * scale;
			const Math::vec2 pivotAt   = glm::mix(anchorMin, anchorMax, rect->pivot) + rect->position * scale;
			const Math::vec2 min       = pivotAt - size * rect->pivot;
			const Math::vec4 placed(min.x, min.y, min.x + size.x, min.y + size.y);

			// Upright in the parent's space, then turned around its own pivot. No rotation: the
			// parent's transform as it is, so un-rotated UI costs no extra maths.
			const glm::mat3 toScreen = rect->rotation == 0.0f
				? parentToScreen
				: parentToScreen * Translate(pivotAt) * RotateOnScreen(rect->rotation) * Translate(-pivotAt);

			UI::LayoutItem item{ .entity = entity, .rect = placed, .pivot = pivotAt, .toScreen = toScreen,
			                     .parentRect = parentRect, .parentToScreen = parentToScreen, .scale = scale, .clip = clip };

			// Only when it changed: a mutable access stamps the component as changed.
			if (ctx.writeComputed) {
				const Math::vec4 bounds = item.Bounds();
				if (rect->computed != bounds) {
					if (UIRect* writable = world.Write<UIRect>(entity)) { writable->computed = bounds; }
				}
			}
			if (const UIScrollView* scroll = ReadActive<UIScrollView>(world, entity)) {
				LayoutScrollView(world, item, *scroll, ctx);
				return;
			}
			ctx.out.push_back(item);

			world.ForEachChild(entity, [&](Entity child) { LayoutNode(world, child, placed, toScreen, clip, ctx); });
		}

		// A scroll view (item: already placed): its content behind the window, the children on it,
		// then its scrollbars on top.
		void LayoutScrollView(World& world, UI::LayoutItem item, const UIScrollView& scroll, const LayoutContext& ctx) {
			std::vector<UI::LayoutItem>& out = ctx.out;
			const float      scale = ctx.scale;
			const Math::vec2 origin(item.rect.x, item.rect.y);
			const Math::vec2 window = glm::max(Math::vec2(item.rect.z, item.rect.w) - origin, Math::vec2(0.0f));

			Math::vec2 wanted = scroll.contentSize * scale;
			if (scroll.autoContentSize) {
				// Lay the children out unscrolled in the view's own space, see how far they reach,
				// and take them off the list again.
				const std::size_t first = out.size();
				const LayoutContext measure{ .scale = scale, .out = out, .writeComputed = false, .unclipped = {} };
				world.ForEachChild(item.entity, [&](Entity child) { LayoutNode(world, child, item.rect, glm::mat3(1.0f), UI::kNoClip, measure); });
				wanted = Math::vec2(0.0f);
				for (std::size_t i = first; i < out.size(); ++i) {
					const Math::vec4 shown = Overlap(out[i].Bounds(), out[i].clip);   // a nested view counts as its window
					if (!IsEmpty(shown)) { wanted = glm::max(wanted, Math::vec2(shown.z, shown.w) - origin); }
				}
				out.erase(out.begin() + static_cast<std::ptrdiff_t>(first), out.end());
			}

			// Never smaller than the window; an axis that doesn't scroll is exactly the window.
			const Math::vec2 size(scroll.horizontal ? std::max(wanted.x, window.x) : window.x,
			                      scroll.vertical   ? std::max(wanted.y, window.y) : window.y);
			const Math::vec2 range  = size - window;
			const Math::vec2 offset = glm::clamp(scroll.scrollOffset * scale, Math::vec2(0.0f), range);
			const Math::vec2 start  = origin - offset;
			item.scrollView = true;
			item.content    = Math::vec4(start, start + size);
			out.push_back(item);

			const bool       cut        = std::find(ctx.unclipped.begin(), ctx.unclipped.end(), item.entity) == ctx.unclipped.end();
			const Math::vec4 clip       = cut ? Overlap(item.clip, item.Bounds()) : item.clip;
			const Math::vec4 parentRect = scroll.autoContentSize ? Math::vec4(start, start + window) : item.content;
			world.ForEachChild(item.entity, [&](Entity child) { LayoutNode(world, child, parentRect, item.toScreen, clip, ctx); });

			// ---- Scrollbars, along the right and bottom edges; both: the corner is left free.
			const auto shown = [&](bool on, float length) {
				return on && scroll.scrollbars != UIScrollView::Scrollbars::Hidden &&
				       (scroll.scrollbars == UIScrollView::Scrollbars::Always || length > 0.5f);
			};
			const bool  verticalBar   = shown(scroll.vertical, range.y);
			const bool  horizontalBar = shown(scroll.horizontal, range.x);
			const float thickness     = std::clamp(scroll.scrollbarSize * scale, 0.0f, std::min(window.x, window.y) * 0.5f);
			if (!(thickness > 0.0f)) { return; }

			// The handle is as much of the track as the window is of the content, but always big enough to grab.
			const auto handleSpan = [&](float trackStart, float track, float visible, float total, float at, float most) {
				const float length = std::min(std::max(track * visible / total, 20.0f * scale), track);
				const float from   = trackStart + (most > 0.0f ? (track - length) * at / most : 0.0f);
				return Math::vec2(from, from + length);
			};
			UI::LayoutItem bar = item;
			bar.scrollView = false;
			if (verticalBar) {
				bar.part = UI::LayoutItem::Part::VerticalBar;
				bar.rect = { item.rect.z - thickness, item.rect.y, item.rect.z, item.rect.w - (horizontalBar ? thickness : 0.0f) };
				const Math::vec2 h = handleSpan(bar.rect.y, bar.rect.w - bar.rect.y, window.y, size.y, offset.y, range.y);
				bar.handle = { bar.rect.x, h.x, bar.rect.z, h.y };
				out.push_back(bar);
			}
			if (horizontalBar) {
				bar.part = UI::LayoutItem::Part::HorizontalBar;
				bar.rect = { item.rect.x, item.rect.w - thickness, item.rect.z - (verticalBar ? thickness : 0.0f), item.rect.w };
				const Math::vec2 h = handleSpan(bar.rect.x, bar.rect.z - bar.rect.x, window.x, size.x, offset.x, range.x);
				bar.handle = { h.x, bar.rect.y, h.y, bar.rect.w };
				out.push_back(bar);
			}
		}

		// ---- Sliders ------------------------------------------------------------------------------ //
		// Everything is worked out in the slider's own upright space (its UIRect's rect), so a turned
		// slider is just the same parts drawn through its transform.

		bool IsVertical(UISlider::Direction d) { return d == UISlider::Direction::BottomToTop || d == UISlider::Direction::TopToBottom; }

		// Reversed: the value grows towards smaller x / y. Screen y points down, so "min at the
		// bottom" (BottomToTop) is the reversed vertical one.
		bool IsReversed(UISlider::Direction d) { return d == UISlider::Direction::RightToLeft || d == UISlider::Direction::BottomToTop; }

		float SliderClamp(const UISlider& slider, float value) {
			const float lo = std::min(slider.minValue, slider.maxValue), hi = std::max(slider.minValue, slider.maxValue);
			value = std::clamp(value, lo, hi);
			return slider.wholeNumbers ? std::round(value) : value;
		}

		// 0 at min, 1 at max (0 when min == max).
		float SliderFraction(const UISlider& slider) {
			const float range = slider.maxValue - slider.minValue;
			if (std::abs(range) < 1.0e-6f) { return 0.0f; }
			return std::clamp((SliderClamp(slider, slider.value) - slider.minValue) / range, 0.0f, 1.0f);
		}

		struct SliderGeometry {
			float start;       // where the slider begins along its axis
			float length;      // its length along the axis
			float handle;      // the handle's length along the axis
			float crossMin;    // its extent across the axis
			float crossMax;
		};

		SliderGeometry MeasureSlider(const Math::vec4& r, const UISlider& slider, float scale) {
			const bool vertical = IsVertical(slider.direction);
			SliderGeometry g{};
			g.start    = vertical ? r.y : r.x;
			g.length   = vertical ? r.w - r.y : r.z - r.x;
			g.crossMin = vertical ? r.x : r.y;
			g.crossMax = vertical ? r.z : r.w;
			g.handle   = std::clamp(slider.handleSize * scale, 0.0f, std::max(g.length, 0.0f));
			return g;
		}

		struct SliderParts { Math::vec4 track, fill, handle; };

		// The track runs the full length; the handle's centre travels between half a handle in from
		// each end, so it never hangs off the slider; the fill runs from the min end to the handle.
		SliderParts LayoutSlider(const Math::vec4& r, const UISlider& slider, float scale) {
			const bool vertical = IsVertical(slider.direction);
			const SliderGeometry g = MeasureSlider(r, slider, scale);

			float t = SliderFraction(slider);
			if (IsReversed(slider.direction)) { t = 1.0f - t; }
			const float centre = g.start + g.handle * 0.5f + (g.length - g.handle) * t;

			const float crossMid  = (g.crossMin + g.crossMax) * 0.5f;
			const float thickness = (g.crossMax - g.crossMin) * std::clamp(slider.trackThickness, 0.0f, 1.0f);
			const float trackMin  = crossMid - thickness * 0.5f, trackMax = crossMid + thickness * 0.5f;

			// Along-axis spans, turned into rects for the slider's orientation.
			auto span = [&](float a0, float a1, float c0, float c1) {
				return vertical ? Math::vec4(c0, a0, c1, a1) : Math::vec4(a0, c0, a1, c1);
			};
			const float end = g.start + g.length;
			SliderParts parts;
			parts.track  = span(g.start, end, trackMin, trackMax);
			parts.fill   = IsReversed(slider.direction) ? span(centre, end, trackMin, trackMax) : span(g.start, centre, trackMin, trackMax);
			parts.handle = span(centre - g.handle * 0.5f, centre + g.handle * 0.5f, g.crossMin, g.crossMax);
			return parts;
		}

		// The value under a point in the slider's own space (pressing jumps there, dragging follows).
		float SliderValueAt(const Math::vec4& r, const UISlider& slider, float scale, Math::vec2 local) {
			const SliderGeometry g = MeasureSlider(r, slider, scale);
			const float along  = IsVertical(slider.direction) ? local.y : local.x;
			const float usable = g.length - g.handle;
			float t = usable > 1.0e-6f ? std::clamp((along - g.start - g.handle * 0.5f) / usable, 0.0f, 1.0f) : 0.0f;
			if (IsReversed(slider.direction)) { t = 1.0f - t; }
			return SliderClamp(slider, slider.minValue + t * (slider.maxValue - slider.minValue));
		}

		// Handle tint for hover / drag, like a button's; a disabled slider fades as a whole.
		Math::vec4 HandleTint(UIButton::State state) {
			switch (state) {
				case UIButton::State::Hovered: return Math::vec4(0.9f, 0.9f, 0.9f, 1.0f);
				case UIButton::State::Pressed: return Math::vec4(0.75f, 0.75f, 0.75f, 1.0f);
				default:                       return Math::vec4(1.0f);
			}
		}
		Math::vec4 SliderFade(const UISlider& slider) {
			return slider.interactable ? Math::vec4(1.0f) : Math::vec4(0.6f, 0.6f, 0.6f, 0.5f);
		}

		// The colour a button's current state multiplies its image by.
		// ---- Text ------------------------------------------------------------------------------

		// Laid-out text, kept between frames (Text/TextBuilder.h). Keyed by entity + bitmap size
		// group: the game and the UI Editor tab can pick different baked sizes for the same label.
		// Layout is in reference pixels, so both views share an entry otherwise.
		TextLayoutCache g_textCache{ "UI" };
		TextQuads       g_textQuads;   // reused for every label, so building them doesn't allocate each frame

		Math::vec4 ButtonTint(const UIButton& button) {
			if (!button.interactable || button.state == UIButton::State::Disabled) { return button.disabled; }
			switch (button.state) {
				case UIButton::State::Pressed: return button.pressed;
				case UIButton::State::Hovered: return button.hovered;
				default:                       return button.normal;
			}
		}

	}   // namespace

	// ------------------------------------------------------------------------------------------- //
	//  LAYOUT AND DRAWING (shared with the editor)
	// ------------------------------------------------------------------------------------------- //

	float UI::CanvasScale(const UICanvas& canvas, Math::vec2 screenSize) {
		if (!canvas.scaleWithScreenSize) { return 1.0f; }
		if (canvas.referenceResolution.x <= 0.0f || canvas.referenceResolution.y <= 0.0f) { return 1.0f; }
		return std::min(screenSize.x / canvas.referenceResolution.x, screenSize.y / canvas.referenceResolution.y);
	}

	void UI::LayoutScreenCanvases(World& world, Math::vec2 screenSize, std::vector<LayoutItem>& out, bool writeComputed,
	                              std::span<const Entity> unclipped) {
		out.clear();
		if (screenSize.x <= 0.0f || screenSize.y <= 0.0f) { return; }

		// Collect first, lay out after: layout writes components, which isn't allowed while a
		// query is iterating. A canvas under another canvas belongs to that canvas's tree.
		struct Root { int sortOrder; Entity entity; float scale; };
		std::vector<Root> roots;
		world.CreateQuery<const UICanvas>().ForEach([&](Entity entity, const UICanvas& canvas) {
			if (canvas.renderMode != UICanvas::RenderMode::ScreenSpace || !canvas.enabled) { return; }   // hidden: not drawn, no clicks
			roots.push_back({ canvas.sortOrder, entity, CanvasScale(canvas, screenSize) });
		});
		std::erase_if(roots, [&](const Root& root) {
			for (Entity p = world.GetParent(root.entity); p.IsValid(); p = world.GetParent(p)) {
				if (world.HasComponent<UICanvas>(p)) { return true; }
			}
			return false;
		});
		std::stable_sort(roots.begin(), roots.end(), [](const Root& a, const Root& b) { return a.sortOrder < b.sortOrder; });

		const Math::vec4 screenRect(0.0f, 0.0f, screenSize.x, screenSize.y);
		for (const Root& root : roots) {
			const LayoutContext ctx{ .scale = root.scale, .out = out, .writeComputed = writeComputed, .unclipped = unclipped };
			world.ForEachChild(root.entity, [&](Entity child) { LayoutNode(world, child, screenRect, glm::mat3(1.0f), kNoClip, ctx); });
		}
	}

	void UI::LayoutWorldCanvas(World& world, Entity canvas, const UICanvas& settings, std::vector<LayoutItem>& out) {
		out.clear();
		const Math::vec2 page = glm::max(settings.referenceResolution, Math::vec2(0.0f));
		if (page.x <= 0.0f || page.y <= 0.0f) { return; }

		const Math::vec4 pageRect(0.0f, 0.0f, page.x, page.y);
		const LayoutContext ctx{ .scale = 1.0f, .out = out, .writeComputed = false, .unclipped = {} };
		world.ForEachChild(canvas, [&](Entity child) { LayoutNode(world, child, pageRect, glm::mat3(1.0f), kNoClip, ctx); });
	}

	bool UI::LayoutElement(World& world, Entity element, LayoutItem& out, Math::vec2 screenSize) {
		Entity canvas = kNullEntity;   // the topmost canvas owns the tree
		for (Entity p = world.GetParent(element); p.IsValid(); p = world.GetParent(p)) {
			if (world.HasComponent<UICanvas>(p)) { canvas = p; }
		}
		const UICanvas* settings = canvas.IsValid() ? world.Read<UICanvas>(canvas) : nullptr;
		if (settings == nullptr) { return false; }

		std::vector<LayoutItem> items;
		if (settings->renderMode == UICanvas::RenderMode::ScreenSpace && screenSize.x > 0.0f && screenSize.y > 0.0f) {
			const Math::vec4 screenRect(0.0f, 0.0f, screenSize.x, screenSize.y);
			const LayoutContext ctx{ .scale = CanvasScale(*settings, screenSize), .out = items, .writeComputed = false, .unclipped = {} };
			world.ForEachChild(canvas, [&](Entity child) { LayoutNode(world, child, screenRect, glm::mat3(1.0f), kNoClip, ctx); });
		} else {
			LayoutWorldCanvas(world, canvas, *settings, items);
		}
		for (const LayoutItem& item : items) {
			if (item.entity == element) { out = item; return true; }   // the element itself comes before its scrollbars
		}
		return false;
	}

	UIRect UI::WithAnchors(const UIRect& rect, const LayoutItem& item, const AnchorChange& change) {
		const Math::vec2 anchorMin = change.anchorMin, anchorMax = change.anchorMax, pivot = change.pivot;
		UIRect result = rect;
		result.anchorMin = anchorMin;
		result.anchorMax = anchorMax;
		result.pivot     = pivot;
		if (!(item.scale > 0.0f)) { return result; }

		// LayoutNode backwards, in the parent's space: the anchor box, then what is left for size and position.
		const Math::vec2 parentMin(item.parentRect.x, item.parentRect.y);
		const Math::vec2 parentSize = Math::vec2(item.parentRect.z, item.parentRect.w) - parentMin;
		const Math::vec2 boxMin  = parentMin + parentSize * anchorMin;
		const Math::vec2 boxMax  = parentMin + parentSize * anchorMax;
		const Math::vec2 shown   = Math::vec2(item.rect.z - item.rect.x, item.rect.w - item.rect.y);
		// Where the new pivot is now, in the parent's space (the element may be turned around the old one).
		const Math::vec2 inElement = Math::vec2(item.rect.x, item.rect.y) + shown * pivot;
		const Math::vec2 pivotAt   = Math::vec2(glm::inverse(item.parentToScreen) * glm::vec3(item.ToScreen(inElement), 1.0f));
		result.size     = (shown - (boxMax - boxMin)) / item.scale;
		result.position = (pivotAt - glm::mix(boxMin, boxMax, pivot)) / item.scale;

		if (change.moveThere) {
			for (int axis = 0; axis < 2; ++axis) {
				if (anchorMin[axis] == anchorMax[axis]) {
					result.position[axis] = result.size[axis] * (pivot[axis] - anchorMin[axis]) + change.margin * (1.0f - 2.0f * anchorMin[axis]);   // the middle: no gap
				} else {
					result.size[axis]     = -2.0f * change.margin;
					result.position[axis] = change.margin * (1.0f - 2.0f * pivot[axis]);
				}
			}
		}
		return result;
	}

	Math::vec2 UI::ScrollOffsetToShow(const LayoutItem& view, const LayoutItem& element) {
		// The element's box in the view's own space, where the window is view.rect.
		const glm::mat3 toView = glm::inverse(view.toScreen) * element.toScreen;
		Math::vec2 min(std::numeric_limits<float>::max()), max(std::numeric_limits<float>::lowest());
		for (const Math::vec2& corner : { Math::vec2(element.rect.x, element.rect.y), Math::vec2(element.rect.z, element.rect.y),
		                                  Math::vec2(element.rect.z, element.rect.w), Math::vec2(element.rect.x, element.rect.w) }) {
			const Math::vec2 p = Math::vec2(toView * glm::vec3(corner, 1.0f));
			min = glm::min(min, p);
			max = glm::max(max, p);
		}

		const Math::vec2 windowMin(view.rect.x, view.rect.y), windowMax(view.rect.z, view.rect.w);
		Math::vec2 offset = view.ScrollOffset();
		for (int axis = 0; axis < 2; ++axis) {
			if (min[axis] < windowMin[axis] || max[axis] - min[axis] > windowMax[axis] - windowMin[axis]) {
				offset[axis] += min[axis] - windowMin[axis];
			} else if (max[axis] > windowMax[axis]) {
				offset[axis] += max[axis] - windowMax[axis];
			}
		}
		return glm::clamp(offset, Math::vec2(0.0f), glm::max(view.ScrollRange(), Math::vec2(0.0f)));
	}

	float UI::BuildWorldCanvasPanel(const UICanvas& settings, std::span<const UIVertex> vertices, std::span<const std::uint32_t> indices,
	                                std::span<const UIDrawCommand> commands,
	                                std::vector<WorldUIVertex>& outVertices, std::vector<WorldUIRun>& outRuns) {
		outVertices.clear();
		outRuns.clear();

		// Page pixels (origin top-left, +y down) -> the canvas's plane (metres from the entity, +y up).
		const Math::vec2 page   = glm::max(settings.referenceResolution, Math::vec2(0.0f));
		const float      ppu    = std::max(settings.pixelsPerUnit, 1.0e-3f);
		const Math::vec2 origin = settings.pivot * page;
		auto toPlane = [&](Math::vec2 p) { return Math::vec2((p.x - origin.x) / ppu, (origin.y - p.y) / ppu); };
		auto emit = [&](Math::vec2 position, Math::vec2 uv, std::uint32_t colour) {
			outVertices.push_back(WorldUIVertex{ toPlane(position), uv, colour });
		};

		const Math::vec4 noClip = UIDrawCommand{}.clipRect;
		const int64_t vertexCount = static_cast<int64_t>(vertices.size());

		for (const UIDrawCommand& command : commands) {
			const uint32_t count = command.indexCount - command.indexCount % 3;
			if (count == 0 || static_cast<uint64_t>(command.firstIndex) + count > indices.size()) { continue; }
			// Every index must land inside the list (as UIPass::Submit checks).
			bool ok = true;
			for (uint32_t i = 0; ok && i < count; ++i) {
				const int64_t v = static_cast<int64_t>(indices[command.firstIndex + i]) + command.vertexOffset;
				ok = v >= 0 && v < vertexCount;
			}
			if (!ok) { continue; }
			auto at = [&](uint32_t i) -> const UIVertex& { return vertices[static_cast<size_t>(static_cast<int64_t>(indices[command.firstIndex + i]) + command.vertexOffset)]; };

			const uint32_t first = static_cast<uint32_t>(outVertices.size());
			const bool clipped = command.clipRect != noClip && count % 6 == 0;
			if (!clipped) {
				// As drawn. The flip to +y up turns every triangle over, so each is emitted b <-> c
				// swapped: counter-clockwise seen from the front again.
				for (uint32_t i = 0; i < count; i += 3) {
					const UIVertex& a = at(i); const UIVertex& b = at(i + 1); const UIVertex& c = at(i + 2);
					emit(a.position, a.uv, a.colour);
					emit(c.position, c.uv, c.colour);
					emit(b.position, b.uv, b.colour);
				}
			} else {
				// Quads from AppendDrawList: top-left, top-right, bottom-right, bottom-left; indices
				// 0 1 2 0 2 3. An upright one is an axis-aligned box: cut it to the clip rect, and its
				// atlas rect by the same share.
				const Math::vec4& clip = command.clipRect;
				for (uint32_t i = 0; i < count; i += 6) {
					const UIVertex& tl = at(i);
					const UIVertex& tr = at(i + 1);
					const UIVertex& br = at(i + 2);
					const UIVertex& bl = at(i + 5);
					const bool upright = std::fabs(tl.position.y - tr.position.y) < 1.0e-3f && std::fabs(tl.position.x - bl.position.x) < 1.0e-3f &&
					                     tr.position.x >= tl.position.x && bl.position.y >= tl.position.y;
					if (!upright) {
						// Turned (an element in a scroll view): whole if it is all inside, else left out.
						bool inside = true;
						for (const UIVertex* v : { &tl, &tr, &br, &bl }) {
							inside = inside && v->position.x >= clip.x && v->position.x <= clip.z && v->position.y >= clip.y && v->position.y <= clip.w;
						}
						if (!inside) { continue; }
						for (const UIVertex* v : { &tl, &br, &tr, &tl, &bl, &br }) { emit(v->position, v->uv, v->colour); }
						continue;
					}
					const Math::vec2 p0 = tl.position, p1 = br.position;
					if (!(p1.x > p0.x) || !(p1.y > p0.y)) { continue; }
					const Math::vec2 c0(std::max(p0.x, clip.x), std::max(p0.y, clip.y));
					const Math::vec2 c1(std::min(p1.x, clip.z), std::min(p1.y, clip.w));
					if (c1.x <= c0.x || c1.y <= c0.y) { continue; }
					const Math::vec2 duv = (br.uv - tl.uv) / (p1 - p0);
					const Math::vec2 uv0 = tl.uv + (c0 - p0) * duv;
					const Math::vec2 uv1 = tl.uv + (c1 - p0) * duv;
					// Top-left, bottom-right, top-right; top-left, bottom-left, bottom-right (the flipped order).
					emit(c0, uv0, tl.colour);
					emit(c1, uv1, tl.colour);
					emit({ c1.x, c0.y }, { uv1.x, uv0.y }, tl.colour);
					emit(c0, uv0, tl.colour);
					emit({ c0.x, c1.y }, { uv0.x, uv1.y }, tl.colour);
					emit(c1, uv1, tl.colour);
				}
			}

			const uint32_t added = static_cast<uint32_t>(outVertices.size()) - first;
			if (added == 0) { continue; }
			if (!outRuns.empty()) {
				WorldUIRun& last = outRuns.back();
				if (last.texture == command.texture && last.mode == command.mode && last.pixelRange == command.pixelRange &&
				    last.effects == command.effects && last.firstVertex + last.vertexCount == first) {
					last.vertexCount += added;
					continue;
				}
			}
			outRuns.push_back(WorldUIRun{ .texture = command.texture, .mode = command.mode, .pixelRange = command.pixelRange,
			                              .effects = command.effects, .firstVertex = first, .vertexCount = added });
		}

		float reach = 0.0f;
		for (const WorldUIVertex& v : outVertices) { reach = std::max(reach, glm::length(v.local)); }
		return reach;
	}

	void UI::AppendDrawList(World& world, const std::vector<LayoutItem>& items, ResourceManager* resources,
	                        std::vector<UIVertex>& vertices, std::vector<std::uint32_t>& indices,
	                        std::vector<UIDrawCommand>& commands) {

		g_textCache.Tick();

		// One quad: `local` is a rect in the element's own (upright) space, so it goes through the
		// element's transform and a turned element draws turned. Merged into the previous draw when
		// the texture, mode, clip and range match and it follows straight on - so a whole label is
		// one draw. `uv` is the texture rect (0,0 = top-left); `clip` is in screen (canvas) pixels, on
		// top of the element's own (the scroll views it is in).
		const Math::vec4 noClip = UIDrawCommand{}.clipRect;
		auto quad = [&](const LayoutItem& item, const Math::vec4& local, const Math::vec4& colour, TextureHandle texture,
		                const Math::vec4& uv = Math::vec4(0.0f, 0.0f, 1.0f, 1.0f), UIDrawMode mode = UIDrawMode::Image,
		                const Math::vec4* clip = nullptr, float pixelRange = 0.0f, const UITextEffects& effects = UITextEffects{}) {
			if (colour.a <= 0.0f || local.z <= local.x || local.w <= local.y) { return; }   // invisible / empty

			const Math::vec4 cut = clip ? Overlap(item.clip, *clip) : item.clip;
			if (item.clip != noClip) {
				// Scrolled out of view: nothing to send. A long list only costs what shows.
				const auto c = item.CornersOf(local);
				const Math::vec2 lo = glm::min(glm::min(c[0], c[1]), glm::min(c[2], c[3]));
				const Math::vec2 hi = glm::max(glm::max(c[0], c[1]), glm::max(c[2], c[3]));
				if (IsEmpty(Overlap(cut, Math::vec4(lo, hi)))) { return; }
			}

			const std::uint32_t packed = PackUIColour(colour);
			const std::uint32_t base   = static_cast<std::uint32_t>(vertices.size());
			vertices.push_back({ item.ToScreen({ local.x, local.y }), { uv.x, uv.y }, packed });
			vertices.push_back({ item.ToScreen({ local.z, local.y }), { uv.z, uv.y }, packed });
			vertices.push_back({ item.ToScreen({ local.z, local.w }), { uv.z, uv.w }, packed });
			vertices.push_back({ item.ToScreen({ local.x, local.w }), { uv.x, uv.w }, packed });

			const std::uint32_t first = static_cast<std::uint32_t>(indices.size());
			for (std::uint32_t i : { 0u, 1u, 2u, 0u, 2u, 3u }) { indices.push_back(base + i); }

			const UIDrawCommand fresh{ .texture = texture, .mode = mode, .clipRect = cut,
			                           .firstIndex = first, .indexCount = 6, .pixelRange = pixelRange, .effects = effects };
			if (!commands.empty()) {
				UIDrawCommand& last = commands.back();
				if (last.texture == texture && last.mode == fresh.mode && last.clipRect == fresh.clipRect &&
				    last.pixelRange == fresh.pixelRange && last.effects == fresh.effects &&
				    last.vertexOffset == 0 && last.firstIndex + last.indexCount == first) {
					last.indexCount += 6;
					return;
				}
			}
			commands.push_back(fresh);
		};

		for (const LayoutItem& item : items) {
			if (IsEmpty(item.clip)) { continue; }   // inside a scroll view that is itself out of view

			// A scroll view's bar: the track and the handle, nothing else of the entity.
			if (item.part != LayoutItem::Part::Element) {
				if (const UIScrollView* scroll = ReadActive<UIScrollView>(world, item.entity)) {
					const UIButton::State state = item.part == LayoutItem::Part::VerticalBar ? scroll->verticalBarState : scroll->horizontalBarState;
					quad(item, item.rect,   scroll->trackColour, TextureHandle{});
					quad(item, item.handle, scroll->handleColour * HandleTint(state), TextureHandle{});
				}
				continue;
			}

			// The image (also a button's picture, or a background behind a slider).
			if (const UIImage* image = ReadActive<UIImage>(world, item.entity)) {
				Math::vec4 colour = image->colour;
				if (const UIButton* button = ReadActive<UIButton>(world, item.entity)) { colour *= ButtonTint(*button); }

				// textureAsset is what's saved; the handle is resolved here every frame, like MeshRenderer.
				TextureHandle texture = image->texture;
				if (resources != nullptr) {
					texture = image->textureAsset != 0 ? resources->GetTexture(image->textureAsset, true) : TextureHandle{};
					if (!(texture == image->texture)) {
						if (UIImage* writable = world.Write<UIImage>(item.entity)) { writable->texture = texture; }
					}
				}
				const float fill = image->horizontalFill;
				Math::vec4 visible = item.rect;
				visible.z = std::lerp(visible.x, visible.z, fill);
				// Crop the texture by the same fraction as its quad to keep the artwork at its authored scale.
				quad(item, visible, colour, texture, { 0.0f, 0.0f, fill, 1.0f });
			}

			// A slider draws its own parts on top: track, the filled part, then the handle.
			if (const UISlider* slider = ReadActive<UISlider>(world, item.entity)) {
				const SliderParts parts = LayoutSlider(item.rect, *slider, item.scale);
				const Math::vec4 fade = SliderFade(*slider);   // whole slider, when disabled
				quad(item, parts.track,  slider->trackColour * fade, TextureHandle{});
				quad(item, parts.fill,   slider->fillColour * fade, TextureHandle{});
				quad(item, parts.handle, slider->handleColour * fade * HandleTint(slider->state), TextureHandle{});
			}

			// Text last, so a button's label sits on its picture.
			const UIText* text = ReadActive<UIText>(world, item.entity);
			if (text == nullptr || resources == nullptr || text->text.empty() || text->colour.a <= 0.0f || !(item.scale > 0.0f)) { continue; }

			const FontAsset* font = text->fontAsset != 0 ? resources->GetFont(text->fontAsset) : nullptr;
			if (font == nullptr) { font = resources->GetDefaultFont(); }   // no font picked, or it can't be loaded
			if (font == nullptr || !font->texture.IsValid()) { continue; }

			// Laid out in reference pixels (the rect divided by the canvas scale), then scaled back up,
			// so the layout is the same at any screen size.
			const float scale = item.scale;
			TextLayoutSettings settings = TextLayoutSettingsOf(*text, { (item.rect.z - item.rect.x) / scale, (item.rect.w - item.rect.y) / scale });
			const bool bitmap         = font->data.m_outputType == FontOutputType::Bitmap;
			settings.pixelScale       = bitmap ? scale : 0.0f;   // bitmap: the baked size nearest the on-screen size, for whatever size is used
			// Only part of the cache key (so the game and the UI Editor tab, at different scales, keep
			// separate entries instead of taking turns); LayoutText picks the group from pixelScale.
			settings.sizeGroup        = bitmap ? font->data.ClosestGroup((text->bestFit ? text->maxFontSize : text->fontSize) * scale) : 0;

			const TextLayoutResult& layout = g_textCache.Get(TextLayoutCache::KeyFor(item.entity.index, item.entity.generation, settings.sizeGroup),
			                                                 item.entity.index, *font, text->text, settings);
			if (layout.quads.empty() && layout.underlines.empty()) { continue; }

			// Glyphs, underlines and the shadow, with the effects worked out - in reference pixels,
			// box-local. Placing them in the element is what's left here.
			BuildTextQuads(*font, layout, TextStyleOf(*text), scale, g_textQuads);

			// Upright (not turned): the clip rect can cut glyphs at the rect's edges exactly, and bitmap
			// glyphs can be put on whole screen pixels so they stay sharp.
			const glm::mat3& m   = item.toScreen;
			const bool upright   = std::fabs(m[0][1]) < 1.0e-5f && std::fabs(m[1][0]) < 1.0e-5f;
			const bool cut       = text->overflow != TextOverflow::Overflow;
			const Math::vec4 box = upright && cut ? item.Bounds() : noClip;
			const Math::vec2 origin(item.rect.x, item.rect.y);
			const Math::vec4 origin4(origin, origin);

			// Turned: no clip rect can follow the rect, so a glyph that pokes out is left out whole.
			auto pokesOut = [&](const Math::vec4& local) {
				return cut && !upright && (local.x < item.rect.x - 0.5f || local.z > item.rect.z + 0.5f ||
				                           local.y < item.rect.y - 0.5f || local.w > item.rect.w + 0.5f);
			};

			for (const TextQuad& q : g_textQuads.quads) {
				Math::vec4 local = origin4 + q.rect * scale;

				// Underlines: solid bars (no texture), at least one screen pixel thick, on whole pixels when upright.
				if (q.kind == TextQuadKind::Underline) {
					const float thickness = std::max(local.w - local.y, 1.0f);
					if (upright && m[1][1] != 0.0f) {
						const float top = item.ToScreen({ local.x, local.y }).y;
						local.y += (std::round(top) - top) / m[1][1];
					}
					local.w = local.y + thickness;
					if (pokesOut(local)) { continue; }
					quad(item, local, q.colour, TextureHandle{}, Math::vec4(0.0f, 0.0f, 1.0f, 1.0f), UIDrawMode::Image, &box);
					continue;
				}

				if (pokesOut(origin4 + q.glyphRect * scale)) { continue; }
				if (g_textQuads.bitmap && upright && m[0][0] != 0.0f && m[1][1] != 0.0f) {
					const Math::vec2 pen  = item.ToScreen(origin + q.pen * scale);
					const Math::vec2 snap = (glm::round(pen) - pen) / Math::vec2(m[0][0], m[1][1]);
					local += Math::vec4(snap, snap);
				}
				if (g_textQuads.field) {
					quad(item, local, q.colour, font->texture, q.uv, font->drawMode, &box, font->data.m_atlas.pixelRange, q.effects);
				} else {
					quad(item, local, q.colour, font->texture, q.uv, font->drawMode, &box);
				}
			}
		}
	}

	float UI::TextEffectFieldPerPixel(const FontAsset& font, float fontSize) {
		return Crucible::TextEffectFieldPerUnit(font, fontSize);   // UIText's layout units are reference pixels
	}

	float UI::MaxTextEffectWidth(const FontAsset& font, float fontSize) {
		return Crucible::MaxTextEffectWidth(font, fontSize);
	}

	// ------------------------------------------------------------------------------------------- //
	//  UIRenderSystem
	// ------------------------------------------------------------------------------------------- //

	void UIRenderSystem::Describe(SystemDesc& desc) const {
		desc.Reads<UICanvas, UIButton, UISlider, UIScrollView, UIText, HierarchyNode>()   // canvases, button / slider / scroll states, text, the tree
			.Writes<UIRect, UIImage>()                      // UIRect::computed, UIImage::texture
			.Affinity(SystemAffinity::MainThread);          // touches the Renderer
	}

	void UIRenderSystem::Update(World& world, [[maybe_unused]] CommandBuffer& commands) {
		const glm::uvec2 screen = m_renderer.GetGameScreenSize();
		if (screen.x == 0 || screen.y == 0) { return; }   // no Game view: nothing to draw into

		UI::LayoutScreenCanvases(world, Math::vec2(screen), m_layout, true);

		m_vertices.clear();
		m_indices.clear();
		m_commands.clear();
		UI::AppendDrawList(world, m_layout, m_resources, m_vertices, m_indices, m_commands);

		if (!m_commands.empty()) {
			m_renderer.SubmitUI(UIDrawList{ .vertices = m_vertices, .indices = m_indices, .commands = m_commands });
		}
	}

	// ------------------------------------------------------------------------------------------- //
	//  WorldCanvasSystem
	// ------------------------------------------------------------------------------------------- //

	void WorldCanvasSystem::Describe(SystemDesc& desc) const {
		// UIRect: every element's layout box and its on/off state (ReadActive / IsComponentActive -
		// also read when checking UIImage, UIText and UISlider, which require it). Left out, the first
		// canvas with an element raised an access violation and the system was switched off.
		desc.Reads<UICanvas, UIRect, UIButton, UISlider, UIScrollView, UIText, HierarchyNode, WorldTransform, SceneHidden>()   // canvases, layout, element states, text, the tree, placement, editor scene visibility
			.Writes<UIImage>()                              // UIImage::texture (AppendDrawList resolves it)
			.RunAfter<HierarchyTransformSystem>()           // the canvases' world matrices must be this frame's
			.Affinity(SystemAffinity::MainThread);          // touches the Renderer
	}

	void WorldCanvasSystem::Update(World& world, [[maybe_unused]] CommandBuffer& commands) {

		// Collected first: laying out and drawing reads (and AppendDrawList writes) components, which
		// isn't allowed while a query is iterating. A canvas under another canvas belongs to that
		// canvas's tree, as on screen.
		m_canvases.clear();
		world.CreateQuery<const WorldTransform, const UICanvas>().ForEach([&](Entity entity, const WorldTransform& transform, const UICanvas& canvas) {
			if (canvas.renderMode != UICanvas::RenderMode::WorldSpace || !canvas.enabled || !transform.valid) { return; }
			m_canvases.push_back(entity);
		});
		std::erase_if(m_canvases, [&](Entity canvas) {
			for (Entity p = world.GetParent(canvas); p.IsValid(); p = world.GetParent(p)) {
				if (world.HasComponent<UICanvas>(p)) { return true; }
			}
			return false;
		});

		for (const Entity entity : m_canvases) {
			const UICanvas canvas = *world.Read<UICanvas>(entity);   // a copy: AppendDrawList may write components
			UI::LayoutWorldCanvas(world, entity, canvas, m_layout);
			if (m_layout.empty()) { continue; }

			const glm::mat4 m = world.Read<WorldTransform>(entity)->matrix;   // a copy, for the same reason as the canvas
			const glm::vec3 right(m[0]), up(m[1]);
			const float scale = std::max(glm::length(right), glm::length(up));
			if (!(scale > 0.0f)) { continue; }   // scaled to nothing

			// One panel from a list of elements, drawn in `views`.
			const auto submit = [&](const std::vector<UI::LayoutItem>& layout, WorldUIViews views) {
			m_vertices.clear();
			m_indices.clear();
			m_commands.clear();
			UI::AppendDrawList(world, layout, m_resources, m_vertices, m_indices, m_commands);
			const float reach = UI::BuildWorldCanvasPanel(canvas, m_vertices, m_indices, m_commands, m_panelVertices, m_panelRuns);
			if (m_panelRuns.empty()) { return; }

			WorldUIDesc desc;
			desc.views       = views;
			desc.anchor      = glm::vec3(m[3]);
			desc.right       = right;
			desc.up          = up;
			desc.radius      = reach * scale;
			desc.facing      = canvas.billboard == WorldBillboard::FaceCamera ? WorldUIFacing::FaceCamera
			                 : canvas.billboard == WorldBillboard::Upright    ? WorldUIFacing::Upright
			                 :                                                  WorldUIFacing::Transform;
			desc.alwaysOnTop = canvas.alwaysOnTop;
			desc.doubleSided = canvas.doubleSided;
			desc.intensity   = std::max(canvas.intensity, 0.0f);
			if (canvas.fade) {
				desc.fadeStart = std::max(canvas.fadeStart, 0.0f);
				desc.fadeEnd   = std::max(canvas.fadeEnd, desc.fadeStart + 0.001f);
			}
			m_renderer.SubmitWorldUI(desc, m_panelVertices, m_panelRuns);
			};

			// Editor scene visibility (the SceneHidden tag, per element). Nothing hidden - always
			// the case in the built game - is one panel, as before. Otherwise two: everything, for
			// the Game view; and the elements that are not hidden, for the editor's Scene view.
			m_sceneLayout.clear();
			for (const UI::LayoutItem& item : m_layout) {
				if (!world.HasComponent<SceneHidden>(item.entity)) { m_sceneLayout.push_back(item); }
			}
			if (m_sceneLayout.size() == m_layout.size()) {
				submit(m_layout, WorldUIViews::All);
			} else {
				submit(m_layout, WorldUIViews::NotInSceneViews);
				if (!m_sceneLayout.empty()) { submit(m_sceneLayout, WorldUIViews::SceneViewsOnly); }
			}
		}
	}

	// ------------------------------------------------------------------------------------------- //
	//  UIMenuSystem
	// ------------------------------------------------------------------------------------------- //

	namespace {
		// One menu state for the whole program. Kept here (not in the header) so the Editor and Game
		// executables share Engine.dll's copy through IsMenuOpen / SetMenuOpen.
		bool g_menuOpen      = false;
		bool g_menuRequested = false;   // SetMenuOpen was called: apply g_menuRequest next Update
		bool g_menuRequest   = false;
		bool g_cursorNeeded  = false;   // UI::IsCursorNeeded

		bool                    g_gamepadNavigation = true;   // UI::SetGamepadNavigation
		std::vector<Math::vec2> g_gamepadStops;               // UI::AddGamepadStop: since the last UIInputSystem update
	}

	void UI::SetGamepadNavigation(bool on) { g_gamepadNavigation = on; }

	void UI::AddGamepadStop(Math::vec2 screenPoint) { g_gamepadStops.push_back(screenPoint); }

	bool UI::IsCursorNeeded() { return g_cursorNeeded; }

	bool UI::IsMenuOpen() { return g_menuOpen; }

	void UI::SetMenuOpen(bool open) {
		g_menuRequested = true;
		g_menuRequest   = open;
	}

	void UIMenuSystem::Describe(SystemDesc& desc) const {
		desc.Writes<UICanvas>()                   // UICanvas::enabled on the menu canvases
			.SimulationOnly()                     // Play mode only
			.RunBefore<UIInputSystem>()           // a menu opened this frame is hoverable this frame
			.Affinity(SystemAffinity::MainThread);  // touches Input (the cursor)
	}

	void UIMenuSystem::Update(World& world, [[maybe_unused]] CommandBuffer& commands) {

		// Play or Resume just started (the tick jumped while this system was off): start closed.
		// The cursor is left alone here - scripts lock it (Input.SetMouseLocked).
		const std::uint64_t tick = world.CurrentTick();
		const bool sessionStarted = tick != m_lastTick + 1;
		m_lastTick = tick;

		bool open = g_menuOpen;
		if (sessionStarted) { open = false; g_menuRequested = false; m_cursorNeeded = false; g_gamepadNavigation = true; }
		if (g_menuRequested) { open = g_menuRequest; g_menuRequested = false; }
		// Escape is the pause menu's key only in a scene that has one (a screen-space toggleWithEscape canvas).
		bool hasMenu = false;
		world.CreateQuery<const UICanvas>().ForEach([&](Entity, const UICanvas& canvas) {
			if (canvas.toggleWithEscape && canvas.renderMode == UICanvas::RenderMode::ScreenSpace) { hasMenu = true; }
		});
		// Not while a rebind takes keys: there Escape cancels the rebind, and the game's own Esc
		// handling (the UI/Pause action) skips it too, so a menu toggled here would get out of step.
		if (hasMenu && Input::IsPressed(KeyCode::Escape) && !InputRebind::IsCapturingKeys()) { open = !open; }
		g_menuOpen = open;

		// Every menu canvas follows the menu (checked every frame: a scene loaded mid-Play brings its
		// menu canvases in visible). Meanwhile, does any canvas that will be shown want the cursor?
		// Collected first, written after: no writes mid-query.
		bool showsCursor = false;
		m_menus.clear();
		world.CreateQuery<const UICanvas>().ForEach([&](Entity entity, const UICanvas& canvas) {
			// Menus are screen-space only: a world-space canvas ignores toggleWithEscape (greyed out in the Inspector).
			const bool menu  = canvas.toggleWithEscape && canvas.renderMode == UICanvas::RenderMode::ScreenSpace;
			const bool shown = menu ? open : canvas.enabled;
			if (menu && canvas.enabled != open) { m_menus.push_back(entity); }
			if (shown && canvas.showsCursor && canvas.renderMode == UICanvas::RenderMode::ScreenSpace) { showsCursor = true; }
		});
		for (Entity entity : m_menus) {
			if (UICanvas* canvas = world.Write<UICanvas>(entity)) { canvas->enabled = open; }
		}

		// The cursor: held free while something needs it. When that stops the game's latest
		// Input::SetMouseLocked request applies again - a cursor that was free stays free.
		const bool needed = open || showsCursor;
		Input::SetMouseReleased(Input::MouseRelease::Menu, needed);
		m_cursorNeeded = needed;
		g_cursorNeeded = needed;
	}

	// ------------------------------------------------------------------------------------------- //
	//  UIInputSystem
	// ------------------------------------------------------------------------------------------- //

	void UIInputSystem::Describe(SystemDesc& desc) const {
		desc.Reads<UICanvas, UIRect, HierarchyNode>()   // the layout and the tree
			.Writes<UIButton, UISlider, UIScrollView>()   // states, UISlider::value, UIScrollView::scrollOffset
			.SimulationOnly()                             // Edit-mode clicks belong to the editor
			.Affinity(SystemAffinity::MainThread);        // reads the Renderer and Input
	}

	// Switched off (or a component it requires was) mid-gesture: the gesture ends here, so
	// switching it back on before release doesn't resume the drag or click. Delivered before
	// Update, so the pointer stops counting as over the UI this frame.
	void UIInputSystem::OnComponentDeactivated([[maybe_unused]] World& world, Entity entity, ComponentId component) {
		if (component == ComponentTypeId<UIButton>() && entity == m_pressed)    { m_pressed = kNullEntity; }
		if (component == ComponentTypeId<UISlider>() && entity == m_dragSlider) { m_dragSlider = kNullEntity; }
		if (component == ComponentTypeId<UIScrollView>() && entity == m_scrollDrag) { m_scrollDrag = kNullEntity; }
	}

	// Wheel, scrollbar and content dragging. Uses this frame's m_layout; the new offsets show when
	// UIRenderSystem lays out, later this frame. `target`: the topmost item under the mouse, or null.
	void UIInputSystem::UpdateScrolling(World& world, bool onScreen, Math::vec2 pointer, const UI::LayoutItem* target, bool down) {
		using Part = UI::LayoutItem::Part;
		constexpr float kDragThreshold = 8.0f;   // screen pixels before a press becomes a scroll

		const auto find = [&](Entity entity, Part part) -> const UI::LayoutItem* {
			for (const UI::LayoutItem& item : m_layout) { if (item.entity == entity && item.part == part) { return &item; } }
			return nullptr;
		};
		// The innermost scroll view around `from` (itself included) that `accept`s.
		const auto findView = [&](Entity from, auto&& accept) -> const UI::LayoutItem* {
			for (Entity e = from; e.IsValid() && world.IsAlive(e); e = world.GetParent(e)) {
				const UIScrollView* scroll = ReadActive<UIScrollView>(world, e);
				const UI::LayoutItem* item = scroll ? find(e, Part::Element) : nullptr;
				if (item && item->scale > 0.0f && accept(*scroll, *item)) { return item; }
			}
			return nullptr;
		};
		// `offset`: screen pixels. Stored in reference pixels, only when it changed.
		const auto scrollTo = [&](const UI::LayoutItem& item, Math::vec2 offset) {
			const Math::vec2 value = glm::clamp(offset, Math::vec2(0.0f), glm::max(item.ScrollRange(), Math::vec2(0.0f))) / item.scale;
			const UIScrollView* scroll = world.Read<UIScrollView>(item.entity);
			if (scroll && (scroll->scrollOffset != value || scroll->gliding)) {
				if (UIScrollView* writable = world.Write<UIScrollView>(item.entity)) { writable->JumpTo(value); }
			}
		};
		const auto local = [&](const UI::LayoutItem& item, Math::vec2 p) { return Math::vec2(glm::inverse(item.toScreen) * glm::vec3(p, 1.0f)); };

		// ---- Let go of the content while it was moving: it slides on.
		if (!down && m_scrollDrag.IsValid() && m_scrollPart == Part::Element && world.IsAlive(m_scrollDrag)) {
			const UIScrollView* scroll = ReadActive<UIScrollView>(world, m_scrollDrag);
			const UI::LayoutItem* view = find(m_scrollDrag, Part::Element);
			if (scroll && scroll->momentum && view && view->scale > 0.0f) {
				if (UIScrollView* writable = world.Write<UIScrollView>(m_scrollDrag)) {
					writable->SlideFrom(view->ScrollOffset() / view->scale, m_scrollVelocity, view->ScrollRange() / view->scale);
				}
			}
		}
		if (!down || (m_scrollDrag.IsValid() && !world.IsAlive(m_scrollDrag))) { m_scrollDrag = kNullEntity; }
		if (!down) { m_scrollPress = kNullEntity; }

		// ---- A new press: on a scrollbar, or on content that may turn into a drag.
		if (Input::IsPressed(KeyCode::MouseLeft)) {
			m_scrollDrag = m_scrollPress = kNullEntity;
			// Pressing moving content catches it.
			for (Entity e = target ? target->entity : kNullEntity; e.IsValid(); e = world.GetParent(e)) {
				const UIScrollView* scroll = world.Read<UIScrollView>(e);
				const UI::LayoutItem* view = scroll && scroll->gliding ? find(e, Part::Element) : nullptr;
				if (view && view->scale > 0.0f) { scrollTo(*view, view->ScrollOffset()); }
			}
			if (target && target->part != Part::Element) {
				const int axis = target->part == Part::VerticalBar ? 1 : 0;
				const float at = local(*target, pointer)[axis], from = target->handle[axis], to = target->handle[axis + 2];
				m_scrollDrag = target->entity;
				m_scrollPart = target->part;
				m_scrollGrab = at >= from && at < to ? (at - from) / (to - from) : 0.5f;   // on the track: the handle's middle jumps there
			} else if (target && !m_dragSlider.IsValid()) {
				m_scrollPress = target->entity;
				m_scrollFrom  = pointer;
			}
		}

		bool dragStarted = false;
		// ---- Far enough: scroll the innermost view that can move that way, and drop the click.
		if (m_scrollPress.IsValid() && onScreen && glm::length(pointer - m_scrollFrom) >= kDragThreshold) {
			const UI::LayoutItem* view = findView(m_scrollPress, [&](const UIScrollView& scroll, const UI::LayoutItem& item) {
				const Math::vec2 moved = glm::abs(local(item, pointer) - local(item, m_scrollFrom));
				return scroll.dragToScroll && item.ScrollRange()[moved.y >= moved.x ? 1 : 0] > 0.5f;
			});
			if (view) {
				m_scrollDrag  = view->entity;
				m_scrollPart  = Part::Element;
				m_scrollStart = view->ScrollOffset() / view->scale;
				m_scrollVelocity = Math::vec2(0.0f);
				dragStarted   = true;
				m_scrollPress = kNullEntity;
				m_pressed     = kNullEntity;
			}
		}

		// ---- The drag. Off the game screen, or switched off, it holds still.
		if (m_scrollDrag.IsValid() && onScreen && ReadActive<UIScrollView>(world, m_scrollDrag)) {
			const UI::LayoutItem* view = find(m_scrollDrag, Part::Element);
			const UI::LayoutItem* bar  = m_scrollPart != Part::Element ? find(m_scrollDrag, m_scrollPart) : nullptr;
			if (view && view->scale > 0.0f && m_scrollPart == Part::Element) {
				scrollTo(*view, m_scrollStart * view->scale - (local(*view, pointer) - local(*view, m_scrollFrom)));
				// How fast it moves, averaged over about the last 50 ms so one odd frame doesn't decide it, and
				// holding still before letting go means no slide. Not the first frame: it catches up the threshold.
				const UIScrollView* scroll = world.Read<UIScrollView>(m_scrollDrag);
				if (const float dt = world.DeltaTime(); scroll && dt > 0.0f && !dragStarted) {
					const Math::vec2 moved = scroll->scrollOffset - view->ScrollOffset() / view->scale;
					m_scrollVelocity = glm::mix(m_scrollVelocity, moved / dt, 1.0f - std::exp(-20.0f * dt));
				}
			} else if (view && view->scale > 0.0f && bar) {
				const int   axis   = m_scrollPart == Part::VerticalBar ? 1 : 0;
				const float length = bar->handle[axis + 2] - bar->handle[axis];
				const float travel = bar->rect[axis + 2] - bar->rect[axis] - length;
				Math::vec2 offset = view->ScrollOffset();
				if (travel > 1.0e-3f) { offset[axis] = (local(*bar, pointer)[axis] - m_scrollGrab * length - bar->rect[axis]) / travel * view->ScrollRange()[axis]; }
				scrollTo(*view, offset);
			}
		} else {
			m_scrollVelocity = Math::vec2(0.0f);
		}

		// ---- Wheel (not during a drag, which sets the offset itself).
		const Math::vec2 wheel = Input::GetMouseScroll();
		// The right stick scrolls the open page wherever the cursor is: the list in sight, unless it is over another.
		Entity wheelOver = target ? target->entity : kNullEntity;
		const auto vertical = [](const UIScrollView& scroll, const UI::LayoutItem& item) { return scroll.vertical && item.ScrollRange().y > 0.5f; };
		if (m_padScroll && !findView(wheelOver, vertical)) {
			for (const UI::LayoutItem& item : m_layout) {
				const UIScrollView* scroll = item.scrollView && item.part == Part::Element ? ReadActive<UIScrollView>(world, item.entity) : nullptr;
				if (scroll && vertical(*scroll, item) && InSight(world, item)) { wheelOver = item.entity; }   // the last drawn is on top
			}
		}
		if (wheelOver.IsValid() && !m_scrollDrag.IsValid() && (wheel.x != 0.0f || wheel.y != 0.0f)) {
			const bool shift = Input::IsDown(KeyCode::LeftShift) || Input::IsDown(KeyCode::RightShift);
			Math::vec2 offset(0.0f);
			const UI::LayoutItem* view = findView(wheelOver, [&](const UIScrollView& scroll, const UI::LayoutItem& item) {
				Math::vec2 notches = wheel;
				if (shift || !scroll.vertical) { notches = { wheel.x + wheel.y, 0.0f }; }
				const Math::vec2 now  = item.ScrollOffset();
				const Math::vec2 step = -notches * scroll.wheelSpeed * item.scale;
				Math::vec2 from = now;
				if (scroll.gliding && scroll.smoothScrolling) {
					// Quick notches add up; turning the wheel back starts from here, not from the far end.
					const Math::vec2 heading = scroll.glideTo * item.scale;
					for (int axis = 0; axis < 2; ++axis) { if ((heading[axis] - now[axis]) * step[axis] >= 0.0f) { from[axis] = heading[axis]; } }
				}
				offset = glm::clamp(from + step, Math::vec2(0.0f), glm::max(item.ScrollRange(), Math::vec2(0.0f)));
				return glm::length(offset - now) > 0.01f;   // already at that end: the view around it
			});
			const UIScrollView* scroll = view ? world.Read<UIScrollView>(view->entity) : nullptr;
			if (scroll && scroll->smoothScrolling) {
				if (UIScrollView* writable = world.Write<UIScrollView>(view->entity)) { writable->GlideTo(view->ScrollOffset() / view->scale, offset / view->scale); }
			} else if (view) {
				scrollTo(*view, offset);
			}
		}

		// ---- Glides: the wheel's and the scripts' (ScrollTo). Every view, wherever the mouse is.
		std::vector<Entity> gliding;
		world.CreateQuery<const UIScrollView>().ForEach([&](Entity entity, const UIScrollView& scroll) { if (scroll.gliding) { gliding.push_back(entity); } });
		for (Entity entity : gliding) {
			if (UIScrollView* scroll = world.Write<UIScrollView>(entity)) { scroll->StepGlide(world.DeltaTime()); }
		}

		// ---- The handles' tints. Collected first, written after, only where they changed.
		struct BarStates { Entity entity; UIButton::State vertical, horizontal; };
		std::vector<BarStates> changes;
		world.CreateQuery<const UIScrollView>().ForEach([&](Entity entity, const UIScrollView& scroll) {
			const auto stateOf = [&](Part part) {
				if (entity == m_scrollDrag && m_scrollPart == part)                { return UIButton::State::Pressed; }
				if (target && target->entity == entity && target->part == part)    { return UIButton::State::Hovered; }
				return UIButton::State::Normal;
			};
			const BarStates now{ entity, stateOf(Part::VerticalBar), stateOf(Part::HorizontalBar) };
			if (now.vertical != scroll.verticalBarState || now.horizontal != scroll.horizontalBarState) { changes.push_back(now); }
		});
		for (const BarStates& change : changes) {
			if (UIScrollView* scroll = world.Write<UIScrollView>(change.entity)) {
				scroll->verticalBarState   = change.vertical;
				scroll->horizontalBarState = change.horizontal;
			}
		}
	}

	// The topmost raycast target at a screen point: the draw order backwards (last drawn = on top).
	// A scrollbar counts as the scroll view, whether or not that is a raycast target itself.
	const UI::LayoutItem* UIInputSystem::TopmostAt(World& world, Math::vec2 point) const {
		for (auto it = m_layout.rbegin(); it != m_layout.rend(); ++it) {
			const UIRect* rect = world.Read<UIRect>(it->entity);
			const bool bar = it->part != UI::LayoutItem::Part::Element;
			if (rect && (rect->raycastTarget || bar) && it->Contains(point)) { return &*it; }
		}
		return nullptr;
	}

	bool UIInputSystem::InSight(World& world, const UI::LayoutItem& view) const {
		const Math::vec2 middle = view.ToScreen(Math::vec2(view.rect.x + view.rect.z, view.rect.y + view.rect.w) * 0.5f);
		const UI::LayoutItem* top = TopmostAt(world, middle);
		if (!top || top <= &view) { return true; }   // drawn before the view: behind it
		for (Entity e = top->entity; e.IsValid(); e = world.GetParent(e)) { if (e == view.entity) { return true; } }
		return false;
	}

	/*********************************************************************
	 \brief  One D-pad step: moves `pointer` to the nearest control in that
			 direction (screen pixels, y down), scrolling it into view when it
			 is in a list. On a slider, left and right change its value.
	 \return True when `pointer` changed.
	 *********************************************************************/
	bool UIInputSystem::StepTo(World& world, SystemContext& ctx, Math::vec2 direction, std::span<const Math::vec2> stops, Math::vec2& pointer) {
		using Part = UI::LayoutItem::Part;

		const UI::LayoutItem* current = TopmostAt(world, pointer);
		if (current && current->part != Part::Element) { current = nullptr; }
		const UISlider* slider = current ? ReadActive<UISlider>(world, current->entity) : nullptr;
		if (slider && slider->interactable && IsVertical(slider->direction) == (direction.y != 0.0f)) {
			const float range = slider->maxValue - slider->minValue;
			float step = range / 20.0f;
			if (slider->wholeNumbers) { step = std::max(1.0f, std::round(step)); }
			const float forward = (IsVertical(slider->direction) ? direction.y : direction.x) * (IsReversed(slider->direction) ? -1.0f : 1.0f);
			const float value = SliderClamp(*slider, slider->value + forward * step);
			if (value != slider->value) {
				const Entity entity = current->entity;
				if (UISlider* writable = world.Write<UISlider>(entity)) { writable->value = value; }
				ctx.events.EmitEngine(UIEvents::SliderChanged{ entity, value });
			}
			return false;
		}

		// The scroll view an element is in, or null.
		const auto viewAround = [&](Entity element) -> const UI::LayoutItem* {
			for (Entity e = world.GetParent(element); e.IsValid(); e = world.GetParent(e)) {
				for (const UI::LayoutItem& item : m_layout) { if (item.entity == e && item.scrollView && item.part == Part::Element) { return &item; } }
			}
			return nullptr;
		};
		const UI::LayoutItem* list = current ? viewAround(current->entity) : nullptr;
		// Nothing drawn over it. Scrolled out of view: only from inside that list, or it would count as below or above it.
		const auto reachable = [&](const UI::LayoutItem& item, Math::vec2 centre) {
			if (item.Contains(centre)) { const UI::LayoutItem* top = TopmostAt(world, centre); return top && top->entity == item.entity; }
			return list && viewAround(item.entity) == list;
		};

		// The nearest in that direction. From nowhere in particular with nothing that way: the nearest of all.
		//   left, right: only in the same row, however far;
		//   up, down:    the next row, so sideways counts little, and only from the control's edge;
		//   a stop has no size: sideways counts double.
		// In a list, everything else in it comes before what is outside.
		const float screenHeight = static_cast<float>(m_renderer.GetGameScreenSize().y);
		const float least = 8.0f * screenHeight / 1080.0f;   // less is the same row
		struct Best { float score = std::numeric_limits<float>::max(); Math::vec2 centre{ 0.0f }; const UI::LayoutItem* item = nullptr; bool found = false; };
		Best ahead, any;
		bool onControl = false;
		const auto offer = [&](Math::vec2 centre, const UI::LayoutItem* item) {
			const Math::vec2 way = centre - pointer;
			const float along = glm::dot(way, direction), across = std::abs(way.x * direction.y - way.y * direction.x);
			float aside = 2.0f * across;
			if (item) {
				const Math::vec4 box = item->Bounds();
				const float half = 0.5f * (direction.x != 0.0f ? box.w - box.y : box.z - box.x);
				const float gap  = std::max(0.0f, across - half);   // 0: straight ahead
				if (direction.x == 0.0f) { aside = 0.3f * gap + 0.1f * across; }
				else if (gap > 0.0f)     { aside = std::numeric_limits<float>::max(); }   // never less than Best's: not taken
				if (list && viewAround(item->entity) != list) { aside += 2.0f * screenHeight; }
			}
			const auto keep = [&](Best& best, float score) { if (score < best.score) { best = { score, centre, item, true }; } };
			keep(any, glm::length(way));
			if (along > least) { keep(ahead, along + aside); }
		};
		for (const UI::LayoutItem& item : m_layout) {
			if (item.part != Part::Element) { continue; }
			const UIButton* button = ReadActive<UIButton>(world, item.entity);
			const UISlider* bar    = ReadActive<UISlider>(world, item.entity);
			if (!(button && button->interactable) && !(bar && bar->interactable)) { continue; }
			if (&item == current) { onControl = true; continue; }
			const Math::vec2 centre = item.ToScreen(Math::vec2(item.rect.x + item.rect.z, item.rect.y + item.rect.w) * 0.5f);
			if (reachable(item, centre)) { offer(centre, &item); }
		}
		// The stop the pointer is on: the nearest, within a wider reach, as a thing may lift or grow under the
		// pointer and take its middle along.
		const Math::vec2* standing = nullptr;
		float reach = 60.0f * screenHeight / 1080.0f;
		for (const Math::vec2& stop : stops) {
			if (const float away = glm::length(stop - pointer); away <= reach) { reach = away; standing = &stop; onControl = true; }
		}
		for (const Math::vec2& stop : stops) {
			if (&stop != standing && !TopmostAt(world, stop)) { offer(stop, nullptr); }   // a thing in the scene, with no UI over it
		}
		const Best& best = ahead.found || onControl ? ahead : any;
		if (!best.found) { return false; }

		pointer = best.centre;
		if (const UI::LayoutItem* view = best.item ? viewAround(best.item->entity) : nullptr; view && view->scale > 0.0f) {
			const Math::vec2 offset = glm::clamp(UI::ScrollOffsetToShow(*view, *best.item), Math::vec2(0.0f), glm::max(view->ScrollRange(), Math::vec2(0.0f)));
			const Math::vec2 moved  = view->ScrollOffset() - offset;
			if (moved != Math::vec2(0.0f)) {
				pointer += view->ToScreen(moved) - view->ToScreen(Math::vec2(0.0f));
				if (UIScrollView* scroll = world.Write<UIScrollView>(view->entity)) { scroll->JumpTo(offset / view->scale); }
			}
		}
		return true;
	}

	/*********************************************************************
	 \brief  Lets a gamepad use the menus, by moving and pressing the mouse:
			 whatever works with the mouse works with the pad. Only while the
			 cursor is free, so never in the fight (UI::SetGamepadNavigation).
	 *********************************************************************/
	void UIInputSystem::UpdateGamepad(World& world, SystemContext& ctx) {
		const std::vector<Math::vec2> stops = std::exchange(g_gamepadStops, {});
		m_padScroll = false;
		// Not while a rebind listens: A or the D-pad may be the new button.
		const bool active = g_gamepadNavigation && Input::IsGamepadConnected() && Input::HasFocus() && !Input::IsMouseLocked() && !InputRebind::IsCapturingKeys();

		if (m_padPress && (!active || !Input::IsDown(KeyCode::GamepadA))) { Input::SetPointerButton(false); m_padPress = false; }
		if (!active) { m_padRepeat = 0.4f; m_padRest = Math::vec2(0.0f); return; }   // held since before: not a step at once

		const float dt = world.DeltaTime();
		const Math::vec2 stick = Input::GetGamepadLeftStick(), wheel = Input::GetGamepadRightStick();
		m_padScroll = wheel.y != 0.0f;
		if (m_padScroll) { Input::AddScroll({ 0.0f, wheel.y * 12.0f * dt }); }   // full tilt: 12 notches a second

		// The D-pad steps when pressed, and again while held.
		Math::vec2 direction(0.0f);
		bool pressed = false;
		for (const auto& [key, way] : { std::pair{ KeyCode::GamepadDpadUp, Math::vec2(0.0f, -1.0f) }, std::pair{ KeyCode::GamepadDpadDown, Math::vec2(0.0f, 1.0f) },
		                                std::pair{ KeyCode::GamepadDpadLeft, Math::vec2(-1.0f, 0.0f) }, std::pair{ KeyCode::GamepadDpadRight, Math::vec2(1.0f, 0.0f) } }) {
			if (Input::IsPressed(key)) { direction = way; pressed = true; }
			else if (!pressed && Input::IsDown(key)) { direction = way; }
		}
		bool step = pressed;
		if (pressed) { m_padRepeat = 0.4f; }
		else if (direction != Math::vec2(0.0f) && (m_padRepeat -= dt) <= 0.0f) { step = true; m_padRepeat = 0.12f; }

		if (step || stick != Math::vec2(0.0f)) {
			// Where the cursor is on the game screen; from the middle of the window when it is off it.
			Math::vec2 window = Input::GetMousePosition(), at(0.0f), other(0.0f);
			if (!m_renderer.WindowToGameScreen(window, at)) {
				window = Input::GetWindowSize() * 0.5f;
				if (!m_renderer.WindowToGameScreen(window, at)) { return; }
			}
			// Window units in a game pixel, from a second point (towards the middle, so it is on the screen too).
			const Math::vec2 screen(m_renderer.GetGameScreenSize());
			const Math::vec2 aside(at.x < screen.x * 0.5f ? 16.0f : -16.0f, at.y < screen.y * 0.5f ? 16.0f : -16.0f);
			if (!m_renderer.WindowToGameScreen(window + aside, other) || other.x == at.x || other.y == at.y) { return; }
			const Math::vec2 perPixel = aside / (other - at);

			Math::vec2 to = at;
			if (step) {
				UI::LayoutScreenCanvases(world, screen, m_layout, false);
				if (StepTo(world, ctx, direction, stops, to)) { Input::MovePointer(window + (to - at) * perPixel); }
				m_padRest = Math::vec2(0.0f);
			} else {
				// Slow near the middle for aiming at small things; full tilt crosses the screen's height in 0.8 s.
				to += Math::vec2(stick.x, -stick.y) * glm::length(stick) * screen.y * 1.25f * dt;
				to = glm::clamp(to, Math::vec2(0.0f), screen - 1.0f);
				const Math::vec2 wanted = window + (to - at) * perPixel + m_padRest;
				Input::MovePointer(wanted);
				m_padRest = wanted - glm::round(wanted);
			}
		}

		if (Input::IsPressed(KeyCode::GamepadA)) { Input::SetPointerButton(true); m_padPress = true; }
	}

	void UIInputSystem::Update(World& world, SystemContext& ctx) {

		UpdateGamepad(world, ctx);   // first: what it does with the mouse counts this frame

		// Where the mouse is on the game screen. Nowhere while the cursor is locked (mouse-look:
		// the hidden cursor still moves, and must not hover or press anything).
		glm::vec2 pointer(0.0f);
		// Nowhere either while a rebind listens for a mouse button: that click (or wheel turn) is
		// the new key, and must not also press or scroll what is under it.
		const bool rebinding = InputRebind::IsCapturingMouse();
		const bool onScreen = !rebinding && !Input::IsMouseLocked() && m_renderer.WindowToGameScreen(Input::GetMousePosition(), pointer);

		// The topmost raycast target under it.
		Entity target = kNullEntity;
		const UI::LayoutItem* targetItem = nullptr;
		if (onScreen) {
			const glm::uvec2 screen = m_renderer.GetGameScreenSize();
			UI::LayoutScreenCanvases(world, Math::vec2(screen), m_layout, false);
			targetItem = TopmostAt(world, pointer);
			if (targetItem) { target = targetItem->entity; }
		}

		const bool onElement = targetItem && targetItem->part == UI::LayoutItem::Part::Element;   // not on a scrollbar

		// The button under the mouse, if the target is one that can be used. A covering panel or a
		// disabled button still blocks (target stays set for IsPointerOverUI), but presses nothing.
		Entity hoveredButton = kNullEntity;
		if (onElement) {
			if (const UIButton* button = ReadActive<UIButton>(world, target); button && button->interactable) { hoveredButton = target; }
		}

		// The slider under the mouse, if it can be used.
		Entity hoveredSlider = kNullEntity;
		if (onElement) {
			if (const UISlider* slider = ReadActive<UISlider>(world, target); slider && slider->interactable) { hoveredSlider = target; }
		}

		// Press and click. A press that started on nothing (or on a blocker) clicks nothing.
		const bool down = Input::IsDown(KeyCode::MouseLeft);
		// A pad changes a slider with the D-pad (StepTo). Its A must not: the value would jump to the
		// cursor, which stands in the middle.
		if (Input::IsPressed(KeyCode::MouseLeft)) { m_pressed = hoveredButton; m_dragSlider = m_padPress ? kNullEntity : hoveredSlider; }
		if (m_dragSlider.IsValid() && (!down || !world.IsAlive(m_dragSlider))) { m_dragSlider = kNullEntity; }   // released / destroyed

		UpdateScrolling(world, onScreen, pointer, targetItem, down);   // before the click: a drag that scrolls cancels it

		// Slider drag: the value follows the mouse - from the press (a jump to where it landed) until
		// release, even outside the slider. Off the game screen it just holds its value.
		if (m_dragSlider.IsValid() && onScreen) {
			const UISlider* slider = ReadActive<UISlider>(world, m_dragSlider);   // switched off mid-drag: stops following
			const UI::LayoutItem* item = nullptr;
			for (const UI::LayoutItem& candidate : m_layout) { if (candidate.entity == m_dragSlider) { item = &candidate; break; } }
			if (slider && item) {
				const Math::vec2 local = Math::vec2(glm::inverse(item->toScreen) * glm::vec3(pointer, 1.0f));
				const float value = SliderValueAt(item->rect, *slider, item->scale, local);
				if (value != slider->value) {
					if (UISlider* writable = world.Write<UISlider>(m_dragSlider)) { writable->value = value; }
					ctx.events.EmitEngine(UIEvents::SliderChanged{ m_dragSlider, value });
				}
			}
		}
		if (m_pressed.IsValid() && !world.IsAlive(m_pressed)) { m_pressed = kNullEntity; }   // destroyed mid-press
		if (Input::IsReleased(KeyCode::MouseLeft)) {
			if (m_pressed.IsValid() && m_pressed == hoveredButton) {
				ctx.events.EmitEngine(UIEvents::ButtonClicked{ m_pressed });
				// Quit and Custom mean something only the app knows (close the game window, or stop
				// Play in the editor; run a named action), so they are reported, not carried out here.
				if (const UIButton* button = world.Read<UIButton>(m_pressed)) {
					if (button->onClick == UIButton::ClickAction::Quit) {
						ctx.events.EmitEngine(UIEvents::QuitRequested{ m_pressed });
					} else if (button->onClick == UIButton::ClickAction::Custom) {
						if (button->actionId.empty()) {
							CRU_USER_WARN("UI button (entity {}): onClick is Custom but actionId is empty", m_pressed.index);
						} else {
							ctx.events.EmitEngine(UIEvents::CustomAction{ m_pressed, button->actionId });
						}
					}
				}
				RunClickAction(world, m_pressed);
			}
			m_pressed = kNullEntity;
		}

		// Every button's state. Collected first and written after the loop, and only where it
		// changed, so steady frames stamp nothing as changed.
		m_stateChanges.clear();
		world.CreateQuery<const UIButton>().ForEach([&](Entity entity, const UIButton& button) {
			UIButton::State state = UIButton::State::Normal;
			if (!button.interactable)          { state = UIButton::State::Disabled; }
			else if (entity == hoveredButton)  { state = (entity == m_pressed && down) ? UIButton::State::Pressed : UIButton::State::Hovered; }
			if (button.state != state) { m_stateChanges.emplace_back(entity, state); }
		});
		for (const auto& [entity, state] : m_stateChanges) {
			if (UIButton* button = world.Write<UIButton>(entity)) { button->state = state; }
		}

		// Every slider's state: Pressed while dragged (wherever the mouse is), Hovered under it.
		m_stateChanges.clear();
		world.CreateQuery<const UISlider>().ForEach([&](Entity entity, const UISlider& slider) {
			UIButton::State state = UIButton::State::Normal;
			if (!slider.interactable)          { state = UIButton::State::Disabled; }
			else if (entity == m_dragSlider)   { state = UIButton::State::Pressed; }
			else if (entity == hoveredSlider)  { state = UIButton::State::Hovered; }
			if (slider.state != state) { m_stateChanges.emplace_back(entity, state); }
		});
		for (const auto& [entity, state] : m_stateChanges) {
			if (UISlider* slider = world.Write<UISlider>(entity)) { slider->state = state; }
		}

		// Gameplay asks this before acting on a click (Input::IsPointerOverUI).
		// `rebinding` counts as over the UI, so the click doesn't reach the game behind the menu.
		Input::SetPointerOverUI(rebinding || target.IsValid() || (m_pressed.IsValid() && down) || m_dragSlider.IsValid() || m_scrollDrag.IsValid());
	}

	void UIInputSystem::RunClickAction(World& world, Entity entity) {
		const UIButton* button = world.Read<UIButton>(entity);
		if (!button) { return; }

		switch (button->onClick) {
			case UIButton::ClickAction::None:
			case UIButton::ClickAction::Quit:     // reported as UIEvents::QuitRequested (see Update)
			case UIButton::ClickAction::Custom:   // reported as UIEvents::CustomAction
				break;

			case UIButton::ClickAction::CloseMenu:
				UI::SetMenuOpen(false);
				break;

			case UIButton::ClickAction::LoadScene: {
				if (!m_scenes) {
					CRU_USER_WARN("UI button (entity {}): can't load a scene - no scene manager", entity.index);
					break;
				}
				if (button->sceneAsset == 0) {
					CRU_USER_WARN("UI button (entity {}): onClick is LoadScene but no scene is picked", entity.index);
					break;
				}
				// Loaded by its GUID through the ResourceManager (SceneManager::RequestLoadAsset checks
				// it is still a scene in the project, and logs why if not). Applied at the next frame's
				// safe point (SceneManager::ApplyPending), never mid-system.
				if (!m_scenes->RequestLoadAsset(button->sceneAsset)) {
					CRU_USER_WARN("UI button (entity {}): its scene ({:X}) can't be loaded - it is no longer a scene in the project",
								  entity.index, button->sceneAsset);
					break;
				}
				// Close the menu, so the new level starts in mouse-look (UIMenuSystem locks the cursor
				// when nothing needs it any more).
				UI::SetMenuOpen(false);
				break;
			}
		}
	}

}   // NAMESPACE CRUCIBLE
