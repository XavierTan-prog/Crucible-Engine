#pragma once
/*!
* @file			CurveWidgets.h
* @author		Chewn Thing Kwan
* @par			kwan.c@digipen.edu
* @date			16 December 2026
*
* @brief		Two Inspector fields for values that change over time: a colour bar with
*				keys (a gradient) and a box with points (a curve).
*
* Both edit a plain std::vector<float> laid out as Engine/src/Graphics/Particles/ParticleCurves.h
* says (a gradient: time, red, green, blue per key; a curve: time, value per key), which is what
* a component holds and a scene file stores. The Inspector draws them for properties marked
* MetaDataTypes::GRADIENT and MetaDataTypes::CURVE (ImGuiPanel_Inspector.cpp, DrawInstance).
*
* Using them is the same for both:
*   - an empty list shows as "off"; double-click it to switch it on (two keys);
*   - double-click empty space to add a key there (up to ParticleCurves::kMaxKeys);
*   - click a key to select it: its colour or value and its time can then be typed below;
*   - drag a key to move it (a gradient's key along the bar, a curve's point anywhere in the box);
*   - right-click a key to remove it. Removing the last one switches the field off again.
*
* Which key is selected is remembered per field for as long as the window is open (ImGui's own
* storage); nothing about that is saved.
*
* All Content copyrighted 2026 DigiPen Institute of Technology Singapore.
* All Rights Reserved
*/

#include <vector>

namespace Crucible::CurveWidgets {

	// A colour gradient. label goes to the right of the bar, like every Inspector field (text
	// after "##" is not shown); tooltip (may be null) shows when the pointer rests on the label.
	// True when keys changed this frame.
	bool GradientField(char const* label, std::vector<float>& keys, char const* tooltip = nullptr);

	// A curve. lowest and highest are the values at the bottom and the top of the box (values
	// are kept inside them); seedStart and seedEnd are what the two first keys are worth when an
	// empty curve is switched on (at time 0 and at time 1). True when keys changed this frame.
	bool CurveField(char const* label, std::vector<float>& keys, float lowest, float highest,
	                float seedStart, float seedEnd, char const* tooltip = nullptr);
}
