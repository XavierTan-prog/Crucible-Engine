/*************************************************************************
  \file       ParticleMesh.h
  \brief
    Mesh particles: an emitter whose particles are each drawn as a mesh
    instead of a square (ParticleEmitter::meshAsset) - rubble, shards,
    spikes. Here: the turn each particle's mesh has, and the matrix that
    turn, its size and the emitter's meshScale amount to.
  \details
    Header-only and needing only glm, like ParticleMotion.h, so the particle
    system and the tests (Tools/ParticleTests) use the very same code.

    A mesh particle is drawn by the particle pass, like a square one: one
    instanced draw for the whole emitter (ParticlePass::Record), each
    instance one particle read from the particle buffer. It is not an
    object of the scene: not lit, no shadow, not culled one by one. For a
    mesh batch a GpuParticle carries
      posSize    its place, and its size (a mesh one metre across is drawn
                 this wide)
      color      its colour x the emitter's brightness, and its opacity
      axisRot    its turn, a quaternion (x, y, z, w): Turn()
      misc.yzw   the emitter's meshScale
    and the vertex shader (Particle.slang, particleMeshVert) places each
    vertex at  place + turn(vertex x meshScale x size) : what Placement()
    gives as a matrix.

    THE TURN. A particle that tumbles starts turned any way at all (every
    turn as likely as any other) and is turned from there about an axis of
    its own by its `rotation`, the angle the emitter's spin advances: both
    come from its own random number, so nothing is stored for it. A
    particle aligned to its velocity has its mesh's own +Y along the way it
    travels (as the top of a square particle's texture leads) and is rolled
    about that by the same angle.
*************************************************************************/
#pragma once

#include <glm/glm.hpp>
#include <glm/gtc/quaternion.hpp>

#include <algorithm>
#include <cmath>
#include <cstdint>

namespace Crucible::ParticleMesh {

    inline constexpr float kTwoPi     = 6.28318530718f;

    /*********************************************************************
     \brief  One more random number from a particle's own (0..1): a
             different one for each `which`, the same every frame.
     \return At least 0 and below 1.
     *********************************************************************/
    inline float Spread(float random, std::uint32_t which) {
        std::uint32_t x = static_cast<std::uint32_t>(std::clamp(random, 0.0f, 1.0f) * 16777215.0f) * 0x9E3779B9u
                        + which * 0x85EBCA6Bu + 0x27D4EB2Fu;
        x ^= x >> 16; x *= 0x7FEB352Du;   // the "lowbias32" mix, as ParticleMotion::BirthRandom
        x ^= x >> 15; x *= 0x846CA68Bu;
        x ^= x >> 16;
        return static_cast<float>(x >> 8) * (1.0f / 16777216.0f);
    }

    /*********************************************************************
     \brief  The turn a tumbling particle starts with: any turn at all,
             each as likely as any other (Shoemake's way of drawing one).
     *********************************************************************/
    inline glm::quat StartTurn(float random) {
        const float u1 = Spread(random, 1u);
        const float u2 = Spread(random, 2u) * kTwoPi;
        const float u3 = Spread(random, 3u) * kTwoPi;
        const float a  = std::sqrt(1.0f - u1);
        const float b  = std::sqrt(u1);
        return glm::quat(b * std::cos(u3), a * std::sin(u2), a * std::cos(u2), b * std::sin(u3));   // (w, x, y, z), length 1
    }

    /*********************************************************************
     \brief  The axis a tumbling particle turns about: its own, any
             direction as likely as any other. Length 1.
     *********************************************************************/
    inline glm::vec3 TumbleAxis(float random) {
        const float y   = Spread(random, 4u) * 2.0f - 1.0f;
        const float phi = Spread(random, 5u) * kTwoPi;
        const float r   = std::sqrt(std::max(0.0f, 1.0f - y * y));
        return glm::vec3(r * std::cos(phi), y, r * std::sin(phi));
    }

