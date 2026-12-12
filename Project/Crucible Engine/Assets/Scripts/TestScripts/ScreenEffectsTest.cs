using System;

namespace Crucible.Scripts
{
    // Tests the ScreenEffects API (the player's own screen effects).
    //   1. Attach to any entity in a scene that has a camera. Open both the Scene and the Game view.
    //   2. Press Play, click the Game view, then:
    //        1  hit: a red flash with colour fringing, gone in 0.35 s
    //        2  out of bounds on/off: pulsing red edges, colours half drained (in 0.4 s, out 0.6 s)
    //        3  low health on/off: steady dark red edges
    //        4  fade to black over 1 s / back over 1 s
    //        5  white flash, gone in 0.6 s
    //        0  ClearAll
    //   What to look for: 2 and 3 together pile up (stronger edges); the Scene view never shows
    //   any of it; the game's UI stays on top, unchanged; after Stop the Game view is clean even
    //   if effects were left on.
    public sealed class ScreenEffectsTest : EntityScript
    {
        public Color dangerColor = new Color(1f, 0.05f, 0.02f);
        public Color lowHealthColor = new Color(0.65f, 0.015f, 0.015f);   // the HUD's vignette tint

        bool outOfBounds;
        bool lowHealth;
        bool black;

        public override void OnUpdate(float deltaTime)
        {
            if (Input.IsPressed(KeyCode.Num1))
            {
                ScreenEffect hit = ScreenEffect.Tint(dangerColor, 0.35f);
                hit.ChromaticAberration = 1f;
                ScreenEffects.Flash(hit, 0.35f);
                Log.Info("[ScreenEffectsTest] hit flash; " + ScreenEffects.ActiveCount + " showing");
            }

            if (Input.IsPressed(KeyCode.Num2))
            {
                outOfBounds = !outOfBounds;
                if (!outOfBounds) ScreenEffects.Clear("out of bounds", 0.6f);
                Log.Info("[ScreenEffectsTest] out of bounds " + (outOfBounds ? "on" : "off"));
            }
            if (outOfBounds)
            {
                // Set every frame to animate it: the fade-in carries on, it does not restart.
                float pulse = 0.5f + 0.5f * (float)Math.Sin(Time.ElapsedTime * 6f);
                ScreenEffect warning = ScreenEffect.Glow(dangerColor, 0.55f + 0.3f * pulse, 0.6f);
                warning.Desaturate = 0.5f;
                ScreenEffects.Set("out of bounds", warning, 0.4f);
            }

            if (Input.IsPressed(KeyCode.Num3))
            {
                lowHealth = !lowHealth;
                if (lowHealth) ScreenEffects.Set("low health", ScreenEffect.Glow(lowHealthColor, 0.8f, 0.45f), 0.3f);
                else ScreenEffects.Clear("low health", 0.3f);
                Log.Info("[ScreenEffectsTest] low health " + (lowHealth ? "on" : "off"));
            }

            if (Input.IsPressed(KeyCode.Num4))
            {
                black = !black;
                if (black) ScreenEffects.Set("fade", ScreenEffect.Tint(Color.Black, 1f), 1f);
                else ScreenEffects.Clear("fade", 1f);
                Log.Info("[ScreenEffectsTest] fade to black " + (black ? "on" : "off"));
            }

            if (Input.IsPressed(KeyCode.Num5))
            {
                ScreenEffects.Flash(ScreenEffect.Tint(Color.White, 0.9f), 0.6f);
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
