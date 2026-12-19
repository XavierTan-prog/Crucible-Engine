/*************************************************************************
  \file       ParticleMotion.h
  \brief
    What moves a particle besides its own speed, gravity and drag: a
    turbulent wind, and the emitter's own movement handed on at birth.
  \details
    Header-only and needing only glm, like ParticleCurves.h, so the particle
    system and the tests (Tools/ParticleTests) use the very same code.

    TURBULENCE is a wind that is different at every place and changes as
    time passes: smooth swirls a chosen size across. A particle is carried
    along by the wind where it is (the wind is added to how it moves, not
    to its own velocity), so it wanders instead of flying dead straight,
    and smoke billows. Three numbers on the emitter:
      - turbulence:       how fast the wind carries a particle, in metres a
                          second, typically (its speed is that on average
                          over the field; 0 = no wind);
      - turbulenceScale:  how large the swirls are, in metres;
      - turbulenceSpeed:  how fast the pattern itself changes: swirl sizes
                          a second it drifts by. 0 = it stands still, and
                          every particle from one spot takes the same path.
    The wind is "curl noise": it swirls without gathering anywhere, so the
    particles it carries stay spread out instead of bunching. It has no
    favourite direction: over the whole field it averages out to nothing.

    INHERITED VELOCITY: an emitter that is itself moving (a projectile, a
    thruster) can hand a share of its own velocity to each new particle, so
    they are thrown along with it instead of being left standing.
    EmitterVelocity() works that velocity out from where the emitter was
    last frame; a jump too fast to be a movement (a teleport) counts as none.

    BIRTHS SPREAD OVER THE FRAME: an emitter owes rate x dt particles a
    frame. Born all together as the frame ends, where the emitter then is,
    they bunch: a fast emitter leaves a row of beads, one bead a frame, and
    a fast stream comes out in bands. So each is born at its own moment
    within the frame (SpreadBirths: evenly spaced at the rate, carrying on
    from the frame before), where the emitter was at that moment, and is
    brought up to the frame's end by the movement it has had time for
    (BringUpToDate). The frame rate then no longer shows in a trail or a
    stream. Every emitter does this; there is nothing to set. A burst and
    particles asked for by a script (Emit) are born together, as the frame
    ends.

    TURNED THE WAY IT TRAVELS: an emitter can have each particle's texture
    turned so that its top points the way the particle is going (Align To
    Velocity). TravelDirection() gives that way; the particle shader turns
    the square, for each camera (ParticleQuad.slang, TravelAcrossPicture).

    A RANDOM NUMBER OF ITS OWN: each particle carries one, between 0 and 1,
    for a material's surface to tell its particles apart by (the shader
    graph's Particle Random). BirthRandom() makes it from how many
    particles the emitter has had and the emitter's seed - not from the
    emitter's own run of random numbers, so giving particles one changed
    nothing about where and how any emitter's particles are born.
*************************************************************************/
#pragma once

#include <glm/glm.hpp>

#include <algorithm>
#include <cmath>
#include <cstdint>

namespace Crucible::ParticleMotion {

    /// Not-a-number and infinities become 0 (numbers from a file, a broken transform).
    inline float Safe(float x) { return std::isfinite(x) ? x : 0.0f; }

    // One of sixteen directions for a corner of the noise's grid (Perlin's twelve edge directions,
    // four of them twice).
    inline glm::vec3 CornerDirection(std::int32_t x, std::int32_t y, std::int32_t z) {
        std::uint32_t h = static_cast<std::uint32_t>(x) * 0x8DA6B343u ^ static_cast<std::uint32_t>(y) * 0xD8163841u ^ static_cast<std::uint32_t>(z) * 0xCB1AB31Fu;
        h ^= h >> 15; h *= 0x2C1B3C6Du;
        h ^= h >> 12; h *= 0x297A2D39u;
        h ^= h >> 15;
        switch (h & 15u) {
            case 0:  return glm::vec3( 1.0f,  1.0f,  0.0f);   case 1:  return glm::vec3(-1.0f,  1.0f,  0.0f);
            case 2:  return glm::vec3( 1.0f, -1.0f,  0.0f);   case 3:  return glm::vec3(-1.0f, -1.0f,  0.0f);
            case 4:  return glm::vec3( 1.0f,  0.0f,  1.0f);   case 5:  return glm::vec3(-1.0f,  0.0f,  1.0f);
            case 6:  return glm::vec3( 1.0f,  0.0f, -1.0f);   case 7:  return glm::vec3(-1.0f,  0.0f, -1.0f);
            case 8:  return glm::vec3( 0.0f,  1.0f,  1.0f);   case 9:  return glm::vec3( 0.0f, -1.0f,  1.0f);
            case 10: return glm::vec3( 0.0f,  1.0f, -1.0f);   case 11: return glm::vec3( 0.0f, -1.0f, -1.0f);
            case 12: return glm::vec3( 1.0f,  1.0f,  0.0f);   case 13: return glm::vec3( 0.0f, -1.0f,  1.0f);
            case 14: return glm::vec3(-1.0f,  1.0f,  0.0f);   default: return glm::vec3( 0.0f, -1.0f, -1.0f);
        }
    }

