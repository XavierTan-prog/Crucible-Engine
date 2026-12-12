/*************************************************************************
* \file:         KeyBindOptions.cs
* \brief         The options menu's Controls page: the rebind buttons, the
*                mouse and stick sensitivity sliders and Invert Y.
*
* \details
*    Each rebind button is a row: one binding of one Input Action
*    (Assets/Config/Game.inputactions), in one control scheme (the keyboard
*    or the gamepad column), and for W/A/S/D one part of the composite.
*    A click starts InputRebind ("press a key", Esc cancels); the key
*    pressed becomes the player's override of that binding, saved to
*    UserSettings.json straight away (the sliders save when the menu
*    closes). The team's keys in the asset never change.
*
*    The six buttons the scenes already have are the first six rows
*    (kRows). Another row needs a button in the scenes, an Entity field
*    and one line in kRows. The optional Reset button puts every key back
*    to the team's.
*
*    A key another action already uses (Q, which Shoulder Left has) is not
*    taken straight away: the row's button asks "Swap?" and the optional
*    hint line says with what and what to press. Enter (A on a gamepad row)
*    or clicking the button again swaps the two keys (Shoulder Left gets the
*    row's old key); Backspace (B), or a click anywhere else, keeps the old
*    key. Esc is not one of them: it closes the menu. Two directions of Move
*    count too: Forward and Backward on one key cancel out, so the mech
*    couldn't walk.
*
*    v1.1 (Hugo Low Ren Hao, 9 December 2026): rows read and write Input
*    Actions bindings instead of InputSettings' six fixed keys, so every
*    rebindable action can get a row, and the gamepad column follows its
*    own scheme.
*
*    v1.2 (Hugo Low Ren Hao, 11 December 2026): "Swap?" on a conflict, and
*    the optional hint line (hintText).
*
*    v1.3 (Hugo Low Ren Hao, 12 December 2026): the Swap question names the
*    keys to press (highlighted), and Enter / Backspace (A / B on a pad)
*    answer it as well as the mouse. The buttons' text turns dark brown
*    while hovered or pressed, so it reads on their light grey.
*
**************************************************************************/
namespace @Crucible.@Scripts
{
    public sealed class @KeyBindOptions : global::Crucible.EntityScript
    {
        public Entity optionsCanvasEntity;
        public Entity forwardButton;
        public Entity backwardButton;
        public Entity leftButton;
        public Entity rightButton;
        public Entity jumpButton;
        public Entity gamepadJumpButton;
        public Entity mouseSensitivitySlider;
        public Entity stickSensitivitySlider;
        public Entity invertYButton;
        public Entity resetButton;              // optional: every key back to the team's defaults
        public Entity hintText;                 // optional: a UIText line for "Press a key" and the Swap question

        // One rebind button: which action, which column (control scheme) and which part.
        private struct RowDef
        {
            public readonly string Action, Scheme, Part;
            public RowDef(string action, string scheme, string part) { Action = action; Scheme = scheme; Part = part; }
        }

        // In the order of the button fields above.
        private static readonly RowDef[] kRows =
        {
            new RowDef("Player/Move", "Keyboard&Mouse", "Up"),
            new RowDef("Player/Move", "Keyboard&Mouse", "Down"),
            new RowDef("Player/Move", "Keyboard&Mouse", "Left"),
            new RowDef("Player/Move", "Keyboard&Mouse", "Right"),
            new RowDef("Player/Jump", "Keyboard&Mouse", ""),
            new RowDef("Player/Jump", "Gamepad", ""),
        };

        private UICanvas canvas;
        private Entity[] rowEntities;           // per row: its button entity (its parent holds the row's name)
        private UIButton[] buttons;
        private UIText[] labels;
        private InputBinding[] bindings;        // per row: the binding it changes (null: none found)
        private UISlider mouseSlider, stickSlider;
        private UIButton invertButton, reset;
        private UIText invertLabel, hint;

        // A button's text, and its own colour, which goes dark while the button is hovered or
        // pressed (see Contrast).
        private struct Tinted
        {
            public UIButton Button;
            public UIText Label;
            public Color Normal;
        }
        private Tinted[] tinted;
        private static readonly Color kDarkText = new Color(0.23f, 0.10f, 0.03f);   // the menu's dark brown
        private int waiting = -1;               // the row listening for a key, or -1
        private bool wasVisible;

        // "Swap?": the row asking, the key it would get, and the key it has now (which the other
        // binding would get). swapRow -1 = not asking.
        private int swapRow = -1;
        private string swapKey = "", swapOldKey = "";

        private T Component<T>(Entity entity) where T : class
        {
            return entity == null ? null : entity.GetComponent<T>();
        }

