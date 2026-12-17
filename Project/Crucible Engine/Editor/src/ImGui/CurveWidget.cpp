/*!
* @file		CurveWidget.cpp
* @brief	The Inspector's editor for a Crucible.Curve field (ManagedScripts/Runtime/Curve.cs):
*			a small graph on the field's row (click it to open the big editor: drag points,
*			double-click to add one, right-click to remove one, or pick a preset) and the
*			curve's Wrap / Period settings under it. EvaluateCurvePoints is Curve.cs's maths.
*/
#include "ImGui/ScriptFieldWidgets.h"

#include <imgui.h>
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <string>
#include <utility>
#include <vector>

namespace {
	using Crucible::ScriptFieldType;
	using Crucible::ScriptFieldValue;

	ScriptFieldValue* Member(ScriptFieldValue& group, char const* name) {
		for (auto& inner : group.elements) if (inner.name == name) return &inner;
		return nullptr;
	}

	// A Vector2 item of the Points list.
	ScriptFieldValue MakePoint(float x, float y) {
		ScriptFieldValue point;
		point.type = ScriptFieldType::Struct;
		point.componentType = "Crucible.Vector2";
		for (char const* axis : { "X", "Y" }) {
			ScriptFieldValue value;
			value.declaringType = "Crucible.Vector2";
			value.name = axis;
			value.type = ScriptFieldType::Single;
			value.single = axis[0] == 'X' ? x : y;
			point.elements.push_back(std::move(value));
		}
		return point;
	}

	struct Points {
		std::vector<float> xs, ys;
	};

	Points Read(ScriptFieldValue const* list) {
		Points points;
		if (!list) return points;
		for (auto const& item : list->elements) {
			float x = 0.0f, y = 0.0f;
			for (auto const& inner : item.elements) {
				if (inner.name == "X") x = inner.single;
				else if (inner.name == "Y") y = inner.single;
			}
			points.xs.push_back(x);
			points.ys.push_back(y);
		}
		return points;
	}

	void Write(ScriptFieldValue& list, Points const& points) {
		list.elements.clear();
		for (std::size_t i = 0; i < points.xs.size(); ++i) list.elements.push_back(MakePoint(points.xs[i], points.ys[i]));
	}

	struct PresetPoint { float x, y; };
	struct Preset {
		char const* name;
		bool smooth;
		std::vector<PresetPoint> points;
	};

	std::vector<Preset> const& Presets() {
		static std::vector<Preset> const presets = {
			{ "Flat",        false, { {0, 1}, {1, 1} } },
			{ "Rise",        false, { {0, 0}, {1, 1} } },
			{ "Fall",        false, { {0, 1}, {1, 0} } },
			{ "Ease In",     true,  { {0, 0}, {.25f, .0625f}, {.5f, .25f}, {.75f, .5625f}, {1, 1} } },
			{ "Ease Out",    true,  { {0, 0}, {.25f, .4375f}, {.5f, .75f}, {.75f, .9375f}, {1, 1} } },
			{ "Ease In-Out", true,  { {0, 0}, {.25f, .15625f}, {.5f, .5f}, {.75f, .84375f}, {1, 1} } },
			{ "Sine",        true,  { {0, 0}, {.25f, 1}, {.5f, 0}, {.75f, -1}, {1, 0} } },
			{ "Cosine",      true,  { {0, 1}, {.25f, 0}, {.5f, -1}, {.75f, 0}, {1, 1} } },
			{ "Bump",        true,  { {0, 0}, {.5f, 1}, {1, 0} } },
			{ "Pause",       false, { {0, 1}, {.3f, 0}, {.6f, 0}, {1, 1} } },
			{ "Late Step",   false, { {0, 0}, {.95f, 0}, {1, 1} } },
			{ "Reverse",     false, { {0, 1}, {.5f, 0}, {1, -1} } },
		};
		return presets;
	}

	// The y range shown: the points' values and the curve between them, with 0 and 1 always in.
	std::pair<float, float> Range(Points const& points, bool smooth) {
		float lo = 0.0f, hi = 1.0f;
		for (int i = 0; i <= 64; ++i) {
			float const y = Crucible::ScriptFieldWidgets::EvaluateCurvePoints(points.xs, points.ys, smooth, static_cast<float>(i) / 64.0f);
			lo = std::min(lo, y);
			hi = std::max(hi, y);
		}
		float const pad = (hi - lo) * 0.08f;
		return { lo - pad, hi + pad };
	}

