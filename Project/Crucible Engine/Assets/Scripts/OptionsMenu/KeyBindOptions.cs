/*************************************************************************
* \file:         KeyBindOptions.cs
* \brief         The options menu's Controls page: the list of keys, the
*                mouse and stick sensitivity sliders and Invert Y.
*
* \details
*    THE LIST FILLS ITSELF. Every key of every rebindable action in Assets/
*    Config/Game.inputactions gets a row, in the asset's order, the first
*    time the page is shown. A new action needs nothing here and nothing in
*    the scenes. To keep one out of the list, untick Rebindable in the Input
*    Actions window (Pause, which is Esc, and the debug keys are).
*
*    A row's name is the action's own with spaces ("HeadAbility" is "Head
*    Ability"), unless kNames has a better one.
*
*    The scene has the scroll view (keyList); a row is a copy of rowPrefab,
*    Prefabs/UI/Key Bind Row: a UIText "Name", a button "Key" for the
*    keyboard and mouse, and a button "Pad" for the gamepad. All looks are
*    changed there. A pad button goes in the row with its name; the first
*    row names the two columns.
*
*    A click on a key starts InputRebind ("press a key", Esc cancels). It
*    takes keys, mouse buttons and the wheel. The new key becomes the
*    player's override of that binding, saved to UserSettings.json straight
*    away (the sliders save when the menu closes). The team's keys in the
*    asset never change, and Reset goes back to them.
*
*    A key another action already uses is not taken straight away: the row
*    asks "Swap?" and the hint line says with what and what to press. Enter
*    (A on a gamepad row) or clicking the button again swaps the two keys;
*    Backspace (B), or a click anywhere else, keeps the old key. Esc is not
*    one of them: it closes the menu. Two directions of Move count too:
*    Forward and Backward on one key cancel out, so the player couldn't walk.
*
*    Swap Part and Scrap Part may share a key (kSharedKeys), as they do by
*    default: a tap swaps, holding it scraps. If a swap gives their old key
*    to another action, both of them move to the new one.
*
*    The wheel can't be held down, so Move and Scrap Part don't take it. On
*    a pad, the button that opens the pause menu (Start) can't be given to
*    anything else: pressing it keeps the old one.
*
*    v1.1 (Hugo, 9 December 2026): rows read and write Input
*    Actions bindings instead of InputSettings' six fixed keys, so every
*    rebindable action can get a row, and the gamepad column follows its
*    own scheme.
*
*    v1.2 (Hugo, 11 December 2026): "Swap?" on a conflict, and
*    the optional hint line (hintText).
*
*    v1.3 (Hugo, 12 December 2026): the Swap question names the
*    keys to press (highlighted), and Enter / Backspace (A / B on a pad)
*    answer it as well as the mouse. The buttons' text turns dark brown
*    while hovered or pressed, so it reads on their light grey.
*
*    v1.4 (Hugo, 12 December 2026): the rows' actions are
*    Inspector fields (InputActionReference) instead of names in code.
*
*    v1.5 (Hugo, 14 December 2026): the dark-text-on-hover code
*    moved into ButtonContrast.cs, so the Video page's Apply and Revert use
*    it too.
*
*    v1.6 (Hugo, 24 December 2026): Camera Lock, Part Pickup and Level Up
*    rows.
*
*    v2.0 (Hugo, 29 December 2026): the scrolling list that fills itself
*    replaces the rows in the scenes; mouse buttons and the wheel can be
*    keys; Swap Part and Scrap Part share one.
*
*    v2.1 (Hugo, 29 December 2026): the gamepad column. It replaces the
*    Jump row of the Controller page.
*
**************************************************************************/
using System.Collections.Generic;

namespace @Crucible.@Scripts
{
    public sealed class @KeyBindOptions : global::Crucible.EntityScript
    {
        public Entity optionsCanvasEntity;
        public Entity keyList;                  // the UIScrollView the rows go into
        public Prefab rowPrefab;                // Prefabs/UI/Key Bind Row
        public Entity gamepadJumpButton;        // the Controller page's old row for one button: hidden, the list has them all
        public Entity mouseSensitivitySlider;
        public Entity stickSensitivitySlider;
        public Entity invertYButton;
        public Entity resetButton;              // optional: every key back to the team's defaults
        public Entity hintText;                 // optional: a UIText line for "Press a key" and the Swap question


