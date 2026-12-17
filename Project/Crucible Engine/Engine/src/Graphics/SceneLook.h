/*************************************************************************
* \file:         SceneLook.h
* \author:       Chewn Thing Kwan - kwan.c - 2401655
* \par Email:    kwan.c@digipen.edu
* \par Section:  CSD3401 / UXG3400
* \par Course:   CSD3401 / UXG3400
*
* \brief
*                Changing the scene's look while the game runs: a blend, over
*                some seconds, from how the scene's Skybox says things are to
*                the values of a "look" (thick fog, a red alert, dusk), from
*                one look to another, and back.
*
* \details
*                The scene's look is the Skybox component: fog, exposure, the
*                ambient light, the colour grading. It is saved in the scene
*                and is the same for every player. A SceneLook is a set of
*                values for SOME of those settings; SceneLookBlend holds what
*                is being blended and lays it over the frame's environment
*                (Renderer::Update), so the Skybox component itself is never
*                written and nothing has to be put back.
*
*                  - Only the settings a look names change. The rest stay as
*                    the scene has them.
*                  - BlendTo() starts from what is on screen at that moment, so
*                    a blend interrupted by another carries on without a jump.
*                    A look with nothing in it blends back to the scene's own.
*                  - It is engine state on this machine, like the screen
*                    effects: not a component, not saved, not sent. For every
*                    player to see it, every machine starts the same blend
*                    (the Host sends an event; a script that runs everywhere
*                    calls BlendTo).
*                  - Core empties it when Play stops and when the scene changes.
*
*                Settings that cannot be blended (toon shading on or off, the
*                sky's picture, volumetric fog on or off) are not part of a look.
*
*                glm only: Tools/ScreenEffectsTests checks it without the renderer.
*
* \copyright     All Content copyrighted 2026 DigiPen Institute of Technology Singapore.
*                All Rights Reserved
**************************************************************************/
#pragma once

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>

#include <glm/glm.hpp>

namespace Crucible {

    /// One setting of the scene's look that a look can change. Each is the Skybox field (and the
    /// EnvironmentSettings member) of the same name, in the same units.
    enum class SceneLookField : uint32_t {
        Exposure,            ///< number
        SkyIntensity,        ///< number: the sky picture's brightness (Skybox::intensity)
        AmbientSky,          ///< colour (used by the scene only when its Skybox has Ambient From Sky off)
        AmbientGround,       ///< colour (the same)
        AmbientIntensity,    ///< number
        FogDensity,          ///< number
        FogColour,           ///< colour
        FogHeightFalloff,    ///< number
        FogBaseHeight,       ///< number
        FogStart,            ///< number
        FogMaxOpacity,       ///< number
        Contrast,            ///< number
        Saturation,          ///< number
        Temperature,         ///< number
        ColourFilter,        ///< colour
        VignetteIntensity,   ///< number
        VignetteSoftness,    ///< number
        Count
    };

    inline constexpr size_t kSceneLookFields = static_cast<size_t>(SceneLookField::Count);

    /// A value for every setting: a number in x, or a colour in x, y, z.
    using SceneLookValues = std::array<glm::vec3, kSceneLookFields>;

    /// Values for SOME settings: the ones whose bit is set in `mask`.
    struct SceneLook {
        SceneLookValues value{};
        uint32_t        mask = 0;

        static constexpr uint32_t Bit(SceneLookField field) { return 1u << static_cast<uint32_t>(field); }

        bool Has(SceneLookField field) const { return (mask & Bit(field)) != 0; }
        bool Empty() const { return mask == 0; }

        void Set(SceneLookField field, const glm::vec3& colour) {
            value[static_cast<size_t>(field)] = colour;
            mask |= Bit(field);
        }
        void Set(SceneLookField field, float number) { Set(field, glm::vec3(number, 0.0f, 0.0f)); }
    };

