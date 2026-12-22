/*************************************************************************
* \file:         AnimationEventMessage.h
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          20 December 2026
* \brief         An event on a clip that an animation has just passed, as
*                AnimatedModelSystem sends it on the ENGINE bus (animation
*                plan step 3; the events themselves: AnimationEvents.h).
*
* \details
*    Sent after each animation update while Playing (not in the Editor, not
*    while paused): one per event fired, in the order they fired. A native
*    fact, so it goes on the engine bus (EventBuses.h); what it MEANS (damage,
*    a sound, the next attack allowed) is gameplay's. Scripts get it as
*    EntityScript.OnAnimationEvent at the start of the next frame, on the
*    source entity and each of its ancestors. Native code can listen too:
*
*        m_onHit = core.Events().engine.Subscribe<AnimationEventMessage>(
*            [this](const AnimationEventMessage& e) {
*                if (e.name == "Hit" && e.kind == AnimationEventKind::Moment) ...
*            });
*
*    Delivered later in the same frame, so the entity may be gone by then:
*    check World::IsAlive before touching it.
*
*    Step 6 (21 Dec 2026): `layer` says which of the controller's layers
*    played the clip (0 the base layer). A layer's events fire while its
*    weight is above 0; at weight 0 its open windows end.
**************************************************************************/
#pragma once
#include "Animation/AnimationEvents.h"
#include "ECS/Core/ECSCore.h"
#include <cstdint>
#include <string>

namespace Crucible {
    struct AnimationEventMessage {
        Entity source;                // the entity whose AnimatedModel played the clip
        AnimationEventKind kind = AnimationEventKind::Moment;   // a moment, or a window that began / ended
        std::string name;             // "Hit", "Footstep" ...
        std::string clip;             // the clip's name
        std::string state;            // the controller state that played it ("" without a controller)
        float time = 0.0f;            // where the event is in its clip, seconds (a window: where it starts)
        float duration = 0.0f;        // a window's length, seconds (0 for a moment)
        float number = 0.0f;          // the event's own payload: a number, a text and an asset id
        std::string text;
        std::uint64_t asset = 0;
        // Which of the controller's layers played the clip (animation plan step 6): 0 the base layer (and a
        // clip played without a controller), 1 the first layer above it, and so on (as Animator.GetLayerIndex).
        std::int32_t layer = 0;
    };
}
