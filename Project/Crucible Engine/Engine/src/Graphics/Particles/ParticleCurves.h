/*************************************************************************
  \file       ParticleCurves.h
  \brief
    Values that change over a particle's life: a curve (one number against
    time) and a gradient (a colour against time), each a short list of keys.
  \details
    Header-only and needing only glm, so the particle system, the Editor's
    curve and gradient fields (Editor/src/ImGui/CurveWidgets) and the tests
    (Tools/ParticleTests) all use the very same code.

    HOW A LIST IS KEPT. A plain std::vector<float>, which is what a
    component holds and what a scene file stores:
      - a curve:    2 numbers a key: time, value
      - a gradient: 4 numbers a key: time, red, green, blue (sRGB, as picked)
    Time runs from 0 (the particle is born) to 1 (it dies). An empty list
    means "off": whoever owns it falls back to something simpler (the
    emitter's start and end values). At most kMaxKeys keys count; numbers
    left over at the end of a list (not a whole key) are ignored.

    Keys stay in the order they were added, NOT in time order: a key keeps
    its place in the list while it is dragged past another, which is what
    lets the Editor follow it. Prepare...() sorts a copy for evaluating.

    BETWEEN KEYS the value moves in a straight line. Before the first key
    it is the first key's value, after the last the last's. Two keys at the
    same time make a step. A gradient is blended in linear light (the keys
    are converted first), which is how the emitter always blended its start
    and end colours.
*************************************************************************/
#pragma once

#include <glm/glm.hpp>

#include <algorithm>
#include <cmath>
#include <cstddef>
#include <vector>

namespace Crucible::ParticleCurves {

    inline constexpr int kMaxKeys        = 8;
    inline constexpr int kCurveStride    = 2;   // time, value
    inline constexpr int kGradientStride = 4;   // time, red, green, blue

    /// A curve ready to evaluate: its keys in time order.
    struct Curve {
        int   count = 0;
        float time[kMaxKeys]{};
        float value[kMaxKeys]{};
    };

    /// A gradient ready to evaluate: its keys in time order, colours in linear light.
    struct Gradient {
        int       count = 0;
        float     time[kMaxKeys]{};
        glm::vec3 colour[kMaxKeys]{};
    };

    /// A number from a file or a text box, made safe: not-a-number and infinities become 0.
    inline float Safe(float x) { return std::isfinite(x) ? x : 0.0f; }

    /// sRGB (as a colour picker shows it) to linear light and back. The same rule the particle
    /// system uses for the emitter's colours.
    inline glm::vec3 SrgbToLinear(const glm::vec3& srgb) {
        return glm::pow(glm::clamp(srgb, glm::vec3(0.0f), glm::vec3(1.0f)), glm::vec3(2.2f));
    }
    inline glm::vec3 LinearToSrgb(const glm::vec3& linear) {
        return glm::pow(glm::clamp(linear, glm::vec3(0.0f), glm::vec3(1.0f)), glm::vec3(1.0f / 2.2f));
    }

    /// How many whole keys a list has (at most kMaxKeys).
    inline int KeyCount(const std::vector<float>& keys, int stride) {
        if (stride <= 0) { return 0; }
        return static_cast<int>(std::min<size_t>(keys.size() / static_cast<size_t>(stride), static_cast<size_t>(kMaxKeys)));
    }

    /*********************************************************************
     \brief  A curve's keys in time order, ready for Evaluate.
     \param[in] keys  time, value per key (see the top of this file).
     \return count 0 when the list has no whole key ("off").
     \note   Times are clamped to 0..1. Keys at the same time keep the
             order they were added in.
     *********************************************************************/
    inline Curve PrepareCurve(const std::vector<float>& keys) {
        Curve out;
        out.count = KeyCount(keys, kCurveStride);
        for (int i = 0; i < out.count; ++i) {
            const float t = std::clamp(Safe(keys[static_cast<size_t>(i) * kCurveStride]), 0.0f, 1.0f);
            const float v = Safe(keys[static_cast<size_t>(i) * kCurveStride + 1]);
            int at = i;   // insertion sort: at most kMaxKeys keys
            while (at > 0 && out.time[at - 1] > t) { out.time[at] = out.time[at - 1]; out.value[at] = out.value[at - 1]; --at; }
            out.time[at]  = t;
            out.value[at] = v;
        }
        return out;
    }

    /*********************************************************************
     \brief  A gradient's keys in time order, ready for Evaluate.
     \param[in] keys      time, red, green, blue per key.
     \param[in] toLinear  true: the keys are sRGB and are converted to
                          linear light (what the renderer wants); false:
                          kept as they are.
     \return count 0 when the list has no whole key ("off").
     *********************************************************************/
    inline Gradient PrepareGradient(const std::vector<float>& keys, bool toLinear = true) {
        Gradient out;
        out.count = KeyCount(keys, kGradientStride);
        for (int i = 0; i < out.count; ++i) {
            const size_t    base = static_cast<size_t>(i) * kGradientStride;
            const float     t    = std::clamp(Safe(keys[base]), 0.0f, 1.0f);
            const glm::vec3 raw  = glm::clamp(glm::vec3(Safe(keys[base + 1]), Safe(keys[base + 2]), Safe(keys[base + 3])), glm::vec3(0.0f), glm::vec3(1.0f));
            const glm::vec3 c    = toLinear ? SrgbToLinear(raw) : raw;
            int at = i;
            while (at > 0 && out.time[at - 1] > t) { out.time[at] = out.time[at - 1]; out.colour[at] = out.colour[at - 1]; --at; }
            out.time[at]   = t;
            out.colour[at] = c;
        }
        return out;
    }

