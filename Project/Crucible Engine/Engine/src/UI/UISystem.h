/*************************************************************************
  \file       UISystem.h
  \brief
    Screen-space UI: layout (UIRect -> a rectangle on the screen) and
    drawing (UIImage / UISlider / UIText -> quads for the renderer), shared by the game and the
    editor's UI Editor tab, plus UIRenderSystem, which draws the game's UI.
  \details
    Layout, per screen-space UICanvas (lowest sortOrder first):
      - The canvas's rect is the whole screen. Its scale turns reference
        pixels into screen pixels (CanvasScale).
      - Each child with a UIRect is placed inside its parent's rect from
        its anchors, pivot, position and size, then its own children inside
        it. Parents come before children, siblings in Hierarchy order, and
        that is also the draw order: later draws on top.
      - Canvas pixels: origin top-left, +y DOWN (UIRect::position too).
      - A child without a UIRect is skipped with its whole subtree, like
        Unity, where everything under a Canvas needs a RectTransform.
      - Rotation: each element is placed upright in its parent's space, then
        turned around its pivot (UIRect::rotation, counter-clockwise). Its
        children are placed inside it in that same turned space, so they
        turn with it. LayoutItem::toScreen is that space -> the screen.

    Input (UIInputSystem, PreUpdate, Play mode only): the mouse is turned
    into game-screen pixels (Renderer::WindowToGameScreen), the topmost
    element with raycastTarget under it is found (walking the draw order
    backwards, turned elements tested in their own space), button states are
    set, and clicks are sent as UIEvents::ButtonClicked. An element that is
    not a button still blocks: clicks never fall through a panel.

    Who calls what:
      - UIRenderSystem (PreRender, also in Edit mode): lays out against the
        game screen (Renderer::GetGameScreenSize), writes UIRect::computed,
        and submits the result with Renderer::SubmitUI (Game view / window).
      - The UI Editor tab: the same two functions against its design
        resolution, keeping the rects to itself (writeComputed = false), so
        the two never overwrite each other's numbers.
*************************************************************************/
#pragma once

// STL
#include <algorithm>
#include <array>
#include <cstdint>
#include <span>
#include <utility>
#include <vector>

// Third party
#include <glm/glm.hpp>

// Crucible engine
#include "ECS/Systems/IECSSystems.h"
#include "EngineExport.h"
#include "Graphics/UITypes.h"
#include "Graphics/WorldUITypes.h"   // world-space canvases are drawn as world UI panels
#include "UI/UIComponents.h"

namespace Crucible {

	class World;
	class Renderer;
	class ResourceManager;
	struct FontAsset;
	class SceneManager;
	class AssetManager;

	namespace UI {

		/// No clipping: UIDrawCommand's default clip rectangle.
		inline const Math::vec4 kNoClip = UIDrawCommand{}.clipRect;

		/// One laid-out UI element, or a scroll view's scrollbar (an extra item with the scroll
		/// view's entity, after its children because it is drawn over them).
		struct LayoutItem {
			enum class Part : std::uint8_t { Element, VerticalBar, HorizontalBar };

			Entity     entity{};
			Math::vec4 rect{ 0.0f };          // min x, min y, max x, max y, upright, in the element's own space
			Math::vec2 pivot{ 0.0f };         // the pivot point, in the same space
			glm::mat3  toScreen{ 1.0f };      // the element's own space -> screen (canvas) pixels; includes its rotation
			Math::vec4 parentRect{ 0.0f };    // the parent's rect, in the parent's space: what the anchors are fractions of
			glm::mat3  parentToScreen{ 1.0f };// its parent's space -> screen: turns a screen drag into a UIRect::position change
			float      scale = 1.0f;          // its canvas's reference -> screen scale (CanvasScale)
			Math::vec4 clip = kNoClip;        // the part of the screen it can show in: the scroll views it is inside

			Part       part = Part::Element;
			bool       scrollView = false;    // an element with an active UIScrollView: content is set
			Math::vec4 content{ 0.0f };       // scroll view: its whole content as scrolled now, in its own space (rect = the window)
			Math::vec4 handle{ 0.0f };        // scrollbar: the handle, in the same space (rect = the track)

