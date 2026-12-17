/*************************************************************************
* \file:         ScreenEffectsBindings.cpp
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          12 December 2026
* \version       1.0
* \brief         Internal calls behind the C# ScreenEffects class
*                (ManagedScripts/Runtime/ScreenEffects.cs).
*
* \details
*    Each call goes to the game's ScreenEffectStack, which the Renderer owns
*    (Renderer::GetScreenEffects; Graphics/ScreenEffects.h says what the
*    effects are and how layers combine). The Renderer is reached through
*    Core (CurrentCore), because the one the Camera bindings hold is const.
*
*    A layer's name never crosses: the C# side sends its key (the same hash
*    as ScreenEffectStack::Key), so a call made every frame allocates
*    nothing.
*
**************************************************************************/
#include "Scripting/ScriptBindings.h"
#include "Scripting/ScriptInterop.h"
#include "Graphics/RenderSystem.h"
#include "Graphics/ScreenEffects.h"
#include "Core.h"
#if CRUCIBLE_WITH_MONO
#include <cstdint>
#include <mono/metadata/loader.h>

namespace Crucible::ScriptBindings
{
	namespace
	{
		using namespace ScriptingDetail;

		// Crucible.ScreenEffect (ScreenEffects.cs), field for field. The colours' alpha is not
		// used: the strengths are EdgeGlow and Wash.
		struct ManagedScreenEffect
		{
			ScriptColor edgeColor;
			float       edgeGlow;
			float       edgeSoftness;
			ScriptColor washColor;
			float       wash;
			float       desaturate;
			float       chromaticAberration;
		};
		static_assert(sizeof(ManagedScreenEffect) == 52, "must match the C# struct");

		ScreenEffect ToEngine(const ManagedScreenEffect& managed)
		{
			ScreenEffect effect;
			effect.edgeColour          = glm::vec3(managed.edgeColor.r, managed.edgeColor.g, managed.edgeColor.b);
			effect.edgeGlow            = managed.edgeGlow;
			effect.edgeSoftness        = managed.edgeSoftness;
			effect.washColour          = glm::vec3(managed.washColor.r, managed.washColor.g, managed.washColor.b);
			effect.wash                = managed.wash;
			effect.desaturate          = managed.desaturate;
			effect.chromaticAberration = managed.chromaticAberration;
			return effect;   // the stack itself ignores values that are out of range or not numbers
		}

		/// The game's stack; nullptr when there is no engine to ask.
		ScreenEffectStack* Stack() noexcept
		{
			Core* core = CurrentCore();
			return core ? &core->GetRenderer().GetScreenEffects() : nullptr;
		}

		/*********************************************************************
		 \brief  C# ScreenEffects.Set.
		 \return 0 with no engine, a null effect, or a new layer when every
		         layer is in use.
		 *********************************************************************/
		int32_t ManagedScreenEffectsSet(uint64_t key, const ManagedScreenEffect* effect, float fadeInSeconds) noexcept
		{
			ScreenEffectStack* stack = Stack();
			if (!stack || !effect)
				return 0;
			return stack->Set(key, ToEngine(*effect), fadeInSeconds) ? 1 : 0;
		}

		/*********************************************************************
		 \brief  C# ScreenEffects.Clear.
		 \return 0 with no engine or no such layer.
		 *********************************************************************/
		int32_t ManagedScreenEffectsClear(uint64_t key, float fadeOutSeconds) noexcept
		{
			ScreenEffectStack* stack = Stack();
			if (!stack)
				return 0;
			return stack->Clear(key, fadeOutSeconds) ? 1 : 0;
		}

		/*********************************************************************
		 \brief  C# ScreenEffects.Flash.
		 \return 0 with no engine or a null effect.
		 *********************************************************************/
		int32_t ManagedScreenEffectsFlash(const ManagedScreenEffect* effect, float seconds) noexcept
		{
			ScreenEffectStack* stack = Stack();
			if (!stack || !effect)
				return 0;
			stack->Flash(ToEngine(*effect), seconds);
			return 1;
		}

		/*********************************************************************
		 \brief  C# ScreenEffects.ClearAll.
		 *********************************************************************/
		int32_t ManagedScreenEffectsClearAll() noexcept
		{
			ScreenEffectStack* stack = Stack();
			if (!stack)
				return 0;
			stack->ClearAll();
			return 1;
		}

		/*********************************************************************
		 \brief  C# ScreenEffects.ActiveCount.
		 \return 0 (and nothing written) with no engine.
		 *********************************************************************/
		int32_t ManagedScreenEffectsGetActiveCount(int32_t* out) noexcept
		{
			const ScreenEffectStack* stack = Stack();
			if (!out || !stack)
				return 0;
			*out = static_cast<int32_t>(stack->ActiveCount());
			return 1;
		}

		template <typename Fn>
		void Add(const char* name, Fn* function)
		{
			mono_add_internal_call(name, reinterpret_cast<const void*>(function));
		}
	}

	void RegisterScreenEffectsBindings()
	{
		Add("Crucible.ScreenEffects::SetInternal", &ManagedScreenEffectsSet);
		Add("Crucible.ScreenEffects::ClearInternal", &ManagedScreenEffectsClear);
		Add("Crucible.ScreenEffects::FlashInternal", &ManagedScreenEffectsFlash);
		Add("Crucible.ScreenEffects::ClearAllInternal", &ManagedScreenEffectsClearAll);
		Add("Crucible.ScreenEffects::GetActiveCountInternal", &ManagedScreenEffectsGetActiveCount);
	}
}
#endif