        private const string kGamepad = "Gamepad";
        private const float kRowGap = 6f;       // reference pixels between two rows

        // Better names than the action's own, by "Map/Action" or "Map/Action/Part". An action that is
        // renamed in the asset shows its new name until its line here is changed too.
        private static readonly Dictionary<string, string> kNames = new Dictionary<string, string>
        {
            { "Player/Move/Up", "Forward" },
            { "Player/Move/Down", "Backward" },
            { "Player/Move/Left", "Left" },
            { "Player/Move/Right", "Right" },
            { "Player/QuickBoost", "Dash" },
            { "Player/FireLeft", "Left Arm" },
            { "Player/FireRight", "Right Arm" },
            { "Player/ShoulderLeft", "Left Shoulder" },
            { "Player/ShoulderRight", "Right Shoulder" },
            { "Player/Interact", "Swap Part" },
            { "Player/Scrap", "Scrap Part" },
            { "Player/CyclePart", "Next Part" },
            { "Player/CyclePart/Negative", "Previous Part" },
            { "Player/CyclePart/Positive", "Next Part" },
            { "Player/CycleAimMode", "Camera Lock" },
            { "Player/LevelUp", "Upgrade Menu" },
        };

        // Pairs of actions that work on one key: tapping it does the first, holding it the second.
        private static readonly string[][] kSharedKeys = { new[] { "Player/Interact", "Player/Scrap" } };

        // Actions that need a key held down, besides every Vector2 (Move).
        private static readonly string[] kHeldActions = { "Player/Scrap" };

        // One key of one binding. Every rebindable one is in keys, so a clash is always found; only
        // those with a button can be clicked.
        private sealed class Key
        {
            public InputBinding Binding;
            public string Part;                 // "" for a plain key
            public string Action, Map;          // "Player/Move", "Player"
            public string Name;                 // "Forward"
            public bool Held;                   // needs a key that can be held down
            public UIButton Button;             // null: not on the page
            public UIText Label;

            public string Text { get { return Binding.GetKeyText(Part); } }
            public string Shown { get { return KeyNames.Full(Text); } }
        }

        // A key and what it gets.
        private struct Change
        {
            public Key Key;
            public string Text;
        }

        private UICanvas canvas;
        private readonly List<Key> keys = new List<Key>();
        private bool listMade;
        private UISlider mouseSlider, stickSlider;
        private UIButton invertButton, reset;
        private UIText invertLabel, hint;

        // The buttons' text goes dark brown while hovered or pressed, so it reads on their light
        // grey (ButtonContrast.cs, shared with GraphicsOptions).
        private readonly ButtonContrast contrast = new ButtonContrast();
        private Key waiting;                    // the row listening for a key, or null
        private bool wasVisible;

        // "Swap?": the row asking, everything a yes changes, and the key it has now.
        private Key asking;
        private List<Change> swap;
        private bool skipRelease;               // the mouse button that asked is still down: letting go is no answer

        private T Component<T>(Entity entity) where T : class
        {
            return entity == null ? null : entity.GetComponent<T>();
        }

        public override void OnCreate()
        {
            canvas = Component<UICanvas>(optionsCanvasEntity);
            mouseSlider = Component<UISlider>(mouseSensitivitySlider);
            stickSlider = Component<UISlider>(stickSensitivitySlider);
            invertButton = Component<UIButton>(invertYButton);
            invertLabel = Component<UIText>(invertYButton);
            reset = Component<UIButton>(resetButton);
            hint = Component<UIText>(hintText);
            contrast.Add(invertButton, invertLabel);
            contrast.Add(reset, Component<UIText>(resetButton));
            Configure(mouseSlider);
            Configure(stickSlider);
            if (canvas == null)
                Log.Warning("KeybindOptions: assign Options Canvas.");
        }

