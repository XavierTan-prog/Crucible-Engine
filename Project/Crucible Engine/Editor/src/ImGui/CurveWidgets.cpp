/*!
* @file			CurveWidgets.cpp
* @author		Chewn Thing Kwan
* @par			kwan.c@digipen.edu
* @date			16 December 2026
*
* @brief		The gradient and curve fields of the Inspector (see CurveWidgets.h).
*
* Each field is ONE ImGui item (an invisible button the size of the bar or the box) and works
* out for itself which key the pointer is on. Separate items for the keys would overlap that
* one and each other, and a key's id would change under the pointer the moment it was dragged
* past its neighbour. For the same reason the list is never re-sorted here: a key keeps its
* place in the list for as long as it exists (ParticleCurves sorts a copy when it evaluates).
*
* All Content copyrighted 2026 DigiPen Institute of Technology Singapore.
* All Rights Reserved
*/
#include "CurveWidgets.h"

#include "Graphics/Particles/ParticleCurves.h"

#include <imgui.h>

#include <algorithm>
#include <cmath>
#include <cstdio>

namespace Crucible::CurveWidgets {

	namespace {

		constexpr float kGrabPixels   = 7.0f;    // how near the pointer must be to a key to take it
		constexpr float kMarkerHalf   = 5.0f;    // half the width of a gradient key's marker
		constexpr float kPointRadius  = 4.0f;    // a curve's point
		constexpr float kInset        = 6.0f;    // times 0 and 1 (and a curve's lowest and highest) sit this far inside the
		                                         // field's edge, so a key there is whole and can be taken hold of from either side
		constexpr int   kBarSteps     = 64;      // pieces the colour bar is drawn in
		constexpr char const* kOffText = "off - double-click to add keys";
		constexpr char const* kHelp =
			"Double-click empty space: add a key\n"
			"Click a key: select it\n"
			"Drag a key: move it\n"
			"Right-click a key: remove it";

		// What a field remembers between frames (ImGui's storage for the window it is in).
		struct Remembered {
			ImGuiStorage* storage = nullptr;
			ImGuiID selectedId = 0, draggingId = 0;
			int selected = -1;   // the key whose numbers are shown under the field
			int dragging = -1;   // the key the pointer took hold of with the button still down
		};
		Remembered Recall(int count) {
			Remembered r;
			r.storage    = ImGui::GetStateStorage();
			r.selectedId = ImGui::GetID("##selected");
			r.draggingId = ImGui::GetID("##dragging");
			r.selected   = r.storage->GetInt(r.selectedId, -1);
			r.dragging   = r.storage->GetInt(r.draggingId, -1);
			if (r.selected >= count) { r.selected = -1; }   // the list changed behind the field (undo, another entity)
			if (r.dragging >= count) { r.dragging = -1; }
			return r;
		}
		void Remember(Remembered const& r) {
			r.storage->SetInt(r.selectedId, r.selected);
			r.storage->SetInt(r.draggingId, r.dragging);
		}

		// The label to the right of the field, on the field's first line, with its tooltip.
		void Label(char const* label, char const* tooltip) {
			char const* end = label;
			while (*end != '\0' && !(end[0] == '#' && end[1] == '#')) { ++end; }
			ImGui::SameLine(0.0f, ImGui::GetStyle().ItemInnerSpacing.x);
			ImGui::AlignTextToFramePadding();
			ImGui::TextUnformatted(label, end);
			bool const hasTooltip = tooltip != nullptr && tooltip[0] != '\0';
			ImGui::SetItemTooltip("%s%s%s", hasTooltip ? tooltip : "", hasTooltip ? "\n\n" : "", kHelp);
		}

		void OffText(ImDrawList* draw, ImVec2 min, ImVec2 max) {
			ImVec2 const size = ImGui::CalcTextSize(kOffText);
			draw->PushClipRect(min, max, true);
			draw->AddText(ImVec2(min.x + std::max((max.x - min.x - size.x) * 0.5f, 4.0f), min.y + (max.y - min.y - size.y) * 0.5f),
			              ImGui::GetColorU32(ImGuiCol_TextDisabled), kOffText);
			draw->PopClipRect();
		}

