using System;

namespace Crucible.Scripts
{
    // Tests changing the scene's look while playing (SceneLook data assets, SceneLooks), and is the
    // place to tune a look. See Docs/Effects.md, "Changing the scene's look while playing".
    //   1. Attach to any entity in a scene that has a Skybox and a camera.
    //   2. Drag SceneLook assets onto Look 1 to 3 (Data/Looks has three to start from).
    //   3. Press Play, click the Game view, then:
    //        1, 2, 3  blend to that look over Blend Seconds (from whatever is on screen)
    //        4        the LIVE look on / off: the fields below, applied every frame, so a number
    //                 changed in the Inspector while playing shows at once
    //        0        blend back to the scene's own look over Restore Seconds
    //   What to look for: only what a look ticks changes; 1 then 2 half way through carries on
    //   without a jump; the Skybox component's own numbers never change; after Stop the scene is
    //   as it was. The Scene view shows the look too (it is the scene's, not one player's).
    //   TUNING: get the live look right with key 4, then copy its numbers into a SceneLook asset
    //   (changes made during Play are undone at Stop).
    public sealed class SceneLookTest : EntityScript
    {
        public SceneLook look1;
        public SceneLook look2;
        public SceneLook look3;
        public float blendSeconds = 2f;
        public float restoreSeconds = 2f;

        // The live look (key 4): the same fields as a SceneLook asset.
        public bool changeExposure = false;
        public float exposure = 1f;
        public bool changeSky = false;
        public float skyBrightness = 1f;
        public bool changeAmbient = false;
        public Color ambientSky = new Color(0.30f, 0.36f, 0.45f);
        public Color ambientGround = new Color(0.20f, 0.18f, 0.16f);
        public float ambientIntensity = 1f;
        public bool changeFog = true;
        public float fogDensity = 0.03f;
        public Color fogColour = new Color(0.55f, 0.63f, 0.72f);
        public float fogStart = 0f;
        public float fogHeightFalloff = 0.08f;
        public float fogBaseHeight = 0f;
        public float fogMaxOpacity = 1f;
        public bool changeGrading = false;
        public float contrast = 1f;
        public float saturation = 1f;
        public float temperature = 0f;
        public Color colourFilter = new Color(1f, 1f, 1f);
        public bool changeVignette = false;
        public float vignetteIntensity = 0.4f;
        public float vignetteSoftness = 0.5f;

        bool live;

        public override void OnUpdate(float deltaTime)
        {
            if (Input.IsPressed(KeyCode.Num1)) { Blend(look1, "Look 1"); }
            if (Input.IsPressed(KeyCode.Num2)) { Blend(look2, "Look 2"); }
            if (Input.IsPressed(KeyCode.Num3)) { Blend(look3, "Look 3"); }
            if (Input.IsPressed(KeyCode.Num4))
            {
                live = !live;
                Log.Info(live ? "[SceneLookTest] live look ON: the script's own fields, every frame" : "[SceneLookTest] live look off");
                if (!live) { SceneLooks.Restore(restoreSeconds); }
            }
            if (Input.IsPressed(KeyCode.Num0))
            {
                live = false;
                SceneLooks.Restore(restoreSeconds);
                Log.Info("[SceneLookTest] back to the scene's own look");
            }
            if (live) { SceneLooks.BlendTo(LiveLook(), 0f); }
        }

        void Blend(SceneLook look, string label)
        {
            live = false;
            if (look == null)
            {
                Log.Info("[SceneLookTest] " + label + " is empty: drag a SceneLook asset onto it");
                return;
            }
            look.BlendTo(blendSeconds);
            Log.Info("[SceneLookTest] blending to " + label + " (" + look.AssetName + ")");
        }

        SceneLookSettings LiveLook()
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
    }
}