    // Which pair of keys time t lies between, and how far along (0..1). False = t is at or before
    // the first key (index 0) or after the last (index count - 1): no blend.
    inline bool Span(const float* time, int count, float t, int& index, float& along) {
        if (!(t > time[0])) { index = 0; return false; }   // also a not-a-number t
        for (int i = 1; i < count; ++i) {
            if (t <= time[i]) {
                const float span = time[i] - time[i - 1];
                index = i;
                along = span > 1e-6f ? (t - time[i - 1]) / span : 1.0f;
                return true;
            }
        }
        index = count - 1;
        return false;
    }

    /// The curve's value at time t (0..1). 0 for a curve with no keys.
    inline float Evaluate(const Curve& curve, float t) {
        if (curve.count <= 0) { return 0.0f; }
        int index = 0; float along = 0.0f;
        if (!Span(curve.time, curve.count, t, index, along)) { return curve.value[index]; }
        return curve.value[index - 1] + (curve.value[index] - curve.value[index - 1]) * along;
    }

    /// The gradient's colour at time t (0..1). White for a gradient with no keys.
    inline glm::vec3 Evaluate(const Gradient& gradient, float t) {
        if (gradient.count <= 0) { return glm::vec3(1.0f); }
        int index = 0; float along = 0.0f;
        if (!Span(gradient.time, gradient.count, t, index, along)) { return gradient.colour[index]; }
        return gradient.colour[index - 1] + (gradient.colour[index] - gradient.colour[index - 1]) * along;
    }

    // ---------------------------------------------------------------------------------------------- //
    //  Editing a list (the Editor's fields)
    // ---------------------------------------------------------------------------------------------- //

    /*********************************************************************
     \brief  Adds a key at the end of the list.
     \param[in,out] keys    The list. A ragged tail is cut off first.
     \param[in] stride      kCurveStride or kGradientStride.
     \param[in] time        0..1 (clamped).
     \param[in] values      stride - 1 numbers: the value, or red green blue.
     \return The new key's index, or -1 when the list already has kMaxKeys.
     *********************************************************************/
    inline int AddKey(std::vector<float>& keys, int stride, float time, const float* values) {
        if (stride < 2 || values == nullptr) { return -1; }
        const size_t whole = keys.size() / static_cast<size_t>(stride);
        if (whole >= static_cast<size_t>(kMaxKeys)) { return -1; }
        keys.resize(whole * static_cast<size_t>(stride));
        keys.push_back(std::clamp(Safe(time), 0.0f, 1.0f));
        for (int i = 0; i < stride - 1; ++i) { keys.push_back(Safe(values[i])); }
        return static_cast<int>(whole);
    }

    /// Removes key `index`. False (and nothing changed) for an index the list does not have.
    inline bool RemoveKey(std::vector<float>& keys, int stride, int index) {
        if (stride < 2 || index < 0 || index >= KeyCount(keys, stride)) { return false; }
        const auto first = keys.begin() + static_cast<std::ptrdiff_t>(index) * stride;
        keys.erase(first, first + stride);
        return true;
    }

    /// Moves key `index` to another time (clamped to 0..1). Its place in the list is unchanged.
    inline bool SetKeyTime(std::vector<float>& keys, int stride, int index, float time) {
        if (stride < 2 || index < 0 || index >= KeyCount(keys, stride)) { return false; }
        keys[static_cast<size_t>(index) * static_cast<size_t>(stride)] = std::clamp(Safe(time), 0.0f, 1.0f);
        return true;
    }

    /// Switches a curve on: one key at time 0 and one at time 1, with these values.
    inline void SeedCurve(std::vector<float>& keys, float atStart, float atEnd) {
        keys = { 0.0f, Safe(atStart), 1.0f, Safe(atEnd) };
    }

    /// Switches a gradient on: one colour (sRGB) at time 0 and one at time 1. White when not given.
    inline void SeedGradient(std::vector<float>& keys, const glm::vec3& atStart = glm::vec3(1.0f), const glm::vec3& atEnd = glm::vec3(1.0f)) {
        keys = { 0.0f, Safe(atStart.r), Safe(atStart.g), Safe(atStart.b), 1.0f, Safe(atEnd.r), Safe(atEnd.g), Safe(atEnd.b) };
    }

    /// The key nearest to time t, among the first KeyCount keys; -1 for an empty list.
    inline int NearestKey(const std::vector<float>& keys, int stride, float t) {
        int best = -1; float bestDistance = 0.0f;
        for (int i = 0; i < KeyCount(keys, stride); ++i) {
            const float d = std::abs(std::clamp(Safe(keys[static_cast<size_t>(i) * static_cast<size_t>(stride)]), 0.0f, 1.0f) - t);
            if (best < 0 || d < bestDistance) { best = i; bestDistance = d; }
        }
        return best;
    }

}   // NAMESPACE CRUCIBLE::PARTICLECURVES
