/*************************************************************************
* \file:         ECSPhysicsInterpolationSystem.cpp
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          19 December 2026
* \version       1.0
* \brief         Implementation - see ECSPhysicsInterpolationSystem.h.
*
* \history
*    -v1.0       first version
*
**************************************************************************/
#include "ECSPhysicsInterpolationSystem.h"

// Crucible engine
#include "ECSPhysicsSystem.h"
#include "ECSRagdollSystem.h"
#include "HierarchyTransformSystem.h"
#include "Network/Systems/NetInterpolationSystem.h"

namespace Crucible {

    void ECSPhysicsInterpolationSystem::Describe(SystemDesc& desc) const {
        // Exclusive, like physics itself: it writes Transforms through physics'
        // own records, which no access declaration can describe. The cost is
        // nothing running beside it, for a pass over the moving bodies only.
        // The order is explained in the header.
        desc.Exclusive()
            .SimulationOnly()
            .RunAfterIfPresent<NetInterpolationSystem>()
            .RunBeforeIfPresent<ECSRagdollSystem>()
            .RunBeforeIfPresent<HierarchyTransformSystem>()
            .Affinity(SystemAffinity::MainThread);
    }   // ECSPhysicsInterpolationSystem::Describe()

    void ECSPhysicsInterpolationSystem::Update(World& world, [[maybe_unused]] CommandBuffer& commands) {
        m_physics.WriteRenderPoses(world);
    }   // ECSPhysicsInterpolationSystem::Update()

}   // NAMESPACE CRUCIBLE