    /*********************************************************************
     \brief  Smooth noise at a point, and which way it rises.
     \param[in]  point  Anywhere; one "bump" about every 1 unit.
     \param[out] slope  How fast the noise changes along x, y and z there
                        (its gradient), worked out exactly, not by trying
                        nearby points.
     \return One number between -1 and 1 that changes gently from place to
             place (gradient noise). The same point always gives the same.
     *********************************************************************/
    inline float Noise(const glm::vec3& point, glm::vec3& slope) {
        // Far enough for any scene; beyond it the grid's whole numbers would no longer fit.
        const glm::vec3 p = glm::clamp(glm::vec3(Safe(point.x), Safe(point.y), Safe(point.z)), glm::vec3(-1.0e6f), glm::vec3(1.0e6f));
        const glm::vec3 cell = glm::floor(p);
        const glm::vec3 f = p - cell;
        const std::int32_t x = static_cast<std::int32_t>(cell.x), y = static_cast<std::int32_t>(cell.y), z = static_cast<std::int32_t>(cell.z);
        const glm::vec3 u  = f * f * f * (f * (f * 6.0f - 15.0f) + 10.0f);        // eases from one corner to the next
        const glm::vec3 du = 30.0f * f * f * (f * (f - 2.0f) + 1.0f);             // ... and how fast that ease moves

        // The eight corners: each one's direction, and that direction dotted with the way to the point.
        const glm::vec3 ga = CornerDirection(x,     y,     z    ), gb = CornerDirection(x + 1, y,     z    );
        const glm::vec3 gc = CornerDirection(x,     y + 1, z    ), gd = CornerDirection(x + 1, y + 1, z    );
        const glm::vec3 ge = CornerDirection(x,     y,     z + 1), gf = CornerDirection(x + 1, y,     z + 1);
        const glm::vec3 gg = CornerDirection(x,     y + 1, z + 1), gh = CornerDirection(x + 1, y + 1, z + 1);
        const float va = glm::dot(ga, f - glm::vec3(0.0f, 0.0f, 0.0f)), vb = glm::dot(gb, f - glm::vec3(1.0f, 0.0f, 0.0f));
        const float vc = glm::dot(gc, f - glm::vec3(0.0f, 1.0f, 0.0f)), vd = glm::dot(gd, f - glm::vec3(1.0f, 1.0f, 0.0f));
        const float ve = glm::dot(ge, f - glm::vec3(0.0f, 0.0f, 1.0f)), vf = glm::dot(gf, f - glm::vec3(1.0f, 0.0f, 1.0f));
        const float vg = glm::dot(gg, f - glm::vec3(0.0f, 1.0f, 1.0f)), vh = glm::dot(gh, f - glm::vec3(1.0f, 1.0f, 1.0f));

        // The blend of the eight written out term by term, so that its slope can be too.
        const float kx = vb - va, ky = vc - va, kz = ve - va;
        const float kxy = va - vb - vc + vd, kyz = va - vc - ve + vg, kzx = va - vb - ve + vf;
        const float kxyz = -va + vb + vc - vd + ve - vf - vg + vh;

        slope = ga + u.x * (gb - ga) + u.y * (gc - ga) + u.z * (ge - ga)
              + u.x * u.y * (ga - gb - gc + gd) + u.y * u.z * (ga - gc - ge + gg) + u.z * u.x * (ga - gb - ge + gf)
              + u.x * u.y * u.z * (-ga + gb + gc - gd + ge - gf - gg + gh)
              + du * glm::vec3(kx + u.y * kxy + u.z * kzx + u.y * u.z * kxyz,
                               ky + u.z * kyz + u.x * kxy + u.z * u.x * kxyz,
                               kz + u.x * kzx + u.y * kyz + u.x * u.y * kxyz);
        return va + u.x * kx + u.y * ky + u.z * kz + u.x * u.y * kxy + u.y * u.z * kyz + u.z * u.x * kzx + u.x * u.y * u.z * kxyz;
    }
    inline float Noise(const glm::vec3& point) { glm::vec3 slope; return Noise(point, slope); }

