/*************************************************************************
* \file:         PhysicsBodies.cpp
* \author:       Hugo Low Ren Hao (main author),
*                Tan Chun Kwang Xavier (v1.2: gravity, damping, axis locks)
* \par:          Email: low.h@digipen.edu,
*                Email: chunkwangxavier.tan@digipen.edu
* \date          27 September 2026
* \version       1.8
* \brief
*                Bodies: create, destroy, teleport, move, set velocity,
*                and push with impulses and forces.
*
* \details
*                Every function starts by checking the handle, so a handle
*                to a destroyed body does nothing instead of reaching into
*                freed memory.
*
* \history
*    -v1.0       first version
*    -v1.1       maths types moved to glm
*    -v1.2       per-body gravity, damping, axis locks and mass (Xavier)
*    -v1.3       forces: AddForce, AddForceAtPosition, AddTorque,
*                ApplyImpulseAtPosition
*    -v1.4       DestroyBody removes the body's joints first
*    -v1.5       sensors (BodyDesc::m_isSensor)
*    -v1.6       GetCenterOfMass
*    -v1.7       a HeightField is refused on a moving body (Jean David)
*    -v1.8       wrecks: pieces that bump into each other once apart
*
**************************************************************************/
#include "PhysicsSystem.h"

// Jolt - Jolt.h always comes before any other Jolt header
#include <Jolt/Jolt.h>
#include <Jolt/Physics/Body/BodyCreationSettings.h>
#include <Jolt/Physics/Body/BodyLock.h>
#include <Jolt/Physics/Collision/CollideShape.h>
#include <Jolt/Physics/Collision/CollisionCollectorImpl.h>
#include <Jolt/Physics/Collision/CollisionDispatch.h>

// STL
#include <algorithm>    // CreateBody()

// Crucible engine
#include "Diagnostics/Logger.h"
#include "Physics/JoltConversions.h"
#include "Physics/PhysicsInternal.h"    

// ---------------------------------------------------------------------------
// Bodies: create, destroy, move, push.
//
// Every one of these starts with Has(), so a handle to a body that was
// destroyed does nothing at all instead of reaching into freed memory. That is
// the promise the header makes, and this is where it is kept.
// ---------------------------------------------------------------------------

namespace {

    using namespace Crucible;

    JPH::EMotionType ToJoltMotion(const BodyMotion& motion) {

        switch (motion) {
            case BodyMotion::Static:    return JPH::EMotionType::Static;
            case BodyMotion::Kinematic: return JPH::EMotionType::Kinematic;
            case BodyMotion::Dynamic:   break;
        }

        return JPH::EMotionType::Dynamic;

    }   // ToJoltMotion()

}   // ANONYMOUS NAMESPACE

namespace Crucible {

    using namespace JoltConvert;