			/// A point in the element's own space, on the screen.
			Math::vec2 ToScreen(Math::vec2 p) const { return Math::vec2(toScreen * glm::vec3(p, 1.0f)); }
			/// The four corners on the screen: top-left, top-right, bottom-right, bottom-left (before turning).
			std::array<Math::vec2, 4> Corners() const { return CornersOf(rect); }
			/// The same for any rectangle in the element's own space.
			std::array<Math::vec2, 4> CornersOf(const Math::vec4& r) const {
				return { ToScreen({ r.x, r.y }), ToScreen({ r.z, r.y }), ToScreen({ r.z, r.w }), ToScreen({ r.x, r.w }) };
			}
			/// Scroll view: how far it is scrolled, and the furthest it can be, in screen pixels.
			Math::vec2 ScrollOffset() const { return { rect.x - content.x, rect.y - content.y }; }
			Math::vec2 ScrollRange() const { return { (content.z - content.x) - (rect.z - rect.x), (content.w - content.y) - (rect.w - rect.y) }; }
			/// The upright screen box around the (possibly turned) corners: min x, min y, max x, max y.
			Math::vec4 Bounds() const {
				const auto c = Corners();
				Math::vec4 b(c[0], c[0]);
				for (const Math::vec2& p : c) { b.x = std::min(b.x, p.x); b.y = std::min(b.y, p.y); b.z = std::max(b.z, p.x); b.w = std::max(b.w, p.y); }
				return b;
			}
			/// True when a screen point is inside the (possibly turned) rect, where it isn't scrolled out of view.
			bool Contains(Math::vec2 screenPoint) const {
				if (screenPoint.x < clip.x || screenPoint.x >= clip.z || screenPoint.y < clip.y || screenPoint.y >= clip.w) { return false; }
				const Math::vec2 p = Math::vec2(glm::inverse(toScreen) * glm::vec3(screenPoint, 1.0f));
				return p.x >= rect.x && p.x < rect.z && p.y >= rect.y && p.y < rect.w;
			}
		};

		/*********************************************************************
		 \brief  Reference pixels -> screen pixels for a canvas on a screen of
				 `screenSize` pixels.
		 \return 1 when scaleWithScreenSize is off. Otherwise the larger scale
				 that still fits the whole reference page on the screen, so a
				 HUD laid out at 1920 x 1080 keeps its shape at any size and
				 nothing laid out on the page ends up off-screen.
		 *********************************************************************/
		ENGINE_API float CanvasScale(const UICanvas& canvas, Math::vec2 screenSize);

		/*********************************************************************
		 \brief  Lays out every screen-space UICanvas against a screen of
				 `screenSize` pixels.
		 \param[out] out          Cleared, then every element, in draw order.
		 \param[in] writeComputed Also store each rect in UIRect::computed
								  (only where it changed). The game does;
								  editor previews don't.
		 \param[in] unclipped     Scroll views that don't cut off their content
								  (the UI Editor tab, for the ones being edited).
		 *********************************************************************/
		ENGINE_API void LayoutScreenCanvases(World& world, Math::vec2 screenSize, std::vector<LayoutItem>& out, bool writeComputed,
		                                     std::span<const Entity> unclipped = {});

		/*********************************************************************
		 \brief  Lays out one world-space canvas's tree on its own page:
				 referenceResolution canvas pixels, origin top-left, +y down,
				 scale 1 (never fitted to a screen). The same per-element
				 layout as screen UI, so anchors, pivots, rotation and sibling
				 order work the same. UIRect::computed is not written (it
				 holds screen boxes).
		 \param[out] out  Cleared, then every element, in draw order.
		 *********************************************************************/
		ENGINE_API void LayoutWorldCanvas(World& world, Entity canvas, const UICanvas& settings, std::vector<LayoutItem>& out);