    /// Makes Flow()'s speed 1 on average (root mean square) over the field: measured, and held
    /// to it by Tools/ParticleTests.
    inline constexpr float kFlowScale = 0.5795f;

    /*********************************************************************
     \brief  The wind at a point of the noise's own space (one swirl about
             every 1 unit): a direction and speed, 1 on average, with no
             favourite direction.
     \details
        The curl of three noises ("curl noise"): the wind goes round the
        noises' hills instead of down them. Such a wind neither gathers
        anywhere nor thins out anywhere, so the particles it carries stay
        spread out and swirl, where a plain noise wind would herd them
        into clumps.
     *********************************************************************/
    inline glm::vec3 Flow(const glm::vec3& point) {
        // Three noises far apart in the same field.
        glm::vec3 a, b, c;
        Noise(point, a);
        Noise(point + glm::vec3(31.416f, -47.853f, 12.679f), b);
        Noise(point + glm::vec3(-71.331f, 19.542f, 53.117f), c);
        return glm::vec3(c.y - b.z, a.z - c.x, b.x - a.y) * kFlowScale;
    }

    /// An emitter's turbulence, worked out once a frame and read for every particle.
    struct Turbulence {
        bool      on = false;
        float     strength = 0.0f;    // metres a second
        float     frequency = 1.0f;   // swirls a metre (1 / turbulenceScale)
        glm::vec3 drift{ 0.0f };      // how far the pattern has moved, in swirl sizes
    };

    /*********************************************************************
     \brief  An emitter's turbulence settings, ready for TurbulenceVelocity.
     \param[in] strength  ParticleEmitter::turbulence (0 or less = off).
     \param[in] scale     ParticleEmitter::turbulenceScale, metres (at least 0.05).
     \param[in] speed     ParticleEmitter::turbulenceSpeed, swirl sizes a second.
     \param[in] seconds   A clock that only runs while particles move.
     *********************************************************************/
    inline Turbulence PrepareTurbulence(float strength, float scale, float speed, double seconds) {
        Turbulence out;
        out.strength = Safe(strength);
        out.on       = out.strength > 0.0f;
        if (!out.on) { return out; }
        out.frequency = 1.0f / std::max(Safe(scale), 0.05f);
        // The pattern slides along one slanted line. Kept within a few thousand swirls, so the
        // numbers stay exact however long the game has run (the pattern starts over when it gets
        // there: a change of wind, once in a long while).
        const double moved = std::fmod(std::max(static_cast<double>(Safe(speed)), 0.0) * std::max(seconds, 0.0), 4096.0);
        out.drift = glm::vec3(0.4082f, -0.8165f, 0.4082f) * static_cast<float>(moved);
        return out;
    }

    /// How fast, and which way, the turbulence carries a particle at this position (metres a second).
    inline glm::vec3 TurbulenceVelocity(const Turbulence& turbulence, const glm::vec3& position) {
        if (!turbulence.on) { return glm::vec3(0.0f); }
        return Flow(position * turbulence.frequency + turbulence.drift) * turbulence.strength;
    }

    /// Faster than this in one frame is a teleport, not a movement (metres a second).
    inline constexpr float kFastestEmitter = 300.0f;

    /*********************************************************************
     \brief  How fast an emitter is moving, from where it was last frame.
     \return Metres a second; zero when no time has passed or the jump is
             too fast to be a movement (a teleport, a respawn).
     *********************************************************************/
    inline glm::vec3 EmitterVelocity(const glm::vec3& previous, const glm::vec3& current, float dt) {
        if (!(dt > 1.0e-5f)) { return glm::vec3(0.0f); }
        const glm::vec3 velocity = (current - previous) / dt;
        const float     squared  = glm::dot(velocity, velocity);
        if (!std::isfinite(squared) || squared > kFastestEmitter * kFastestEmitter) { return glm::vec3(0.0f); }
        return velocity;
    }

    // ---------------------------------------------------------------------------------------------- //
    //  Births spread over the frame
    // ---------------------------------------------------------------------------------------------- //

    /// When within the frame each of its new particles is born: 0 = as the frame begins, 1 = as it
    /// ends. The default is "all as it ends" (no spreading).
    struct FrameBirths {
        float first = 1.0f;   // the first particle's moment
        float step  = 0.0f;   // how much later each next one is
    };