        public override void OnCreate()
        {
            canvas = Component<UICanvas>(optionsCanvasEntity);
            rowEntities = new Entity[] { forwardButton, backwardButton, leftButton,
                                         rightButton, jumpButton, gamepadJumpButton };
            buttons = new UIButton[kRows.Length];
            labels = new UIText[kRows.Length];
            bindings = new InputBinding[kRows.Length];
            for (int i = 0; i < kRows.Length; ++i)
            {
                buttons[i] = Component<UIButton>(rowEntities[i]);
                labels[i] = Component<UIText>(rowEntities[i]);
                if (buttons[i] == null || labels[i] == null)
                    Log.Warning("KeybindOptions: binding " + i + " needs an assigned button with UIText.");
                bindings[i] = FindBinding(kRows[i]);
            }
            mouseSlider = Component<UISlider>(mouseSensitivitySlider);
            stickSlider = Component<UISlider>(stickSensitivitySlider);
            invertButton = Component<UIButton>(invertYButton);
            invertLabel = Component<UIText>(invertYButton);
            reset = Component<UIButton>(resetButton);
            hint = Component<UIText>(hintText);
            tinted = new Tinted[kRows.Length + 2];
            for (int i = 0; i < kRows.Length; ++i)
                tinted[i] = MakeTinted(buttons[i], labels[i]);
            tinted[kRows.Length] = MakeTinted(invertButton, invertLabel);
            tinted[kRows.Length + 1] = MakeTinted(reset, Component<UIText>(resetButton));
            Configure(mouseSlider);
            Configure(stickSlider);
            if (canvas == null)
                Log.Warning("KeybindOptions: assign Options Canvas.");
            Refresh();
        }

        // The row's binding: the action's first binding in the row's scheme that has the row's
        // key (its part, for a composite). Found once; the player's rebinds don't change it.
        private static InputBinding FindBinding(RowDef row)
        {
            InputAction action = InputActions.FindAction(row.Action);
            foreach (InputBinding binding in action.Bindings)
            {
                if (binding.ControlScheme != row.Scheme || binding.IsAnalog) continue;
                if (row.Part.Length == 0 ? !binding.IsComposite : System.Array.IndexOf(binding.Parts, row.Part) >= 0)
                    return binding;
            }
            Log.Warning("KeybindOptions: " + row.Action + " has no " + row.Scheme + " key"
                        + (row.Part.Length > 0 ? " for " + row.Part : "") + " to rebind.");
            return null;
        }

        // The label's colour from the scene is its normal colour (white on these buttons).
        private static Tinted MakeTinted(UIButton button, UIText label)
        {
            Tinted t = new Tinted();
            t.Button = button;
            t.Label = label;
            t.Normal = label != null ? label.Color : Color.White;
            return t;
        }

        // The buttons turn light grey while hovered or pressed (their UIButton colours), and white
        // text on light grey is hard to read. It matters most on "Swap?", which appears under the
        // mouse that just clicked. So the text goes dark brown in those two states. (Unity would
        // change the Button's Highlighted colour instead: here that is the prefab plus its copies
        // in all 5 scenes, so the script does it.)
        private void Contrast()
        {
            foreach (Tinted t in tinted)
            {
                if (t.Button == null || t.Label == null) continue;
                UIState state = t.Button.State;
                t.Label.Color = state == UIState.Hovered || state == UIState.Pressed ? kDarkText : t.Normal;
            }
        }

        private void Configure(UISlider slider)
        {
            if (slider == null) return;
            slider.MinValue = 0.1f;
            slider.MaxValue = 10f;
            slider.WholeNumbers = false;
        }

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
            if (!wasVisible) { Refresh(); SetHint(""); wasVisible = true; }
            Contrast();   // first, so the early returns below can't skip it

            // Asking "Swap?": Enter (A on a pad) or a click on that button swaps; Backspace (B)
            // keeps the old key. So does a click anywhere else, which carries on below, so a
            // click on another row starts that row's rebind. (A click counts on the mouse button's
            // release, the same frame WasClicked is true.) Esc isn't used: it closes the menu,
            // which keeps the old key anyway. The key that caused the question was pressed on an
            // earlier frame, so it can't answer it by itself.
            if (swapRow >= 0)
            {
                if ((buttons[swapRow] != null && buttons[swapRow].WasClicked)
                    || Input.IsPressed(KeyCode.Enter) || Input.IsPressed(KeyCode.KPEnter)
                    || Input.IsPressed(KeyCode.GamepadA))
                {
                    Swap();
                    return;
                }
                if (Input.IsPressed(KeyCode.Backspace) || Input.IsPressed(KeyCode.GamepadB))
                {
                    CancelSwap("Kept " + swapOldKey + ".");
                    return;
                }
                if (Input.IsReleased(KeyCode.MouseLeft))
                    CancelSwap("Kept " + swapOldKey + ".");
            }

            for (int i = 0; i < buttons.Length; ++i)
            {
                if (buttons[i] == null || !buttons[i].WasClicked || bindings[i] == null) continue;
                // No mouse buttons: the click that started it would otherwise bind itself, and
                // mouse clicks stay for the menu. Only the row's scheme's devices count, so the
                // gamepad column takes only pad buttons. Escape cancels.
                if (!InputRebind.Start(bindings[i], kRows[i].Part, false)) continue;
                waiting = i;
                Refresh();
                if (labels[i] != null) labels[i].Text = "Press key...";
                SetHint("Press the new key for " + RowName(i) + ". Esc cancels.");
                return;
            }