        private void Configure(UISlider slider)
        {
            if (slider == null) return;
            slider.MinValue = 0.1f;
            slider.MaxValue = 10f;
            slider.WholeNumbers = false;
        }

        // ---------------------------------------------------------------------------- //
        // The list
        // ---------------------------------------------------------------------------- //

        // When the page is shown for the first time, not in OnCreate: most missions are played
        // without opening it, and the rows are about 70 entities.
        private void MakeList()
        {
            listMade = true;
            FindKeys();

            UIScrollView view = Component<UIScrollView>(keyList);
            if (view == null || rowPrefab == null)
                Log.Warning("KeybindOptions: assign Key List (a UIScrollView) and Row Prefab, or the page has no key rows.");
            else
            {
                float height = 0f;
                AddHeader(ref height);
                List<Key> pad = keys.FindAll(k => k.Binding.ControlScheme == kGamepad);
                foreach (Key key in keys)
                {
                    if (key.Binding.ControlScheme == kGamepad) continue;
                    Key padKey = pad.Find(k => k.Name == key.Name);
                    pad.Remove(padKey);
                    AddRow(key, padKey, ref height);
                }
                foreach (Key padKey in pad) AddRow(null, padKey, ref height);   // on the pad only
                view.ContentSize = new Vector2(0f, height);   // as wide as the view: it only scrolls down
                view.ScrollOffset = Vector2.Zero;
            }

            // The button is a child of its label, so the whole row goes with the label.
            Entity oldRow = gamepadJumpButton == null ? null : gamepadJumpButton.Transform.Parent;
            if (oldRow != null) oldRow.SetActive(false);
        }

        // Every rebindable key in the asset, whatever its map or device.
        private void FindKeys()
        {
            foreach (string mapName in InputActions.ActionMapNames)
            {
                InputActionMap map = InputActions.FindActionMap(mapName);
                foreach (string actionName in map.ActionNames)
                {
                    InputAction action = map.FindAction(actionName);
                    if (!action.Rebindable) continue;
                    foreach (InputBinding binding in action.Bindings)
                    {
                        if (binding.IsAnalog) continue;   // a stick or the mouse's movement: no key to change
                        foreach (string part in binding.IsComposite ? binding.Parts : new[] { "" })
                        {
                            var key = new Key { Binding = binding, Part = part, Action = action.Path, Map = mapName };
                            key.Name = NameOf(key, actionName);
                            key.Held = action.Type == InputActionType.Vector2 || System.Array.IndexOf(kHeldActions, key.Action) >= 0;
                            keys.Add(key);
                        }
                    }
                }
            }
        }

        // The name in the list. A second key for the same thing gets a number: "Next Part 2".
        private string NameOf(Key key, string actionName)
        {
            string name;
            if (!kNames.TryGetValue(key.Part.Length > 0 ? key.Action + "/" + key.Part : key.Action, out name))
                name = KeyNames.Spaced(actionName) + (key.Part.Length > 0 ? " " + key.Part : "");
            string first = name;
            for (int number = 2; keys.Exists(k => k.Name == name && k.Binding.ControlScheme == key.Binding.ControlScheme); ++number)
                name = first + " " + number;
            return name;
        }

        // Puts a copy of the row prefab at this height, and moves the height on to the next one.
        private Entity CopyRow(string title, ref float top)
        {
            Entity row = rowPrefab.Instantiate(keyList);
            UIRect rect = Component<UIRect>(row);
            if (rect != null)
            {
                rect.Position = new Vector2(rect.Position.X, top);
                top += rect.Size.Y + kRowGap;
            }
            UIText name = Component<UIText>(row.FindChild("Name"));
            if (name != null) name.Text = title;
            return row;
        }

        // key or padKey is null for an action that has nothing to change on that device.
        private void AddRow(Key key, Key padKey, ref float top)
        {
            Entity row = CopyRow((key ?? padKey).Name, ref top);
            Entity keyButton = row.FindChild("Key"), padButton = row.FindChild("Pad");
            if (key != null) SetButton(key, keyButton);
            else if (keyButton != null) keyButton.SetActive(false);
            if (padKey != null) SetButton(padKey, padButton);
            else if (padButton != null) padButton.SetActive(false);
        }

