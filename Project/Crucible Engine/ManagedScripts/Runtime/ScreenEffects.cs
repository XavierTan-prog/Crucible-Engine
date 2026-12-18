/*************************************************************************
* \file:         ScreenEffects.cs
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          12 December 2026
* \version       1.0
* \brief         The player's own screen effects: a coloured glow round the
*                edges of the picture, a colour washed over it, drained
*                colour, colour fringing. Part of Crucible.ScriptCore.dll.
*
* \details
*        // out of bounds: red edges that fade in, and out again on the way back
*        ScreenEffects.Set("out of bounds", ScreenEffect.Glow(Color.Red, 0.7f), 0.4f);
*        ScreenEffects.Clear("out of bounds", 0.6f);
*
*        // hit: a red flash that fades by itself
*        ScreenEffects.Flash(ScreenEffect.Tint(Color.Red, 0.35f), 0.25f);
*
*    WHO SEES IT. Only the player on this machine: screen effects are never
*    saved and never sent over the network. In multiplayer, call them where
*    the thing happens to this machine's player - `if (Entity.IsMine)` in a
*    script that runs Everywhere, or in an event the Host sent to one player
*    (Network.SendEvent(kind, data, target, toPeer)). A script that runs only
*    on the Host and calls ScreenEffects shows the effect to the Host's
*    player, whoever was hit.
*
*    What everyone should see the same - fog, colour grading, the scene's
*    vignette - is the scene's look: the Skybox component, saved in the
*    scene. What a player chose in the options menu is QualitySettings.
*
*    LAYERS AND FLASHES. A layer has a name and stays until it is cleared;
*    setting the same name again replaces it, so a script animates its layer
*    by setting it every frame. Different names pile up, so "low health" and
*    "out of bounds" can both show without knowing of each other. A flash
*    needs no name: it is at full strength at once and fades by itself.
*    Give each use its own name; a layer is best cleared by the script that
*    set it (in OnDestroy too).
*
*    They are drawn over the scene and under the game's UI, in the Game view
*    and the built game only (never in the editor's Scene view). The engine
*    removes them all when Play stops and whenever a scene loads.
*
*    C++ side: Engine/src/Graphics/ScreenEffects.h (what each part does, how
*    layers combine) and Engine/src/Scripting/Bindings/ScreenEffectsBindings.cpp.
*
**************************************************************************/
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Crucible
{
    /// <summary>
    /// One screen effect. Every part starts at "nothing", so set only the ones wanted, or start
    /// from <see cref="Glow"/> or <see cref="Tint"/>. Colours are as picked in a colour box
    /// (their alpha is not used: the strengths are EdgeGlow and Wash).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]   // read field for field by ScreenEffectsBindings.cpp
    public struct ScreenEffect
    {
        /// <summary>The colour the picture's edges are blended toward.</summary>
        public Color EdgeColor;
        /// <summary>How strong the edge glow is: 0 = none, 1 = the very edge is EdgeColor.</summary>
        public float EdgeGlow;
        /// <summary>How far in from the edges the glow reaches, 0.05..1 (1 = to the centre). 0 = the default, 0.5.</summary>
        public float EdgeSoftness;
        /// <summary>The colour the whole picture is blended toward.</summary>
        public Color WashColor;
        /// <summary>How much of the picture WashColor replaces: 0 = none, 1 = all (black at 1 is a fade-out).</summary>
        public float Wash;
        /// <summary>Colour drained from the picture: 0 = none, 1 = grey.</summary>
        public float Desaturate;
        /// <summary>Colour fringes toward the edges, 0..1. Not shown when the player turned colour fringing off.</summary>
        public float ChromaticAberration;

        /// <summary>A glow of this colour round the edges of the picture. softness 0 = the default reach.</summary>
        public static ScreenEffect Glow(Color color, float strength, float softness = 0f)
        {
            ScreenEffect effect = new ScreenEffect();
            effect.EdgeColor = color;
            effect.EdgeGlow = strength;
            effect.EdgeSoftness = softness;
            return effect;
        }

        /// <summary>The whole picture washed with this colour: Tint(Color.Black, 1f) is a black screen.</summary>
        public static ScreenEffect Tint(Color color, float amount)
        {
            ScreenEffect effect = new ScreenEffect();
            effect.WashColor = color;
            effect.Wash = amount;
            return effect;
        }
    }

    /// <summary>The screen effects of the player on this machine (see the top of this file).</summary>
    public static class ScreenEffects
    {
        /// <summary>
        /// Sets the layer called <paramref name="name"/>, or replaces it. It stays until Clear.
        /// With <paramref name="fadeInSeconds"/> above 0 a new layer fades in over that time; one
        /// already there carries on from where it is, so calling this every frame is fine.
        /// </summary>
        /// <returns>false when the layer is new and all 16 layers are in use.</returns>
        public static bool Set(string name, ScreenEffect effect, float fadeInSeconds = 0f)
        {
            return SetInternal(Key(name), ref effect, fadeInSeconds) != 0;
        }

        /// <summary>Removes a layer: at once, or fading out over <paramref name="fadeOutSeconds"/>.</summary>
        /// <returns>false if there was no such layer.</returns>
        public static bool Clear(string name, float fadeOutSeconds = 0f)
        {
            return ClearInternal(Key(name), fadeOutSeconds) != 0;
        }

        /// <summary>
        /// A one-off: <paramref name="effect"/> at full strength now, fading to nothing over
        /// <paramref name="seconds"/> (fast at first, then a tail). Nothing to clear.
        /// </summary>
        public static void Flash(ScreenEffect effect, float seconds)
        {
            FlashInternal(ref effect, seconds);
        }

        /// <summary>Removes every layer and flash at once.</summary>
        public static void ClearAll()
        {
            ClearAllInternal();
        }

        /// <summary>Layers and flashes showing now (for checking that nothing was left on).</summary>
        public static int ActiveCount
        {
            get { int count; return GetActiveCountInternal(out count) != 0 ? count : 0; }
        }

        // A layer's key from its name: the same hash as ScreenEffectStack::Key in the engine
        // (FNV-1a over each character's two bytes), worked out here so no string crosses to C++.
        private static ulong Key(string name)
        {
            unchecked
            {
                ulong hash = 14695981039346656037UL;
                if (name != null)
                {
                    for (int i = 0; i < name.Length; i++)
                    {
                        char c = name[i];
                        hash ^= (ulong)(c & 0xFF);
                        hash *= 1099511628211UL;
                        hash ^= (ulong)(c >> 8);
                        hash *= 1099511628211UL;
                    }
                }
                return hash;
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int SetInternal(ulong key, ref ScreenEffect effect, float fadeInSeconds);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int ClearInternal(ulong key, float fadeOutSeconds);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int FlashInternal(ref ScreenEffect effect, float seconds);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int ClearAllInternal();
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int GetActiveCountInternal(out int count);
    }
}