            if (waiting >= 0)
            {
                InputRebind.State state = InputRebind.CurrentState;
                if (state == InputRebind.State.Listening) return;
                int row = waiting;
                waiting = -1;
                Refresh();
                if (state != InputRebind.State.Done)
                {
                    SetHint("");
                    return;
                }
                string key = InputRebind.Result;
                if (InputRebind.Conflict.Length > 0)
                {
                    // Someone else has this key: ask before changing anything. Two directions of
                    // Move on one key would cancel out, and two actions on one key both happen.
                    swapRow = row;
                    swapKey = key;
                    swapOldKey = bindings[row].GetKeyText(kRows[row].Part);
                    if (labels[row] != null) labels[row].Text = "Swap?";
                    // Three short lines, so it fits the hint box: what clashes, then the key that
                    // swaps and the key that keeps, highlighted. A pad row names the pad's buttons.
                    // (A click anywhere else also keeps it; that needs no line.)
                    bool pad = kRows[row].Scheme == "Gamepad";
                    SetHint(key + " is already " + ConflictName() + ".\n"
                            + "Swap them: press " + KeyHint(pad ? "A" : "Enter") + " or click Swap?\n"
                            + "Keep " + swapOldKey + ": press " + KeyHint(pad ? "B" : "Backspace"));
                    return;
                }
                if (!bindings[row].ApplyOverride(key, kRows[row].Part))
                {
                    Log.Warning("KeybindOptions: could not rebind " + kRows[row].Action + " to " + key);
                    SetHint("");
                    return;
                }
                // Saved now, not when the menu closes: Esc, a scene change or a crash would
                // otherwise lose the new key.
                InputActions.SaveBindingOverrides();
                Refresh();
                SetHint(RowName(row) + " is " + key + ".");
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

        // "Swap?" was answered yes: this row takes the new key, the other binding takes this
        // row's old one. Both are rebinds, saved together.
        private void Swap()
        {
            int row = swapRow;
            string other = ConflictName();
            swapRow = -1;
            if (!bindings[row].ApplyOverride(swapKey, kRows[row].Part) || !InputRebind.SwapWithConflict(swapOldKey))
            {
                Log.Warning("KeybindOptions: could not swap " + swapKey + " and " + swapOldKey + " between " + kRows[row].Action + " and " + other);
                SetHint("");
            }
            else
            {
                InputActions.SaveBindingOverrides();
                SetHint("Swapped: " + RowName(row) + " is " + swapKey + ", " + other + " is " + swapOldKey + ".");
            }
            Refresh();
        }

        // Not swapping after all: nothing changed, so only the label and the hint go back.
        private void CancelSwap(string message)
        {
            if (swapRow < 0) return;
            swapRow = -1;
            Refresh();
            SetHint(message);
        }

        private void StopWaiting()
        {
            CancelSwap("");
            if (waiting < 0) return;
            InputRebind.Cancel();
            waiting = -1;
            Refresh();
            SetHint("");
        }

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

        // The row's name as the player sees it: the label the button sits in ("Forward").
        private string RowName(int row)
        {
            Entity parent = rowEntities[row] != null ? rowEntities[row].Transform.Parent : null;
            UIText label = Component<UIText>(parent);
            string name = label != null ? (label.Text ?? "").Trim() : "";
            return name.Length > 0 ? name : kRows[row].Action.Substring(kRows[row].Action.IndexOf('/') + 1);
        }

        // Who already has the key: a row's name when it is one of the rows ("Backward"), else the
        // action and part without the map ("ShoulderLeft", "Move Down").
        private string ConflictName()
        {
            for (int i = 0; i < kRows.Length; ++i)
                if (bindings[i] != null && bindings[i].Id == InputRebind.ConflictBindingId && kRows[i].Part == InputRebind.ConflictPart)
                    return RowName(i);
            string conflict = InputRebind.Conflict;
            return conflict.Substring(conflict.IndexOf('/') + 1).Replace('/', ' ');
        }

        private void Refresh()
        {
            for (int i = 0; i < kRows.Length; ++i)
                if (labels[i] != null) labels[i].Text = bindings[i] != null ? bindings[i].GetKeyText(kRows[i].Part) : "-";
            if (mouseSlider != null) mouseSlider.Value = InputSettings.MouseSensitivity;
            if (stickSlider != null) stickSlider.Value = InputSettings.StickSensitivity;
            if (invertLabel != null) invertLabel.Text = InputSettings.InvertY ? "On" : "Off";
        }

        public override void OnDestroy()
        {
            if (waiting >= 0) InputRebind.Cancel();   // a scene change while listening: let the key go
        }
    }
}