    class SceneLookBlend {
    public:
        /*********************************************************************
         \brief  Starts a blend from what is shown now to `look`.
         \param  look     The settings to end on. A setting it does not name
                          ends as the scene has it. An empty look = back to
                          the scene's own. A value that is not a number
                          (NaN, infinite) is left out.
         \param  seconds  How long the blend takes; 0 or less (or not a
                          number) = at once.
         *********************************************************************/
        void BlendTo(const SceneLook& look, float seconds) {
            for (size_t i = 0; i < kSceneLookFields; ++i) {
                Slot& slot = m_slots[i];
                const bool wanted = (look.mask & (1u << i)) != 0 && Finite(look.value[i]);
                slot.fromWeight = slot.weight;
                slot.toWeight   = wanted ? 1.0f : 0.0f;
                // A setting coming in from nothing fades in AT its value; one going out fades
                // out at the value it has; one in both looks moves from one value to the other.
                slot.fromValue = slot.weight > 0.0f ? slot.value : look.value[i];
                slot.toValue   = wanted ? look.value[i] : slot.value;
                if (!wanted && slot.weight <= 0.0f) { slot.fromValue = slot.toValue = slot.value = glm::vec3(0.0f); }
            }
            m_seconds = (std::isfinite(seconds) && seconds > 0.0f) ? seconds : 0.0f;
            m_elapsed = 0.0f;
            m_blending = true;
            if (m_seconds <= 0.0f) { Finish(); }
        }

        /// Back to the scene's own look at once, whatever was blending.
        void Clear() { *this = SceneLookBlend{}; }

        /// Moves the blend on by `dt` seconds (once a frame). A negative or bad dt counts as 0.
        void Advance(float dt) {
            if (!m_blending) { return; }
            if (std::isfinite(dt) && dt > 0.0f) { m_elapsed += dt; }
            if (m_elapsed >= m_seconds) { Finish(); return; }
            const float t = Ease(m_elapsed / m_seconds);
            for (Slot& slot : m_slots) {
                slot.weight = glm::mix(slot.fromWeight, slot.toWeight, t);
                slot.value  = glm::mix(slot.fromValue, slot.toValue, t);
            }
        }

        /// Something is being laid over the scene's look (a blend running, or a look held).
        bool Active() const {
            if (m_blending) { return true; }
            for (const Slot& slot : m_slots) { if (slot.weight > 0.0f) { return true; } }
            return false;
        }

        bool  Blending() const { return m_blending; }
        /// 0 as a blend starts, 1 once it has ended (and with none running).
        float Progress() const { return m_blending && m_seconds > 0.0f ? std::clamp(m_elapsed / m_seconds, 0.0f, 1.0f) : 1.0f; }
        /// How much of a setting is the look's (0 = the scene's own value, 1 = the look's).
        float WeightOf(SceneLookField field) const { return m_slots[static_cast<size_t>(field)].weight; }

        /// Lays the blend over `values` (the scene's own, this frame). Untouched when not Active().
        void Apply(SceneLookValues& values) const {
            for (size_t i = 0; i < kSceneLookFields; ++i) {
                const Slot& slot = m_slots[i];
                if (slot.weight > 0.0f) { values[i] = glm::mix(values[i], slot.value, std::min(slot.weight, 1.0f)); }
            }
        }

        /// The curve a blend follows: slow out of the start, slow into the end.
        static float Ease(float t) {
            t = std::clamp(t, 0.0f, 1.0f);
            return t * t * (3.0f - 2.0f * t);
        }

    private:
        struct Slot {
            glm::vec3 fromValue{ 0.0f }, toValue{ 0.0f }, value{ 0.0f };
            float     fromWeight = 0.0f, toWeight = 0.0f, weight = 0.0f;
        };

        static bool Finite(const glm::vec3& v) { return std::isfinite(v.x) && std::isfinite(v.y) && std::isfinite(v.z); }

        void Finish() {
            for (Slot& slot : m_slots) {
                slot.weight = slot.toWeight;
                slot.value  = slot.toValue;
            }
            m_blending = false;
            m_elapsed  = m_seconds;
        }

        std::array<Slot, kSceneLookFields> m_slots{};
        float m_seconds = 0.0f;
        float m_elapsed = 0.0f;
        bool  m_blending = false;
    };

}
