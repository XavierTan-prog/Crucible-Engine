/*************************************************************************
  \file       ScreenEffects.cpp
  \brief
    See ScreenEffects.h.
*************************************************************************/
#include "Graphics/ScreenEffects.h"

#include <algorithm>
#include <cmath>

namespace Crucible {

    namespace {

        // 0..1, and 0 for anything that is not a number (so one bad value from a script cannot
        // turn the whole picture into NaN).
        float Unit(float v) {
            return v > 0.0f ? std::min(v, 1.0f) : 0.0f;
        }

        // One sRGB channel (as picked in a colour box) to linear light, where the shader blends.
        float SrgbToLinear(float c) {
            c = Unit(c);
            return c <= 0.04045f ? c / 12.92f : std::pow((c + 0.055f) / 1.055f, 2.4f);
        }

        glm::vec3 ToLinear(const glm::vec3& srgb) {
            return glm::vec3(SrgbToLinear(srgb.r), SrgbToLinear(srgb.g), SrgbToLinear(srgb.b));
        }

        float Softness(float s) {
            return s > 0.0f ? std::clamp(s, 0.05f, 1.0f) : ScreenEffectStack::kDefaultEdgeSoftness;
        }

        // What one effect adds to the running totals, at `weight` (0..1).
        struct Totals {
            glm::vec3 edgeColour{ 0.0f };
            float     edgeSum = 0.0f;        // sum of the edge strengths (the colours' weights)
            float     edgeKeep = 1.0f;       // how much of the picture every edge glow so far leaves
            float     softnessSum = 0.0f;
            glm::vec3 washColour{ 0.0f };
            float     washSum = 0.0f;
            float     washKeep = 1.0f;
            float     colourKeep = 1.0f;     // how much colour the desaturation so far leaves
            float     fringing = 0.0f;

            void Add(const ScreenEffect& e, float weight) {
                const float w = Unit(weight);
                if (w <= 0.0f) { return; }

                const float edge = Unit(e.edgeGlow) * w;
                if (edge > 0.0f) {
                    edgeColour  += ToLinear(e.edgeColour) * edge;
                    softnessSum += Softness(e.edgeSoftness) * edge;
                    edgeSum     += edge;
                    edgeKeep    *= 1.0f - edge;
                }
                const float wash = Unit(e.wash) * w;
                if (wash > 0.0f) {
                    washColour += ToLinear(e.washColour) * wash;
                    washSum    += wash;
                    washKeep   *= 1.0f - wash;
                }
                colourKeep *= 1.0f - Unit(e.desaturate) * w;
                fringing   += Unit(e.chromaticAberration) * w;
            }
        };

    }   // anonymous namespace

    std::uint64_t ScreenEffectStack::Key(std::string_view name) {
        // FNV-1a over each character as two bytes (low, high): what ScreenEffects.cs does with a
        // C# string's 16-bit characters, so an ASCII name is the same layer from both sides.
        std::uint64_t hash = 14695981039346656037ull;
        for (const char c : name) {
            hash ^= static_cast<std::uint8_t>(c);
            hash *= 1099511628211ull;
            hash *= 1099511628211ull;   // the high byte is 0: hash ^= 0, then the multiply
        }
        return hash;
    }

    ScreenEffectStack::Layer* ScreenEffectStack::Find(std::uint64_t key) {
        for (Layer& layer : m_layers) {
            if (layer.used && layer.key == key) { return &layer; }
        }
        return nullptr;
    }

    bool ScreenEffectStack::Set(std::uint64_t key, const ScreenEffect& effect, float fadeInSeconds) {
        Layer* layer = Find(key);
        if (!layer) {
            for (Layer& candidate : m_layers) {
                if (!candidate.used) { layer = &candidate; break; }
            }
            if (!layer) { return false; }
            *layer = Layer{};
            layer->used = true;
            layer->key  = key;
        }
        layer->effect = effect;
        layer->target = 1.0f;
        if (fadeInSeconds > 0.0f) {
            layer->rate = 1.0f / fadeInSeconds;
        } else {
            layer->rate   = 0.0f;
            layer->weight = 1.0f;
        }
        return true;
    }

    bool ScreenEffectStack::Clear(std::uint64_t key, float fadeOutSeconds) {
        Layer* layer = Find(key);
        if (!layer) { return false; }
        if (fadeOutSeconds > 0.0f) {
            layer->target = 0.0f;
            layer->rate   = 1.0f / fadeOutSeconds;
        } else {
            *layer = Layer{};
        }
        return true;
    }

    void ScreenEffectStack::Flash(const ScreenEffect& effect, float seconds) {
        if (!(seconds > 0.0f)) { return; }

        // A free slot, or else the flash with the least left of it.
        FlashLayer* slot = nullptr;
        float       least = 2.0f;
        for (FlashLayer& flash : m_flashes) {
            if (!flash.used) { slot = &flash; break; }
            const float left = 1.0f - flash.age / flash.seconds;
            if (left < least) { least = left; slot = &flash; }
        }
        slot->used    = true;
        slot->effect  = effect;
        slot->age     = 0.0f;
        slot->seconds = seconds;
    }

    void ScreenEffectStack::ClearAll() {
        for (Layer& layer : m_layers)       { layer = Layer{}; }
        for (FlashLayer& flash : m_flashes) { flash = FlashLayer{}; }
    }

    void ScreenEffectStack::Advance(float dt) {
        if (!(dt > 0.0f)) { return; }

        for (Layer& layer : m_layers) {
            if (!layer.used || layer.rate <= 0.0f) { continue; }
            const float step = layer.rate * dt;
            if (layer.weight < layer.target) { layer.weight = std::min(layer.weight + step, layer.target); }
            else                             { layer.weight = std::max(layer.weight - step, layer.target); }
            if (layer.weight == layer.target) {
                if (layer.target <= 0.0f) { layer = Layer{}; }   // faded out: gone
                else                      { layer.rate = 0.0f; }
            }
        }
        for (FlashLayer& flash : m_flashes) {
            if (!flash.used) { continue; }
            flash.age += dt;
            if (flash.age >= flash.seconds) { flash = FlashLayer{}; }
        }
    }

    ScreenEffectState ScreenEffectStack::Resolve() const {
        Totals totals;
        for (const Layer& layer : m_layers) {
            if (layer.used) { totals.Add(layer.effect, layer.weight); }
        }
        for (const FlashLayer& flash : m_flashes) {
            if (!flash.used) { continue; }
            // Fast at first, then a tail: the square of what is left of its time.
            const float left = 1.0f - Unit(flash.age / flash.seconds);
            totals.Add(flash.effect, left * left);
        }

        ScreenEffectState state;
        if (totals.edgeSum > 0.0f) {
            state.edge         = glm::vec4(totals.edgeColour / totals.edgeSum, 1.0f - totals.edgeKeep);
            state.edgeSoftness = totals.softnessSum / totals.edgeSum;
        }
        if (totals.washSum > 0.0f) {
            state.wash = glm::vec4(totals.washColour / totals.washSum, 1.0f - totals.washKeep);
        }
        state.desaturate          = 1.0f - totals.colourKeep;
        state.chromaticAberration = std::min(totals.fringing, 1.0f);
        return state;
    }

    std::uint32_t ScreenEffectStack::ActiveCount() const {
        std::uint32_t count = 0;
        for (const Layer& layer : m_layers)       { count += layer.used ? 1u : 0u; }
        for (const FlashLayer& flash : m_flashes) { count += flash.used ? 1u : 0u; }
        return count;
    }

}   // NAMESPACE CRUCIBLE