		/*********************************************************************
		 \brief  One element's layout as the world is right now, on a screen- or
				 world-space canvas, shown or not. For editor tools and scripts;
				 lays out the whole canvas.
		 \param[in] screenSize  A screen-space canvas is fitted to a screen of
								this many pixels. 0 (or a world-space canvas):
								its reference page, so sizes are reference
								pixels. Divide by LayoutItem::scale otherwise.
		 \return False if it isn't laid out (no canvas, a switched-off rect).
		 *********************************************************************/
		ENGINE_API bool LayoutElement(World& world, Entity element, LayoutItem& out, Math::vec2 screenSize = Math::vec2(0.0f));

		/*********************************************************************
		 \brief  The scroll offset (in the layout's pixels) that brings `element`
				 into `view`'s window, moving as little as possible: unchanged on
				 an axis where it already shows completely. An element bigger
				 than the window shows its top / left. Within the content.
		 \note   Both from the same canvas and screen size; view.scrollView.
		 *********************************************************************/
		ENGINE_API Math::vec2 ScrollOffsetToShow(const LayoutItem& view, const LayoutItem& element);

		/// What WithAnchors changes.
		struct AnchorChange {
			Math::vec2 anchorMin{ 0.5f };
			Math::vec2 anchorMax{ 0.5f };
			Math::vec2 pivot{ 0.5f };      // pass UIRect::pivot to keep it
			/// Also go there. An axis whose anchors are together keeps its size and sits against that
			/// part of the parent (0 = left / top edge, 0.5 = middle, 1 = right / bottom edge); an axis
			/// whose anchors are apart fills the space between them. A turned element is placed as if upright.
			bool       moveThere = false;
			float      margin = 0.0f;      // moveThere: the gap left at those edges, reference pixels
		};

		/*********************************************************************
		 \brief  `rect` with other anchors and pivot, showing exactly where
				 `item` (its layout now) has it: position and size make up the
				 difference. Or moved to the new anchors (moveThere).
		 *********************************************************************/
		ENGINE_API UIRect WithAnchors(const UIRect& rect, const LayoutItem& item, const AnchorChange& change);

		/*********************************************************************
		 \brief  Turns a world-space canvas's draw list (AppendDrawList, in page
				 pixels) into a world UI panel (Graphics/WorldUITypes.h): six
				 corners per triangle pair in the canvas's plane - metres from
				 the canvas entity, +y up, the page placed by settings.pivot and
				 sized by pixelsPerUnit.
		 \details Clip rects (Truncate / Ellipsis text) become exact cuts, the
				 atlas rect cut by the same share. A turned quad can't be cut
				 that way: it is left out unless it is wholly inside. Draw order is kept, so the
				 canvas's layering holds. Triangles are wound counter-clockwise
				 seen from the front (+z), like WorldText's.
		 \param[out] vertices, runs  Cleared first.
		 \return How far the farthest corner is from the canvas entity, in
				 metres before the Transform's scale. 0 = nothing to draw.
		 *********************************************************************/
		ENGINE_API float BuildWorldCanvasPanel(const UICanvas& settings, std::span<const UIVertex> vertices, std::span<const std::uint32_t> indices,
		                                       std::span<const UIDrawCommand> commands,
		                                       std::vector<WorldUIVertex>& outVertices, std::vector<WorldUIRun>& outRuns);

		/*********************************************************************
		 \brief  Appends what every laid-out element draws, in this order:
				 - UIImage: one textured quad cropped to its horizontal fill.
				   Its colour is multiplied by the UIButton tint if present.
				 - UISlider: track, fill, handle.
				 - UIText: one quad per glyph (Text/TextLayout.h), with the
				   font's atlas and draw mode. Truncate / Ellipsis cut at the
				   rect (clip rect when upright, whole glyphs when turned);
				   bitmap fonts are snapped to whole screen pixels.
				 Consecutive quads with the same texture, mode and clip share a
				 draw, so a label is one draw. Text layouts are cached between
				 calls and redone only when the text or its settings change.
		 \param[in] resources  Resolves UIImage::textureAsset into
							   UIImage::texture (as MeshRenderer does) and
							   UIText::fontAsset into a font. Null: images use
							   whatever UIImage::texture holds; no text is drawn.
		 *********************************************************************/
		ENGINE_API void AppendDrawList(World& world, const std::vector<LayoutItem>& items, ResourceManager* resources,
		                               std::vector<UIVertex>& vertices, std::vector<std::uint32_t>& indices,
		                               std::vector<UIDrawCommand>& commands);

