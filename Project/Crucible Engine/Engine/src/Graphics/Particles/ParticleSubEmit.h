/*************************************************************************
  \file       ParticleSubEmit.h
  \brief
    Sub-emitters: an emitter that is fed by the particles of the emitter on
    its parent entity instead of by its own place (ParticleEmitter::
    subEmitter). Here: what one of the parent's particles did during a
    frame, and when and where along it the sub-emitter's particles are born.
  \details
    Header-only and needing only glm, like ParticleMotion.h, so the particle
    system and the tests (Tools/ParticleTests) use the very same code.

    TRAIL: each particle of the parent gives off the sub-emitter's `rate`
    particles a second for as long as it lives: the smoke behind a spark,
    the embers behind a piece of debris. One is born each time the parent
    particle's AGE passes 1/rate, 2/rate, 3/rate..., so nothing has to be
    remembered for each particle, every one gives off exactly as many at
    any frame rate (lifetime x rate, rounded down), and each is born at its
    own place along the stretch the particle covered in the frame, not all
    of them at the end of it: a fast spark leaves an even line behind it,
    as an emitter's own births do (ParticleMotion.h, "births spread over
    the frame").

    DEATH: `burstCount` particles where one of the parent's particles dies,
    at the moment within the frame that it dies: the pop of a firework,
    the puff where a spark goes out.

    The parent's emitter writes down a Source for each of its particles
    each frame (only while something is fed by them); the sub-emitter reads
    them after it. Everything in a Source is in world space, whatever
    space the parent simulates in.
*************************************************************************/
#pragma once

#include <glm/glm.hpp>

#include <algorithm>
#include <cmath>
#include <cstdint>

namespace Crucible::ParticleSubEmit {

    /// The most particles a second one particle may give off (a higher `rate` counts as this).
    inline constexpr float kFastestTrail = 2000.0f;

    /// What one particle of the parent emitter did during a frame. World space.
    struct Source {
        glm::vec3 from{ 0.0f };       // where it was as the frame began (where it was born, if born in it)
        glm::vec3 to{ 0.0f };         // where it is as the frame ends (where it died, if it died in it)
        glm::vec3 velocity{ 0.0f };   // how it is moving at `to`, metres a second: what its sub-particles can inherit
        float     ageFrom = 0.0f;     // its age at `from`, seconds
        float     ageTo = 0.0f;       // its age at `to` (its whole lifetime, if it died)
        float     left = 0.0f;        // seconds of the frame still to go at `to`: 0, unless it died before the frame's end
        bool      died = false;
    };

    /*********************************************************************
     \brief  A particle that lived through the frame.
     \param[in] before, after        Where it was as the frame began and
                                     where it is now.
     \param[in] velocity             How it is moving now.
     \param[in] ageBefore, ageAfter  Its age then and now.
     *********************************************************************/
    inline Source Moved(const glm::vec3& before, const glm::vec3& after, const glm::vec3& velocity, float ageBefore, float ageAfter) {
        Source s;
        s.from = before;  s.to = after;  s.velocity = velocity;
        s.ageFrom = ageBefore;
        s.ageTo   = std::max(ageAfter, ageBefore);
        return s;
    }

    /*********************************************************************
     \brief  A particle that died during the frame: it went on as it was
             going until its lifetime was up.
     \param[in] before     Where it was as the frame began.
     \param[in] velocity   How it was moving.
     \param[in] ageBefore  Its age as the frame began.
     \param[in] lifetime   The age it died at.
     \param[in] dt         The frame's length, seconds.
     *********************************************************************/
    inline Source Died(const glm::vec3& before, const glm::vec3& velocity, float ageBefore, float lifetime, float dt) {
        Source s;
        const float frame = std::max(dt, 0.0f);
        const float lived = std::clamp(lifetime - ageBefore, 0.0f, frame);   // of this frame
        s.from = before;  s.to = before + velocity * lived;  s.velocity = velocity;
        s.ageFrom = ageBefore;
        // Its lifetime itself, to the last digit (not ageBefore + lived, which rounds): a trail
        // particle due at the very age it dies at must not depend on the frame times.
        s.ageTo   = std::clamp(lifetime, ageBefore, std::max(ageBefore + frame, ageBefore));
        s.left    = frame - lived;
        s.died    = true;
        return s;
    }

    /*********************************************************************
     \brief  A particle born during the frame (already brought up to its
             end, as ParticleSystem::Spawn does).
     \param[in] now       Where it is as the frame ends.
     \param[in] velocity  How it is moving.
     \param[in] age       How long ago in the frame it was born.
     *********************************************************************/
    inline Source Born(const glm::vec3& now, const glm::vec3& velocity, float age) {
        Source s;
        const float lived = std::max(age, 0.0f);
        s.from = now - velocity * lived;  s.to = now;  s.velocity = velocity;
        s.ageFrom = 0.0f;
        s.ageTo   = lived;
        return s;
    }

    /// The trail particles one Source owes: numbers `first` to `last` of its particle's life
    /// (number k is born at age k / rate). None when last < first.
    struct Births { std::int64_t first = 1; std::int64_t last = 0; };

    /// The rate as it is used: never negative, not a number -> 0, at most kFastestTrail.
    inline float TrailRate(float rate) { return std::isfinite(rate) ? std::clamp(rate, 0.0f, kFastestTrail) : 0.0f; }

    /*********************************************************************
     \brief  Which trail particles are born on this stretch of a particle's
             life: those whose age k / rate is after ageFrom and not after
             ageTo.
     \note   The age a particle ends one frame with is the very number it
             begins the next with, so no birth is counted twice or left
             out between two frames.
     *********************************************************************/
    inline Births TrailBirths(const Source& source, float rate) {
        Births births;
        const double r = static_cast<double>(TrailRate(rate));
        if (!(r > 0.0) || !std::isfinite(source.ageFrom) || !std::isfinite(source.ageTo)) { return births; }
        births.first = static_cast<std::int64_t>(std::floor(static_cast<double>(std::max(source.ageFrom, 0.0f)) * r)) + 1;
        births.last  = static_cast<std::int64_t>(std::floor(static_cast<double>(std::max(source.ageTo, 0.0f)) * r));
        return births;
    }

    /// Where a sub-emitter's particle is born, and how long before the frame's end.
    struct Birth {
        glm::vec3 position{ 0.0f };   // world space
        float     earlier = 0.0f;     // seconds before the frame's end: it has that much moving to catch up on
    };

    /*********************************************************************
     \brief  Trail particle number k of a Source (one of TrailBirths): born
             where its particle was when it reached the age k / rate.
     *********************************************************************/
    inline Birth TrailBirth(const Source& source, float rate, std::int64_t k) {
        Birth birth;
        const float r    = TrailRate(rate);
        const float age  = r > 0.0f ? static_cast<float>(static_cast<double>(k) / static_cast<double>(r)) : source.ageTo;
        const float span = source.ageTo - source.ageFrom;
        const float f    = span > 1.0e-9f ? std::clamp((age - source.ageFrom) / span, 0.0f, 1.0f) : 1.0f;   // how far along the stretch
        birth.position = glm::mix(source.from, source.to, f);
        birth.earlier  = std::max(source.ageTo - age, 0.0f) + source.left;
        return birth;
    }

    /// The burst where a particle died (source.died): at the place and the moment it died.
    inline Birth DeathBirth(const Source& source) {
        Birth birth;
        birth.position = source.to;
        birth.earlier  = source.left;
        return birth;
    }

}   // NAMESPACE CRUCIBLE::PARTICLESUBEMIT