        // The row that names the columns: the two buttons with only their text left.
        private void AddHeader(ref float top)
        {
            Entity row = CopyRow("", ref top);
            foreach (string column in new[] { "Key", "Pad" })
            {
                Entity button = row.FindChild(column);
                UIText text = Component<UIText>(button);
                if (text == null) continue;
                text.Text = column == "Key" ? "Keyboard & Mouse" : "Controller";
                button.SetEnabled<UIButton>(false);
                button.SetEnabled<UIImage>(false);
            }
        }

        private void SetButton(Key key, Entity button)
        {
            key.Button = Component<UIButton>(button);
            key.Label = Component<UIText>(button);
            if (key.Button == null || key.Label == null)
                Log.Warning("KeybindOptions: the row of " + key.Name + " needs a button with UIText.");
            contrast.Add(key.Button, key.Label);
        }

        // ---------------------------------------------------------------------------- //
        // Every frame
        // ---------------------------------------------------------------------------- //

        public override void OnUpdate(float deltaTime)
        {
            bool visible = canvas != null && canvas.Enabled
                && optionsCanvasEntity.IsEnabled<UICanvas>() && Entity.IsEnabled<UIRect>();
            // Scripts still run when their UI is hidden. Cancel capture on leaving the page.
            if (!visible || UI.WasActionTriggered("CloseOptions")
                || UI.WasActionTriggered("TabGraphics") || UI.WasActionTriggered("TabAudio"))
            {
                StopWaiting();
                wasVisible = false;
                return;
            }
            if (!listMade) MakeList();
            if (!wasVisible) { Refresh(); SetHint(""); wasVisible = true; }
            // First, so the early returns below can't skip it. It matters most on "Swap?", which
            // appears under the mouse that just clicked.
            contrast.Update();

            if (asking != null || waiting != null) MenuPad.HoldBack();   // B is an answer or a new button, not Back

            if (asking != null && UpdateQuestion()) return;

            foreach (Key key in keys)
            {
                if (key.Button == null || !key.Button.WasClicked) continue;
                // The click that starts it can't bind itself: it counts on the mouse button's
                // release, and only a new press is taken. While it listens for the mouse the menu
                // ignores it (InputRebind.h). Only the devices of the row's own scheme count, so a
                // gamepad row takes only pad buttons, and leaves the mouse to the menu.
                bool mouse = key.Binding.ControlScheme != kGamepad;
                if (!InputRebind.Start(key.Binding, key.Part, mouse)) continue;
                waiting = key;
                Refresh();
                if (key.Label != null) key.Label.Text = mouse ? "Press key..." : "Press button...";
                SetHint(mouse ? "Press the new key or mouse button for " + key.Name + ". Esc cancels."
                              : "Press the new controller button for " + key.Name + ". " + PauseButtons() + " cancels.");
                return;
            }

            if (waiting != null)
            {
                InputRebind.State state = InputRebind.CurrentState;
                if (state == InputRebind.State.Listening) return;
                Key key = waiting;
                waiting = null;
                Refresh();
                SetHint("");
                if (state == InputRebind.State.Done) Take(key, InputRebind.Result);
                return;
            }

            if (mouseSlider != null && mouseSlider.WasChanged)
                InputSettings.MouseSensitivity = mouseSlider.Value;
            if (stickSlider != null && stickSlider.WasChanged)
                InputSettings.StickSensitivity = stickSlider.Value;
            if (invertButton != null && invertButton.WasClicked)
            {
                InputSettings.InvertY = !InputSettings.InvertY;
                Refresh();
            }
            if (reset != null && reset.WasClicked)
            {
                CancelSwap("");
                InputActions.RemoveAllBindingOverrides();
                InputActions.SaveBindingOverrides();
                Refresh();
                SetHint("Every key is back to the default.");
            }
        }

        // ---------------------------------------------------------------------------- //
        // A new key, and "Swap?"
        // ---------------------------------------------------------------------------- //

