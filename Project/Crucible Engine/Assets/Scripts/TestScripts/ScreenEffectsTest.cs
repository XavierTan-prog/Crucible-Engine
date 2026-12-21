using System;

namespace Crucible.Scripts
{
    // Tests the ScreenEffects API (the player's own screen effects), and is the place to try
    // values out. See Docs/ScreenEffects.md for how gameplay scripts use it.
    //   1. Attach to any entity in a scene that has a camera. Open both the Scene and the Game view.
    //   2. Press Play, click the Game view, then:
    //        1  hit: a flash with colour fringing that fades by itself
    //        2  out of bounds on/off: pulsing edges, colours partly drained
    //        3  low health on/off: steady dark edges
    //        4  fade to black / back
    //        5  white flash
    //        0  ClearAll
    //   TUNING: every number below is in the Inspector and can be changed WHILE PLAYING - the
    //   layers that are on are set again every frame, so a change shows at once. Copy the values
    //   you settle on into your own script (changes made during Play are undone at Stop).
    //   What to look for: 2 and 3 together pile up (stronger edges); the Scene view never shows
    //   any of it; the game's UI stays on top, unchanged; after Stop the Game view is clean even
    //   if effects were left on.
    public sealed class ScreenEffectsTest : EntityScript
    {
        // 2: out of bounds. The glow swings between Glow and Glow + Pulse.
        public Color dangerColor = new Color(1f, 0.05f, 0.02f);
        public float dangerGlow = 0.35f;              // edge strength at the pulse's low point (0..1)
        public float dangerPulse = 0.15f;             // added at the pulse's high point
        public float dangerPulsesPerSecond = 1f;
        public float dangerSoftness = 0.5f;           // how far in from the edges it reaches (0.05..1)
        public float dangerDesaturate = 0.3f;         // colour drained from the picture (0..1)
        public float dangerFadeIn = 0.4f;             // seconds
        public float dangerFadeOut = 0.6f;

        // 3: low health.
        public Color lowHealthColor = new Color(0.65f, 0.015f, 0.015f);   // the HUD's vignette tint
        public float lowHealthGlow = 0.5f;
        public float lowHealthSoftness = 0.4f;
        public float lowHealthFade = 0.3f;

        // 1: hit.
        public Color hitColor = new Color(1f, 0.05f, 0.02f);
        public float hitWash = 0.2f;                  // how much of the picture the colour replaces at the start (0..1)
        public float hitFringing = 1f;                // colour fringes at the start (0..1)
        public float hitSeconds = 0.35f;

        // 4 and 5.
        public float fadeSeconds = 1f;
        public float whiteFlash = 0.8f;
        public float whiteFlashSeconds = 0.6f;

        bool outOfBounds;
        bool lowHealth;
        bool black;

        public override void OnUpdate(float deltaTime)
        {
            if (Input.IsPressed(KeyCode.Num1))
            {
                ScreenEffect hit = ScreenEffect.Tint(hitColor, hitWash);
                hit.ChromaticAberration = hitFringing;
                ScreenEffects.Flash(hit, hitSeconds);
                Log.Info("[ScreenEffectsTest] hit flash; " + ScreenEffects.ActiveCount + " showing");
            }

            if (Input.IsPressed(KeyCode.Num2))
            {
                outOfBounds = !outOfBounds;
                if (!outOfBounds) ScreenEffects.Clear("out of bounds", dangerFadeOut);
                Log.Info("[ScreenEffectsTest] out of bounds " + (outOfBounds ? "on" : "off"));
            }
            if (outOfBounds)
            {
                // Set every frame to animate it: the fade-in carries on, it does not restart.
                float pulse = 0.5f + 0.5f * (float)Math.Sin(Time.ElapsedTime * dangerPulsesPerSecond * 6.2831853f);
                ScreenEffect warning = ScreenEffect.Glow(dangerColor, dangerGlow + dangerPulse * pulse, dangerSoftness);
                warning.Desaturate = dangerDesaturate;
                ScreenEffects.Set("out of bounds", warning, dangerFadeIn);
            }

            if (Input.IsPressed(KeyCode.Num3))
            {
                lowHealth = !lowHealth;
                if (!lowHealth) ScreenEffects.Clear("low health", lowHealthFade);
                Log.Info("[ScreenEffectsTest] low health " + (lowHealth ? "on" : "off"));
            }
            if (lowHealth)
            {
                // A steady layer needs setting only once; it is set every frame here so that the
                // Inspector's values show while playing.
                ScreenEffects.Set("low health", ScreenEffect.Glow(lowHealthColor, lowHealthGlow, lowHealthSoftness), lowHealthFade);
            }

            if (Input.IsPressed(KeyCode.Num4))
            {
                black = !black;
                if (black) ScreenEffects.Set("fade", ScreenEffect.Tint(Color.Black, 1f), fadeSeconds);
                else ScreenEffects.Clear("fade", fadeSeconds);
                Log.Info("[ScreenEffectsTest] fade to black " + (black ? "on" : "off"));
            }

            if (Input.IsPressed(KeyCode.Num5))
            {
                ScreenEffects.Flash(ScreenEffect.Tint(Color.White, whiteFlash), whiteFlashSeconds);
                Log.Info("[ScreenEffectsTest] white flash");
            }

            if (Input.IsPressed(KeyCode.Num0))
            {
                outOfBounds = lowHealth = black = false;
                ScreenEffects.ClearAll();
                Log.Info("[ScreenEffectsTest] ClearAll; " + ScreenEffects.ActiveCount + " showing");
            }
        }

        public override void OnDestroy()
        {
            // A layer is cleared by the script that set it.
            ScreenEffects.Clear("out of bounds");
            ScreenEffects.Clear("low health");
            ScreenEffects.Clear("fade");
        }
    }
}