    /*********************************************************************
     \brief  The moments at which the particles an emitter owes this frame
             are born: evenly spaced at its rate, carrying on from where
             the frame before left off.
     \param[in] debtBefore  The part of a particle already owed when the
                            frame began (0..1).
     \param[in] perFrame    rate x dt: the particles this frame's time is
                            worth. Nothing owed gives "all as it ends".
     *********************************************************************/
    inline FrameBirths SpreadBirths(float debtBefore, float perFrame) {
        FrameBirths out;
        if (!(perFrame > 1.0e-6f)) { return out; }
        out.step  = 1.0f / perFrame;
        out.first = (1.0f - std::clamp(Safe(debtBefore), 0.0f, 1.0f)) * out.step;
        return out;
    }

    /// How long before the frame's end particle number `index` (0 = the first) was born, in
    /// seconds: between 0 and dt.
    inline float BornBeforeFrameEnd(const FrameBirths& births, int index, float dt) {
        const float moment = std::clamp(births.first + births.step * static_cast<float>(index), 0.0f, 1.0f);
        return (1.0f - moment) * std::max(Safe(dt), 0.0f);
    }

    /*********************************************************************
     \brief  Brings a particle born `earlier` seconds before the frame's
             end up to that end: it started where the emitter was at that
             moment, and has since moved by its own velocity and gravity.
     \param[in,out] position  In: at the emitter's present place. Out:
                              where the particle is as the frame ends.
     \param[in,out] velocity  Its velocity (gravity is added for the time).
     \param[in] emitterVelocity  How fast the emitter is moving; zero for a
                              particle kept in the emitter's own space.
     \param[in] gravity       Metres a second, each second.
     \param[in] earlier       Seconds (0 or less: nothing is changed).
     \return The particle's age as the frame ends.
     *********************************************************************/
    inline float BringUpToDate(glm::vec3& position, glm::vec3& velocity, const glm::vec3& emitterVelocity, const glm::vec3& gravity, float earlier) {
        if (!(earlier > 0.0f)) { return 0.0f; }
        position -= emitterVelocity * earlier;   // where the emitter was at that moment
        velocity += gravity * earlier;
        position += velocity * earlier;          // and what the particle has flown since
        return earlier;
    }

    // ---------------------------------------------------------------------------------------------- //
    //  Turned the way it travels
    // ---------------------------------------------------------------------------------------------- //

    /*********************************************************************
     \brief  The way a particle is travelling, as a direction of length 1.
     \param[in] travel  How it moves, metres a second: its own velocity
                        plus what the turbulence adds (TurbulenceVelocity).
     \return Length 1 however slow the particle has become: drag slows it
             for ever without stopping it, and it must not lose its
             direction on the way. Zero only for one that is not moving at
             all, or whose movement is not a number.
     *********************************************************************/
    inline glm::vec3 TravelDirection(const glm::vec3& travel) {
        if (!std::isfinite(travel.x) || !std::isfinite(travel.y) || !std::isfinite(travel.z)) { return glm::vec3(0.0f); }
        const float largest = std::max({ std::fabs(travel.x), std::fabs(travel.y), std::fabs(travel.z) });
        if (!(largest > 1.0e-30f)) { return glm::vec3(0.0f); }
        const glm::vec3 scaled = travel / largest;   // its largest part is now 1, so squaring it cannot run out of digits
        return scaled / glm::length(scaled);
    }

    /*********************************************************************
     \brief  A particle's own random number.
     \param[in] birth  How many particles its emitter had had before it
                       (0 for the first, 1 for the next...).
     \param[in] seed   The emitter's seed.
     \return At least 0 and below 1; the same for the same pair, and
             spread evenly however the births follow each other.
     *********************************************************************/
    inline float BirthRandom(std::uint32_t birth, std::uint32_t seed) {
        std::uint32_t x = birth * 0x9E3779B9u + (seed ^ 0x85EBCA6Bu) * 0xC2B2AE35u;   // then stirred (the "lowbias32" mix)
        x ^= x >> 16; x *= 0x7FEB352Du;
        x ^= x >> 15; x *= 0x846CA68Bu;
        x ^= x >> 16;
        return static_cast<float>(x >> 8) * (1.0f / 16777216.0f);   // 24 bits: every value a float holds exactly, never 1
    }

}   // NAMESPACE CRUCIBLE::PARTICLEMOTION
