/*************************************************************************
* \file:         MenuClickSound.cs
* \brief         Button sounds for in-game menus (pause, options,
*                are-you-sure): the main menu's click, plus a soft hover.
*
* \details
*    Put it on the PauseMenuParent prefab's root.
*
*    Click: every UIButton click reaches every script (OnButtonClicked), so
*    one copy sounds all of the scene's buttons, once each. Same feel as
*    Main Menu Scene V2: buttonClickSound = Audio/SFX/UI/button_click.mp3
*    at 0.6, a random pitch between 0.9 and 1.1 each click.
*
*    Hover: the engine has no hover event, so the buttons under this
*    entity and under the entities named in hoverRoots (comma-separated,
*    default the options menu's "OptionsCanvas") are polled, and
*    buttonHoverSound plays on the frame the mouse moves onto one (not
*    again for Pressed -> Hovered after a click), with its own small pitch
*    spread. Roots not found yet are looked for again once a second.
*
*    Both play 2D on the SFX bus (the SFX slider controls them) through a
*    temporary voice (Audio.PlayClipAtPoint), so no AudioSource is needed.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class MenuClickSound : EntityScript
    {
        public AudioClip buttonClickSound;        // Audio/SFX/UI/button_click.mp3 (as the main menu)
        public float buttonClickVolume = 0.6f;    // the main menu's value
        public float buttonClickPitchMin = 0.9f;  // each click picks a pitch between these
        public float buttonClickPitchMax = 1.1f;  // (1 = as recorded, 2 = an octave up)

        public AudioClip buttonHoverSound;        // UI Hover Soft.wav
        public float buttonHoverVolume = 0.5f;
        public float buttonHoverPitchMin = 0.95f;
        public float buttonHoverPitchMax = 1.05f;
        public string hoverRoots = "OptionsCanvas";   // besides this entity; comma-separated names

        readonly Random random = new Random();
        readonly List<UIButton> buttons = new List<UIButton>();
        readonly List<bool> wasOver = new List<bool>();
        readonly List<string> foundRoots = new List<string>();   // not HashSet: it is in System.Core, which the engine's runtime cannot load
        float rescanTimer;
        bool scannedSelf;

        public override void OnUpdate(float deltaTime)
        {
            // Scan on the first update so every entity exists by then; retry missing roots.
            if (!scannedSelf) { Collect(Entity); scannedSelf = true; ScanRoots(); }
            else if ((rescanTimer -= deltaTime) <= 0f) { rescanTimer = 1f; ScanRoots(); }

            for (int i = 0; i < buttons.Count; i++)
            {
                UIState state = buttons[i].State;
                bool over = state == UIState.Hovered || state == UIState.Pressed;
                if (over && !wasOver[i]) Play(buttonHoverSound, buttonHoverVolume, buttonHoverPitchMin, buttonHoverPitchMax);
                wasOver[i] = over;
            }
        }

        public override void OnButtonClicked(Entity button)
        {
            Play(buttonClickSound, buttonClickVolume, buttonClickPitchMin, buttonClickPitchMax);
        }

        public override void OnDestroy()
        {
            buttons.Clear();
            wasOver.Clear();
        }

        void ScanRoots()
        {
            if (string.IsNullOrEmpty(hoverRoots)) return;
            foreach (string raw in hoverRoots.Split(','))
            {
                string name = raw.Trim();
                if (name.Length == 0 || foundRoots.Contains(name)) continue;
                Entity root = Entity.Find(name);
                if (root == null || !root.IsAlive) continue;
                foundRoots.Add(name);
                Collect(root);
            }
        }

        void Collect(Entity entity)
        {
            UIButton button = entity.GetComponent<UIButton>();
            if (button != null && !buttons.Contains(button))
            {
                buttons.Add(button);
                UIState state = button.State;   // start "already over" so nothing plays on load
                wasOver.Add(state == UIState.Hovered || state == UIState.Pressed);
            }
            Transform transform = entity.Transform;
            for (int i = 0; i < transform.ChildCount; i++)
            {
                Entity child = transform.GetChild(i);
                if (child != null && child.IsAlive) Collect(child);
            }
        }

        void Play(AudioClip clip, float volume, float pitchMin, float pitchMax)
        {
            if (clip == null || volume <= 0f) return;
            Entity voice = Audio.PlayClipAtPoint(clip, Entity.Transform.WorldPosition, Math.Min(1f, volume), AudioBus.SFX);
            if (voice == null) return;
            float low = Math.Min(pitchMin, pitchMax);
            float high = Math.Max(pitchMin, pitchMax);
            voice.AudioSource.SpatialBlend = 0f;   // 2D: before the audio system starts it (later this frame)
            voice.AudioSource.Pitch = Math.Max(0.01f, low + (float)random.NextDouble() * (high - low));
        }
    }
}
