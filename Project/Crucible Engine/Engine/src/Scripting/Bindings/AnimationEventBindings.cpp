/*************************************************************************
* \file:         AnimationEventBindings.cpp
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          20 December 2026
* \brief         Animation events -> the scripts' EntityScript.OnAnimationEvent
*                (animation plan step 3).
*
* \details
*    AnimatedModelSystem sends an AnimationEventMessage on the engine bus for
*    every event its clips pass (Animation/AnimationEventMessage.h). The
*    listener here keeps them until the scripts next run; EntityScriptSystem
*    then hands each to the scripts of its source entity and of the entity's
*    ancestors (ScriptRuntime::DispatchAnimationEvent) and clears the list.
*    The same shape as the physics events (PhysicsBindings.cpp).
**************************************************************************/
#include "Scripting/ScriptBindings.h"
#include "Scripting/Bindings/EntityContext.h"
#include "Animation/AnimationEventMessage.h"
#include "ECS/Systems/EventBus/EventBuses.h"
#include "Diagnostics/Logger.h"
#if CRUCIBLE_WITH_MONO
#include <utility>
#include <vector>

namespace Crucible::ScriptBindings
{
	namespace
	{
		constexpr std::size_t kMaxQueued = 16384; // more than this between two script updates is a runaway

		std::vector<EntityContext::AnimationEvent> animationEvents; // since scripts last ran (main thread)
		// A Subscription only holds a weak link to its bus, so releasing it after the bus is gone is safe.
		Subscription onAnimationEvent;
		bool warnedFull = false;
	}

	void SetAnimationEvents(EventBuses* events)
	{
		onAnimationEvent = {};
		animationEvents.clear();
		warnedFull = false;
		if (!events)
			return;
		onAnimationEvent = events->engine.Subscribe<AnimationEventMessage>(
		    [](const AnimationEventMessage& e)
		    {
			    if (animationEvents.size() >= kMaxQueued)
			    {
				    if (!warnedFull)
					    CRU_USER_WARN("[Animation] More than {} animation events waiting for the scripts; the rest are dropped "
					                  "(said once)", kMaxQueued);
				    warnedFull = true;
				    return;
			    }
			    EntityContext::AnimationEvent event;
			    event.kind = static_cast<int32_t>(e.kind);
			    event.source = e.source;
			    event.name = e.name;
			    event.clip = e.clip;
			    event.state = e.state;
			    event.text = e.text;
			    event.time = e.time;
			    event.duration = e.duration;
			    event.number = e.number;
			    event.asset = e.asset;
			    event.layer = e.layer;
			    animationEvents.push_back(std::move(event));
		    });
	}

	namespace EntityContext
	{
		const std::vector<AnimationEvent>& AnimationEvents()
		{
			return animationEvents;
		}

		void ClearAnimationEvents()
		{
			animationEvents.clear();
		}
	}
}
#endif