        // The player pressed `text` for this row: give it, ask first, or say why not.
        private void Take(Key key, string text)
        {
            string old = key.Text;
            if (text == old) return;
            if (key.Binding.ControlScheme == kGamepad && FixedPadButtons().Contains(text))
            {
                SetHint("Kept " + key.Shown + ".");
                return;
            }
            List<Change> changes = ChangesFor(key, text, old);
            foreach (Change change in changes)
            {
                if (!change.Key.Held || !IsWheel(change.Text)) continue;
                SetHint(change.Key.Name + " needs a key that can be held down, so it can't be on the wheel.");
                return;
            }
            if (changes.Count == 1)
            {
                if (Apply(changes)) SetHint(key.Name + " is " + key.Shown + ".");
                return;
            }

            // Someone else has this key: ask before changing anything.
            asking = key;
            swap = changes;
            skipRelease = Input.IsDown(KeyCode.MouseLeft);
            if (key.Label != null) key.Label.Text = "Swap?";
            // Three short lines, so it fits the hint box: what clashes, then the key that
            // swaps and the key that keeps, highlighted. A pad row names the pad's buttons.
            // (A click anywhere else also keeps it; that needs no line.)
            bool pad = key.Binding.ControlScheme == kGamepad;
            SetHint(KeyNames.Full(text) + " is already " + Names(changes, old) + ".\n"
                    + "Swap them: press " + KeyHint(pad ? "A" : "Enter") + " or click Swap?\n"
                    + "Keep " + key.Shown + ": press " + KeyHint(pad ? "B" : "Backspace"));
        }

        // Everything that changes when this row gets `text`: the row itself, and whoever has `text`
        // now gets the row's old key. The old key's other owner (kSharedKeys) then comes along, or
        // it would clash with the one that just got it.
        private List<Change> ChangesFor(Key key, string text, string old)
        {
            var changes = new List<Change> { new Change { Key = key, Text = text } };
            foreach (Key other in keys)
                if (Clash(key, other) && other.Text == text) changes.Add(new Change { Key = other, Text = old });
            if (changes.Count == 1) return changes;
            foreach (Key other in keys)
                if (Shared(key, other) && SameDevice(key, other) && other.Text == old) changes.Add(new Change { Key = other, Text = text });
            return changes;
        }

        // Would these two be in each other's way on one key?
        private static bool Clash(Key a, Key b)
        {
            if (a == b || a.Map != b.Map || !SameDevice(a, b)) return false;   // two maps: not on together
            // One action: two directions cancel out, but two keys for the same thing are fine.
            if (a.Action == b.Action) return a.Part != b.Part;
            return !Shared(a, b);
        }

        private static bool SameDevice(Key a, Key b)
        {
            return a.Binding.ControlScheme == b.Binding.ControlScheme;
        }

        private static bool Shared(Key a, Key b)
        {
            foreach (string[] pair in kSharedKeys)
                if ((a.Action == pair[0] && b.Action == pair[1]) || (a.Action == pair[1] && b.Action == pair[0])) return true;
            return false;
        }

        // The pad's buttons that the player can't change (Start, for the pause menu). They are in a
        // map of their own, so they are no clash, but they work at the same time as the fight's.
        private static List<string> FixedPadButtons()
        {
            var buttons = new List<string>();
            foreach (string mapName in InputActions.ActionMapNames)
            {
                InputActionMap map = InputActions.FindActionMap(mapName);
                if (!map.Enabled) continue;
                foreach (string actionName in map.ActionNames)
                {
                    InputAction action = map.FindAction(actionName);
                    if (action.Rebindable) continue;
                    foreach (InputBinding binding in action.Bindings)
                        if (binding.ControlScheme == kGamepad && !binding.IsAnalog && !binding.IsComposite) buttons.Add(binding.GetKeyText(""));
                }
            }
            return buttons;
        }

        private static string PauseButtons()
        {
            string names = "Esc";
            foreach (string button in FixedPadButtons()) names += " or " + KeyNames.Full(button);
            return names;
        }

        private static bool IsWheel(string text)
        {
            return text.EndsWith("MouseScrollUp") || text.EndsWith("MouseScrollDown");
        }