		/*********************************************************************
		 \brief  Field units (see UITextEffects) per reference pixel, for text of
				 `fontSize` in this font. 0 for bitmap fonts (no field).
		 *********************************************************************/
		ENGINE_API float TextEffectFieldPerPixel(const FontAsset& font, float fontSize);

		/*********************************************************************
		 \brief  The widest outline + glow (+ bold) a font allows at `fontSize`,
				 in reference pixels: the distance field only reaches half its
				 pixel range past each edge. 0 for bitmap fonts. Raise the
				 font's Pixel Range in the Font Importer for more.
		 *********************************************************************/
		ENGINE_API float MaxTextEffectWidth(const FontAsset& font, float fontSize);

		/// Is the in-game menu open (UIMenuSystem)? Gameplay can use it to ignore input or pause.
		ENGINE_API bool IsMenuOpen();

		/*********************************************************************
		 \brief  Opens or closes the in-game menu from code - e.g. a "Resume"
				 button's UIEvents::ButtonClicked listener calls SetMenuOpen(false).
		 \note   Applied by UIMenuSystem at the start of the next frame, exactly
				 as if Escape had been pressed: menus shown / hidden, cursor
				 freed / locked.
		 *********************************************************************/
		ENGINE_API void SetMenuOpen(bool open);

		/*********************************************************************
		 \brief  May a gamepad use the UI (UIInputSystem)? While the cursor is
				 free the left stick moves it, the D-pad steps from control to
				 control, A is the left mouse button and the right stick the
				 wheel. On again at every Play. A screen that reads the pad
				 itself switches it off while it is shown.
		 *********************************************************************/
		ENGINE_API void SetGamepadNavigation(bool on);

		/*********************************************************************
		 \brief  A place outside the UI that the D-pad can step to, in screen
				 pixels: a 3D thing that scripts pick with the mouse. Counts for
				 one frame, so whoever has one adds it every frame.
		 *********************************************************************/
		ENGINE_API void AddGamepadStop(Math::vec2 screenPoint);

		/// Does the game want a free cursor right now (menu open, or a shown UICanvas::showsCursor
		/// canvas)? The editor checks it before re-locking the cursor on a Game-view click.
		ENGINE_API bool IsCursorNeeded();

	}   // NAMESPACE UI

	/*************************************************************************
	 \brief  Draws the game's screen-space UI every frame, in Edit mode too
			 (so the Game view shows the HUD while you build it).
	 \details
		Lays out against Renderer::GetGameScreenSize(), writes
		UIRect::computed, and hands the quads to Renderer::SubmitUI. Does
		nothing while there is no game screen (no Game view open).
	 *************************************************************************/
	class UIRenderSystem final : public IECSSystem {
	public:
		UIRenderSystem(Renderer& renderer, ResourceManager* resources) : m_renderer(renderer), m_resources(resources) {}

		void Update(World& world, CommandBuffer& commands) override;
		void Describe(SystemDesc& desc) const override;
		SystemStage Stage() const override { return SystemStage::PreRender; }

	private:
		Renderer&        m_renderer;
		ResourceManager* m_resources = nullptr;

		// Reused every frame, so steady-state frames don't allocate.
		std::vector<UI::LayoutItem> m_layout;
		std::vector<UIVertex>       m_vertices;
		std::vector<std::uint32_t>  m_indices;
		std::vector<UIDrawCommand>  m_commands;
	};

