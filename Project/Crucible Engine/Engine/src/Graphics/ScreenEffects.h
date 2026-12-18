/*************************************************************************
  \file       ScreenEffects.h
  \brief
    The player's own screen effects: a coloured glow round the edges of the
    picture (out of bounds, low health), a colour washed over all of it (a
    hit flash, a fade to black), colour drained from it, and extra colour
    fringing. Set by gameplay while the game runs; drawn by the tonemap pass.
  \details
    Three things shape the final picture, and they are kept apart:

      1. The SCENE'S LOOK - fog, colour grading, the lens vignette, film
         grain. It belongs to the scene (its Skybox component), is saved
         with it, and is the same for every player.
      2. The PLAYER'S OPTIONS - brightness, field of view, and the switches
         that turn the vignette, grain and fringing off (PostSettings, from
         the options menu). They belong to the machine.
      3. SCREEN EFFECTS (this file) - what is happening to THIS player right
         now. Never saved and never sent over the network: every machine has
         its own stack, so in a multiplayer game a red edge glow shows only
         for the player who is out of bounds.

    Screen effects are drawn only in what the player sees - the editor's Game
    view and the standalone game's window - never in the Scene view, and
    under the game's UI, so the HUD stays readable.

    A stack holds LAYERS, each a ScreenEffect under a name ("out of bounds",
    "low health"), so scripts that know nothing of each other can each own
    one; and FLASHES, which appear at full strength and fade out by
    themselves (a hit). Resolve() combines them all into the few numbers the
    shader needs. The order they were set in never matters.

    How they combine:
      - edge glow and wash: strengths pile up without ever passing 1 (two
        layers of 0.5 give 0.75); the colour is the layers' colours weighted
        by their strengths.
      - desaturate: piles up the same way.
      - chromatic aberration: adds up, capped at 1.

    No Vulkan here and nothing allocated, so it can be used and tested
    without a renderer. Main thread only. The Renderer owns the game's stack
    (Renderer::GetScreenEffects) and advances it once a frame; Core empties
    it when Play stops and when the scene changes.
*************************************************************************/
#pragma once

#include "Math/Math.h"
#include "EngineExport.h"

#include <cstdint>
#include <string_view>

namespace Crucible {

    /*************************************************************************
     \brief
        One screen effect, as gameplay sets it. All zero does nothing, so set
        only the parts wanted.
     \details
          - edgeColour / edgeGlow: the edges of the picture blended toward
            a colour (sRGB, as picked). edgeGlow 0 = none, 1 = the very edge
            is that colour. Red for danger; black gives dark edges.
          - edgeSoftness: how far in from the edges it reaches, 0.05..1
            (1 = to the centre). 0 = the default, kDefaultEdgeSoftness.
          - washColour / wash: the whole picture blended toward a colour
            (sRGB, as picked). 0 = none, 1 = only that colour: black at 1 is
            a fade-out, white a flash-bang.
          - desaturate: 0 = full colour, 1 = grey.
          - chromaticAberration: colour fringes toward the edges, 0..1, on
            top of the scene's own. Off when the player's options turn
            colour fringing off.
     *************************************************************************/
    struct ScreenEffect {
        glm::vec3 edgeColour{ 0.0f, 0.0f, 0.0f };
        float     edgeGlow = 0.0f;
        float     edgeSoftness = 0.0f;
        glm::vec3 washColour{ 0.0f, 0.0f, 0.0f };
        float     wash = 0.0f;
        float     desaturate = 0.0f;
        float     chromaticAberration = 0.0f;
    };

    /*************************************************************************
     \brief
        Every layer and flash of a stack combined (ScreenEffectStack::Resolve):
        what the tonemap pass is given. The default is "no effect".
     \details
        Colours are linear here. edge.a and wash.a are the strengths (0..1).
     *************************************************************************/
    struct ScreenEffectState {
        glm::vec4 edge{ 0.0f, 0.0f, 0.0f, 0.0f };
        float     edgeSoftness = 0.5f;
        glm::vec4 wash{ 0.0f, 0.0f, 0.0f, 0.0f };
        float     desaturate = 0.0f;
        float     chromaticAberration = 0.0f;
    };

    class ScreenEffectStack {
    public:
        /// Most named layers at once; Set() refuses a new name past it.
        static constexpr std::uint32_t kMaxLayers = 16;
        /// Most flashes fading at once; one more replaces the faintest.
        static constexpr std::uint32_t kMaxFlashes = 16;
        /// What an edgeSoftness of 0 means.
        static constexpr float kDefaultEdgeSoftness = 0.5f;

        /*********************************************************************
         \brief  A layer's key from its name. The same name always gives the
                 same key, here and in C# (ScreenEffects.cs) for plain ASCII
                 names.
         *********************************************************************/
        ENGINE_API static std::uint64_t Key(std::string_view name);

        /*********************************************************************
         \brief  Sets a layer, or replaces the one already under this key. It
                 stays until Clear().
         \param[in] key            Key(name).
         \param[in] effect         What it does at full weight.
         \param[in] fadeInSeconds  0 = at full weight at once. Above 0 = a new
                                   layer starts at nothing and reaches full
                                   weight in this many seconds; a layer already
                                   there carries on from its weight, so calling
                                   this every frame (to animate the effect) does
                                   not restart the fade.
         \return false only when the layer is new and kMaxLayers are in use.
         *********************************************************************/
        ENGINE_API bool Set(std::uint64_t key, const ScreenEffect& effect, float fadeInSeconds = 0.0f);
        bool Set(std::string_view name, const ScreenEffect& effect, float fadeInSeconds = 0.0f) { return Set(Key(name), effect, fadeInSeconds); }

        /*********************************************************************
         \brief  Removes a layer: at once, or fading out over fadeOutSeconds.
         \return false if there is no such layer.
         *********************************************************************/
        ENGINE_API bool Clear(std::uint64_t key, float fadeOutSeconds = 0.0f);
        bool Clear(std::string_view name, float fadeOutSeconds = 0.0f) { return Clear(Key(name), fadeOutSeconds); }

        /*********************************************************************
         \brief  A one-off: `effect` at full strength now, fading to nothing
                 over `seconds` (fast at first, then a tail). Needs no name
                 and no clearing. Ignored when seconds is not above 0.
         *********************************************************************/
        ENGINE_API void Flash(const ScreenEffect& effect, float seconds);

        /// Removes every layer and flash at once.
        ENGINE_API void ClearAll();

        /// Moves fades and flashes on by dt seconds, and drops what has faded out.
        ENGINE_API void Advance(float dt);

        /// Everything combined, as it is now.
        ENGINE_API ScreenEffectState Resolve() const;

        /// Layers and flashes in use.
        ENGINE_API std::uint32_t ActiveCount() const;

    private:
        struct Layer {
            bool          used = false;
            std::uint64_t key = 0;
            ScreenEffect  effect;
            float         weight = 0.0f;   // 0..1, multiplies the effect's strengths
            float         target = 1.0f;   // the weight it is moving to: 1, or 0 once cleared
            float         rate = 0.0f;     // weight per second; 0 = not moving
        };
        struct FlashLayer {
            bool         used = false;
            ScreenEffect effect;
            float        age = 0.0f;       // seconds since Flash()
            float        seconds = 0.0f;   // its whole length
        };

        Layer*       Find(std::uint64_t key);

        Layer      m_layers[kMaxLayers];
        FlashLayer m_flashes[kMaxFlashes];
    };

}   // NAMESPACE CRUCIBLE