        // Asking "Swap?": Enter or a click on that button swaps (A on a pad is that click: the
        // cursor still stands on the button that was pressed); Backspace (B)
        // keeps the old key. So does a click anywhere else, which goes on to do what it clicked,
        // so a click on another row starts that row's rebind. (A click counts on the mouse button's
        // release, the same frame WasClicked is true.) Esc isn't used: it closes the menu,
        // which keeps the old key anyway. The key that caused the question was pressed on an
        // earlier frame, so it can't answer it by itself; a mouse button's release could, and is
        // skipped. True when it was answered with a key or the button.
        private bool UpdateQuestion()
        {
            if ((asking.Button != null && asking.Button.WasClicked)
                || Input.IsPressed(KeyCode.Enter) || Input.IsPressed(KeyCode.KPEnter))
            {
                Swap();
                return true;
            }
            string kept = "Kept " + asking.Shown + ".";
            if (Input.IsPressed(KeyCode.Backspace) || Input.IsPressed(KeyCode.GamepadB))
            {
                CancelSwap(kept);
                return true;
            }
            if (Input.IsReleased(KeyCode.MouseLeft))
            {
                if (!skipRelease) CancelSwap(kept);
                skipRelease = false;
            }
            return false;
        }

        // "Swap?" was answered yes: every change at once, saved together.
        private void Swap()
        {
            List<Change> changes = swap;
            string text = changes[0].Text, old = asking.Text;
            asking = null;
            swap = null;
            if (Apply(changes))
                SetHint("Swapped: " + Names(changes, text) + Are(changes, text) + KeyNames.Full(text) + ", "
                        + Names(changes, old) + Are(changes, old) + KeyNames.Full(old) + ".");
        }

        // Saved now, not when the menu closes: Esc, a scene change or a crash would
        // otherwise lose the new keys.
        private bool Apply(List<Change> changes)
        {
            bool done = true;
            foreach (Change change in changes)
            {
                if (change.Key.Binding.ApplyOverride(change.Text, change.Key.Part)) continue;
                Log.Warning("KeybindOptions: could not rebind " + change.Key.Action + " to " + change.Text);
                done = false;
            }
            InputActions.SaveBindingOverrides();
            Refresh();
            if (!done) SetHint("");
            return done;
        }

        // Not swapping after all: nothing changed, so only the label and the hint go back.
        private void CancelSwap(string message)
        {
            if (asking == null) return;
            asking = null;
            swap = null;
            Refresh();
            SetHint(message);
        }

        private void StopWaiting()
        {
            CancelSwap("");
            if (waiting == null) return;
            InputRebind.Cancel();
            waiting = null;
            Refresh();
            SetHint("");
        }

        // ---------------------------------------------------------------------------- //
        // What the page shows
        // ---------------------------------------------------------------------------- //

        private void SetHint(string text)
        {
            if (hint != null) hint.Text = text;
        }

        // A key name in the hint, in the tabs' yellow so it stands out from the white text
        // (UIText rich text: <color=#RRGGBB>).
        private static string KeyHint(string key)
        {
            return "<color=#FFE066>" + key + "</color>";
        }

        // The names of those that get this key: "Swap Part and Scrap Part".
        private static string Names(List<Change> changes, string text)
        {
            string names = "";
            foreach (Change change in changes)
                if (change.Text == text) names += (names.Length > 0 ? " and " : "") + change.Key.Name;
            return names;
        }

        private static string Are(List<Change> changes, string text)
        {
            int count = 0;
            foreach (Change change in changes) if (change.Text == text) ++count;
            return count == 1 ? " is " : " are ";
        }

        private void Refresh()
        {
            foreach (Key key in keys)
                if (key.Label != null) key.Label.Text = key.Shown;
            if (mouseSlider != null) mouseSlider.Value = InputSettings.MouseSensitivity;
            if (stickSlider != null) stickSlider.Value = InputSettings.StickSensitivity;
            if (invertLabel != null) invertLabel.Text = InputSettings.InvertY ? "On" : "Off";
        }

        public override void OnDestroy()
        {
            if (waiting != null) InputRebind.Cancel();   // a scene change while listening: let the key go
        }
    }
}
