/*************************************************************************
* \file:         AnimatorBindings.cpp
* \author:       Tan Chun Kwang Xavier
* \par:          Email: chunkwangxavier.tan@digipen.edu
* \author:       Hugo Low Ren Hao (v1.1: Animator.Speed, for hit stop)
* \par:          Email: low.h@digipen.edu
* \date          30 October 2026
* \version       1.1
* \brief         Internal call behind the C# Animator class
*                (ManagedScripts/Runtime/Animator.cs).
*
* \details
*    C# Animator.SetBool(...) -> ManagedAnimatorParameter (here)
*      -> IScriptAnimatorBinding::SetParameter (ScriptAnimatorBinding.h)
*      -> AnimatedModelSystem, which queues the write for its next update.
*
*    C# Animator.Speed -> ManagedAnimatorGet/SetSpeed (here), which read and
*    write AnimatedModel::speed directly: AnimatedModelSystem passes it to the
*    controller as its playback speed every frame, so 0 holds the pose.
*
*    C# Animator.Play / CrossFade -> ManagedAnimatorPlay (here)
*      -> IScriptAnimatorBinding::Play, queued like the parameters.
*
*    C# Animator.StateName, NormalizedTime, BlendWeight, StateLength,
*    HasState, HasParameter -> ManagedAnimatorState / ManagedAnimatorQuery
*    (here), which read the AnimatedModel's controller as the last update
*    left it (a Play or a parameter set this frame shows next frame).
*
*    v1.1  Animator.Speed (Unity's animator.speed), for the combat hit stop.
*    v1.2  Play / CrossFade by state name and the read-only questions
*          (animation plan step 1, 18 Dec 2026).
*
**************************************************************************/
#include "Scripting/ScriptBindings.h"
#include "Scripting/ScriptInterop.h"
#include "Scripting/ScriptAnimatorBinding.h"
#if CRUCIBLE_WITH_MONO
#include "Scripting/Bindings/EntityContext.h"
#include "ECS/World.h"
#include "ECS/Components/Components.h"
#include <cmath>
#include <string>
#include <mono/metadata/appdomain.h>
#include <mono/metadata/loader.h>
#include <mono/metadata/object.h>

namespace Crucible::ScriptBindings
{
	namespace
	{
		using namespace ScriptingDetail;

		// The adapter set by SetAnimator(). thread_local, so calls arriving on any
		// other thread (e.g. a GC finalizer thread) see nullptr and do nothing.
		thread_local IScriptAnimatorBinding* animatorBinding = nullptr;