	// The graph in a rectangle: grid lines at 0 and 1, the curve, and (big) the points.
	void DrawGraph(ImDrawList* draw, ImVec2 min, ImVec2 max, Points const& points, bool smooth, std::pair<float, float> range,
	               int hovered = -1, bool showPoints = false) {
		draw->AddRectFilled(min, max, IM_COL32(32, 34, 38, 255), 3.0f);
		auto const toScreen = [&](float x, float y) {
			float const v = (y - range.first) / std::max(1e-6f, range.second - range.first);
			return ImVec2(min.x + x * (max.x - min.x), max.y - v * (max.y - min.y));
		};
		for (float level : { 0.0f, 1.0f }) {
			float const y = toScreen(0.0f, level).y;
			if (y >= min.y && y <= max.y) draw->AddLine(ImVec2(min.x, y), ImVec2(max.x, y), IM_COL32(80, 84, 92, 255));
		}
		if (showPoints)
			for (float x : { 0.25f, 0.5f, 0.75f }) {
				float const px = toScreen(x, 0.0f).x;
				draw->AddLine(ImVec2(px, min.y), ImVec2(px, max.y), IM_COL32(52, 55, 62, 255));
			}
		int const samples = showPoints ? 160 : 64;
		ImVec2 previous = toScreen(0.0f, Crucible::ScriptFieldWidgets::EvaluateCurvePoints(points.xs, points.ys, smooth, 0.0f));
		for (int i = 1; i <= samples; ++i) {
			float const t = static_cast<float>(i) / static_cast<float>(samples);
			ImVec2 const next = toScreen(t, Crucible::ScriptFieldWidgets::EvaluateCurvePoints(points.xs, points.ys, smooth, t));
			draw->AddLine(previous, next, IM_COL32(90, 220, 110, 255), showPoints ? 2.0f : 1.5f);
			previous = next;
		}
		if (showPoints)
			for (std::size_t i = 0; i < points.xs.size(); ++i)
				draw->AddCircleFilled(toScreen(points.xs[i], points.ys[i]), static_cast<int>(i) == hovered ? 6.0f : 4.5f,
				                      static_cast<int>(i) == hovered ? IM_COL32(255, 230, 120, 255) : IM_COL32(235, 235, 235, 255));
		draw->AddRect(min, max, IM_COL32(70, 74, 82, 255), 3.0f);
	}

