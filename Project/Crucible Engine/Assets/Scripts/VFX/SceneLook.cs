using System;

namespace Crucible.Scripts
{
    // A LOOK for the scene, as a data asset: fog, exposure, ambient light and colour grading that
    // a script blends the scene to while the game runs (a boss phase, an alarm, a storm rolling in),
    // and blends back from.
    //
    //   MAKE ONE: Asset Browser > right-click > Create Data Asset > SceneLook. Double-click the file
    //   to edit it. Tick the groups this look CHANGES ("Change Fog" ...); the values of a group that
    //   is not ticked are not used, and that part of the scene stays as its Skybox has it.
    //
    //   USE ONE:
    //       public SceneLook redAlert;      // on any script: drag the .asset onto the field
    //       redAlert.BlendTo(2f);           // two seconds
    //       SceneLook.Restore(3f);          // back to the scene's own look
    //
    //   Every value means what the Skybox component's field of the same name means, so a look can be
    //   worked out on a Skybox in a test scene and its numbers copied here.
    //
    //   A change to the file shows the next time Play starts (data assets are loaded then). To tune
    //   WHILE playing, use SceneLookTest's own fields (key 4) and copy the numbers over.
    //
    //   MULTIPLAYER: the scene's look is the same for everyone, so every machine starts the blend:
    //   the Host sends an event and a script that runs everywhere calls BlendTo.
    public sealed class SceneLook : ScriptableObject
    {
        // Overall brightness (1 = as the scene is).
        public bool changeExposure = false;
        public float exposure = 1f;

        // The sky picture's brightness (the Skybox's Intensity).
        public bool changeSky = false;
        public float skyBrightness = 1f;

        // The ambient light. The two colours only count in a scene whose Skybox has
        // Ambient From Sky OFF; the intensity counts either way.
        public bool changeAmbient = false;
        public Color ambientSky = new Color(0.30f, 0.36f, 0.45f);
        public Color ambientGround = new Color(0.20f, 0.18f, 0.16f);
        public float ambientIntensity = 1f;

        // Fog. Density 0 = none; 0.01 to 0.05 is plenty.
        public bool changeFog = false;
        public float fogDensity = 0.02f;
        public Color fogColour = new Color(0.55f, 0.63f, 0.72f);
        public float fogStart = 0f;            // clear metres in front of the camera
        public float fogHeightFalloff = 0.08f; // how fast it thins above the base height (0 = same at every height)
        public float fogBaseHeight = 0f;
        public float fogMaxOpacity = 1f;       // the most the fog may hide (1 = everything)

        // Colour grading. 1, 1, 0 and white change nothing.
        public bool changeGrading = false;
        public float contrast = 1f;
        public float saturation = 1f;          // 0 = black and white
        public float temperature = 0f;         // negative = cooler, positive = warmer
        public Color colourFilter = new Color(1f, 1f, 1f);

        // Dark corners.
        public bool changeVignette = false;
        public float vignetteIntensity = 0.4f;
        public float vignetteSoftness = 0.5f;

        /// <summary>This look as the engine takes it.</summary>
        public SceneLookSettings ToSettings()
        {
            SceneLookSettings look = SceneLookSettings.Neutral;
            if (changeExposure) { look.Parts |= SceneLookParts.Exposure; }
            if (changeSky)      { look.Parts |= SceneLookParts.Sky; }
            if (changeAmbient)  { look.Parts |= SceneLookParts.Ambient; }
            if (changeFog)      { look.Parts |= SceneLookParts.Fog; }
            if (changeGrading)  { look.Parts |= SceneLookParts.Grading; }
            if (changeVignette) { look.Parts |= SceneLookParts.Vignette; }
            look.Exposure = exposure;
            look.SkyBrightness = skyBrightness;
            look.AmbientSky = ambientSky;
            look.AmbientGround = ambientGround;
            look.AmbientIntensity = ambientIntensity;
            look.FogDensity = fogDensity;
            look.FogColor = fogColour;
            look.FogStart = fogStart;
            look.FogHeightFalloff = fogHeightFalloff;
            look.FogBaseHeight = fogBaseHeight;
            look.FogMaxOpacity = fogMaxOpacity;
            look.Contrast = contrast;
            look.Saturation = saturation;
            look.Temperature = temperature;
            look.ColorFilter = colourFilter;
            look.VignetteIntensity = vignetteIntensity;
            look.VignetteSoftness = vignetteSoftness;
            return look;
        }

        /// <summary>Blends the scene to this look over `seconds` (0 = at once), from whatever is on screen now.</summary>
        public void BlendTo(float seconds = 1f)
        {
            SceneLooks.BlendTo(ToSettings(), seconds);
        }

        /// <summary>Blends back to the scene's own look (what its Skybox says) over `seconds`.</summary>
        public static void Restore(float seconds = 1f)
        {
            SceneLooks.Restore(seconds);
        }
    }
}
