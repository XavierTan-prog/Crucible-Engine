/*************************************************************************
* \file:         MainMenuIntro.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          25 November 2026
* \version       1.1   on-screen skip hint; controller A / Start also skip;
*                      the logo slams in again on the way back to the title;
*                      no intro after a completed mission
* \brief         The main menu's boot intro: the golem powers on and looks
*                up at the camera, the LITHO / MACHIA logo slams in, then
*                the Start / Options / Quit buttons fade in.
*
* \details
*    Goes on the scene's "manager" entity. In order:
*      1. Waking    the torso straightens (torsoSeconds); the head starts
*                   headDelay later and lifts (headSeconds), so the body
*                   wakes first and then looks up. As the head starts to
*                   lift, the head light (MainMenuHeadLight's Sprite and
*                   Sparks) fades its alphaStart from 0 up to the
*                   Inspector value (headLightFadeSeconds).
*      2. Beat      a short pause once the golem is looking at the camera.
*      3. Slam      the logo is switched on and its Animator gets PlayStart
*                   (Logo_StartIdle -> Logo_Start -> Logo_Idle, see
*                   MainMenuLogo.animcontroller). The engine can't tell a
*                   script when a clip ends, so this waits logoSeconds (the
*                   clip's length).
*      4. Buttons   the three buttons fade in together, then become
*                   clickable.
*    Click, Space, Enter, Esc, or A / Start on a controller (MenuSkip) skips
*    to the end behind a quick fade (skipFade: to black, the end put in place,
*    and back); skipHint is the line on screen that says so. It is only shown
*    here: the same press skips the menu's later animations too.
*    IsFinished then tells the next script (Start, the camera pans) that the
*    menu is ready.
*
*    After a completed mission the menu opens on the quest board, so there is
*    no intro (StartsOnBoard): the golem is up and lit from the first frame,
*    the logo and the title buttons wait for the first visit to the title.
*
*    ReturnLogo / LandLogo: MainMenuFlow's, for going back to the title. They
*    are here because the slam, its sound and its length are.
*
*    Unity: a Timeline, or a coroutine with yield-waits; here it is a small
*    state machine stepped by OnUpdate, using MenuTween for the motion.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class MainMenuIntro : EntityScript
    {
        // ---- The golem (set in the Inspector) ----
        public Entity torso;                 // the "Torso" entity: the head is its child, so it turns too
        public Entity head;                  // the "Head" entity
        public float torsoHunched = 20f;     // degrees forward around X when powered off (Jinhao's numbers)
        public float torsoUpright = 0f;
        public float headHunched = 30f;      // relative to the torso
        public float headUpright = 16f;      // still tipped a little: the camera sits below its eyes
        public float torsoSeconds = 3f;
        public float headDelay = 0.6f;       // head starts this long after the torso
        public float headSeconds = 2.5f;

        // ---- The logo ----
        public Entity logo;                  // the "logo" entity with the MeshRenderer and AnimatedModel
        public float beatSeconds = 0.3f;     // pause between the golem settling and the slam
        public float logoSeconds = 1.83f;    // Logo_Start's length: LITHO lands ~0.75 s, MACHIA ~1.5 s
        // Back at the title, a skip plays the slam this much faster at most, however short the skip is.
        // LITHO is seen falling for 5 to 6 frames at 60 fps; at 1.5 that is 3 to 4, at 2 only 2 to 3,
        // and at 7 (the whole slam in 0.25 s) both halves just popped into place.
        public float slamRushSpeed = 1.5f;

        // ---- The buttons ----
        public Entity startButton;           // each has a UIImage and a child "Text" with a UIText
        public Entity optionsButton;
        public Entity quitButton;
        public float buttonFadeSeconds = 0.6f;

        // ---- The skip hint ----
        // "Skip Hint" on the menu's canvas: its words, place and colour are edited in the scene.
        // On screen from the first frame; fades out while the buttons fade in.
        public Entity skipHint;              // has a UIText (empty = no hint, skipping still works)
        // "Skip Fade": a black UIImage over the whole screen, clear in the scene. A skip fades it in,
        // jumps to the intro's end behind it, and fades it out.
        public Entity skipFade;              // (empty = a hard cut)
        public float skipFadeSeconds = 0.3f; // there and back

        // ---- The head light (the glow on the golem's head) ----
        public Entity headLight;                 // the "MainMenuHeadLight" entity (found by name if left empty)
        public float headLightFadeSeconds = 2.5f;  // 0% -> 100% of each emitter's Inspector alphaStart

        // ---- Sounds (played at the camera on the SFX bus; empty = silent) ----
        public AudioClip headLightSound;     // the head light powering on (plays as the scene starts)
        public float headLightVolume = 1f;
        public AudioClip headLightStartLoop; // starts with headLightSound and keeps looping (2D) until the scene ends
        public float headLightStartLoopVolume = 1f;
        public AudioClip logoStartSound;     // the logo's Logo_Start slam
        public float logoStartVolume = 1f;
        public float logoStartSoundDelay = 0f;   // seconds after Logo_Start begins before logoStartSound plays

        /// <summary>True once the buttons are in and clickable (also after a skip, one frame later).</summary>
        public bool IsFinished { get; private set; }

        /// <summary>True when this menu follows a completed mission: no intro, MainMenuFlow opens the quest board.</summary>
        public bool StartsOnBoard { get; private set; }

        private enum Phase { Waking, Beat, Slam, Buttons, Finished }
        private Phase phase = Phase.Waking;
        private float phaseTime;             // seconds since the current phase began

        private MenuTween torsoTween;
        private MenuTween headTween;         // null until headDelay has passed
        private MenuTween wait;              // the Beat and the Slam
        private readonly List<MenuTween> fades = new List<MenuTween>();
        private bool slamStarted;            // PlayStart sent (decides what Skip must do)
        private MenuTween covering;          // a skip: the screen going black, or null
        private MenuTween uncovering;        // ...and coming back, on the finished intro

        // One button's parts, with the opacities the scene gave them (faded back up to these).
        private struct ButtonParts
        {
            public UIButton button;
            public UIImage image;
            public UIText text;
            public float imageAlpha;
            public float textAlpha;
        }
        private readonly List<ButtonParts> buttons = new List<ButtonParts>();

        // One head light emitter (Sprite, Sparks), with the alphaStart the Inspector gave it.
        private struct GlowParts
        {
            public ParticleEmitter emitter;
            public float alphaStart;
        }
        private readonly List<GlowParts> headLightGlows = new List<GlowParts>();
        private MenuTween headLightFade;     // null until the head starts to lift

        // Seconds left before logoStartSound plays (see PlayLogoStartSound); < 0 = none waiting.
        private float logoStartSoundTimer = -1f;

        // Seconds left before the logo slams in again (see ReturnLogo); < 0 = none waiting.
        private float logoReturnTimer = -1f;
        private bool returning;              // from that slam's start until LandLogo (see RushLogo)

        // headLightStartLoop's temporary sound entity (see PlayHeadLightStartLoop), or null.
        private Entity headLightLoopVoice;

        public override void OnCreate()
        {
            if (torso == null) Log.Warning("MainMenuIntro: torso is not set.");
            if (head == null)  Log.Warning("MainMenuIntro: head is not set.");
            if (logo == null)  Log.Warning("MainMenuIntro: logo is not set.");

            // Powered off: hunched over the table. Set here, not in the scene, so the scene can be
            // saved in any pose and the intro still starts from the same place.
            if (torso != null) torso.Transform.Rotation = Quaternion.Euler(torsoHunched, 0f, 0f);
            if (head != null)  head.Transform.Rotation  = Quaternion.Euler(headHunched, 0f, 0f);

            // The logo stays hidden until its slam. Its controller starts in Logo_StartIdle (letters
            // off-screen), but the scene can't be trusted to have the renderer on or off.
            if (logo != null) logo.SetEnabled<MeshRenderer>(false);

            AddButton(startButton);
            AddButton(optionsButton);
            AddButton(quitButton);

            // The head light starts dark and powers up with the head (see StartHeadLightFade).
            if (headLight == null) headLight = Entity.Find("MainMenuHeadLight");
            if (headLight == null) Log.Warning("MainMenuIntro: headLight is not set (no \"MainMenuHeadLight\" found).");
            AddHeadLightGlow("Sprite");
            AddHeadLightGlow("Sparks");

            StartsOnBoard = QuestBoard.TakeOpenOnBoard();
            if (StartsOnBoard) { StartSettled(); return; }

            // The head light's sound (and its loop) start with the scene, before the light fades in.
            PlayHeadLightSound();

            if (torso != null) torsoTween = MenuTween.RotateLocal(torso.Transform, Quaternion.Euler(torsoUpright, 0f, 0f), torsoSeconds);
            Enter(Phase.Waking);
        }

        public override void OnUpdate(float deltaTime)
        {
            // First: a delayed logo sound keeps counting down even once the intro has finished, and
            // the logo only ever returns after it has.
            UpdateLogoStartSoundDelay(deltaTime);
            UpdateLogoReturn(deltaTime);

            if (uncovering != null)
            {
                uncovering.Update(deltaTime);
                if (uncovering.Done) uncovering = null;
            }
            if (covering != null)
            {
                covering.Update(deltaTime);
                if (covering.Done)
                {
                    // Black: nobody sees the jump. Then back up on the finished menu.
                    covering = null;
                    if (phase != Phase.Finished) Skip();
                    uncovering = FadeCover(0f);
                    return;
                }
                // Not black yet: the intro plays on under it (and may even end by itself).
            }

            if (phase == Phase.Finished)
            {
                // The buttons go live one frame AFTER the intro ends; after a skip, once its fade is
                // over and a moment more (MenuSkip.Used). A button only counts a press that lands
                // while it is clickable, so neither half of a double click to skip can press Start.
                if (!IsFinished && covering == null && uncovering == null && !MenuSkip.Used) EnableButtons();
                return;
            }

            if (MenuSkip.Pressed && !MenuSkip.Used && covering == null) StartSkip();
            if (phase == Phase.Finished) return;   // no skipFade: it cut straight to the end

            phaseTime += deltaTime;

            // The head light fade runs on its own clock, so it may outlast the Waking phase.
            if (headLightFade != null) headLightFade.Update(deltaTime);

            switch (phase)
            {
                case Phase.Waking:
                    if (torsoTween != null) torsoTween.Update(deltaTime);
                    if (headTween == null && head != null && phaseTime >= headDelay)
                        headTween = MenuTween.RotateLocal(head.Transform, Quaternion.Euler(headUpright, 0f, 0f), headSeconds);
                    // The head light powers up as the head starts to lift (or at once with no head).
                    if (headLightFade == null && (head == null || phaseTime >= headDelay))
                        StartHeadLightFade();
                    if (headTween != null) headTween.Update(deltaTime);
                    // Done when both have arrived (a missing torso or head counts as arrived).
                    bool torsoDone = torsoTween == null || torsoTween.Done;
                    bool headDone = head == null || (headTween != null && headTween.Done);
                    if (torsoDone && headDone)
                    {
                        wait = MenuTween.Wait(beatSeconds);
                        Enter(Phase.Beat);
                    }
                    break;

                case Phase.Beat:
                    wait.Update(deltaTime);
                    if (wait.Done)
                    {
                        StartSlam();
                        wait = MenuTween.Wait(logoSeconds);
                        Enter(Phase.Slam);
                    }
                    break;

                case Phase.Slam:
                    wait.Update(deltaTime);
                    if (wait.Done)
                    {
                        StartFades();
                        Enter(Phase.Buttons);
                    }
                    break;

                case Phase.Buttons:
                    bool allDone = true;
                    foreach (MenuTween fade in fades)
                    {
                        fade.Update(deltaTime);
                        if (!fade.Done) allDone = false;
                    }
                    if (allDone) Finish();
                    break;
            }
        }

        /*********************************************************************
         \brief  A skip press. Starts the fade to black (OnUpdate takes it from
                 there), or, with only the buttons still fading in, hurries
                 those: everything else is in place, so there is nothing to
                 hide. Without a skipFade it is a hard cut.
         *********************************************************************/
        private void StartSkip()
        {
            MenuSkip.UseFor(skipFadeSeconds);
            if (phase == Phase.Buttons)
            {
                foreach (MenuTween fade in fades) fade.Rush(skipFadeSeconds);
                return;
            }
            covering = FadeCover(1f);
            if (covering == null) Skip();
        }

        // Half of skipFadeSeconds for skipFade's image to reach `alpha`; null without one.
        private MenuTween FadeCover(float alpha)
        {
            UIImage image = skipFade != null ? skipFade.GetComponent<UIImage>() : null;
            return image != null ? MenuTween.Fade(image, alpha, skipFadeSeconds * 0.5f, Ease.Linear) : null;
        }

        /*********************************************************************
         \brief  Jumps to the end of the intro from whatever phase it is in:
                 golem upright, logo stacked, buttons shown and clickable.
         *********************************************************************/
        private void Skip()
        {
            if (torsoTween != null) torsoTween.Finish();
            // The head may not have started yet (still in headDelay): put it there directly.
            if (head != null) head.Transform.Rotation = Quaternion.Euler(headUpright, 0f, 0f);

            // Head light straight to full (it may not have started fading yet).
            if (headLightFade == null) StartHeadLightFade();
            headLightFade.Finish();

            if (logo != null)
            {
                logo.SetEnabled<MeshRenderer>(true);
                // Skip leads from Logo_StartIdle and from Logo_Start straight to Logo_Idle. If the
                // slam had already ended (logo in Logo_Idle) nothing is sent: a Skip with nowhere
                // to go would stay set in the Animator (see MainMenuLogo.animcontroller).
                if (!slamStarted || phase == Phase.Slam) logo.Animator.SetTrigger("Skip");
            }

            if (phase != Phase.Buttons) StartFades();
            foreach (MenuTween fade in fades) fade.Finish();
            Finish();
        }   // MainMenuIntro::Skip()

        /*********************************************************************
         \brief  The menu as the intro would leave it, but with the title still
                 put away (MainMenuFlow opens the quest board): golem upright,
                 head light on, its loop playing, no skip hint. The logo stays
                 hidden and the buttons clear and unclickable, as OnCreate set
                 them; MainMenuFlow brings both in on the way to the title.
         *********************************************************************/
        private void StartSettled()
        {
            if (torso != null) torso.Transform.Rotation = Quaternion.Euler(torsoUpright, 0f, 0f);
            if (head != null)  head.Transform.Rotation  = Quaternion.Euler(headUpright, 0f, 0f);
            StartHeadLightFade();
            headLightFade.Finish();
            PlayHeadLightStartLoop();   // not headLightSound: that is the light powering on
            UIText hint = skipHint != null ? skipHint.GetComponent<UIText>() : null;
            if (hint != null) SetAlpha(hint, 0f);
            Enter(Phase.Finished);
            IsFinished = true;   // at once: no intro ran, so there is no skip click to keep off the buttons
        }   // MainMenuIntro::StartSettled()

        // ------------------------------------------------------------------ MainMenuFlow's calls

        /*********************************************************************
         \brief  Going back to the title: `delay` seconds from now the logo
                 slams in exactly as in the intro, sound included. The caller
                 waits delay + logoSeconds, then calls LandLogo.
         *********************************************************************/
        public void ReturnLogo(float delay)
        {
            logoReturnTimer = Math.Max(delay, 0f);   // UpdateLogoReturn starts it
        }

        /*********************************************************************
         \brief  A skip press while the logo explodes or returns: what is left
                 of it, `left` seconds, plays in `seconds`. The slam goes
                 slamRushSpeed times faster at most, so it takes longer; one
                 still waiting for its delay starts now. Its sound, if it is
                 still to come, comes sooner to match. Returns the seconds the
                 logo needs from now, for the caller's wait.
         *********************************************************************/
        public float RushLogo(float left, float seconds)
        {
            if (logo == null || seconds <= 0f) return seconds;
            if (logoReturnTimer >= 0f)
            {
                if (SendReturn()) PlayLogoStartSound();
                left = logoSeconds;
            }
            float rate = left / seconds;
            if (returning) rate = Math.Min(rate, slamRushSpeed);
            rate = Math.Max(rate, 1f);    // nearly over: it just plays out
            logo.Animator.Speed = rate;   // back to 1 in LandLogo or HideLogo
            if (logoStartSoundTimer >= 0f) logoStartSoundTimer /= rate;
            return left / rate;
        }

        /// <summary>The logo has exploded: hidden until ReturnLogo, its speed back to normal.</summary>
        public void HideLogo()
        {
            if (logo == null) return;
            logo.SetEnabled<MeshRenderer>(false);
            logo.Animator.Speed = 1f;
        }

        /*********************************************************************
         \brief  The end of ReturnLogo, played out or rushed: the logo is
                 stacked, its speed back to normal.
         *********************************************************************/
        public void LandLogo()
        {
            if (logo == null) return;
            if (logoReturnTimer >= 0f) SendReturn();   // rushed in no time at all: it never began
            returning = false;
            logo.Animator.Speed = 1f;
            // Logo_Start -> Logo_Idle now. Played out, this only beats the clip's own end by a frame,
            // in the same pose. Sent too late it would stay set; SendReturn clears it next time.
            logo.Animator.SetTrigger("Skip");
        }

        // Counts down ReturnLogo's delay, then starts the slam.
        private void UpdateLogoReturn(float deltaTime)
        {
            if (logoReturnTimer < 0f) return;
            logoReturnTimer -= deltaTime;
            if (logoReturnTimer > 0f) return;
            if (SendReturn()) PlayLogoStartSound();
        }

        // Shows the logo and sends it to Logo_Start (from any state: after a mission it never played).
        private bool SendReturn()
        {
            logoReturnTimer = -1f;
            returning = true;
            if (logo == null) return false;
            logo.SetEnabled<MeshRenderer>(true);
            logo.Animator.ResetTrigger("Skip");   // one left over would end the slam as it begins
            if (logo.Animator.SetTrigger("Return")) return true;
            Log.Warning("MainMenuIntro: the logo's Animator has no Return trigger (MainMenuLogo.animcontroller).");
            return false;
        }

        // ------------------------------------------------------------------ helpers

        // Remembers one button's parts and hides it: invisible and not clickable until the fade.
        private void AddButton(Entity entity)
        {
            if (entity == null) { Log.Warning("MainMenuIntro: a button is not set."); return; }
            ButtonParts parts = new ButtonParts();
            parts.button = entity.GetComponent<UIButton>();
            parts.image = entity.GetComponent<UIImage>();
            Entity label = entity.FindChild("Text");
            parts.text = label != null ? label.GetComponent<UIText>() : null;
            if (parts.button != null) parts.button.Interactable = false;   // a skip click can't press it
            if (parts.image != null) { parts.imageAlpha = parts.image.Color.A; SetAlpha(parts.image, 0f); }
            if (parts.text != null)  { parts.textAlpha = parts.text.Color.A;  SetAlpha(parts.text, 0f); }
            buttons.Add(parts);
        }

        // Remembers one head light emitter's Inspector alphaStart and sets it to 0 (dark).
        private void AddHeadLightGlow(string childName)
        {
            if (headLight == null) return;
            Entity child = headLight.FindChild(childName);
            ParticleEmitter emitter = child != null ? child.GetComponent<ParticleEmitter>() : null;
            if (emitter == null) { Log.Warning("MainMenuIntro: no \"" + childName + "\" ParticleEmitter under the head light."); return; }
            GlowParts glow = new GlowParts();
            glow.emitter = emitter;
            glow.alphaStart = emitter.StartColor.A;   // the alphaStart typed in the Inspector
            // Readable and settable even while the component is switched off (the scene saves
            // these off): it keeps its data, it just isn't run or drawn until StartHeadLightFade.
            SetAlphaStart(emitter, 0f);
            headLightGlows.Add(glow);
        }

        /*********************************************************************
         \brief  Fades the head light's Sprite and Sparks alphaStart from 0%
                 to 100% of the value each had in the Inspector, over
                 headLightFadeSeconds.
         *********************************************************************/
        private void StartHeadLightFade()
        {
            headLightFade = MenuTween.Value(0f, 1f, headLightFadeSeconds, SetHeadLightLevel);
            // TorsoSelector may have the whole light off (a worn set with no place for it). An emitter
            // switched on would show all the same, so the light comes on for just this moment: off again
            // below, it remembers that its emitters are to be on when TorsoSelector next shows it.
            bool keptOff = headLight != null && !headLight.IsActiveSelf;
            if (keptOff) headLight.SetActive(true);
            // The scene saves Sprite and Sparks switched off: on now, starting from alpha 0.
            foreach (GlowParts glow in headLightGlows)
            {
                glow.emitter.Entity.SetEnabled<ParticleEmitter>(true);
                glow.emitter.Play();
            }
            if (keptOff) headLight.SetActive(false);
        }

        /*********************************************************************
         \brief  The head light's sound (headLightSound), played once as the
                 scene starts, with headLightStartLoop starting alongside it.
         *********************************************************************/
        private void PlayHeadLightSound()
        {
            PlaySfx(headLightSound, headLightVolume);
            PlayHeadLightStartLoop();
        }

        /// <summary>The logo's slam sound (logoStartSound), as Logo_Start begins.</summary>
        private void PlayLogoStartSound()
        {
            if (logoStartSoundDelay > 0f) logoStartSoundTimer = logoStartSoundDelay;   // UpdateLogoStartSoundDelay plays it
            else PlaySfx(logoStartSound, logoStartVolume);
        }

        // Counts down logoStartSoundDelay and plays logoStartSound when it runs out. Skipping the
        // intro does not cancel or hurry it: the sound still comes at its time.
        private void UpdateLogoStartSoundDelay(float deltaTime)
        {
            if (logoStartSoundTimer < 0f) return;
            logoStartSoundTimer -= deltaTime;
            if (logoStartSoundTimer > 0f) return;
            logoStartSoundTimer = -1f;
            PlaySfx(logoStartSound, logoStartVolume);
        }

        /*********************************************************************
         \brief  Starts headLightStartLoop looping, until StopHeadLightStartLoop
                 or the scene ends. It is a PlayClipAtPoint sound with Loop
                 switched on before the audio system starts it (later this
                 frame), and 2D (SpatialBlend 0) so it stays the same volume
                 when the camera pans away from where it started.
         *********************************************************************/
        private void PlayHeadLightStartLoop()
        {
            StopHeadLightStartLoop();   // never two at once
            headLightLoopVoice = PlaySfx(headLightStartLoop, headLightStartLoopVolume);
            if (headLightLoopVoice == null) return;
            headLightLoopVoice.AudioSource.Loop = true;
            headLightLoopVoice.AudioSource.SpatialBlend = 0f;
        }

        /// <summary>Stops headLightStartLoop if it is playing (nothing calls this yet: the loop runs until the scene ends).</summary>
        public void StopHeadLightStartLoop()
        {
            if (headLightLoopVoice != null && headLightLoopVoice.IsAlive) headLightLoopVoice.AudioSource.Stop();
            headLightLoopVoice = null;
        }

        // Plays a clip once at the menu camera (MainMenuFlow's viewCamera, else this entity) on the
        // SFX bus. Audio.PlayClipAtPoint needs no AudioSource, so the manager's own AudioSource is
        // left to the music (MainMenuBGM). Returns the temporary entity playing it, or null.
        private Entity PlaySfx(AudioClip clip, float volume)
        {
            if (clip == null) return null;
            MainMenuFlow flow = Entity.GetComponent<MainMenuFlow>();
            Entity ear = flow != null && flow.viewCamera != null ? flow.viewCamera : Entity;
            return Audio.PlayClipAtPoint(clip, ear.Transform.WorldPosition, volume, AudioBus.SFX);
        }

        // Sets every head light emitter to `level` (0..1) of its Inspector alphaStart.
        private void SetHeadLightLevel(float level)
        {
            foreach (GlowParts glow in headLightGlows)
                SetAlphaStart(glow.emitter, glow.alphaStart * level);
        }

        // Switches the logo on and starts its slam.
        private void StartSlam()
        {
            slamStarted = true;
            if (logo == null) return;
            logo.SetEnabled<MeshRenderer>(true);
            if (!logo.Animator.SetTrigger("PlayStart"))
                Log.Warning("MainMenuIntro: the logo's Animator has no PlayStart trigger (MainMenuLogo.animcontroller).");
            else
                PlayLogoStartSound();
        }

        // Fades every button's picture and label back up to the opacity the scene gave it, and the
        // skip hint away: in the same list, so Skip finishes it with the rest and it can't be left up.
        private void StartFades()
        {
            fades.Clear();
            foreach (ButtonParts parts in buttons)
            {
                if (parts.image != null) fades.Add(MenuTween.Fade(parts.image, parts.imageAlpha, buttonFadeSeconds));
                if (parts.text != null)  fades.Add(MenuTween.Fade(parts.text, parts.textAlpha, buttonFadeSeconds));
            }
            UIText hint = skipHint != null ? skipHint.GetComponent<UIText>() : null;
            if (hint != null) fades.Add(MenuTween.Fade(hint, 0f, buttonFadeSeconds));
        }

        // The end, normal or skipped. The buttons go live next frame (see OnUpdate).
        private void Finish()
        {
            Enter(Phase.Finished);
        }

        // Buttons clickable, then IsFinished up for the next script.
        private void EnableButtons()
        {
            foreach (ButtonParts parts in buttons)
                if (parts.button != null) parts.button.Interactable = true;
            IsFinished = true;
        }

        private void Enter(Phase next)
        {
            phase = next;
            phaseTime = 0f;
        }

        private static void SetAlpha(UIImage image, float alpha) { Color c = image.Color; c.A = alpha; image.Color = c; }
        private static void SetAlpha(UIText text, float alpha)   { Color c = text.Color;  c.A = alpha; text.Color = c; }
        private static void SetAlphaStart(ParticleEmitter emitter, float alpha) { Color c = emitter.StartColor; c.A = alpha; emitter.StartColor = c; }

    }   // MAINMENUINTRO CLASS

}   // NAMESPACE CRUCIBLE.SCRIPTS