    /*!
        \brief
        Builds a body and puts it in the world.
        \param desc
        The shape, where to put it, and how it should behave.
        \return
        A handle to it, or an invalid handle with the reason in the log.
    */
    BodyHandle Physics::CreateBody(const BodyDesc& desc) {

        Impl& impl = *m_impl;
        if (!impl.m_initialised) return BodyHandle{};

        if (!IsFinite(desc.m_position) || !IsFinite(desc.m_rotation)) {
            CRU_ERROR("Physics::CreateBody: the position or rotation holds NaN or infinity");
            return BodyHandle{};
        }

        if (static_cast<std::size_t>(desc.m_layer) >= kPhysicsLayerCount) {
            CRU_ERROR("Physics::CreateBody: layer {} is not one of the {} in PhysicsLayer",
                      static_cast<int>(desc.m_layer), kPhysicsLayerCount);
            return BodyHandle{};
        }

        // Jolt can only collide a heightfield as static ground: as a dynamic or
        // kinematic body it would assert. Refused here, where the motion is known.
        if (desc.m_shape.m_type == ShapeType::HeightField && desc.m_motion != BodyMotion::Static) {
            CRU_ERROR("Physics::CreateBody: a HeightField can only be static ground - remove the RigidBody from the terrain");
            return BodyHandle{};
        }

        const JPH::RefConst<JPH::Shape> shape = Impl::BuildShape(desc.m_shape);
        if (shape == nullptr) return BodyHandle{};      // BuildShape already logged why

        // WHAT KIND OF BODY ------------------------------------------------- //
        const JPH::EMotionType motion = ToJoltMotion(desc.m_motion);

        JPH::BodyCreationSettings creation(shape, ToJolt(desc.m_position), ToJolt(desc.m_rotation),
                                           motion, static_cast<JPH::ObjectLayer>(desc.m_layer));

        creation.mFriction    = std::max(desc.m_friction, 0.0f);
        creation.mRestitution = std::clamp(desc.m_restitution, 0.0f, 1.0f);
        creation.mUserData    = desc.m_userData;

        // Damping comes from the description (RigidBody::drag / angularDrag). Its
        // defaults match Unity: linear 0, because Jolt's own 0.05 gently brakes
        // everything and a thrown crate would quietly lose the speed it was given.
        // Negative damping would ADD energy every step, so it is clamped away.
        creation.mLinearDamping  = std::max(desc.m_linearDamping, 0.0f);
        creation.mAngularDamping = std::max(desc.m_angularDamping, 0.0f);

        // Jolt's per-body gravity multiplier; 0 is Unity's useGravity = false.
        creation.mGravityFactor  = desc.m_gravityFactor;

        // Unity's isTrigger. A static sensor - the usual trigger, a Collider with
        // no RigidBody - is the cheapest kind and sees every moving body,
        // characters included: Jolt keeps a character's hidden body awake for
        // exactly this. Like Unity's, it does not notice other static things.
        creation.mIsSensor       = desc.m_isSensor;

        // Every corpse carries the filter that decides which other corpse it may
        // touch: none, unless both are pieces of one wreck.
        if (desc.m_layer == PhysicsLayer::Corpse)
            creation.mCollisionGroup = JPH::CollisionGroup(impl.m_wreckFilter.GetPtr(), desc.m_wreck, desc.m_wreckPart);

        // A wreck is thrown hard, and the core of each part starts at several times
        // the throw's speed (ECSRagdollSystem::Spawn). LinearCast sweeps the body
        // along its path, so a small fast piece cannot skip through the terrain,
        // which has no thickness.
        if (desc.m_wreck != 0 && motion == JPH::EMotionType::Dynamic)
            creation.mMotionQuality = JPH::EMotionQuality::LinearCast;

        // Frozen axes (Unity's Rigidbody constraints). Only a dynamic body is
        // simulated, so only it has axes to lock. Jolt crashes on a dynamic body
        // with no free axis at all - its own advice is a static body instead,
        // which is what the ECS binding does - so that is refused here, not passed on.
        if (motion == JPH::EMotionType::Dynamic && desc.m_lockedAxes != AxisLock::None) {
            const std::uint8_t allowed = static_cast<std::uint8_t>(~desc.m_lockedAxes & AxisLock::All);
            if (allowed == 0) {
                CRU_ERROR("Physics::CreateBody: every axis is locked on a dynamic body - make it Static instead");
                return BodyHandle{};
            }
            creation.mAllowedDOFs = static_cast<JPH::EAllowedDOFs>(allowed);
        }

        // Unity sets mass directly. Jolt would rather work it out from the shape's
        // volume, which is what m_mass = 0 asks for. Given a real mass,
        // CalculateInertia keeps the shape's spin behaviour and scales it to fit.
        if (motion == JPH::EMotionType::Dynamic && desc.m_mass > 0.0f) {
            creation.mOverrideMassProperties       = JPH::EOverrideMassProperties::CalculateInertia;
            creation.mMassPropertiesOverride.mMass = desc.m_mass;
        }

        // CREATE, THEN ADD --------------------------------------------------- //
        // Two steps in Jolt: creating is cheap, adding is what makes the
        // simulation see it. A static body is added asleep - it has nothing to do.
        JPH::BodyInterface& bodies = impl.Bodies();

        JPH::Body* body = bodies.CreateBody(creation);
        if (body == nullptr) {
            CRU_ERROR("Physics::CreateBody: the world is full at {} bodies - raise PhysicsSettings::m_maxBodies",
                      impl.m_settings.m_maxBodies);
            return BodyHandle{};
        }

        bodies.AddBody(body->GetID(), motion == JPH::EMotionType::Static ? JPH::EActivation::DontActivate
                                                                         : JPH::EActivation::Activate);

        const std::uint32_t id = body->GetID().GetIndexAndSequenceNumber();
        impl.m_bodies.insert(id);
        if (desc.m_wreck != 0 && desc.m_layer == PhysicsLayer::Corpse) impl.AddWreckPiece(desc.m_wreck, desc.m_wreckPart, id);
        return BodyHandle{ id };

    }   // Physics::CreateBody()