		/*********************************************************************
		 \brief  C# Animator.SetBool/SetFloat/SetInteger/SetTrigger/ResetTrigger end
		         up here. Validates the arguments, converts the name to UTF-8 and
		         forwards to the animation system's IScriptAnimatorBinding.
		 \return 1 if the write was queued, 0 otherwise (int, not bool, so the
		         size is unambiguous across the C#/C++ boundary).
		 *********************************************************************/
		int32_t ManagedAnimatorParameter(int32_t index, int32_t generation, MonoString* name,
		                                 int32_t operation, int32_t integer, float number) noexcept
		{
			try
			{
				// Thread-local registration rejects worker/finalizer threads before
				// touching a managed object or the ECS. All native exceptions stay here.
				if (!animatorBinding || !name || operation < 0 || operation > 4 || !std::isfinite(number))
					return 0;
				if (mono_string_length(name) > 1024)
					return 0;
				GcRoot root(reinterpret_cast<MonoObject*>(name));
				ScriptAnimatorCommand command;
				if (!FromManagedString(reinterpret_cast<MonoString*>(root.Get()), command.name))
					return 0;
				command.operation = static_cast<ScriptAnimatorOperation>(operation);
				command.integer = integer;
				command.number = number;
				return animatorBinding->SetParameter(static_cast<uint32_t>(index),
				                                     static_cast<uint32_t>(generation), command)
				           ? 1
				           : 0;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# Animator.Speed (get): the AnimatedModel's playback speed.
		 \return 1 with *out set, 0 if the entity is gone or has no AnimatedModel.
		 *********************************************************************/
		int32_t ManagedAnimatorGetSpeed(int32_t index, int32_t generation, float* out) noexcept
		{
			try
			{
				Entity entity;
				if (!out || !EntityContext::ResolveEntity(index, generation, entity))
					return 0;
				const AnimatedModel* model = EntityContext::GetWorld()->Read<AnimatedModel>(entity);
				if (!model)
					return 0;
				*out = model->speed;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# Animator.Speed (set). Written straight into the component,
		         not queued like the parameters: it is not a controller
		         parameter, and the system reads it fresh every frame anyway.
		         Any finite value; a negative one plays clips backwards, as the
		         Inspector's speed field already allows.
		 \return 1 if written, 0 for a NaN/infinite value or no AnimatedModel.
		 *********************************************************************/
		int32_t ManagedAnimatorSetSpeed(int32_t index, int32_t generation, const float* value) noexcept
		{
			try
			{
				Entity entity;
				if (!value || !std::isfinite(*value) || !EntityContext::ResolveEntity(index, generation, entity))
					return 0;
				AnimatedModel* model = EntityContext::GetWorld()->Write<AnimatedModel>(entity);
				if (!model)
					return 0;
				model->speed = *value;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# Animator.Play / CrossFade(state, seconds, offset).
		 \return 1 if queued (see IScriptAnimatorBinding::Play), 0 otherwise.
		 *********************************************************************/
		int32_t ManagedAnimatorPlay(int32_t index, int32_t generation, MonoString* state,
		                            float seconds, float offset) noexcept
		{
			try
			{
				if (!animatorBinding || !state || !std::isfinite(seconds) || !std::isfinite(offset) ||
				    mono_string_length(state) > 1024)
					return 0;
				GcRoot root(reinterpret_cast<MonoObject*>(state));
				std::string name;
				if (!FromManagedString(reinterpret_cast<MonoString*>(root.Get()), name))
					return 0;
				return animatorBinding->Play(static_cast<uint32_t>(index), static_cast<uint32_t>(generation),
				                             name, seconds, offset) ? 1 : 0;
			}
			catch (...)
			{
				return 0;
			}
		}

		// The entity's running controller, or null (no AnimatedModel, no controller, not started yet).
		const AnimatorInstance* RunningController(int32_t index, int32_t generation)
		{
			Entity entity;
			if (!EntityContext::ResolveEntity(index, generation, entity))
				return nullptr;
			const AnimatedModel* model = EntityContext::GetWorld()->Read<AnimatedModel>(entity);
			if (!model || !model->controllerAsset || !model->controller.Initialized())
				return nullptr;
			return &model->controller;
		}

		/*********************************************************************
		 \brief  C# Animator.StateName (which 0) and NextStateName (which 1):
		         the state playing, or the one being faded to.
		 \return The name, or null for none.
		 *********************************************************************/
		MonoString* ManagedAnimatorState(int32_t index, int32_t generation, int32_t which) noexcept
		{
			try
			{
				const AnimatorInstance* controller = RunningController(index, generation);
				if (!controller)
					return nullptr;
				const uint32_t state = which == 0 ? controller->CurrentState() : controller->NextState();
				const AnimatorController* definition = controller->Definition();
				if (!definition || state >= definition->states.size())
					return nullptr;
				std::wstring wide;
				if (!ToUtf16(definition->states[state].name, wide))
					return nullptr;
				return mono_string_new_utf16(mono_domain_get(), reinterpret_cast<const mono_unichar2*>(wide.data()),
				                             static_cast<int32_t>(wide.size()));
			}
			catch (...)
			{
				return nullptr;
			}
		}

		/*********************************************************************
		 \brief  The read-only questions with a number for an answer. `what`:
		         0 NormalizedTime (cycles of the playing state since it was
		           entered: 0.5 half way, 2.25 a quarter into its third loop),
		         1 BlendWeight (0..1 of a running crossfade, 0 if none),
		         2 StateLength(name) (seconds one pass takes at speed 1),
		         3 HasState(name) (1 or 0 in *out),
		         4 HasParameter(name) (1 or 0 in *out).
		 \return 1 with *out set, 0 if the entity has no running controller,
		         or for 2 and 3, no state of that name.
		 *********************************************************************/
		int32_t ManagedAnimatorQuery(int32_t index, int32_t generation, int32_t what, MonoString* name,
		                             float* out) noexcept
		{
			try
			{
				if (!out || what < 0 || what > 4)
					return 0;
				const AnimatorInstance* controller = RunningController(index, generation);
				if (!controller)
					return 0;
				if (what == 0) { *out = static_cast<float>(controller->NormalizedProgress()); return 1; }
				if (what == 1) { *out = controller->TransitionWeight(); return 1; }
				if (!name || mono_string_length(name) > 1024)
					return 0;
				GcRoot root(reinterpret_cast<MonoObject*>(name));
				std::string text;
				if (!FromManagedString(reinterpret_cast<MonoString*>(root.Get()), text))
					return 0;
				if (what == 4)
				{
					const auto& parameters = controller->Definition()->parameters;
					bool found = false;
					for (const auto& parameter : parameters)
						found = found || parameter.name == text;
					*out = found ? 1.0f : 0.0f;
					return 1;
				}
				const uint32_t state = controller->FindState(text);
				if (what == 3) { *out = state == InvalidModelIndex ? 0.0f : 1.0f; return 1; }
				if (state == InvalidModelIndex)
					return 0;
				*out = controller->StateLength(state);
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}
	}

	void SetAnimator(IScriptAnimatorBinding* binding)
	{
		animatorBinding = binding;
	}

	void RegisterAnimatorBindings()
	{
		mono_add_internal_call("Crucible.Animator::SetParameterInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorParameter));
		mono_add_internal_call("Crucible.Animator::GetSpeedInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorGetSpeed));
		mono_add_internal_call("Crucible.Animator::SetSpeedInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorSetSpeed));
		mono_add_internal_call("Crucible.Animator::PlayInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorPlay));
		mono_add_internal_call("Crucible.Animator::StateInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorState));
		mono_add_internal_call("Crucible.Animator::QueryInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorQuery));
	}
}
#endif
