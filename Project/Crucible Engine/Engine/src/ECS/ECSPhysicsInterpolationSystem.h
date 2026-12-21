/*************************************************************************
* \file:         ECSPhysicsInterpolationSystem.h
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          19 December 2026
* \version       1.0
* \brief
*                Draws moving physics objects between their last two physics
*                steps, so motion is even at any frame rate (Unity's
*                Rigidbody Interpolate).
*
* \details
*                Physics steps 60 times a second; the screen may draw 144
*                frames. Without this, most frames would run no step, and a
*                moving crate, golem or mech would sit still for two frames
*                and jump on the third - and the camera, a child of the mech,
*                would make the whole world judder with it.
*
*                This system only calls ECSPhysicsSystem::WriteRenderPoses,
*                which does the work (see ECSPhysicsSystem.h). It is its own
*                system because the write has to happen in PreRender - after
*                the network send in PostUpdate has read the EXACT poses, and
*                before the hierarchy turns Transforms into what is drawn -
*                and one system runs in one stage only.
*
*                Order inside PreRender:
*                  - after NetInterpolationSystem: on a client it writes the
*                    proxies' Transforms, and WriteRenderPoses leaves a
*                    Transform alone once something else has written it
*                  - before ECSRagdollSystem: it poses the golem's mesh from
*                    its pieces' Transforms, which must already be smoothed
*                  - before HierarchyTransformSystem: it turns them into the
*                    WorldTransforms that are rendered (and the camera's)
*
*                SimulationOnly, like physics: nothing to draw between in Edit,
*                and while Paused the last drawn pose simply stays on screen.
*
* \history
*    -v1.0       first version
*
**************************************************************************/
#pragma once

// Crucible engine
#include "ECS/Systems/IECSSystems.h"
#include "EngineExport.h"

namespace Crucible {

    class ECSPhysicsSystem;

    // Exported like NetInterpolationSystem, so a Game-side test can find it with
    // FindSystem<ECSPhysicsInterpolationSystem>() (or register it itself).
    class ENGINE_API ECSPhysicsInterpolationSystem final : public IECSSystem {

    public:

        explicit ECSPhysicsInterpolationSystem(ECSPhysicsSystem& physics) : m_physics{ physics } {}

        SystemStage Stage() const override { return SystemStage::PreRender; }
        void        Describe(SystemDesc& desc) const override;
        void        Update(World& world, CommandBuffer& commands) override;

    private:

        ECSPhysicsSystem& m_physics;   // owns the poses; outlives this system (registered before it)

    };  // ECSPHYSICSINTERPOLATIONSYSTEM CLASS

}   // NAMESPACE CRUCIBLE
