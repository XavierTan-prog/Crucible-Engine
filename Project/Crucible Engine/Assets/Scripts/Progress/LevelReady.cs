/*************************************************************************
* \file:         LevelReady.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.2
* \brief         The short animation of a level up: words on top of the EXP
*                bar and a gold burst around the mech. On the root of
*                Prefabs/UI/Level HUD, next to LevelHud.cs, which plays it.
*
* \details
*    In seconds after the level:
*
*        0.00   the mech flashes gold, the burst starts (the Burst prefab)
*        0.05   LEVEL UP! lands over the bar, bounces a little
*        1.20   it begins to fade (Fade At)
*        3.00   it is gone (Fade Seconds later)
*
*    The words stay where the prefab puts "Ready Words", and out of the
*    middle of the screen, where the fight is.
*
*    Nothing pauses and no control is taken. The burst follows the mech.
*    Levels that come close together start it again instead of queueing up,
*    and the words count them.
*
* \history
*    -v1.0 First version.
*    -v1.1 LEVEL UP! instead of LEVEL READY!: the level comes by itself now.
*    -v1.2 The words stand on the EXP bar and fade there, instead of flying
*          to it from the middle of the screen.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed class LevelReady : EntityScript
    {
        [Min(0.5f)] [Tooltip("When the words begin to fade, seconds after the level")] public float fadeAt = 1.2f;
        [Min(0.1f)] [Tooltip("How long they take to fade away, in seconds")] public float fadeSeconds = 1.8f;
        [Tooltip("The effect around the mech (Prefabs/VFX/Level Ready). Empty = none")] public Prefab burst;
        [Min(0.1f)] [Tooltip("1 = made for the player's mech, rings 3.8 m wide each way")] public float burstSize = 1f;
        [Min(0f)] [Tooltip("How strongly the mech lights up gold for a moment. 0 = not at all")] public float mechFlash = 0.9f;

        const string Words = "LEVEL UP!";     // several levels at once add x2, x3
        const float LandFrom = 1.3f;           // how large the words come in, against their size in the prefab

        Entity burstEntity;
        UIText words;
        float wordsFont;
        Color wordsColour;

        bool playing;
        float time;
        int counted;             // levels the words stand for

        public override void OnCreate()
        {
            Entity child = Entity.FindChild("Ready Words");
            words = child != null ? child.GetComponent<UIText>() : null;
            if (words == null) { Log.Warning("LevelReady: no 'Ready Words' in the level display, so no words are shown."); return; }
            wordsFont = words.FontSize;
            wordsColour = words.Color;
            child.SetActive(false);
        }

        /// <summary>Plays it from the start for this many new levels. If the words before it are not fading yet, their levels are counted in.</summary>
        public void Play(int levels)
        {
            counted = playing && time < fadeAt ? counted + levels : levels;
            playing = true;
            time = 0f;
            if (words != null) words.Text = counted > 1 ? Words + " x" + counted : Words;
            Draw();
            if (words != null) words.Entity.SetActive(true);

            MechPlayer mech = MechPlayer.Active;
            StopBurst();   // the one before: only the newest is moved along with the mech
            if (mech != null && burst != null) burstEntity = Effect.Play(burst, mech.Feet, Quaternion.Identity, burstSize);
        }

        /// <summary>Everything off at once: a menu, or the mech is gone.</summary>
        public void Stop()
        {
            if (!playing) return;
            playing = false;
            if (words != null) words.Entity.SetActive(false);
            if (MechPlayer.Active != null) MechPlayer.Active.ReadyFlash = 0f;
        }

        public override void OnUpdate(float deltaTime)
        {
            // The burst goes where the mech goes, and ends with it. Otherwise it ends by itself.
            MechPlayer mech = MechPlayer.Active;
            if (mech == null || mech.IsDead) StopBurst();
            else if (burstEntity != null)
            {
                if (Effect.IsPlaying(burstEntity)) burstEntity.Transform.WorldPosition = mech.Feet;
                else burstEntity = null;   // over: the same copy may be played again by someone else
            }
            if (!playing) return;
            time += deltaTime;
            if (time >= fadeAt + fadeSeconds) { Stop(); return; }
            Draw();
            if (mech != null) mech.ReadyFlash = mechFlash * (time < 0.05f ? time / 0.05f : 1f - Part(0.05f, 0.42f));
        }

        // Not part of Stop: after a pause the burst may finish.
        void StopBurst()
        {
            if (burstEntity != null && Effect.IsPlaying(burstEntity)) Effect.Stop(burstEntity);
            burstEntity = null;
        }

        void Draw()
        {
            if (words == null) return;
            float landing = Part(0.05f, 0.20f), bounce = Part(0.20f, 0.42f);
            float size = LandFrom + (1f - LandFrom) * landing * landing * landing + 0.07f * (float)Math.Sin(bounce * Math.PI);
            words.FontSize = Math.Max(1f, wordsFont * size);
            // The alpha takes the outline, the glow and the shadow along.
            float seen = Part(0.05f, 0.12f) * (1f - Part(fadeAt, fadeAt + fadeSeconds));
            Color colour = Color.Lerp(Color.White, wordsColour, Part(0.05f, 0.5f));
            words.Color = new Color(colour.R, colour.G, colour.B, wordsColour.A * seen);
        }

        // How far the animation is between two moments, 0 to 1.
        float Part(float from, float to) { return MechMath.Clamp01((time - from) / (to - from)); }
    }
}