		ImU32 ToColour(glm::vec3 const& srgb) {
			return ImGui::ColorConvertFloat4ToU32(ImVec4(std::clamp(srgb.r, 0.0f, 1.0f), std::clamp(srgb.g, 0.0f, 1.0f), std::clamp(srgb.b, 0.0f, 1.0f), 1.0f));
		}

		float KeyTime(std::vector<float> const& keys, int stride, int index) {
			return std::clamp(ParticleCurves::Safe(keys[static_cast<size_t>(index) * static_cast<size_t>(stride)]), 0.0f, 1.0f);
		}
	}

	bool GradientField(char const* label, std::vector<float>& keys, char const* tooltip) {
		using namespace ParticleCurves;
		constexpr int stride = kGradientStride;

		ImGui::PushID(label);
		int        count = KeyCount(keys, stride);
		Remembered state = Recall(count);
		bool       changed = false;

		// The bar, and under it a strip the keys' markers hang in. One item for both.
		float const  width      = std::max(ImGui::CalcItemWidth(), 60.0f);
		float const  barHeight  = ImGui::GetFrameHeight();
		float const  markHeight = std::floor(ImGui::GetFontSize() * 0.7f);
		ImVec2 const origin     = ImGui::GetCursorScreenPos();
		ImVec2 const barMax(origin.x + width, origin.y + barHeight);
		float const  timeLeft   = origin.x + kInset;            // where time 0 is
		float const  timeWidth  = width - 2.0f * kInset;        // ... and how far it is to time 1

		ImGui::InvisibleButton("##bar", ImVec2(width, barHeight + markHeight));
		bool const   hovered   = ImGui::IsItemHovered();
		bool const   pressed   = ImGui::IsItemActivated();
		bool const   held      = ImGui::IsItemActive();
		ImVec2 const mouse     = ImGui::GetIO().MousePos;
		float const  mouseTime = std::clamp((mouse.x - timeLeft) / timeWidth, 0.0f, 1.0f);

		// The key under the pointer: the nearest along the bar, within reach.
		auto const keyUnderPointer = [&]() {
			int best = -1; float bestDistance = kGrabPixels;
			for (int i = 0; i < count; ++i) {
				float const distance = std::fabs(mouse.x - (timeLeft + KeyTime(keys, stride, i) * timeWidth));
				if (distance < bestDistance || (distance == bestDistance && i == state.selected)) { best = i; bestDistance = distance; }
			}
			return best;
		};

		if (hovered && ImGui::IsMouseDoubleClicked(ImGuiMouseButton_Left)) {
			if (count == 0) {
				SeedGradient(keys);
				state.selected = 0;
				changed = true;
			}
			else if (keyUnderPointer() < 0) {
				// A new key takes the colour the bar has there, so adding it changes nothing yet.
				glm::vec3 const colour = LinearToSrgb(Evaluate(PrepareGradient(keys), mouseTime));
				int const added = AddKey(keys, stride, mouseTime, &colour.x);
				if (added >= 0) { state.selected = added; state.dragging = added; changed = true; }
			}
		}
		else if (pressed) {
			state.selected = keyUnderPointer();   // a click on empty space selects nothing
			state.dragging = state.selected;
		}
		if (!held) { state.dragging = -1; }
		count = KeyCount(keys, stride);

		if (held && state.dragging >= 0 && state.dragging < count && ImGui::IsMouseDragging(ImGuiMouseButton_Left)) {
			if (KeyTime(keys, stride, state.dragging) != mouseTime) {
				SetKeyTime(keys, stride, state.dragging, mouseTime);
				changed = true;
			}
		}
		if (hovered && ImGui::IsMouseClicked(ImGuiMouseButton_Right)) {
			int const hit = keyUnderPointer();
			if (hit >= 0 && RemoveKey(keys, stride, hit)) {
				state.selected = -1;
				state.dragging = -1;
				changed = true;
				count = KeyCount(keys, stride);
			}
		}

		// Drawn after the edits, so the bar never shows last frame's keys.
		ImDrawList* const draw   = ImGui::GetWindowDrawList();
		ImU32 const       border = ImGui::GetColorU32(ImGuiCol_Border);
		if (count == 0) {
			draw->AddRectFilled(origin, barMax, ImGui::GetColorU32(ImGuiCol_FrameBg));
			OffText(draw, origin, barMax);
		}
		else {
			// The colours as the particles get them: blended in linear light, shown as sRGB.
			Gradient const gradient = PrepareGradient(keys);
			ImU32 before = ToColour(LinearToSrgb(Evaluate(gradient, 0.0f)));
			draw->AddRectFilled(origin, ImVec2(timeLeft, barMax.y), before);   // the margin before time 0
			for (int i = 1; i <= kBarSteps; ++i) {
				float const t    = static_cast<float>(i) / static_cast<float>(kBarSteps);
				ImU32 const here = ToColour(LinearToSrgb(Evaluate(gradient, t)));
				float const x0   = timeLeft + timeWidth * static_cast<float>(i - 1) / static_cast<float>(kBarSteps);
				float const x1   = timeLeft + timeWidth * t;
				draw->AddRectFilledMultiColor(ImVec2(x0, origin.y), ImVec2(x1, barMax.y), before, here, here, before);
				before = here;
			}
			draw->AddRectFilled(ImVec2(timeLeft + timeWidth, origin.y), barMax, before);   // ... and after time 1
			for (int i = 0; i < count; ++i) {
				if (i == state.selected) { continue; }   // the selected one last, on top
				float const  x = timeLeft + KeyTime(keys, stride, i) * timeWidth;
				size_t const base = static_cast<size_t>(i) * stride;
				draw->AddTriangleFilled(ImVec2(x, barMax.y), ImVec2(x - kMarkerHalf, barMax.y + markHeight), ImVec2(x + kMarkerHalf, barMax.y + markHeight),
				                        ToColour(glm::vec3(Safe(keys[base + 1]), Safe(keys[base + 2]), Safe(keys[base + 3]))));
				draw->AddTriangle(ImVec2(x, barMax.y), ImVec2(x - kMarkerHalf, barMax.y + markHeight), ImVec2(x + kMarkerHalf, barMax.y + markHeight), border);
			}
			if (state.selected >= 0 && state.selected < count) {
				float const  x = timeLeft + KeyTime(keys, stride, state.selected) * timeWidth;
				size_t const base = static_cast<size_t>(state.selected) * stride;
				draw->AddLine(ImVec2(x, origin.y), ImVec2(x, barMax.y), ImGui::GetColorU32(ImGuiCol_Text));
				draw->AddTriangleFilled(ImVec2(x, barMax.y), ImVec2(x - kMarkerHalf, barMax.y + markHeight), ImVec2(x + kMarkerHalf, barMax.y + markHeight),
				                        ToColour(glm::vec3(Safe(keys[base + 1]), Safe(keys[base + 2]), Safe(keys[base + 3]))));
				draw->AddTriangle(ImVec2(x, barMax.y), ImVec2(x - kMarkerHalf, barMax.y + markHeight), ImVec2(x + kMarkerHalf, barMax.y + markHeight),
				                  ImGui::GetColorU32(ImGuiCol_Text), 2.0f);
			}
		}
		draw->AddRect(origin, barMax, border);

		Label(label, tooltip);

		// The selected key's own numbers.
		if (state.selected >= 0 && state.selected < count) {
			size_t const base = static_cast<size_t>(state.selected) * stride;
			if (ImGui::ColorEdit3("key colour", &keys[base + 1])) { changed = true; }
			float time = KeyTime(keys, stride, state.selected);
			if (ImGui::SliderFloat("key time", &time, 0.0f, 1.0f, "%.3f")) {
				SetKeyTime(keys, stride, state.selected, time);
				changed = true;
			}
			bool const removeOne = ImGui::SmallButton("Remove key");
			ImGui::SameLine();
			bool const removeAll = ImGui::SmallButton("Remove all (off)");
			if (removeAll)      { keys.clear(); state.selected = -1; changed = true; }
			else if (removeOne) { RemoveKey(keys, stride, state.selected); state.selected = -1; changed = true; }
		}

		Remember(state);
		ImGui::PopID();
		return changed;
	}

