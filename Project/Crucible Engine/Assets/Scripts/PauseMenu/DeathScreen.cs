/*************************************************************************
* \file:         DeathScreen.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.1
* \brief         The screen after the player's mech is destroyed: SCRAPPED,
*                then a choice, Retry or Quest Board.
*
* \details
*    On the root of Prefabs/UI/Death Screen (a UICanvas). MissionExit makes
*    one copy when the mission starts, hidden, so nothing has to load in the
*    middle of the death, and calls Show when every player is down.
*
*    In seconds after the killing hit:
*        0              the player and mission HUDs go, the wreck flies
*        wordDelay      the dark tint and the word fade in, over wordFade
*        buttonDelay    the buttons fade in, over buttonFade
*        after that     they work, and the mouse is free. Not earlier, so that
*                       nobody skips the wreck by still hammering attack
*    Then it waits for the player, for as long as they like.
*
*    Choosing: the mouse; A / D, the arrow keys, the D-pad or the left stick,
*    then Enter or the pad's A. The engine's UI only knows the mouse, so this
*    script does the rest: the chosen button is bigger and bright, whichever
*    device chose it, and the other one is dimmed. The mouse only chooses the
*    button it is over, so over neither of them both are dimmed. Keys and pad
*    keep their choice. Enter or A while nothing is chosen only lights up a
*    button, so nothing is pressed that did not show it first. The keys are
*    fixed and not Input Actions, like MenuSkip's: rebinding the game's
*    controls must not be able to lock anyone out of a menu.
*
*    Retry        the same scene again, with the same map
*                 (SubLevelGenerator.KeepSeedForReload).
*    Quest Board  the main menu, open at its quest table. The quest does not
*                 count as completed.
*
*    The layout is the prefab's, so it can be changed in the UI Editor. Found
*    by name: Dim, Word (one text per letter, each with its own place and
*    tilt), Subtitle, Retry, Quest Board, Key Hint. A missing one is skipped,
*    but without both buttons Show refuses, and MissionExit loads the menu.
*
*    The pause menu stays shut while this shows (PauseMenu asks IsShown).
*    Unity: a Canvas with a CanvasGroup faded by a coroutine, and an
*    EventSystem with a first selected button.
*
* \history
*    -v1.0 First version.
*    -v1.1 No button is lit while the mouse is over neither.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class DeathScreen : EntityScript
    {
        [Header("Seconds after the killing hit")]
        [Min(0f)] [Tooltip("The word starts to fade in: about when the wreck's parts land")]
        public float wordDelay = 1.9f;
        [Min(0f)] [Tooltip("Seconds the word takes to fade in")]
        public float wordFade = 0.4f;
        [Min(0f)] [Tooltip("The buttons start to fade in")]
        public float buttonDelay = 3.1f;
        [Min(0f)] [Tooltip("Seconds the buttons take to fade in. They work once they are there")]
        public float buttonFade = 0.4f;

        [Header("Look")]
        [Tooltip("Pixels the word drops while it fades in")]
        public float wordDrop = 70f;
        [Min(0.1f)] [Tooltip("Size of the chosen button, 1 = as in the prefab")]
        public float chosenScale = 1.1f;
        [Range(0f, 1f)] [Tooltip("Brightness of the button that is not chosen")]
        public float otherBrightness = 0.72f;
        [Tooltip("Canvases to hide while this shows: entity names, separated by commas")]
        public string hideCanvases = "Player HUD,Mission HUD,PartSwapHUD,PartSwapWorldC";

        [Header("Input and sound")]
        [Tooltip("Any action of the Player map (Player/Move). The whole map is off while the buttons work")]
        public InputActionReference playerMapInput;
        public AudioClip moveSound;            // another button becomes the chosen one
        [Range(0f, 1f)] public float moveVolume = 1f;
        public AudioClip pressSound;           // Enter or pad A. A mouse click already sounds (MenuClickSound)
        [Range(0f, 1f)] public float pressVolume = 0.6f;

        /// <summary>True from the killing hit until the scene is gone.</summary>
        public static bool IsShown { get; private set; }

        // One image or text, and the colour the prefab gave it: a fade multiplies that colour's alpha.
        private struct Part { public UIImage Image; public UIText Text; public Color Colour; }

        private sealed class Choice
        {
            public Entity Entity;
            public UIRect Rect;
            public UIButton Button;
            public Vector2 Size;               // as in the prefab
            public UIText Label;
            public float FontSize;
            public readonly List<Part> Parts = new List<Part>();
        }

        private enum Device { Mouse, Keys, Pad }

        private const float StickPushed = 0.5f, StickBack = 0.3f;   // two numbers, or a stick held near one would flicker

        private bool ready;
        private UICanvas canvas;
        private readonly List<Part> wordParts = new List<Part>();   // the tint, the letters and the line under them
        private UIRect word;
        private Vector2 wordPlace;
        private readonly Choice[] choices = new Choice[2];          // 0 = Retry, 1 = Quest Board
        private UIRect hint;
        private UIText hintText;
        private float hintWidth;

        private SubLevelGenerator generator;
        private string menuScene;
        private float age = -1f;               // seconds since Show; below 0 = not shown
        private bool live;                     // the buttons work
        private bool leaving;                  // a choice was made
        private int chosen;
        private bool lit;                      // the chosen button shows it; not while the mouse is over neither
        private Device device = Device.Mouse;
        private bool stickUsed;                // the stick has to come back before it counts again
        private InputActionMap playerMap;      // switched off by this screen, to be switched back on

        public override void OnCreate()
        {
            EnsureReady();
            if (age < 0f) IsShown = false;     // a static, so it can be left over from an earlier Play in the Editor
        }

        /// <summary>
        /// Every player is down: starts the screen. False if the prefab lacks what it needs, and then
        /// nothing is shown and the caller has to leave the level by itself.
        /// </summary>
        public bool Show(SubLevelGenerator map, string menu)
        {
            if (age >= 0f) return true;
            EnsureReady();
            if (canvas == null || choices[0] == null || choices[1] == null) return false;
            generator = map;
            menuScene = menu;
            age = 0f;
            IsShown = true;
            HideOthers();
            Pose();                            // all see-through, before the canvas is drawn for the first time
            canvas.Enabled = true;
            return true;
        }

        public override void OnUpdate(float deltaTime)
        {
            if (age < 0f || leaving) return;
            age += deltaTime;
            if (!live && age >= buttonDelay + buttonFade) GoLive();
            if (live) Choose();
            if (!leaving) Pose();
        }

        public override void OnDestroy()
        {
            // An action map's switch outlives the scene, so the next level would start with dead controls.
            if (playerMap != null) playerMap.Enable();
            playerMap = null;
            if (age >= 0f) IsShown = false;
            if (live) UI.GamepadNavigation = true;
        }

        // ---------------------------------------------------------------------------- //
        // The prefab's pieces
        // ---------------------------------------------------------------------------- //

        // Not only in OnCreate: that runs a frame after the prefab was made, and Show may come before it.
        private void EnsureReady()
        {
            if (ready) return;
            ready = true;
            canvas = Entity.GetComponent<UICanvas>();
            if (canvas == null) { Log.Warning("DeathScreen: '" + Entity.Name + "' has no UICanvas."); return; }
            canvas.Enabled = false;

            CollectParts(Entity.FindChild("Dim"), wordParts);
            CollectParts(Entity.FindChild("Subtitle"), wordParts);
            Entity letters = Entity.FindChild("Word");
            CollectParts(letters, wordParts);
            word = letters != null ? letters.GetComponent<UIRect>() : null;
            if (word != null) wordPlace = word.Position;

            choices[0] = FindChoice("Retry");
            choices[1] = FindChoice("Quest Board");

            Entity key = Entity.FindChild("Key Hint");
            Entity keyText = key != null ? key.FindChild("Text") : null;
            hint = key != null ? key.GetComponent<UIRect>() : null;
            hintText = keyText != null ? keyText.GetComponent<UIText>() : null;
            if (hint == null || hintText == null) { hint = null; return; }
            hintWidth = hint.Size.X;
            key.SetEnabled<UIRect>(false);
        }

        private Choice FindChoice(string name)
        {
            Entity entity = Entity.FindChild(name);
            Choice choice = new Choice { Entity = entity };
            if (entity != null)
            {
                choice.Rect = entity.GetComponent<UIRect>();
                choice.Button = entity.GetComponent<UIButton>();
            }
            if (choice.Rect == null || choice.Button == null)
            {
                Log.Warning("DeathScreen: no button named '" + name + "' (it needs a UIRect and a UIButton).");
                return null;
            }
            choice.Size = choice.Rect.Size;
            Entity label = entity.FindChild("Text");
            choice.Label = label != null ? label.GetComponent<UIText>() : null;
            if (choice.Label != null) choice.FontSize = choice.Label.FontSize;
            choice.Button.Interactable = false;     // until GoLive
            CollectParts(entity, choice.Parts);
            return choice;
        }

        // The image and text of an entity and of everything under it.
        private static void CollectParts(Entity entity, List<Part> into)
        {
            if (entity == null) return;
            UIImage image = entity.GetComponent<UIImage>();
            if (image != null) into.Add(new Part { Image = image, Colour = image.Color });
            UIText text = entity.GetComponent<UIText>();
            if (text != null) into.Add(new Part { Text = text, Colour = text.Color });
            Transform transform = entity.Transform;
            for (int i = 0; i < transform.ChildCount; i++) CollectParts(transform.GetChild(i), into);
        }

        // Once is enough: nothing switches these canvases back on, and the scene ends with this screen.
        private void HideOthers()
        {
            foreach (string raw in (hideCanvases ?? "").Split(','))
            {
                string name = raw.Trim();
                Entity other = name.Length > 0 ? Entity.Find(name) : null;
                UICanvas otherCanvas = other != null ? other.GetComponent<UICanvas>() : null;
                if (otherCanvas != null) otherCanvas.Enabled = false;
            }
        }

        // ---------------------------------------------------------------------------- //
        // The look
        // ---------------------------------------------------------------------------- //

        // Everything for this moment, from age, chosen and lit alone.
        private void Pose()
        {
            float shown = MenuTween.Evaluate(Ease.Out, Share(age - wordDelay, wordFade));
            Paint(wordParts, shown, 1f);
            if (word != null) word.Position = new Vector2(wordPlace.X, wordPlace.Y - wordDrop * (1f - shown));   // +y is down

            float buttons = Share(age - buttonDelay, buttonFade);
            for (int i = 0; i < choices.Length; i++)
            {
                Choice choice = choices[i];
                bool on = live && lit && i == chosen;
                float scale = on ? chosenScale : 1f;
                choice.Rect.Size = choice.Size * scale;
                if (choice.Label != null) choice.Label.FontSize = choice.FontSize * scale;
                Paint(choice.Parts, buttons, on ? 1f : otherBrightness);
            }
            PoseHint();
        }

        // Which key presses the chosen button. The mouse needs no telling.
        private void PoseHint()
        {
            if (hint == null) return;
            bool wanted = live && device != Device.Mouse;
            hint.Entity.SetEnabled<UIRect>(wanted);
            if (!wanted) return;
            hintText.Text = device == Device.Pad ? "A" : "Enter";
            hint.Size = new Vector2(device == Device.Pad ? hintWidth * 0.45f : hintWidth, hint.Size.Y);
            Choice choice = choices[chosen];
            Vector2 centre = choice.Rect.Position;
            hint.Position = new Vector2(centre.X, centre.Y - choice.Size.Y * chosenScale * 0.5f);   // across its top edge
        }

        // brightness is for the images only: a dimmed label would be hard to read on the dimmed stone.
        private static void Paint(List<Part> parts, float alpha, float brightness)
        {
            foreach (Part part in parts)
            {
                Color colour = part.Colour;
                if (part.Image != null) colour = colour * brightness;   // leaves alpha alone
                colour.A = part.Colour.A * alpha;
                if (part.Image != null) part.Image.Color = colour; else part.Text.Color = colour;
            }
        }

        private static float Share(float seconds, float of)
        {
            if (seconds <= 0f) return 0f;
            return of > 0f ? Math.Min(1f, seconds / of) : 1f;
        }

        // ---------------------------------------------------------------------------- //
        // Choosing
        // ---------------------------------------------------------------------------- //

        private void GoLive()
        {
            live = true;
            foreach (Choice choice in choices) choice.Button.Interactable = true;
            // Until now the player could still look around the wreck. The next scene's CursorLock takes the mouse back.
            Input.SetMouseLocked(false);
            UI.GamepadNavigation = false;      // the pad chooses here (Choose), it must not move the mouse as well
            InputActionMap map = playerMapInput != null ? playerMapInput.Map : null;
            if (map != null && map.Enabled) { map.Disable(); playerMap = map; }
            if (InputActions.CurrentControlScheme == "Gamepad") { device = Device.Pad; lit = true; }   // a pad always has a choice
            stickUsed = Math.Abs(Input.GamepadLeftStick.X) > StickBack;    // held since the fight: not a choice
        }

        private void Choose()
        {
            int over = -1;                     // the button under the mouse
            for (int i = 0; i < choices.Length; i++)
            {
                UIButton button = choices[i].Button;
                if (button.WasClicked) { device = Device.Mouse; chosen = i; lit = true; Take(); return; }
                if (button.State == UIState.Hovered || button.State == UIState.Pressed) over = i;
            }
            // After a key or the pad the mouse has to move first, or lying over a button it would win from them every frame.
            if (over >= 0 && (device == Device.Mouse || Input.MouseDelta.Length > 0f)) Point(over, Device.Mouse);
            else if (over < 0 && device == Device.Mouse) lit = false;

            float stick = Input.GamepadLeftStick.X;
            bool pushed = !stickUsed && Math.Abs(stick) > StickPushed;
            if (Math.Abs(stick) > StickPushed) stickUsed = true;
            else if (Math.Abs(stick) < StickBack) stickUsed = false;

            if (Input.IsPressed(KeyCode.A) || Input.IsPressed(KeyCode.Left)) Point(0, Device.Keys);
            else if (Input.IsPressed(KeyCode.D) || Input.IsPressed(KeyCode.Right)) Point(1, Device.Keys);
            else if (Input.IsPressed(KeyCode.GamepadDpadLeft) || (pushed && stick < 0f)) Point(0, Device.Pad);
            else if (Input.IsPressed(KeyCode.GamepadDpadRight) || (pushed && stick > 0f)) Point(1, Device.Pad);

            // IsPressed is the moment it goes down, so a key held since the fight does nothing.
            bool enter = Input.IsPressed(KeyCode.Enter) || Input.IsPressed(KeyCode.KPEnter);
            if (!enter && !Input.IsPressed(KeyCode.GamepadA)) return;
            Device by = enter ? Device.Keys : Device.Pad;
            if (!lit) { Point(chosen, by); return; }
            device = by;
            Play(pressSound, pressVolume);
            Take();
        }

        private void Point(int index, Device by)
        {
            device = by;
            if (lit && index == chosen) return;
            chosen = index;
            lit = true;
            Play(moveSound, moveVolume);
        }

        // Does what the chosen button says. The scene changes at the start of the next frame, or once the
        // loading screen lets it, and until then this screen stands still.
        private void Take()
        {
            Pose();
            if (!(chosen == 0 ? Retry() : ToQuestBoard())) return;   // it could not load: the other button may
            leaving = true;
            foreach (Choice choice in choices) choice.Button.Interactable = false;
        }

        private bool Retry()
        {
            if (!Scene.Reload()) { Log.Warning("DeathScreen: could not load this scene again."); return false; }
            if (generator != null) generator.KeepSeedForReload();   // only now that it really comes back
            Log.Info("DeathScreen: retry, on the same map.");
            return true;
        }

        private bool ToQuestBoard()
        {
            if (!Scene.Load(menuScene)) { Log.Warning("DeathScreen: could not load '" + menuScene + "'."); return false; }
            QuestBoard.OpenOnBoard();
            Log.Info("DeathScreen: back to the quest board.");
            return true;
        }

        private void Play(AudioClip clip, float volume)
        {
            if (clip == null || volume <= 0f) return;
            Entity voice = Audio.PlayClipAtPoint(clip, Entity.Transform.WorldPosition, volume, AudioBus.SFX);
            if (voice != null) voice.AudioSource.SpatialBlend = 0f;   // 2D, as in MenuClickSound
        }
    }
}