    /*!
        \brief
        Puts a new body on its wreck's list. It and every piece of the wreck's
        other parts pass through each other until ReleaseApartPairs finds a gap
        between them. Pairs that do not overlap at all are found by the first
        Step, so nobody has to work out here which ones do.
    */
    void Physics::Impl::AddWreckPiece(std::uint32_t wreck, std::uint32_t part, std::uint32_t bodyId) {

        std::vector<WreckPiece>& pieces = m_wrecks[wreck];
        for (const WreckPiece& other : pieces)
            if (other.part != part) m_contactFilter->IgnoreUntilApart(bodyId, other.body);
        pieces.push_back(WreckPiece{ bodyId, part });

    }   // Physics::Impl::AddWreckPiece()

    // A body is going. Its id will be used again, so no list may keep it.
    void Physics::Impl::RemoveWreckPiece(std::uint32_t bodyId) {

        for (auto wreck = m_wrecks.begin(); wreck != m_wrecks.end(); ++wreck) {
            std::vector<WreckPiece>& pieces = wreck->second;
            if (std::erase_if(pieces, [&](const WreckPiece& piece) { return piece.body == bodyId; }) == 0) continue;
            if (pieces.empty()) m_wrecks.erase(wreck);
            break;
        }
        std::erase_if(m_contactFilter->PairsUntilApart(), [&](const std::uint64_t& pair) {
            return static_cast<std::uint32_t>(pair) == bodyId || static_cast<std::uint32_t>(pair >> 32) == bodyId;
        });

    }   // Physics::Impl::RemoveWreckPiece()

    /*!
        \brief
        Looks at the wreck pieces that still ignore each other, and lets those
        with a gap between them collide from the next Step on.

        Asked of the shapes themselves, not guessed from who Jolt called
        OnContactValidate for: Jolt skips that call for a pair that has hardly
        moved, so an overlapping pair lying still would look like one that has
        come apart, and be thrown apart when it moved again.
    */
    void Physics::Impl::ReleaseApartPairs() {

        std::unordered_set<std::uint64_t>& pairs = m_contactFilter->PairsUntilApart();
        if (pairs.empty()) return;      // nearly always

        // After the Step no worker runs, so the bodies can be read without locks.
        const JPH::BodyLockInterfaceNoLock& bodies = m_world->GetBodyLockInterfaceNoLock();
        JPH::CollideShapeSettings settings;
        // Jolt already makes contacts this far apart, so a smaller gap is not a gap yet.
        settings.mMaxSeparationDistance = m_world->GetPhysicsSettings().mSpeculativeContactDistance;

        std::erase_if(pairs, [&](const std::uint64_t& pair) {
            const JPH::Body* a = bodies.TryGetBody(JPH::BodyID(static_cast<std::uint32_t>(pair)));
            const JPH::Body* b = bodies.TryGetBody(JPH::BodyID(static_cast<std::uint32_t>(pair >> 32)));
            if (a == nullptr || b == nullptr) return true;
            if (!a->IsActive() && !b->IsActive()) return false;    // both lie still: nothing has changed

            JPH::AABox around = a->GetWorldSpaceBounds();
            around.ExpandBy(JPH::Vec3::sReplicate(settings.mMaxSeparationDistance));
            if (!around.Overlaps(b->GetWorldSpaceBounds())) return true;    // the cheap answer first

            JPH::AnyHitCollisionCollector<JPH::CollideShapeCollector> touching;
            JPH::CollisionDispatch::sCollideShapeVsShape(a->GetShape(), b->GetShape(),
                JPH::Vec3::sReplicate(1.0f), JPH::Vec3::sReplicate(1.0f),
                a->GetCenterOfMassTransform(), b->GetCenterOfMassTransform(),
                JPH::SubShapeIDCreator(), JPH::SubShapeIDCreator(), settings, touching);
            return !touching.HadHit();
        });

    }   // Physics::Impl::ReleaseApartPairs()