	bool CurveField(char const* label, std::vector<float>& keys, float lowest, float highest,
	                float seedStart, float seedEnd, char const* tooltip) {
		using namespace ParticleCurves;
		constexpr int stride = kCurveStride;
		if (!(highest > lowest)) { highest = lowest + 1.0f; }

		ImGui::PushID(label);
		int        count = KeyCount(keys, stride);
		Remembered state = Recall(count);
		bool       changed = false;

		float const  width  = std::max(ImGui::CalcItemWidth(), 60.0f);
		float const  height = std::floor(ImGui::GetFrameHeight() * 3.5f);
		ImVec2 const origin = ImGui::GetCursorScreenPos();
		ImVec2 const boxMax(origin.x + width, origin.y + height);
		// The part of the box the curve is plotted in: time 0 to 1 across, lowest to highest up.
		ImVec2 const plotMin(origin.x + kInset, origin.y + kInset);
		ImVec2 const plotSize(width - 2.0f * kInset, height - 2.0f * kInset);

		ImGui::InvisibleButton("##curve", ImVec2(width, height));
		bool const   hovered    = ImGui::IsItemHovered();
		bool const   pressed    = ImGui::IsItemActivated();
		bool const   held       = ImGui::IsItemActive();
		ImVec2 const mouse      = ImGui::GetIO().MousePos;
		float const  mouseTime  = std::clamp((mouse.x - plotMin.x) / plotSize.x, 0.0f, 1.0f);
		float const  mouseValue = lowest + (highest - lowest) * std::clamp((plotMin.y + plotSize.y - mouse.y) / plotSize.y, 0.0f, 1.0f);

		// Where a key is drawn. A value outside the box (typed in a file) is shown on its edge.
		auto const place = [&](float time, float value) {
			float const up = std::clamp((Safe(value) - lowest) / (highest - lowest), 0.0f, 1.0f);
			return ImVec2(plotMin.x + std::clamp(Safe(time), 0.0f, 1.0f) * plotSize.x, plotMin.y + plotSize.y - up * plotSize.y);
		};
		auto const keyUnderPointer = [&]() {
			int best = -1; float bestDistance = kGrabPixels + 1.0f;
			for (int i = 0; i < count; ++i) {
				size_t const base = static_cast<size_t>(i) * stride;
				ImVec2 const at = place(keys[base], keys[base + 1]);
				float const distance = std::sqrt((mouse.x - at.x) * (mouse.x - at.x) + (mouse.y - at.y) * (mouse.y - at.y));
				if (distance < bestDistance || (distance == bestDistance && i == state.selected)) { best = i; bestDistance = distance; }
			}
			return best;
		};

		if (hovered && ImGui::IsMouseDoubleClicked(ImGuiMouseButton_Left)) {
			if (count == 0) {
				SeedCurve(keys, std::clamp(seedStart, lowest, highest), std::clamp(seedEnd, lowest, highest));
				state.selected = -1;
				changed = true;
			}
			else if (keyUnderPointer() < 0) {
				int const added = AddKey(keys, stride, mouseTime, &mouseValue);
				if (added >= 0) { state.selected = added; state.dragging = added; changed = true; }
			}
		}
		else if (pressed) {
			state.selected = keyUnderPointer();
			state.dragging = state.selected;
		}
		if (!held) { state.dragging = -1; }
		count = KeyCount(keys, stride);

		if (held && state.dragging >= 0 && state.dragging < count && ImGui::IsMouseDragging(ImGuiMouseButton_Left)) {
			size_t const base = static_cast<size_t>(state.dragging) * stride;
			if (keys[base] != mouseTime || keys[base + 1] != mouseValue) {
				keys[base]     = mouseTime;
				keys[base + 1] = mouseValue;
				changed = true;
			}
		}
		if (hovered && ImGui::IsMouseClicked(ImGuiMouseButton_Right)) {
			int const hit = keyUnderPointer();
			if (hit >= 0 && RemoveKey(keys, stride, hit)) {
				state.selected = -1;
				state.dragging = -1;
				changed = true;
				count = KeyCount(keys, stride);
			}
		}

		ImDrawList* const draw   = ImGui::GetWindowDrawList();
		ImU32 const       border = ImGui::GetColorU32(ImGuiCol_Border);
		ImU32 const       grid   = ImGui::GetColorU32(ImGuiCol_Border, 0.45f);
		draw->AddRectFilled(origin, boxMax, ImGui::GetColorU32(ImGuiCol_FrameBg));
		for (int i = 0; i <= 4; ++i) {   // quarters of life across, quarters of the range up
			float const x = plotMin.x + plotSize.x * static_cast<float>(i) * 0.25f;
			float const y = plotMin.y + plotSize.y * static_cast<float>(i) * 0.25f;
			draw->AddLine(ImVec2(x, origin.y), ImVec2(x, boxMax.y), grid);
			draw->AddLine(ImVec2(origin.x, y), ImVec2(boxMax.x, y), grid);
		}
		if (count == 0) {
			OffText(draw, origin, boxMax);
		}
		else {
			// The line: flat from the start of life to the first key, key to key, flat to the end.
			Curve const curve = PrepareCurve(keys);
			ImVec2 points[kMaxKeys + 2];
			int    used = 0;
			points[used++] = ImVec2(origin.x, place(0.0f, curve.value[0]).y);
			for (int i = 0; i < curve.count; ++i) { points[used++] = place(curve.time[i], curve.value[i]); }
			points[used++] = ImVec2(boxMax.x, place(1.0f, curve.value[curve.count - 1]).y);
			draw->PushClipRect(origin, boxMax, true);
			draw->AddPolyline(points, used, ImGui::GetColorU32(ImGuiCol_PlotLines), 2.0f);
			draw->PopClipRect();
			for (int i = 0; i < count; ++i) {
				size_t const base = static_cast<size_t>(i) * stride;
				ImVec2 const at = place(keys[base], keys[base + 1]);
				bool const   isSelected = i == state.selected;
				draw->AddCircleFilled(at, kPointRadius + (isSelected ? 1.0f : 0.0f), ImGui::GetColorU32(isSelected ? ImGuiCol_Text : ImGuiCol_PlotLines));
				draw->AddCircle(at, kPointRadius + (isSelected ? 1.0f : 0.0f), ImGui::GetColorU32(ImGuiCol_FrameBg));
			}
		}
		// What the top and the bottom of the box are worth.
		char text[32];
		std::snprintf(text, sizeof(text), "%g", static_cast<double>(highest));
		draw->AddText(ImVec2(plotMin.x + 3.0f, plotMin.y + 1.0f), ImGui::GetColorU32(ImGuiCol_TextDisabled), text);
		std::snprintf(text, sizeof(text), "%g", static_cast<double>(lowest));
		draw->AddText(ImVec2(plotMin.x + 3.0f, plotMin.y + plotSize.y - ImGui::GetFontSize() - 1.0f), ImGui::GetColorU32(ImGuiCol_TextDisabled), text);
		draw->AddRect(origin, boxMax, border);

		Label(label, tooltip);

		if (state.selected >= 0 && state.selected < count) {
			size_t const base = static_cast<size_t>(state.selected) * stride;
			float value = std::clamp(Safe(keys[base + 1]), lowest, highest);
			if (ImGui::SliderFloat("key value", &value, lowest, highest, "%.3f")) { keys[base + 1] = std::clamp(value, lowest, highest); changed = true; }
			float time = KeyTime(keys, stride, state.selected);
			if (ImGui::SliderFloat("key time", &time, 0.0f, 1.0f, "%.3f")) {
				SetKeyTime(keys, stride, state.selected, time);
				changed = true;
			}
			bool const removeOne = ImGui::SmallButton("Remove key");
			ImGui::SameLine();
			bool const removeAll = ImGui::SmallButton("Remove all (off)");
			if (removeAll)      { keys.clear(); state.selected = -1; changed = true; }
			else if (removeOne) { RemoveKey(keys, stride, state.selected); state.selected = -1; changed = true; }
		}

		Remember(state);
		ImGui::PopID();
		return changed;
	}
}
