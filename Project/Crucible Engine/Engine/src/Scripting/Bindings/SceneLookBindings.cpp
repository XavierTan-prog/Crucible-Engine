/*************************************************************************
* \file:         SceneLookBindings.cpp
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          18 December 2026
* \version       1.0
* \brief         Internal calls behind the C# SceneLooks class
*                (ManagedScripts/Runtime/SceneLooks.cs).
*
* \details
*    Each call goes to the game's SceneLookBlend, which the Renderer owns
*    (Renderer::GetSceneLook; Graphics/SceneLook.h says what a look is and
*    how a blend runs). The Renderer is reached through Core (CurrentCore).
*
*    C# sends a look as one struct of every value plus which PARTS of it
*    count (exposure, sky, ambient, fog, grading, vignette); here a part
*    becomes the engine's settings it stands for.
*
**************************************************************************/
#include "Scripting/ScriptBindings.h"
#include "Scripting/ScriptInterop.h"
#include "Graphics/RenderSystem.h"
#include "Graphics/SceneLook.h"
#include "Core.h"
#if CRUCIBLE_WITH_MONO
#include <cstdint>
#include <mono/metadata/loader.h>

namespace Crucible::ScriptBindings
{
	namespace
	{
		using namespace ScriptingDetail;

		// Crucible.SceneLookParts (SceneLooks.cs), bit for bit.
		enum ManagedParts : int32_t
		{
			PartExposure = 1, PartSky = 2, PartAmbient = 4, PartFog = 8, PartGrading = 16, PartVignette = 32
		};

		// Crucible.SceneLookSettings (SceneLooks.cs), field for field.
		struct ManagedSceneLook
		{
			int32_t     parts;
			float       exposure;
			float       skyBrightness;
			ScriptColor ambientSky;
			ScriptColor ambientGround;
			float       ambientIntensity;
			float       fogDensity;
			ScriptColor fogColor;
			float       fogHeightFalloff;
			float       fogBaseHeight;
			float       fogStart;
			float       fogMaxOpacity;
			float       contrast;
			float       saturation;
			float       temperature;
			ScriptColor colorFilter;
			float       vignetteIntensity;
			float       vignetteSoftness;
		};
		static_assert(sizeof(ManagedSceneLook) == 120, "must match the C# struct");

		glm::vec3 Rgb(const ScriptColor& colour) { return glm::vec3(colour.r, colour.g, colour.b); }

		SceneLook ToEngine(const ManagedSceneLook& managed)
		{
			using F = SceneLookField;
			SceneLook look;
			if (managed.parts & PartExposure)
				look.Set(F::Exposure, managed.exposure);
			if (managed.parts & PartSky)
				look.Set(F::SkyIntensity, managed.skyBrightness);
			if (managed.parts & PartAmbient)
			{
				look.Set(F::AmbientSky, Rgb(managed.ambientSky));
				look.Set(F::AmbientGround, Rgb(managed.ambientGround));
				look.Set(F::AmbientIntensity, managed.ambientIntensity);
			}
			if (managed.parts & PartFog)
			{
				look.Set(F::FogDensity, managed.fogDensity);
				look.Set(F::FogColour, Rgb(managed.fogColor));
				look.Set(F::FogHeightFalloff, managed.fogHeightFalloff);
				look.Set(F::FogBaseHeight, managed.fogBaseHeight);
				look.Set(F::FogStart, managed.fogStart);
				look.Set(F::FogMaxOpacity, managed.fogMaxOpacity);
			}
			if (managed.parts & PartGrading)
			{
				look.Set(F::Contrast, managed.contrast);
				look.Set(F::Saturation, managed.saturation);
				look.Set(F::Temperature, managed.temperature);
				look.Set(F::ColourFilter, Rgb(managed.colorFilter));
			}
			if (managed.parts & PartVignette)
			{
				look.Set(F::VignetteIntensity, managed.vignetteIntensity);
				look.Set(F::VignetteSoftness, managed.vignetteSoftness);
			}
			return look;   // the blend itself leaves out values that are not numbers
		}

		SceneLookBlend* Blend() noexcept
		{
			Core* core = CurrentCore();
			return core ? &core->GetRenderer().GetSceneLook() : nullptr;
		}

		/*********************************************************************
		 \brief  C# SceneLooks.BlendTo.
		 \return 0 with no engine or a null look.
		 *********************************************************************/
		int32_t ManagedSceneLookBlendTo(const ManagedSceneLook* look, float seconds) noexcept
		{
			SceneLookBlend* blend = Blend();
			if (!blend || !look)
				return 0;
			blend->BlendTo(ToEngine(*look), seconds);
			return 1;
		}

		/*********************************************************************
		 \brief  C# SceneLooks.Restore: blends back to the scene's own look.
		 *********************************************************************/
		int32_t ManagedSceneLookRestore(float seconds) noexcept
		{
			SceneLookBlend* blend = Blend();
			if (!blend)
				return 0;
			blend->BlendTo(SceneLook{}, seconds);
			return 1;
		}

		/*********************************************************************
		 \brief  C# SceneLooks.IsActive / IsBlending / Progress, in one call.
		 \return 0 (and nothing written) with no engine.
		 *********************************************************************/
		int32_t ManagedSceneLookGetState(int32_t* active, int32_t* blending, float* progress) noexcept
		{
			const SceneLookBlend* blend = Blend();
			if (!blend || !active || !blending || !progress)
				return 0;
			*active   = blend->Active() ? 1 : 0;
			*blending = blend->Blending() ? 1 : 0;
			*progress = blend->Progress();
			return 1;
		}

		template <typename Fn>
		void Add(const char* name, Fn* function)
		{
			mono_add_internal_call(name, reinterpret_cast<const void*>(function));
		}
	}

	void RegisterSceneLookBindings()
	{
		Add("Crucible.SceneLooks::BlendToInternal", &ManagedSceneLookBlendTo);
		Add("Crucible.SceneLooks::RestoreInternal", &ManagedSceneLookRestore);
		Add("Crucible.SceneLooks::GetStateInternal", &ManagedSceneLookGetState);
	}
}
#endif