	// The big editor (inside the popup). True when the points changed.
	bool EditGraph(Points& points, bool& smooth) {
		static int dragging = -1;
		static std::pair<float, float> frozen{ 0.0f, 1.0f };   // the y range, held while a point is dragged
		bool changed = false;
		ImVec2 const size(420.0f, 220.0f);
		ImGui::InvisibleButton("##canvas", size, ImGuiButtonFlags_MouseButtonLeft | ImGuiButtonFlags_MouseButtonRight);
		ImVec2 const min = ImGui::GetItemRectMin(), max = ImGui::GetItemRectMax();
		std::pair<float, float> const range = dragging >= 0 ? frozen : Range(points, smooth);
		auto const toScreen = [&](float x, float y) {
			float const v = (y - range.first) / std::max(1e-6f, range.second - range.first);
			return ImVec2(min.x + x * (max.x - min.x), max.y - v * (max.y - min.y));
		};
		auto const fromScreen = [&](ImVec2 p) {
			float const x = std::clamp((p.x - min.x) / (max.x - min.x), 0.0f, 1.0f);
			float const y = range.first + (max.y - p.y) / (max.y - min.y) * (range.second - range.first);
			return std::make_pair(x, y);
		};
		ImVec2 const mouse = ImGui::GetIO().MousePos;
		int hovered = -1;
		if (ImGui::IsItemHovered() || dragging >= 0)
			for (std::size_t i = 0; i < points.xs.size(); ++i) {
				ImVec2 const p = toScreen(points.xs[i], points.ys[i]);
				if ((p.x - mouse.x) * (p.x - mouse.x) + (p.y - mouse.y) * (p.y - mouse.y) <= 64.0f) { hovered = static_cast<int>(i); break; }
			}
		if (ImGui::IsItemHovered() && ImGui::IsMouseClicked(ImGuiMouseButton_Left) && hovered >= 0) { dragging = hovered; frozen = range; }
		if (dragging >= 0 && dragging < static_cast<int>(points.xs.size())) {
			if (ImGui::IsMouseDown(ImGuiMouseButton_Left)) {
				auto [x, y] = fromScreen(mouse);
				std::size_t const i = static_cast<std::size_t>(dragging);
				if (i == 0) x = 0.0f;                                   // the ends stay at time 0 and 1
				else if (i + 1 == points.xs.size()) x = 1.0f;
				else x = std::clamp(x, points.xs[i - 1] + 0.001f, points.xs[i + 1] - 0.001f);
				if (x != points.xs[i] || y != points.ys[i]) { points.xs[i] = x; points.ys[i] = y; changed = true; }
				hovered = dragging;
			}
			else dragging = -1;
		}
		else dragging = -1;
		if (ImGui::IsItemHovered() && ImGui::IsMouseDoubleClicked(ImGuiMouseButton_Left) && hovered < 0) {
			auto const [x, y] = fromScreen(mouse);
			auto const at = std::upper_bound(points.xs.begin(), points.xs.end(), x) - points.xs.begin();
			if (at > 0 && at < static_cast<std::ptrdiff_t>(points.xs.size())) {
				points.xs.insert(points.xs.begin() + at, x);
				points.ys.insert(points.ys.begin() + at, y);
				changed = true;
			}
		}
		if (ImGui::IsItemHovered() && ImGui::IsMouseClicked(ImGuiMouseButton_Right) && hovered > 0 &&
		    hovered + 1 < static_cast<int>(points.xs.size())) {
			points.xs.erase(points.xs.begin() + hovered);
			points.ys.erase(points.ys.begin() + hovered);
			hovered = -1;
			changed = true;
		}
		DrawGraph(ImGui::GetWindowDrawList(), min, max, points, smooth, range, hovered, true);
		char scale[64];
		std::snprintf(scale, sizeof(scale), "%.3g", range.second);
		ImGui::GetWindowDrawList()->AddText(ImVec2(min.x + 4.0f, min.y + 2.0f), IM_COL32(150, 150, 150, 255), scale);
		std::snprintf(scale, sizeof(scale), "%.3g", range.first);
		ImGui::GetWindowDrawList()->AddText(ImVec2(min.x + 4.0f, max.y - ImGui::GetTextLineHeight() - 2.0f), IM_COL32(150, 150, 150, 255), scale);
		if (hovered >= 0) ImGui::SetTooltip("time %.3f\nvalue %.4g", points.xs[static_cast<std::size_t>(hovered)], points.ys[static_cast<std::size_t>(hovered)]);
		ImGui::TextDisabled("Drag a point to move it, double-click to add one, right-click one to remove it.");
		return changed;
	}
}

float Crucible::ScriptFieldWidgets::EvaluateCurvePoints(std::vector<float> const& xs, std::vector<float> const& ys, bool smooth, float t) {
	std::size_t const count = std::min(xs.size(), ys.size());
	if (count == 0) return 0.0f;
	if (count == 1 || t <= xs[0]) return ys[0];
	std::size_t const last = count - 1;
	if (t >= xs[last]) return ys[last];
	std::size_t i = 0;
	while (i < last - 1 && t > xs[i + 1]) ++i;
	float const span = xs[i + 1] - xs[i];
	float const u = span > 1e-6f ? (t - xs[i]) / span : 0.0f;
	if (!smooth) return ys[i] + (ys[i + 1] - ys[i]) * u;
	// Cubic Hermite, each point's slope from its left neighbour to its right one (as Curve.cs).
	auto const slope = [&](std::size_t k) {
		std::size_t const a = k > 0 ? k - 1 : k, b = k < last ? k + 1 : k;
		float const dx = xs[b] - xs[a];
		return dx > 1e-6f ? (ys[b] - ys[a]) / dx : 0.0f;
	};
	float const m1 = slope(i) * span, m2 = slope(i + 1) * span;
	float const u2 = u * u, u3 = u2 * u;
	return (2.0f * u3 - 3.0f * u2 + 1.0f) * ys[i] + (u3 - 2.0f * u2 + u) * m1 + (-2.0f * u3 + 3.0f * u2) * ys[i + 1] + (u3 - u2) * m2;
}

