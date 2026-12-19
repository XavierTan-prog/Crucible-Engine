/*!
* @file			ShaderGraphPreviewSetup.h
* @author		Chewn Thing Kwan
* @par			kwan.c@digipen.edu
* @date			18 December 2026
*
* @brief		What the Shader Graph window's preview can be set to, and the sums behind it.
*
* The preview used to show every graph on a solid material in front of the sky. A graph made
* for an effect is worn by a see-through material, where its alpha matters and its lit-surface
* pins do not: so the preview can be told what kind of material to be (Blend), and what to
* stand in front of (Backdrop), next to which mesh and which textures it shows.
*
* Only the standard library is used here, so Tools/ShaderGraphTests can check it without the
* renderer or ImGui.
*
* All Content copyrighted 2026 DigiPen Institute of Technology Singapore.
* All Rights Reserved
*/
#pragma once

#include <algorithm>
#include <array>
#include <cmath>

namespace Crucible::ShaderGraph::PreviewSetup {

	// The kind of material the preview's mesh wears. The order is the combo's.
	enum Blend : int { kSolid = 0, kAdditive, kTransparent, kTransparentUnlit, kBlendCount };
	inline constexpr std::array<const char*, kBlendCount> kBlendNames{ "Solid", "Additive", "Transparent", "Transparent, Unlit" };

	// A material's three tick boxes for a blend. Anything out of range is solid.
	struct BlendFlags {
		bool additive = false;
		bool transparent = false;
		bool unlit = false;
	};
	constexpr BlendFlags FlagsOf(int blend) {
		switch (blend) {
		case kAdditive:         return { true,  false, false };
		case kTransparent:      return { false, true,  false };
		case kTransparentUnlit: return { false, true,  true  };
		default:                return {};
		}
	}

	// What is behind the mesh: the scene's sky (nothing is added), or a flat sheet of one grey.
	enum Backdrop : int { kSky = 0, kDark, kGrey, kLight, kBackdropCount };
	inline constexpr std::array<const char*, kBackdropCount> kBackdropNames{ "Sky", "Dark", "Grey", "Light" };

	// The sheet's brightness (linear, before the tone map); below 0 = no sheet.
	constexpr float BackdropLevel(int backdrop) {
		switch (backdrop) {
		case kDark:  return 0.01f;
		case kGrey:  return 0.18f;
		case kLight: return 0.8f;
		default:     return -1.0f;
		}
	}

	// How far behind the mesh's middle the sheet stands, in mesh radii, and how much wider than
	// the view it is there (so its edge never shows, turned or zoomed).
	inline constexpr float kBackdropBehind = 1.5f;
	inline constexpr float kBackdropSpare  = 1.6f;

	/*********************************************************************
	 \brief  Where the backdrop sheet goes: the model matrix (column by
	         column, as glm stores one) for the built-in Plane, which lies
	         in its own XZ from -0.5 to 0.5 with its face along +Y.
	 \param  place           the mesh's middle
	 \param  forward,right,up  the preview camera's axes (unit length)
	 \param  radius          the mesh's radius
	 \param  cameraDistance  from the camera to the mesh's middle
	 \param  fovYDegrees     the camera's field of view (the view is square)
	 \return The sheet square to the camera, kBackdropBehind radii behind
	         the mesh's middle, facing the camera, wider than the view.
	 *********************************************************************/
	inline std::array<float, 16> BackdropPlacement(const std::array<float, 3>& place, const std::array<float, 3>& forward,
	                                               const std::array<float, 3>& right, const std::array<float, 3>& up,
	                                               float radius, float cameraDistance, float fovYDegrees) {
		const float behind = (std::max)(radius, 0.0f) * kBackdropBehind;
		const float away   = (std::max)(cameraDistance, 0.0f) + behind;
		const float side   = (std::max)(2.0f * away * std::tan(fovYDegrees * 0.5f * 3.14159265f / 180.0f) * kBackdropSpare, 0.001f);
		std::array<float, 16> m{};
		for (size_t i = 0; i < 3; ++i) {
			m[0 + i]  = right[i] * side;            // the sheet's own x: across the view
			m[4 + i]  = -forward[i];                // its face: at the camera
			m[8 + i]  = up[i] * side;               // its own z: up the view
			m[12 + i] = place[i] + forward[i] * behind;
		}
		m[15] = 1.0f;
		return m;
	}

	// The preview camera's near and far planes for a mesh of this radius seen from this far:
	// a chosen mesh may be a centimetre across or a whole level piece, and the backdrop stands
	// behind it.
	struct Planes {
		float nearZ = 0.05f;
		float farZ = 200.0f;
	};
	inline Planes PlanesFor(float radius, float cameraDistance) {
		Planes planes;
		planes.nearZ = std::clamp(cameraDistance * 0.02f, 0.0005f, 1.0f);
		planes.farZ  = (std::max)(200.0f, (cameraDistance + (std::max)(radius, 0.0f) * kBackdropBehind) * 2.0f);
		return planes;
	}

}