    /*!
        \brief
        Makes a wreck lie still. Limbs that landed folded against their joint
        limits keep pushing at them, and in about two throws out of three some
        piece went on twitching at up to 1.2 m/s for as long as we watched.
        Golem corpses do it too, but they are removed after a while; a wreck
        stays on screen. So once a piece has had time to land, it loses its
        spin quickly, and Jolt can put it to sleep.

        Not from the start: the tumbling in the air is the point of the throw.
        Only the spin: a piece that is still falling falls on as before.
        Set here and not through RigidBody::angularDrag, because the ECS builds
        a body again when its drag changes, and its joints with it.
    */
    void Physics::Impl::CalmWrecks(float fixedDt) {

        constexpr float kCalmAfter   = 2.5f;    // seconds. Most parts have landed after 2, and hop once more
        constexpr float kCalmDamping = 8.0f;    // spin lost per second. 4 still left one throw in 24 twitching

        const JPH::BodyLockInterfaceNoLock& bodies = m_world->GetBodyLockInterfaceNoLock();   // no worker runs after the Step
        for (auto& [wreck, pieces] : m_wrecks) {
            for (WreckPiece& piece : pieces) {
                if (piece.age >= kCalmAfter) continue;      // done already
                piece.age += fixedDt;
                if (piece.age < kCalmAfter) continue;

                JPH::Body* body = bodies.TryGetBody(JPH::BodyID(piece.body));
                if (body == nullptr || !body->IsDynamic()) continue;
                JPH::MotionProperties* motion = body->GetMotionProperties();
                motion->SetAngularDamping(std::max(motion->GetAngularDamping(), kCalmDamping));
            }
        }

    }   // Physics::Impl::CalmWrecks()

    void Physics::DestroyBody(const BodyHandle& body) {

        Impl& impl = *m_impl;
        if (!impl.Has(body)) return;

        // Its joints first: each holds a raw pointer to this body, and would be
        // pointing at freed memory the moment the body is destroyed.
        impl.RemoveJointsOn(body.m_id);
        if (!impl.m_wrecks.empty()) impl.RemoveWreckPiece(body.m_id);

        impl.Bodies().RemoveBody(Impl::ToId(body));     // out of the simulation...
        impl.Bodies().DestroyBody(Impl::ToId(body));    // ...then gone
        impl.m_bodies.erase(body.m_id);

    }   // Physics::DestroyBody()

    // A teleport: the body arrives with whatever velocity it already had.
    // Wakes it, because something that was asleep somewhere else has work to do.
    void Physics::SetTransform(const BodyHandle& body, const Math::vec3& position, const Math::quat& rotation) {

        Impl& impl = *m_impl;
        if (!impl.Has(body) || !IsFinite(position) || !IsFinite(rotation)) return;

        impl.Bodies().SetPositionAndRotation(Impl::ToId(body), ToJolt(position), ToJolt(rotation), JPH::EActivation::Activate);

    }   // Physics::SetTransform()

    void Physics::GetTransform(const BodyHandle& body, Math::vec3& outPosition, Math::quat& outRotation) const {

        const Impl& impl = *m_impl;

        if (!impl.Has(body)) {          // a stale handle answers with the origin, never with rubbish
            outPosition = Math::vec3(0.0f, 0.0f, 0.0f);
            outRotation = Math::quat(1.0f, 0.0f, 0.0f, 0.0f);
            return;
        }

        JPH::RVec3 position;
        JPH::Quat  rotation;
        impl.Bodies().GetPositionAndRotation(Impl::ToId(body), position, rotation);

        outPosition = FromJolt(position);
        outRotation = FromJolt(rotation);

    }   // Physics::GetTransform()

    Math::vec3 Physics::GetCenterOfMass(const BodyHandle& body) const {

        const Impl& impl = *m_impl;
        if (!impl.Has(body)) return Math::vec3(0.0f, 0.0f, 0.0f);    // the same answer as GetTransform for a stale handle
        return FromJolt(impl.Bodies().GetCenterOfMassPosition(Impl::ToId(body)));

    }   // Physics::GetCenterOfMass()