	/*************************************************************************
	 \brief  Draws every world-space UICanvas in the 3D scene, every frame, in
			 Edit mode too (so the Scene view shows it while you build it).
	 \details
		Each enabled world canvas (not under another canvas) is laid out on
		its page (UI::LayoutWorldCanvas), drawn into a UI draw list like
		screen UI (UI::AppendDrawList - images, sliders, text, effects),
		turned into a world UI panel (UI::BuildWorldCanvasPanel) and handed
		to Renderer::SubmitWorldUI with the canvas's world settings:
		billboard, always on top, double-sided, intensity, distance fade.
		Display only: nothing reads the mouse here.
	 *************************************************************************/
	class WorldCanvasSystem final : public IECSSystem {
	public:
		WorldCanvasSystem(Renderer& renderer, ResourceManager* resources) : m_renderer(renderer), m_resources(resources) {}

		void Update(World& world, CommandBuffer& commands) override;
		void Describe(SystemDesc& desc) const override;
		SystemStage Stage() const override { return SystemStage::PreRender; }

	private:
		Renderer&        m_renderer;
		ResourceManager* m_resources = nullptr;

		// Reused every frame, so steady-state frames don't allocate.
		std::vector<Entity>         m_canvases;
		std::vector<UI::LayoutItem> m_layout;
		std::vector<UI::LayoutItem> m_sceneLayout;   // m_layout without the elements hidden in the editor's Scene view
		std::vector<UIVertex>       m_vertices;
		std::vector<std::uint32_t>  m_indices;
		std::vector<UIDrawCommand>  m_commands;
		std::vector<WorldUIVertex>  m_panelVertices;
		std::vector<WorldUIRun>     m_panelRuns;
	};

	/*************************************************************************
	 \brief  Escape opens / closes the game's in-game menu: every canvas with
			 UICanvas::toggleWithEscape is shown or hidden (UICanvas::enabled),
			 and the cursor is freed so the menu's buttons can be clicked, then
			 locked again for mouse-look.
	 \details
		- Play mode only. The menu starts closed whenever Play (or Resume)
		  starts, so menu canvases can stay visible while you lay them out in
		  the editor - they are hidden as the game begins.
		- Escape only works in a scene with a menu canvas (a screen-space
		  canvas with toggleWithEscape); in any other scene it does nothing.
		- The cursor: held free (Input::MouseRelease::Menu) while the menu is
		  open or any shown canvas has UICanvas::showsCursor (a title screen).
		  When that stops, the game's latest Input::SetMouseLocked request
		  applies again - this never locks a cursor the game left free.
		- Menu canvases are kept matching the menu every frame, so a scene
		  loaded mid-Play has its menus hidden too.
		- Runs before UIInputSystem, so a menu opened this frame can already be
		  hovered.
	 *************************************************************************/
	class UIMenuSystem final : public IECSSystem {
	public:
		void Update(World& world, CommandBuffer& commands) override;
		void Describe(SystemDesc& desc) const override;
		SystemStage Stage() const override { return SystemStage::PreUpdate; }

	private:
		std::uint64_t       m_lastTick = 0;          // a gap means Play / Resume just started (same trick as ECSPlayerControllerSystem)
		bool                m_cursorNeeded = false;  // last frame's answer (the Menu release hold)
		std::vector<Entity> m_menus;                 // reused
	};

