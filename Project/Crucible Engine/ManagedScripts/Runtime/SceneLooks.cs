/*************************************************************************
* \file:         SceneLooks.cs
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          18 December 2026
* \version       1.0
* \brief         Changing the scene's look while the game runs: fog, exposure,
*                the ambient light and the colour grading blended over some
*                seconds to new values, and back. Part of Crucible.ScriptCore.dll.
*
* \details
*        // the usual way: a look is a data asset (Assets/Scripts/VFX/SceneLook.cs)
*        public SceneLook redAlert;                 // drag a SceneLook .asset onto it
*        redAlert.BlendTo(2f);                      // two seconds
*        SceneLook.Restore(3f);                     // back to what the scene's Skybox says
*
*        // or straight from code
*        var fog = new SceneLookSettings { Parts = SceneLookParts.Fog, FogDensity = 0.05f,
*                                          FogColor = new Color(0.4f, 0.45f, 0.5f), FogMaxOpacity = 1f };
*        SceneLooks.BlendTo(fog, 1.5f);
*
*    WHAT A LOOK IS. Values for some PARTS of the scene's look. Only the
*    parts named in Parts change; the rest stay as the scene's Skybox has
*    them. Every value means what the Skybox field of the same name means.
*    The Skybox component itself is never changed, so nothing has to be
*    put back: Restore, Stop, or a scene change ends it.
*
*    WHO SEES IT. This machine. The scene's look should be the same for
*    every player, so in multiplayer every machine starts the same blend:
*    the Host sends an event (Network.SendEvent) and a script that runs
*    everywhere calls BlendTo when it arrives. A script that runs only on
*    the Host changes the Host's picture alone.
*
*    A new BlendTo starts from what is on screen at that moment, so blends
*    can interrupt each other without a jump.
*
**************************************************************************/
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Crucible
{
    /// <summary>The parts of the scene's look a SceneLookSettings changes. Combine with |.</summary>
    [Flags]
    public enum SceneLookParts
    {
        None = 0,
        /// <summary>Exposure.</summary>
        Exposure = 1,
        /// <summary>SkyBrightness.</summary>
        Sky = 2,
        /// <summary>AmbientSky, AmbientGround, AmbientIntensity.</summary>
        Ambient = 4,
        /// <summary>FogDensity, FogColor, FogHeightFalloff, FogBaseHeight, FogStart, FogMaxOpacity.</summary>
        Fog = 8,
        /// <summary>Contrast, Saturation, Temperature, ColorFilter.</summary>
        Grading = 16,
        /// <summary>VignetteIntensity, VignetteSoftness.</summary>
        Vignette = 32,
        All = Exposure | Sky | Ambient | Fog | Grading | Vignette
    }

    /// <summary>
    /// Values for the scene's look. Only the groups named in Parts are used. `Neutral` has every
    /// value at the Skybox component's own default; start from it and change what you need.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]   // read field for field by SceneLookBindings.cpp
    public struct SceneLookSettings
    {
        public SceneLookParts Parts;
        /// <summary>Overall brightness (1 = as shot).</summary>
        public float Exposure;
        /// <summary>The sky picture's brightness (the Skybox's Intensity).</summary>
        public float SkyBrightness;
        /// <summary>Flat ambient light from above. Used by the scene only when its Skybox has Ambient From Sky off.</summary>
        public Color AmbientSky;
        /// <summary>Flat ambient light from below (the same condition).</summary>
        public Color AmbientGround;
        /// <summary>Strength of the ambient light, whichever kind the scene uses.</summary>
        public float AmbientIntensity;
        /// <summary>0 = no fog; 0.01 to 0.05 is plenty.</summary>
        public float FogDensity;
        public Color FogColor;
        /// <summary>How quickly the fog thins above FogBaseHeight (0 = equally thick at every height).</summary>
        public float FogHeightFalloff;
        public float FogBaseHeight;
        /// <summary>Clear distance in front of the camera, in metres.</summary>
        public float FogStart;
        /// <summary>The most the fog may hide (1 = everything).</summary>
        public float FogMaxOpacity;
        /// <summary>1 = unchanged.</summary>
        public float Contrast;
        /// <summary>1 = unchanged, 0 = black and white.</summary>
        public float Saturation;
        /// <summary>0 = unchanged; negative = cooler (bluer), positive = warmer.</summary>
        public float Temperature;
        /// <summary>A tint over everything (white = none).</summary>
        public Color ColorFilter;
        /// <summary>Dark corners (0 = none).</summary>
        public float VignetteIntensity;
        /// <summary>How far in the dark corners reach.</summary>
        public float VignetteSoftness;

        /// <summary>Every value at the Skybox's default, and no part named.</summary>
        public static SceneLookSettings Neutral
        {
            get
            {
                SceneLookSettings look;
                look.Parts = SceneLookParts.None;
                look.Exposure = 1f;
                look.SkyBrightness = 1f;
                look.AmbientSky = new Color(0.30f, 0.36f, 0.45f);
                look.AmbientGround = new Color(0.20f, 0.18f, 0.16f);
                look.AmbientIntensity = 1f;
                look.FogDensity = 0f;
                look.FogColor = new Color(0.55f, 0.63f, 0.72f);
                look.FogHeightFalloff = 0.08f;
                look.FogBaseHeight = 0f;
                look.FogStart = 0f;
                look.FogMaxOpacity = 1f;
                look.Contrast = 1f;
                look.Saturation = 1f;
                look.Temperature = 0f;
                look.ColorFilter = new Color(1f, 1f, 1f);
                look.VignetteIntensity = 0f;
                look.VignetteSoftness = 0.5f;
                return look;
            }
        }
    }

    /// <summary>The scene's look, blended while the game runs. See the file header.</summary>
    public static class SceneLooks
    {
        /// <summary>
        /// Blends from what is on screen now to `look`, over `seconds` (0 = at once). Parts the
        /// look does not name end as the scene's Skybox has them.
        /// </summary>
        public static void BlendTo(SceneLookSettings look, float seconds = 1f)
        {
            BlendToInternal(ref look, seconds);
        }

        /// <summary>Blends back to the scene's own look, over `seconds` (0 = at once).</summary>
        public static void Restore(float seconds = 1f)
        {
            RestoreInternal(seconds);
        }

        /// <summary>true while a look is laid over the scene's own (blending, or held).</summary>
        public static bool IsActive
        {
            get { int active, blending; float progress; return GetStateInternal(out active, out blending, out progress) != 0 && active != 0; }
        }

        /// <summary>true while a blend is still running.</summary>
        public static bool IsBlending
        {
            get { int active, blending; float progress; return GetStateInternal(out active, out blending, out progress) != 0 && blending != 0; }
        }

        /// <summary>How far the running blend has got: 0 at its start, 1 once it has ended (and with none running).</summary>
        public static float Progress
        {
            get { int active, blending; float progress; return GetStateInternal(out active, out blending, out progress) != 0 ? progress : 1f; }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int BlendToInternal(ref SceneLookSettings look, float seconds);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int RestoreInternal(float seconds);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int GetStateInternal(out int active, out int blending, out float progress);
    }
}
