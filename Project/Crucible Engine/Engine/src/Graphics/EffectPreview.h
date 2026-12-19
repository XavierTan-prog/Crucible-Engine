/* Start Header ************************************************************************/
/*!
\file       EffectPreview.h
\brief      What the Editor's Effect Preview panel asks of the renderer and the
            particle system for the entities of an effect it is previewing
            outside Play: nothing here is saved, sent, or used in a game.
\details
            An effect's timing is run by scripts (EffectLife, EffectLayer),
            which do not run in Edit mode. The panel does their sums instead
            and writes down, each frame, for each entity of the effect:
              - a mesh: the Effect Age to draw it at, and whether it shows
                (RenderExtractSystem reads this);
              - a particle emitter: play it as if `playing` were ticked,
                start it over, hold it still, or run it on by some seconds
                (ParticleSystem reads this).
            The table is emptied by the panel at the start of each of its
            frames, so an effect that is no longer previewed goes back to
            what its components say at once.
*/
/* End Header **************************************************************************/
#pragma once
#include "EngineExport.h"
#include "ECS/Core/ECSCore.h"
#include <vector>

namespace Crucible {

    class ENGINE_API EffectPreview {
    public:
        struct Item {
            Entity entity{};
            // Meshes
            bool   setsAge = false;     // draw the entity's meshes at `age` seconds
            float  age     = 0.0f;
            bool   hidden  = false;     // not drawn (a layer before its start, or after its end)
            // Particles
            bool   drivesParticles = false;   // the fields below apply
            bool   playing = false;     // as if the emitter's Playing were this
            bool   restart = false;     // forget its particles and start its run over, this frame
            bool   hold    = false;     // no time passes for it this frame
            float  advance = 0.0f;      // run it on by this many seconds this frame (a jump forward)
        };

        /// Empties the table (the panel, once a frame, before it writes).
        static void Clear();
        /// Adds or replaces the entry of `item.entity`.
        static void Set(const Item& item);
        /// The entry of an entity, or nullptr. Cheap when the table is empty (the usual case).
        static const Item* Find(Entity entity);
        static bool Any();

        /// The longest a jump forward may be, seconds (ParticleSystem runs it in small steps).
        static constexpr float kMostAdvance = 10.0f;

    private:
        static std::vector<Item>& Items();
    };

}   // namespace Crucible