bool Crucible::ScriptFieldWidgets::CurveField(ScriptFieldValue& curve, std::string const& label) {
	ScriptFieldValue* list = Member(curve, "Points");
	ScriptFieldValue* smooth = Member(curve, "Smooth");
	if (!list || !smooth) { ImGui::TextDisabled("%s: not a curve", label.c_str()); return false; }
	Points points = Read(list);
	bool changed = false;

	// The row: the small graph (click to edit) and the label.
	float const width = ImGui::CalcItemWidth();
	ImVec2 const size(width, ImGui::GetFrameHeight() * 1.6f);
	if (ImGui::InvisibleButton("##graph", size)) ImGui::OpenPopup("##curve");
	bool const hovered = ImGui::IsItemHovered();
	ImVec2 const min = ImGui::GetItemRectMin(), max = ImGui::GetItemRectMax();
	DrawGraph(ImGui::GetWindowDrawList(), min, max, points, smooth->boolean, Range(points, smooth->boolean));
	if (hovered) ImGui::SetTooltip("Click to edit the curve");
	if (label.rfind("##", 0) != 0) {
		ImGui::SameLine(0.0f, ImGui::GetStyle().ItemInnerSpacing.x);
		ImGui::AlignTextToFramePadding();
		ImGui::TextUnformatted(label.c_str());
	}

	if (ImGui::BeginPopup("##curve")) {
		ImGui::TextUnformatted(label.rfind("##", 0) == 0 ? "Curve" : label.c_str());
		// Presets: replace the points.
		for (std::size_t p = 0; p < Presets().size(); ++p) {
			Preset const& preset = Presets()[p];
			if (p > 0 && p % 6 != 0) ImGui::SameLine();
			if (ImGui::SmallButton(preset.name)) {
				points.xs.clear();
				points.ys.clear();
				for (auto const& [x, y] : preset.points) { points.xs.push_back(x); points.ys.push_back(y); }
				smooth->boolean = preset.smooth;
				changed = true;
			}
		}
		bool round = smooth->boolean;
		if (ImGui::Checkbox("Smooth", &round)) { smooth->boolean = round; changed = true; }
		if (ImGui::IsItemHovered()) ImGui::SetTooltip("A smooth line through the points (otherwise straight lines between them)");
		if (points.xs.size() < 2) {   // fewer than two points can't be edited by dragging
			points.xs = { 0.0f, 1.0f };
			points.ys = { points.ys.empty() ? 1.0f : points.ys[0], points.ys.empty() ? 1.0f : points.ys[0] };
			changed = true;
		}
		changed |= EditGraph(points, smooth->boolean);
		if (ImGui::TreeNode("Points (exact values)")) {
			for (std::size_t i = 0; i < points.xs.size(); ++i) {
				ImGui::PushID(static_cast<int>(i));
				float v[2] = { points.xs[i], points.ys[i] };
				ImGui::SetNextItemWidth(220.0f);
				if (ImGui::InputFloat2("##point", v, "%.4g") && std::isfinite(v[0]) && std::isfinite(v[1])) {
					float const lo = i == 0 ? 0.0f : points.xs[i - 1];
					float const hi = i + 1 == points.xs.size() ? 1.0f : points.xs[i + 1];
					points.xs[i] = i == 0 ? 0.0f : i + 1 == points.xs.size() ? 1.0f : std::clamp(v[0], lo, hi);
					points.ys[i] = v[1];
					changed = true;
				}
				ImGui::SameLine();
				ImGui::TextDisabled("time, value");
				ImGui::PopID();
			}
			ImGui::TreePop();
		}
		ImGui::EndPopup();
	}
	if (changed) Write(*list, points);

	// The curve's settings under the graph.
	ImGui::Indent();
	ScriptFieldValue* wrap = Member(curve, "Wrap");
	ScriptFieldValue* period = Member(curve, "Period");
	ScriptFieldValue* lifetime = Member(curve, "PeriodIsLifetime");
	if (wrap) changed |= DrawValue(*wrap, "Wrap");
	if (lifetime) changed |= DrawValue(*lifetime, "Period Is Lifetime");
	if (period && !(lifetime && lifetime->boolean)) changed |= DrawValue(*period, "Period (s)");
	ImGui::Unindent();
	return changed;
}