    /*********************************************************************
     \brief  A tumbling particle's turn: its start, turned about its own
             axis by `angle` (radians; the particle's rotation).
     *********************************************************************/
    inline glm::quat Tumbling(float random, float angle) {
        return glm::normalize(glm::angleAxis(angle, TumbleAxis(random)) * StartTurn(random));
    }

    /*********************************************************************
     \brief  The turn of a particle aligned to the way it travels: the
             mesh's own +Y along `heading`, rolled about it by `angle`.
     \param[in] heading  The way it travels, in the world. Length 1.
     \param[in] angle    Radians (the particle's rotation).
     *********************************************************************/
    inline glm::quat Aligned(const glm::vec3& heading, float angle) {
        const glm::vec3 y     = heading;
        const glm::vec3 other = std::abs(y.y) < 0.99f ? glm::vec3(0.0f, 1.0f, 0.0f) : glm::vec3(1.0f, 0.0f, 0.0f);
        const glm::vec3 x     = glm::normalize(glm::cross(other, y));
        const glm::vec3 z     = glm::cross(x, y);   // x, y, z: right-handed, each of length 1
        return glm::normalize(glm::quat_cast(glm::mat3(x, y, z)) * glm::angleAxis(angle, glm::vec3(0.0f, 1.0f, 0.0f)));
    }

    /*********************************************************************
     \brief  A particle's turn in the world.
     \param[in] aligned   The emitter's alignToVelocity.
     \param[in] heading   The way the particle travels, in the world:
                          length 1, or zero when it is not moving (it then
                          tumbles, as a square one is then left unturned).
     \param[in] random    Its own random number.
     \param[in] angle     Its rotation, radians.
     \param[in] frame     For a particle that tumbles in its emitter's own
                          space: the emitter's turn. Identity otherwise.
     *********************************************************************/
    inline glm::quat Turn(bool aligned, const glm::vec3& heading, float random, float angle, const glm::quat& frame) {
        if (aligned && glm::dot(heading, heading) > 0.25f) { return Aligned(glm::normalize(heading), angle); }
        return glm::normalize(frame * Tumbling(random, angle));
    }

    /*********************************************************************
     \brief  The turn alone of an emitter's matrix (its scale left out),
             for particles that live in the emitter's own space. A matrix
             with a flattened or mirrored axis gives no turn.
     *********************************************************************/
    inline glm::quat TurnOf(const glm::mat3& basis) {
        const float lx = glm::length(basis[0]), ly = glm::length(basis[1]), lz = glm::length(basis[2]);
        if (lx < 1e-6f || ly < 1e-6f || lz < 1e-6f) { return glm::quat(1.0f, 0.0f, 0.0f, 0.0f); }
        const glm::mat3 turn(basis[0] / lx, basis[1] / ly, basis[2] / lz);
        if (glm::determinant(turn) < 0.5f) { return glm::quat(1.0f, 0.0f, 0.0f, 0.0f); }
        return glm::normalize(glm::quat_cast(turn));
    }

    /*********************************************************************
     \brief  The matrix of one particle's mesh: what the particle pass's
             vertex shader does to each vertex, as a matrix (the tests'
             and any CPU-side user's reference).
     \param[in] position  Where the particle is, in the world.
     \param[in] turn      Its turn (Turn()).
     \param[in] size      The particle's size now, metres: a mesh one metre
                          across (the built-in ones) is drawn this wide.
     \param[in] shape     The emitter's meshScale: the mesh's own x, y and
                          z are stretched by it first.
     *********************************************************************/
    inline glm::mat4 Placement(const glm::vec3& position, const glm::quat& turn, float size, const glm::vec3& shape) {
        const glm::vec3 scale = glm::max(shape, glm::vec3(0.0f)) * std::max(size, 0.0f);
        glm::mat4 m = glm::mat4_cast(turn);
        m[0] *= scale.x;
        m[1] *= scale.y;
        m[2] *= scale.z;
        m[3] = glm::vec4(position, 1.0f);
        return m;
    }

}   // NAMESPACE CRUCIBLE::PARTICLEMESH