    // Drives a kinematic body toward a target over one step. Jolt works out the
    // velocity that gets it there, and it is that velocity - not the teleport -
    // that lets a lift carry a crate instead of sliding through it.
    void Physics::MoveKinematic(const BodyHandle& body, const Math::vec3& targetPosition, const Math::quat& targetRotation, float fixedDt) {

        Impl& impl = *m_impl;
        if (!impl.Has(body) || !IsFinite(targetPosition) || !IsFinite(targetRotation) || !(fixedDt > 0.0f)) return;

        // Unlike the velocity and impulse calls, Jolt's MoveKinematic has no
        // static-body guard. A static body owns no motion properties, so this
        // would assert in Debug and dereference null in Release.
        if (impl.Bodies().GetMotionType(Impl::ToId(body)) == JPH::EMotionType::Static) {
            CRU_WARN("Physics::MoveKinematic: that body is static and cannot be driven - create it as Kinematic");
            return;
        }

        impl.Bodies().MoveKinematic(Impl::ToId(body), ToJolt(targetPosition), ToJolt(targetRotation), fixedDt);

    }   // Physics::MoveKinematic()

    void Physics::SetLinearVelocity(const BodyHandle& body, const Math::vec3& velocity) {

        Impl& impl = *m_impl;
        if (!impl.Has(body) || !IsFinite(velocity)) return;

        impl.Bodies().SetLinearVelocity(Impl::ToId(body), ToJolt(velocity));    // ignored on static bodies; wakes the rest

    }   // Physics::SetLinearVelocity()

    Math::vec3 Physics::GetLinearVelocity(const BodyHandle& body) const {

        const Impl& impl = *m_impl;
        if (!impl.Has(body)) return Math::vec3(0.0f, 0.0f, 0.0f);

        return FromJolt(impl.Bodies().GetLinearVelocity(Impl::ToId(body)));

    }   // Physics::GetLinearVelocity()

    // The crate jumping when it is shot. Jolt applies this to dynamic bodies
    // only, and wakes them, so shooting a wall is harmless rather than special-cased.
    void Physics::ApplyImpulse(const BodyHandle& body, const Math::vec3& impulse) {

        Impl& impl = *m_impl;
        if (!impl.Has(body) || !IsFinite(impulse)) return;

        impl.Bodies().AddImpulse(Impl::ToId(body), ToJolt(impulse));

    }   // Physics::ApplyImpulse()

    // Jolt adds this to the body's running total, uses the total in the next
    // Step, then zeroes it - a force nobody re-applies simply stops. Jolt skips
    // static and kinematic bodies itself, so no motion check here (unlike
    // MoveKinematic, which Jolt does not guard).
    void Physics::AddForce(const BodyHandle& body, const Math::vec3& force) {

        Impl& impl = *m_impl;
        if (!impl.Has(body) || !IsFinite(force)) return;

        impl.Bodies().AddForce(Impl::ToId(body), ToJolt(force));   // wakes it, like ApplyImpulse

    }   // Physics::AddForce()

    // Off-centre, so Jolt also turns part of the push into spin around the
    // centre of mass - the further from it, the more spin.
    void Physics::AddForceAtPosition(const BodyHandle& body, const Math::vec3& force, const Math::vec3& worldPoint) {

        Impl& impl = *m_impl;
        if (!impl.Has(body) || !IsFinite(force) || !IsFinite(worldPoint)) return;

        impl.Bodies().AddForce(Impl::ToId(body), ToJolt(force), ToJolt(worldPoint));

    }   // Physics::AddForceAtPosition()

    // Cleared after every Step, exactly like AddForce.
    void Physics::AddTorque(const BodyHandle& body, const Math::vec3& torque) {

        Impl& impl = *m_impl;
        if (!impl.Has(body) || !IsFinite(torque)) return;

        impl.Bodies().AddTorque(Impl::ToId(body), ToJolt(torque));

    }   // Physics::AddTorque()

    // Instant, like ApplyImpulse, so it needs no repeating and is safe to call
    // once from a frame update (on Fire). Dynamic bodies only; wakes them.
    void Physics::ApplyImpulseAtPosition(const BodyHandle& body, const Math::vec3& impulse, const Math::vec3& worldPoint) {

        Impl& impl = *m_impl;
        if (!impl.Has(body) || !IsFinite(impulse) || !IsFinite(worldPoint)) return;

        impl.Bodies().AddImpulse(Impl::ToId(body), ToJolt(impulse), ToJolt(worldPoint));

    }   // Physics::ApplyImpulseAtPosition()

}   // NAMESPACE CRUCIBLE