	/*************************************************************************
	 \brief  Mouse -> the game's screen-space UI, every frame while Playing:
			 button states (hover / pressed tints), clicks
			 (UIEvents::ButtonClicked) and Input::IsPointerOverUI().
	 \details
		Rules (Unity's Selectable):
		  - The target is the topmost element with raycastTarget under the
			mouse. A button under another raycast-target element is covered.
		  - Pressed: the mouse went down on this button and is still over it.
		  - Hovered: the mouse is over this button (and not pressing it).
		  - Click: released over the same button it went down on.
		  - Disabled: interactable is off. Never hovered, pressed or clicked.
		  - Switched off (World::SetComponentEnabled on the UIButton / UISlider
			or a component it requires): its press or drag is cancelled, so
			switching it back on before release neither clicks nor drags.
		Scroll views: the wheel scrolls the innermost one under the mouse that
		can still move that way. Dragging its content scrolls too: past a few
		pixels the press stops being a click, so a list of buttons can be
		dragged. Pressing a scrollbar's track jumps there. Glides (smooth
		wheel, scripts' ScrollTo, momentum after a drag) move here too;
		pressing the content or its scrollbar stops them.
		Sliders: pressing one jumps its value to the mouse, dragging follows
		it until release (even outside), each change sends
		UIEvents::SliderChanged; Pressed while dragged, Hovered under the mouse.
		A click sends UIEvents::ButtonClicked, then runs the button's own
		onClick action (load a scene, close the menu). Quit and Custom are
		only reported - UIEvents::QuitRequested / CustomAction - because what
		they mean is the app's call (GameApp quits / runs its action table;
		the editor stops Play / logs).
		While the cursor is locked (mouse-look) the UI ignores the mouse and
		every button shows Normal.
	 \note  SimulationOnly, so the editor's clicks in Edit mode never press
			buttons. Stop restores the scene, and states are not saved, so
			buttons come back Normal.
	 *************************************************************************/
	class UIInputSystem final : public IECSSystem {
	public:
		/// scenes: for UIButton::ClickAction::LoadScene, which loads by GUID through the
		/// ResourceManager (SceneManager::RequestLoadAsset). Null: that action only warns.
		UIInputSystem(Renderer& renderer, SceneManager* scenes)
			: m_renderer(renderer), m_scenes(scenes) {}

		void Update(World& world, SystemContext& ctx) override;
		void Describe(SystemDesc& desc) const override;
		SystemStage Stage() const override { return SystemStage::PreUpdate; }

	private:
		void RunClickAction(World& world, Entity button);   // UIButton::onClick, after the event is sent
		void UpdateScrolling(World& world, bool onScreen, Math::vec2 pointer, const UI::LayoutItem* target, bool down);
		void UpdateGamepad(World& world, SystemContext& ctx);   // moves and presses the mouse for a pad
		bool StepTo(World& world, SystemContext& ctx, Math::vec2 direction, std::span<const Math::vec2> stops, Math::vec2& pointer);
		const UI::LayoutItem* TopmostAt(World& world, Math::vec2 point) const;   // in m_layout, or null
		bool InSight(World& world, const UI::LayoutItem& view) const;            // a scroll view with nothing over its middle
		// ReactiveTo<UIButton, UISlider, UIScrollView> (Core.cpp): a control switched off drops its press / drag.
		void OnComponentDeactivated(World& world, Entity entity, ComponentId component) override;

		Renderer&                   m_renderer;
		SceneManager*               m_scenes = nullptr;
		std::vector<UI::LayoutItem> m_layout;     // this frame's layout at the game screen's size (reused)
		Entity                      m_pressed{};  // the button the current press started on (none: kNullEntity)
		Entity                      m_dragSlider{};  // the slider being dragged (none: kNullEntity)

		// Scrolling. A press on content remembers what it was on; the view it scrolls is picked once
		// the mouse has moved far enough to say which way.
		Entity                      m_scrollPress{};   // the element a possible content drag started on
		Entity                      m_scrollDrag{};    // the scroll view being dragged (none: kNullEntity)
		UI::LayoutItem::Part        m_scrollPart = UI::LayoutItem::Part::Element;   // its content, or which scrollbar
		Math::vec2                  m_scrollFrom{ 0.0f };     // content: where the press was, on the screen
		Math::vec2                  m_scrollStart{ 0.0f };    // content: the offset then, reference pixels
		Math::vec2                  m_scrollVelocity{ 0.0f }; // content: how fast the drag is moving it, reference pixels per second
		float                       m_scrollGrab = 0.0f;      // scrollbar: the mouse's distance from the handle's start, as a share of its length
		std::vector<std::pair<Entity, UIButton::State>> m_stateChanges;   // collected, then written

		// The gamepad.
		bool                        m_padPress = false;       // A holds the left mouse button
		bool                        m_padScroll = false;      // this frame's wheel is the right stick
		float                       m_padRepeat = 0.0f;       // seconds until a held D-pad steps again
		Math::vec2                  m_padRest{ 0.0f };        // the stick's movement that was less than a pixel
	};

}   // NAMESPACE CRUCIBLE
