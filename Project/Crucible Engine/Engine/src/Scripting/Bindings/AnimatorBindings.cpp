/*************************************************************************
* \file:         AnimatorBindings.cpp
* \author:       Tan Chun Kwang Xavier
* \par:          Email: chunkwangxavier.tan@digipen.edu
* \author:       Hugo Low Ren Hao (v1.1: Animator.Speed, for hit stop)
* \par:          Email: low.h@digipen.edu
* \date          30 October 2026
* \version       1.7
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
*    C# Animator.EventTime / EventEnd -> ManagedAnimatorEventTime (here):
*    the state's clip and the events beside the renderer's model.
*
*    v1.1  Animator.Speed (Unity's animator.speed), for the combat hit stop.
*    v1.2  Play / CrossFade by state name and the read-only questions
*          (animation plan step 1, 18 Dec 2026).
*    v1.3  FindBone, GetBone, SetBoneRotation, ClearBoneRotation: the pose
*          hook (animation plan step 7a, 19 Dec 2026).
*    v1.4  EventTime / EventEnd: where a state's clip has an event, from the
*          model's events (ResourceManager::GetModelEventTable), so gameplay
*          can time itself by the clips (animation plan step 5, 21 Dec 2026).
*    v1.5  FootPosition: where a foot is, by its label, from the legs the
*          AnimatedModel's footLegs names (FootPlanter; animation plan step
*          7e, 21 Dec 2026), for footstep sounds and dust.
*    v1.6  Layers (animation plan step 6, 21 Dec 2026): LayerCount,
*          GetLayerIndex, GetLayerName, GetLayerWeight, SetLayerWeight and
*          LayerStateName. Layer 0 is the base layer ("Base Layer", as
*          Unity), the controller's layers count from 1. SetLayerWeight
*          writes AnimatedModel::layerWeights, which AnimatedModelSystem
*          applies before every update; not through IScriptAnimatorBinding,
*          whose parameter writes the network code also carries: a weight
*          is local to this machine.
*    v1.7  AnimationEvent.AssetPrefab / AssetSound: what kind of asset an
*          event's asset id is (AssetKindInternal: a prefab, a sound, or
*          anything else), for the cues a clip's events play by themselves
*          (AnimationCues.cs; animation plan step 8, 22 Dec 2026).
*
**************************************************************************/
#include "Scripting/ScriptBindings.h"
#include "Scripting/ScriptInterop.h"
#include "Scripting/ScriptAnimatorBinding.h"
#if CRUCIBLE_WITH_MONO
#include "Scripting/Bindings/EntityContext.h"
#include "ECS/World.h"
#include "ECS/Components/Components.h"
#include "Resources/ResourceManager.h"   // the model's events (EventTime)
#include "Scene/SceneManager.h"
#include <algorithm>
#include <cmath>
#include <limits>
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

		/*********************************************************************
		 \brief  C# Animator.EventTime (end 0) / EventEnd (end 1): seconds from
		         the start of one pass of `state` at speed 1 to the first event
		         called `name` on the clip it plays (a window's begin, or its
		         end), as AnimatorInstance::EventTime works it out from the
		         model's events. Step 5.
		 \return 1 with *out set (-1 when the clip has no such event), or 0 if
		         the entity has no running controller or no state of that name.
		 *********************************************************************/
		int32_t ManagedAnimatorEventTime(int32_t index, int32_t generation, MonoString* state, MonoString* name,
		                                 int32_t end, float* out) noexcept
		{
			try
			{
				if (!out || !state || !name || mono_string_length(state) > 1024 || mono_string_length(name) > 1024)
					return 0;
				const AnimatorInstance* controller = RunningController(index, generation);
				if (!controller)
					return 0;
				GcRoot stateRoot(reinterpret_cast<MonoObject*>(state));
				GcRoot nameRoot(reinterpret_cast<MonoObject*>(name));
				std::string stateText, nameText;
				if (!FromManagedString(reinterpret_cast<MonoString*>(stateRoot.Get()), stateText) ||
				    !FromManagedString(reinterpret_cast<MonoString*>(nameRoot.Get()), nameText))
					return 0;
				const uint32_t found = controller->FindState(stateText);
				if (found == InvalidModelIndex)
					return 0;
				// The same table the animation system fires from: the events beside the renderer's model.
				Entity entity;
				const MeshRenderer* renderer = EntityContext::ResolveEntity(index, generation, entity)
				                                   ? EntityContext::GetWorld()->Read<MeshRenderer>(entity) : nullptr;
				SceneManager* scenes = EntityContext::GetScenes();
				ResourceManager* resources = scenes ? scenes->Resources() : nullptr;
				const auto table = renderer && resources ? resources->GetModelEventTable(renderer->modelAsset) : nullptr;
				*out = controller->EventTime(found, table.get(), nameText, end != 0);
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		// ---- layers (step 6) ----------------------------------------------------------- //
		// Script layer numbers: 0 the base layer, n the controller's layer n - 1 (AnimatorInstance::Layer).
		constexpr int32_t MaxScriptLayer = 16;   // ValidateAnimatorController: at most 16 layers above the base

		// The entity's controller: the running one's definition, or before the animator first runs, its asset's
		// (`keep` holds that one). Null without an AnimatedModel or a controller.
		const AnimatorController* LayeredController(int32_t index, int32_t generation, const AnimatedModel*& model,
		                                            std::shared_ptr<const AnimatorController>& keep)
		{
			Entity entity;
			model = EntityContext::ResolveEntity(index, generation, entity) ? EntityContext::GetWorld()->Read<AnimatedModel>(entity) : nullptr;
			if (!model || !model->controllerAsset)
				return nullptr;
			if (model->controller.Initialized())
				return model->controller.Definition();
			SceneManager* scenes = EntityContext::GetScenes();
			ResourceManager* resources = scenes ? scenes->Resources() : nullptr;
			keep = resources ? resources->GetAnimatorController(model->controllerAsset) : nullptr;
			return keep.get();
		}

		/*********************************************************************
		 \brief  C# Animator.LayerCount (what 0: the base layer and those above
		         it), GetLayerIndex(name) (what 1: -1 for none; "Base Layer" is
		         0) and GetLayerWeight(layer) (what 2: the base layer's is 1; a
		         weight a script asked for counts from when it asked). Before the
		         animator first runs, from the controller asset.
		 \return 1 with *out set, 0 if the entity has no controller or (what 2)
		         no such layer.
		 *********************************************************************/
		int32_t ManagedAnimatorLayer(int32_t index, int32_t generation, int32_t what, int32_t layer, MonoString* name,
		                             float* out) noexcept
		{
			try
			{
				if (!out || what < 0 || what > 2)
					return 0;
				const AnimatedModel* model = nullptr;
				std::shared_ptr<const AnimatorController> keep;
				const AnimatorController* definition = LayeredController(index, generation, model, keep);
				if (!definition)
					return 0;
				if (what == 0) { *out = static_cast<float>(1 + definition->layers.size()); return 1; }
				if (what == 2)
				{
					if (layer == 0) { *out = 1.0f; return 1; }
					if (layer < 1 || static_cast<size_t>(layer - 1) >= definition->layers.size())
						return 0;
					const size_t above = static_cast<size_t>(layer - 1);
					if (above < model->layerWeights.size() && !std::isnan(model->layerWeights[above]))
						*out = model->layerWeights[above];
					else if (model->controller.Initialized())
						*out = model->controller.LayerWeight(above);
					else
						*out = definition->layers[above].weight;
					return 1;
				}
				if (!name || mono_string_length(name) > 1024)
					return 0;
				GcRoot root(reinterpret_cast<MonoObject*>(name));
				std::string text;
				if (!FromManagedString(reinterpret_cast<MonoString*>(root.Get()), text))
					return 0;
				*out = -1.0f;
				if (text == AnimatorBaseLayerName)
					*out = 0.0f;
				else
					for (size_t l = 0; l < definition->layers.size(); ++l)
						if (definition->layers[l].name == text) { *out = static_cast<float>(l + 1); break; }
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# Animator.GetLayerName(layer) (which 0), LayerStateName(layer)
		         (which 1: the state playing in it) and LayerNextStateName(layer)
		         (which 2: the state it is fading to; both once the animator runs).
		 \return The name, or null for none (no such layer, not fading).
		 *********************************************************************/
		MonoString* ManagedAnimatorLayerName(int32_t index, int32_t generation, int32_t which, int32_t layer) noexcept
		{
			try
			{
				const AnimatedModel* model = nullptr;
				std::shared_ptr<const AnimatorController> keep;
				const AnimatorController* definition = LayeredController(index, generation, model, keep);
				if (!definition || which < 0 || which > 2 || layer < 0 || static_cast<size_t>(layer) > definition->layers.size())
					return nullptr;
				std::string text;
				if (which == 0)
					text = layer == 0 ? std::string(AnimatorBaseLayerName) : definition->layers[static_cast<size_t>(layer - 1)].name;
				else
				{
					if (!model->controller.Initialized())
						return nullptr;
					const AnimatorInstance* machine = layer == 0 ? &model->controller : model->controller.Layer(static_cast<size_t>(layer - 1));
					if (!machine || !machine->Definition())
						return nullptr;
					const uint32_t state = which == 1 ? machine->CurrentState() : machine->NextState();
					if (state >= machine->Definition()->states.size())
						return nullptr;
					text = machine->Definition()->states[state].name;
				}
				std::wstring wide;
				if (!ToUtf16(text, wide))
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
		 \brief  C# Animator.SetLayerWeight(layer, weight): how much of a layer
		         above the base shows (0..1, clamped), from the next update on,
		         until the controller changes or the play session ends. Local
		         to this machine.
		 \return 1 if kept; 0 for the base layer, a weight that is not a finite
		         number, or a layer the controller does not have.
		 *********************************************************************/
		int32_t ManagedAnimatorSetLayerWeight(int32_t index, int32_t generation, int32_t layer, const float* weight) noexcept
		{
			try
			{
				if (!weight || !std::isfinite(*weight) || layer < 1 || layer > MaxScriptLayer)
					return 0;
				const AnimatedModel* model = nullptr;
				std::shared_ptr<const AnimatorController> keep;
				const AnimatorController* definition = LayeredController(index, generation, model, keep);
				const size_t above = static_cast<size_t>(layer - 1);
				if (!definition || above >= definition->layers.size())
					return 0;
				Entity entity;
				if (!EntityContext::ResolveEntity(index, generation, entity))
					return 0;
				AnimatedModel* writable = EntityContext::GetWorld()->Write<AnimatedModel>(entity);
				if (!writable)
					return 0;
				if (writable->layerWeights.size() <= above)
					writable->layerWeights.resize(above + 1, std::numeric_limits<float>::quiet_NaN());
				writable->layerWeights[above] = std::clamp(*weight, 0.0f, 1.0f);
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		// ---- the pose hook (step 7a) ---------------------------------------------------- //
		// The entity's animated model, its renderer and its evaluated model, or false.
		bool PosedModel(int32_t index, int32_t generation, Entity& entity, const AnimatedModel*& animation,
		                const MeshRenderer*& renderer)
		{
			if (!EntityContext::ResolveEntity(index, generation, entity)) return false;
			World* world = EntityContext::GetWorld();
			animation = world->Read<AnimatedModel>(entity);
			renderer = world->Read<MeshRenderer>(entity);
			return animation && renderer && animation->evaluatedModel;
		}

		/*********************************************************************
		 \brief  C# Animator.FindBone(name): the first node of the model with
		         that name. -1 = none; -2 = the model is not evaluated yet (ask
		         again next frame).
		 *********************************************************************/
		int32_t ManagedAnimatorFindBone(int32_t index, int32_t generation, MonoString* name) noexcept
		{
			try
			{
				Entity entity; const AnimatedModel* animation; const MeshRenderer* renderer;
				if (!name || mono_string_length(name) > 1024) return -1;
				if (!PosedModel(index, generation, entity, animation, renderer)) return -2;
				GcRoot root(reinterpret_cast<MonoObject*>(name));
				std::string text;
				if (!FromManagedString(reinterpret_cast<MonoString*>(root.Get()), text)) return -1;
				const auto& nodes = animation->evaluatedModel->nodes;
				for (size_t i = 0; i < nodes.size(); ++i)
					if (nodes[i].name == text) return static_cast<int32_t>(i);
				return -1;
			}
			catch (...)
			{
				return -1;
			}
		}

		/*********************************************************************
		 \brief  C# Animator.GetBone(bone, out position, out rotation): where the
		         bone is in the world in the pose the last update made.
		 *********************************************************************/
		int32_t ManagedAnimatorBoneWorld(int32_t index, int32_t generation, int32_t bone,
		                                 ScriptVec3* position, ScriptQuat* rotation) noexcept
		{
			try
			{
				Entity entity; const AnimatedModel* animation; const MeshRenderer* renderer;
				if (!position || !rotation || bone < 0 || !PosedModel(index, generation, entity, animation, renderer) ||
				    !animation->poseValid)
					return 0;
				Math::mat4 entityWorld; glm::mat4 rootInverse; glm::vec3 p; glm::quat q;
				if (!EntityContext::GetWorld()->TryGetWorldMatrix(entity, entityWorld) ||
				    !ModelRootInverse(animation->pose, renderer->modelRoot, rootInverse) ||
				    !ModelNodeWorld(animation->pose, glm::mat4(entityWorld) * rootInverse, static_cast<uint32_t>(bone), p, q))
					return 0;
				*position = {p.x, p.y, p.z};
				*rotation = {q.x, q.y, q.z, q.w};   // copy by name: glm is (w, x, y, z)
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# Animator.FootPosition(foot, out position): where the foot
		         with that label ("L", "R", "FL" ...) is in the world in the pose
		         the last update made (after foot planting). The legs are those
		         the AnimatedModel's footLegs names, planted or not.
		 *********************************************************************/
		int32_t ManagedAnimatorFootWorld(int32_t index, int32_t generation, MonoString* foot, ScriptVec3* position) noexcept
		{
			try
			{
				Entity entity; const AnimatedModel* animation; const MeshRenderer* renderer;
				if (!foot || !position || mono_string_length(foot) > 64 || !PosedModel(index, generation, entity, animation, renderer) ||
				    !animation->poseValid || animation->footFailed || !animation->footPlanter.Ready())
					return 0;
				GcRoot root(reinterpret_cast<MonoObject*>(foot));
				std::string label;
				if (!FromManagedString(reinterpret_cast<MonoString*>(root.Get()), label)) return 0;
				const int leg = animation->footPlanter.FindLeg(label);
				Math::mat4 entityWorld; glm::mat4 rootInverse; glm::vec3 p;
				if (leg < 0 || !EntityContext::GetWorld()->TryGetWorldMatrix(entity, entityWorld) ||
				    !ModelRootInverse(animation->pose, renderer->modelRoot, rootInverse) ||
				    !animation->footPlanter.FootWorld(animation->pose, glm::mat4(entityWorld) * rootInverse, static_cast<size_t>(leg), p))
					return 0;
				*position = {p.x, p.y, p.z};
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# Animator.SetBoneRotation(bone, worldRotation): from the next
		         update on, the bone has this world rotation after the animation,
		         every frame until ClearBoneRotation. At most 64 bones a model.
		 *********************************************************************/
		int32_t ManagedAnimatorSetBoneRotation(int32_t index, int32_t generation, int32_t bone,
		                                       const ScriptQuat* rotation) noexcept
		{
			try
			{
				Entity entity; const AnimatedModel* animation; const MeshRenderer* renderer;
				if (!rotation || bone < 0 || !PosedModel(index, generation, entity, animation, renderer) ||
				    static_cast<size_t>(bone) >= animation->evaluatedModel->nodes.size())
					return 0;
				const glm::quat q(rotation->w, rotation->x, rotation->y, rotation->z);   // glm is (w, x, y, z)
				if (!std::isfinite(q.x) || !std::isfinite(q.y) || !std::isfinite(q.z) || !std::isfinite(q.w) ||
				    glm::length(q) < 1e-6f)
					return 0;
				AnimatedModel* writable = EntityContext::GetWorld()->Write<AnimatedModel>(entity);
				if (!writable) return 0;
				for (auto& existing : writable->worldBoneRotations)
					if (existing.node == static_cast<uint32_t>(bone)) { existing.rotation = glm::normalize(q); return 1; }
				if (writable->worldBoneRotations.size() >= 64) return 0;
				writable->worldBoneRotations.push_back({static_cast<uint32_t>(bone), glm::normalize(q)});
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# Animator.ClearBoneRotation(bone): the clip moves the bone
		         again. -1 = every bone. Returns 1 if something was cleared.
		 *********************************************************************/
		int32_t ManagedAnimatorClearBoneRotation(int32_t index, int32_t generation, int32_t bone) noexcept
		{
			try
			{
				Entity entity;
				if (!EntityContext::ResolveEntity(index, generation, entity)) return 0;
				AnimatedModel* animation = EntityContext::GetWorld()->Write<AnimatedModel>(entity);
				if (!animation || animation->worldBoneRotations.empty()) return 0;
				auto& list = animation->worldBoneRotations;
				const size_t before = list.size();
				if (bone < 0) list.clear();
				else list.erase(std::remove_if(list.begin(), list.end(),
				                               [&](const WorldBoneRotation& r) { return r.node == static_cast<uint32_t>(bone); }), list.end());
				return list.size() != before ? 1 : 0;
			}
			catch (...)
			{
				return 0;
			}
		}

		// ---- an animation event's asset (step 8: cues) ----------------------------------------- //
		/*********************************************************************
		 \brief  C# AnimationEvent.AssetPrefab / AssetSound: what kind of asset
		         an event's asset id names, so a script knows what to play.
		         The same tests Prefab.Instantiate and Audio.PlayClipAtPoint make.
		 \return 1 a prefab, 2 a sound (audio file), 0 anything else (no asset,
		         an unknown id, another kind of asset).
		 *********************************************************************/
		int32_t ManagedAnimationEventAssetKind(int32_t low, int32_t high) noexcept
		{
			try
			{
				const std::uint64_t id = static_cast<std::uint64_t>(static_cast<std::uint32_t>(low)) |
				                         (static_cast<std::uint64_t>(static_cast<std::uint32_t>(high)) << 32);
				if (EntityContext::IsPrefabAsset(id)) return 1;
				if (EntityContext::IsAudioAsset(id)) return 2;
				return 0;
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
		mono_add_internal_call("Crucible.Animator::EventTimeInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorEventTime));
		mono_add_internal_call("Crucible.Animator::FindBoneInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorFindBone));
		mono_add_internal_call("Crucible.Animator::BoneWorldInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorBoneWorld));
		mono_add_internal_call("Crucible.Animator::FootWorldInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorFootWorld));
		mono_add_internal_call("Crucible.Animator::SetBoneRotationInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorSetBoneRotation));
		mono_add_internal_call("Crucible.Animator::ClearBoneRotationInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorClearBoneRotation));
		mono_add_internal_call("Crucible.Animator::LayerInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorLayer));
		mono_add_internal_call("Crucible.Animator::LayerNameInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorLayerName));
		mono_add_internal_call("Crucible.Animator::SetLayerWeightInternal",
		                       reinterpret_cast<const void*>(ManagedAnimatorSetLayerWeight));
		mono_add_internal_call("Crucible.AnimationEvent::AssetKindInternal",
		                       reinterpret_cast<const void*>(ManagedAnimationEventAssetKind));
	}
}
#endif
