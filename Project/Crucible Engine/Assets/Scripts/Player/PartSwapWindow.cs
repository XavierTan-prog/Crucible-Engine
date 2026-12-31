/*************************************************************************
* \file:         PartSwapWindow.cs
* \author:       <your name>
* \par:          Email: <your email>
* \date          28 November 2026
* \version       1.1 (Hugo: ShowSelection, the "1/3" counter and the
*                one-line key prompts; long names shrink to one line, stats never
*                wrap: FitLongText)
* \brief         One part card of the part swap UI. Goes on the root entity of
*                the PartSwapWindow prefab (the two screen-space windows under
*                PartSwapHUD/RAnchor and /LAnchor) and of the PartSwapWorldSpace
*                prefab (the world-space card over a dropped part).
*
* \details
*    Expected children (found by name, anywhere under the root):
*
*        PartName, PartType, PartStatName, PartStat   UIText
*        PartIcon                                     UIImage
*        INTERACTABLE Background                      UIButton (optional)
*        Tooltip                                      UIText (optional): the key prompts
*                                                     on the world card (ShowSelection)
*
*    Two states, both about the root's UIRect:
*
*        Active     the UIRect is switched on: the card is drawn (with all of its
*                   children, which the layout skips while the root is off) and
*                   a click on the card swaps.
*        Inactive   the UIRect is switched off: nothing is drawn, nothing is
*                   clicked. This is the starting state (startActive = false).
*
*    Everything below is public so a script on another entity can drive the
*    card (MechPlayer does):
*
*        window.SetActive(true / false);
*        window.SetPartName("throwing_axe");     // shows the part id: THROWING AXE
*        window.SetPartType(MechPartKind.Arm);   // or any string
*        window.SetPartStatNames("Damage\nRange");
*        window.SetPartStats("50\n32m");
*        window.SetPartIcon(texture);            // null = the prefab's own artwork
*
*    or in one go:
*
*        window.ShowPart(def);        // name, type, stat names, stats and icon from a part
*        window.ShowEmpty();          // "-EMPTY-", icon alpha 0, no stat text
*        window.ShowSelection(0, 3);  // "HAMMER  < 1/3 >" and "[F] Swap   [Scroll] Cycle"
*                                     // (the keys are the player's own bindings);
*                                     // with one part: "HAMMER" and "[F] Swap" only
*
*    Clicking: the card listens to its own INTERACTABLE Background button
*    (OnButtonClicked), whatever the button's Action Id is, so the left and
*    right cards stay apart without sharing one id. A click calls
*    MechPlayer.CompletePartSwap(Socket), which swaps the highlighted dropped
*    part into the socket this card shows (Bind sets it). Only the screen-space
*    cards can be clicked: the engine's world-space canvases ignore the mouse.
*
*    Icons come from the MechHud on the "Player HUD" entity (its public icon
*    textures), so they are assigned in one place. A part with no icon there
*    keeps the prefab's own icon.
*
**************************************************************************/
using System;
using System.Text;

namespace Crucible.Scripts
{
    public sealed class PartSwapWindow : EntityScript
    {
        /// <summary>Tick to start Active; the scene starts every card Inactive.</summary>
        public bool startActive = false;
        /// <summary>The entity carrying MechHud, where the part icon textures are assigned.</summary>
        public string hudEntityName = "Player HUD";
        // --- Selection prompts (world card only; ShowSelection, called by MechPlayer) --------- //
        // Rich text: <color> and <b> work. The key is white, its action the Tooltip's own yellow,
        // so the key reads like a key cap. An empty prompt leaves the Tooltip as the prefab wrote it.
        // {0} is the key the action is bound to right now, so a rebind shows here too (KeyLabel).
        // {1} in swapPrompt is the key that scraps the part (MechPlayer.Scrap.cs puts that line in).
        /// <summary>The Tooltip whenever a part is highlighted.</summary>
        public string swapPrompt = "<color=#FFFFFF>[{0}]</color> Swap";
        /// <summary>Added after swapPrompt, on the same line, while two or more parts are in reach.</summary>
        public string cyclePrompt = "<color=#FFFFFF>[{0}]</color> Cycle";
        /// <summary>After the part name while two or more parts are in reach: {0} = this part (from 1), {1} = how many.</summary>
        public string counterFormat = "  <color=#FFFFFF>< {0}/{1} ></color>";
        /// <summary>The Tooltip's text size for the prompts. 0 keeps the prefab's (20, which fits only "Press F to Swap!").</summary>
        public float promptFontSize = 16f;
        /// <summary>The Tooltip's width for the prompts, grown to the LEFT so it stays inside the card's right edge. 0 keeps the prefab's (171).</summary>
        public float promptWidth = 230f;
        /// <summary>How small a long name ("GIANT ROCK ON A ROPE  &lt; 1/3 &gt;") may shrink to stay on one line. The prefab's size is the largest.</summary>
        public float nameMinFontSize = 12f;
        /// <summary>The mech whose Interact and CyclePart actions the prompts name (the world card is not bound to one).</summary>
        public string playerName = "Player";

        /// <summary>What PartName reads for a socket with nothing in it.</summary>
        public const string EmptyName = "-EMPTY-";

        const string NameChild = "PartName";
        const string TypeChild = "PartType";
        const string StatNameChild = "PartStatName";
        const string StatChild = "PartStat";
        const string IconChild = "PartIcon";
        const string ButtonChild = "INTERACTABLE Background";
        const string TooltipChild = "Tooltip";

        /// <summary>Active: the root UIRect is on and a click swaps.</summary>
        public bool IsActive { get; private set; }
        /// <summary>The socket this card shows and swaps into (set by Bind).</summary>
        public MechSocket Socket { get; private set; }

        /// <summary>Raised when the card is clicked while Active (after the swap was asked for).</summary>
        public event Action<PartSwapWindow> Pressed;

        MechPlayer player;
        bool ready;
        UIText nameText, typeText, statNameText, statText, tooltipText;
        string shownName = EmptyName;           // PartName without the counter, so the counter can be redrawn
        int selectionIndex = -1, selectionCount = -1;   // what ShowSelection last drew (-1: nothing yet)
        bool promptLayoutDone;
        string swapKey = "F", cycleKey = "Scroll";      // the prompts' {0}; null: the action has no key
        string scrapKey = "F";                          // {1}
        MechPlayer promptPlayer;                        // whose actions they are
        float nextKeyCheck;                             // when ShowSelection looks at the bindings again
        string clickPrompt;                             // the prefab's text for the mouse
        bool clickIsPad;
        UIImage iconImage;
        Entity button;
        Texture defaultIcon;
        Color defaultIconColour = Color.White;
        MechHud hud;
        int hudSearches;

        public override void OnCreate()
        {
            EnsureReady();
            SetActive(startActive);
        }

        // Lazily too: another script may drive the card before this one's OnCreate has run.
        void EnsureReady()
        {
            if (ready) return;
            ready = true;
            nameText = TextOf(NameChild);
            typeText = TextOf(TypeChild);
            statNameText = TextOf(StatNameChild);
            statText = TextOf(StatChild);
            tooltipText = TextOf(TooltipChild);
            FitLongText();
            Entity icon = Entity.FindChild(IconChild);
            iconImage = icon != null ? icon.GetComponent<UIImage>() : null;
            if (iconImage != null)
            {
                defaultIcon = iconImage.Texture;
                defaultIconColour = iconImage.Color;
            }
            button = Entity.FindChild(ButtonChild);
        }

        // How text longer than its box behaves, set here rather than in the prefabs (a prefab change
        // only reaches the game once every scene holding a copy is opened and saved again).
        void FitLongText()
        {
            // The name: one line, shrunk until it fits (best fit), so the "< 1/3 >" counter never
            // drops to a second line under a long name. Wrap off, or best fit would rather break
            // the name in two than shrink it. The prefab's size stays the largest it is drawn at.
            if (nameText != null)
            {
                nameText.MaxFontSize = nameText.FontSize;
                nameText.MinFontSize = nameMinFontSize < nameText.FontSize ? nameMinFontSize : nameText.FontSize;
                nameText.Wrap = false;
                nameText.BestFit = true;
            }
            // The stats: each label and value is one line, so the two columns stay in line row for
            // row. A wrapped value ("10.47 / m/s") pushed every row under it down a line. A long
            // value now runs past its column to the right, into the gap before the icon.
            if (statNameText != null) statNameText.Wrap = false;
            if (statText != null) statText.Wrap = false;
        }

        UIText TextOf(string childName)
        {
            Entity child = Entity.FindChild(childName);
            return child != null ? child.GetComponent<UIText>() : null;
        }

        // ---------------------------------------------------------------------------- //
        // Active / Inactive
        // ---------------------------------------------------------------------------- //

        /// <summary>Active switches the root UIRect on (the card and its children show); Inactive switches it off.</summary>
        public void SetActive(bool active)
        {
            EnsureReady();
            IsActive = active;
            Entity.SetEnabled<UIRect>(active);
        }

        /// <summary>Which socket this card represents, and who to ask when it is clicked.</summary>
        public void Bind(MechPlayer owner, MechSocket socket)
        {
            player = owner;
            Socket = socket;
            NameClick();
        }

        public override void OnUpdate(float deltaTime)
        {
            if (IsActive && player != null && MenuPad.InUse != clickIsPad) NameClick();
        }

        // "Click to swap!", or the pad's button, which can't be changed. Only the cards that are clicked (Bind).
        void NameClick()
        {
            EnsureReady();
            if (tooltipText == null) return;
            if (clickPrompt == null) clickPrompt = tooltipText.Text;
            clickIsPad = MenuPad.InUse;
            tooltipText.Text = clickIsPad ? "A to swap!" : clickPrompt;
        }

        // ---------------------------------------------------------------------------- //
        // Content
        // ---------------------------------------------------------------------------- //

        /// <summary>PartName takes after the part id: "throwing_axe" reads THROWING AXE. Null or empty reads -EMPTY-.</summary>
        public void SetPartName(string partId)
        {
            EnsureReady();
            shownName = string.IsNullOrEmpty(partId) ? EmptyName : partId.Replace('_', ' ').ToUpperInvariant();
            if (nameText != null) nameText.Text = shownName;
            selectionIndex = selectionCount = -1;   // the counter went with the old text: ShowSelection redraws it
        }

        /// <summary>The part's name, in its rarity's colour (WeaponRarity.cs).</summary>
        public void SetPartName(PartData def)
        {
            SetPartName(def != null ? def.Id : null);
            shownName = InRarityColour(WeaponRarity.Of(def), shownName);
            if (nameText != null) nameText.Text = shownName;
        }

        static string InRarityColour(RarityTier rarity, string text)
        {
            if (rarity == null) return text;
            Color c = rarity.Colour;
            return "<color=#" + Hex(c.R) + Hex(c.G) + Hex(c.B) + ">" + text + "</color>";
        }

        static string Hex(float channel) { return ((int)Math.Round(MechMath.Clamp01(channel) * 255f)).ToString("X2"); }

        /// <summary>PartType: any text, e.g. "SHOULDER".</summary>
        public void SetPartType(string type)
        {
            EnsureReady();
            if (typeText != null) typeText.Text = type ?? string.Empty;
        }

        public void SetPartType(MechPartKind kind) { SetPartType(kind.ToString().ToUpperInvariant()); }

        /// <summary>PartStatName: one stat name per line ("Damage\nMag size\n..."), lined up with PartStat.</summary>
        public void SetPartStatNames(string names)
        {
            EnsureReady();
            if (statNameText != null) statNameText.Text = names ?? string.Empty;
        }

        /// <summary>The stat names of a part (Damage, Mag size, Fire rate, Reload, Range ...; a head / torso / legs shows Health, Speed, Ability ...).</summary>
        public void SetPartStatNames(PartData def)
        {
            string names, values;
            BuildStats(def, out names, out values);
            SetPartStatNames(names);
        }

        /// <summary>PartStat: one value per line, lined up with PartStatName.</summary>
        public void SetPartStats(string values)
        {
            EnsureReady();
            if (statText != null) statText.Text = values ?? string.Empty;
        }

        public void SetPartStats(PartData def)
        {
            string names, values;
            BuildStats(def, out names, out values);
            SetPartStats(values);
        }

        /// <summary>PartIcon: this texture, fully opaque. Null puts the prefab's own artwork back.</summary>
        public void SetPartIcon(Texture icon)
        {
            EnsureReady();
            if (iconImage == null) return;
            if (icon != null)
            {
                iconImage.Texture = icon;
                iconImage.Color = Color.White;
            }
            else
            {
                iconImage.Texture = defaultIcon;
                iconImage.Color = defaultIconColour;
            }
        }

        /// <summary>The part's icon, from MechHud's textures.</summary>
        public void SetPartIcon(PartData def) { SetPartIcon(IconFor(def)); }

        /// <summary>PartIcon invisible (alpha 0), keeping its texture and tint.</summary>
        public void HidePartIcon()
        {
            EnsureReady();
            if (iconImage == null) return;
            Color c = iconImage.Color;
            iconImage.Color = new Color(c.R, c.G, c.B, 0f);
        }

        /// <summary>Everything from one part: name, type, stat names, stats and icon. Null shows the empty card.</summary>
        public void ShowPart(PartData def)
        {
            if (def == null) { ShowEmpty(); return; }
            SetPartName(def);
            SetPartType(def.Kind);
            SetPartStatNames(def);
            SetPartStats(def);
            SetPartIcon(def);
        }

        /// <summary>A socket with no part: "-EMPTY-", the icon at alpha 0, no stat text (and no type).</summary>
        public void ShowEmpty() { ShowEmptyCard(null); }

        /// <summary>As ShowEmpty, with the socket's kind in PartType ("SHOULDER") so the player sees what the slot is.</summary>
        public void ShowEmpty(MechPartKind kind) { ShowEmptyCard(kind.ToString().ToUpperInvariant()); }

        /// <summary>
        /// Which of the parts in reach this card shows: index from 0, count = how many. With two or
        /// more, PartName gets the counter ("HAMMER  &lt; 1/3 &gt;") and the Tooltip both prompts on one
        /// line ("[F] Swap   [Scroll] Cycle"); with one, the plain name and swapPrompt only, because
        /// scrolling would do nothing. Writes only when something changed, so it is free to call
        /// every frame. Call it after ShowPart: a new name drops the old counter.
        /// </summary>
        public void ShowSelection(int index, int count)
        {
            EnsureReady();
            bool keysChanged = RefreshPromptKeys();
            if (index == selectionIndex && count == selectionCount && !keysChanged) return;
            selectionIndex = index;
            selectionCount = count;
            bool several = count > 1;

            if (nameText != null)
                nameText.Text = several && !string.IsNullOrEmpty(counterFormat)
                    ? shownName + string.Format(counterFormat, index + 1, count)
                    : shownName;

            if (tooltipText == null || string.IsNullOrEmpty(swapPrompt)) return;
            FitPromptLayout();
            string text = PromptFor(swapPrompt, swapKey).Replace("{1}", KeyNames.Full(scrapKey));
            string cycle = several ? PromptFor(cyclePrompt, cycleKey) : string.Empty;
            if (text.Length > 0 && cycle.Length > 0) text += "   ";
            tooltipText.Text = text + cycle;
        }

        // The prompt with its key, or nothing while the action has no key: it could not be used.
        static string PromptFor(string prompt, string key)
        {
            return string.IsNullOrEmpty(prompt) || key == null ? string.Empty : prompt.Replace("{0}", KeyNames.Full(key));
        }

        // Twice a second, not every frame: each look builds strings, and a key only changes in a menu
        // or when the player moves between the keyboard and a pad. True when a prompt must be redrawn.
        bool RefreshPromptKeys()
        {
            float now = Time.ElapsedTime;
            if (now < nextKeyCheck) return false;
            nextKeyCheck = now + 0.5f;

            if (promptPlayer == null || !promptPlayer.Entity.IsAlive)
            {
                Entity found = Entity.Find(playerName);
                promptPlayer = player != null ? player : found != null ? found.GetComponent<MechPlayer>() : null;
                if (promptPlayer == null) return false;
            }
            string swap = KeyLabel(promptPlayer.interactInput, swapKey);
            string cycle = KeyLabel(promptPlayer.cyclePartInput, cycleKey);
            string scrap = KeyLabel(promptPlayer.ScrapAction, scrapKey);
            if (swap == swapKey && cycle == cycleKey && scrap == scrapKey) return false;
            swapKey = swap;
            scrapKey = scrap;
            cycleKey = cycle;
            return true;
        }

        // One short name for the action's keys: "Scroll" while the wheel does it both ways (next and
        // previous part), else its first key.
        // An action with nothing on the device in use (CyclePart has no pad button) names its other
        // device's key. Null: every binding is unbound. An empty Inspector field keeps the old label.
        // Public because the HUD's pods name their keys the same way (MechHud).
        public static string KeyLabel(InputActionReference reference, string current)
        {
            return reference == null ? current : KeyLabel(reference.Action, current);
        }

        // The same for an action that is not picked in the Inspector.
        public static string KeyLabel(InputAction action, string current)
        {
            if (action == null) return current;
            InputBinding[] bindings = action.Bindings;
            return KeyLabel(bindings, InputActions.CurrentControlScheme) ?? KeyLabel(bindings, null);
        }

        static string KeyLabel(InputBinding[] bindings, string scheme)
        {
            string first = null;
            foreach (InputBinding binding in bindings)
            {
                if (binding.IsAnalog || (scheme != null && binding.ControlScheme != scheme)) continue;
                string label = null;
                string modifiers = "";
                bool up = false, down = false, left = false, right = false;
                foreach (string part in binding.IsComposite ? binding.Parts : new[] { "" })
                {
                    KeyCode key = binding.GetKey(part);
                    if (key == KeyCode.Unknown) continue;
                    string text = binding.GetKeyText(part);   // with its modifiers: "Ctrl+K"
                    if (key == KeyCode.MouseScrollUp) up = true;
                    if (key == KeyCode.MouseScrollDown) down = true;
                    if (key == KeyCode.GamepadDpadLeft) left = true;
                    if (key == KeyCode.GamepadDpadRight) right = true;
                    modifiers = text.Substring(0, text.LastIndexOf('+') + 1);
                    label = label == null ? text : label + "/" + text;
                }
                // One direction alone keeps its own name: the other may be another action's key.
                if (up && down) return modifiers + "Scroll";
                if (left && right) return "GamepadDpad";
                if (first == null) first = label;
            }
            return first;
        }

        // The prefab's Tooltip (171 wide, size 20) was made for "Press F to Swap!" alone; both prompts
        // on one line need it wider and a little smaller. Done from here, once, rather than in the
        // prefab, because a prefab change only reaches the game after every scene with a copy (8 of
        // them) is opened and saved again. Grown to the left: the right edge is the card's edge.
        void FitPromptLayout()
        {
            if (promptLayoutDone) return;
            promptLayoutDone = true;
            if (promptFontSize > 0f) tooltipText.FontSize = promptFontSize;
            UIRect rect = tooltipText.Entity.GetComponent<UIRect>();
            if (rect == null || promptWidth <= 0f) return;
            Vector2 size = rect.Size;
            Vector2 position = rect.Position;
            // The pivot is the centre (0.5), so keeping the right edge moves the centre left by half the growth.
            rect.Position = new Vector2(position.X - (promptWidth - size.X) * 0.5f, position.Y);
            rect.Size = new Vector2(promptWidth, size.Y);
        }

        void ShowEmptyCard(string type)
        {
            SetPartName((string)null);
            SetPartType(type);
            SetPartStatNames(string.Empty);
            SetPartStats(string.Empty);
            HidePartIcon();
        }

        // ---------------------------------------------------------------------------- //
        // Click: the swap
        // ---------------------------------------------------------------------------- //

        public override void OnButtonClicked(Entity clicked)
        {
            EnsureReady();
            if (!IsActive || button == null || clicked != button) return;
            if (player != null) player.CompletePartSwap(Socket);
            if (Pressed != null) Pressed(this);
        }

        // ---------------------------------------------------------------------------- //
        // Icons and stats
        // ---------------------------------------------------------------------------- //

        // MechHud's icon textures (assigned once, on the Player HUD). Same mapping as MechHud.
        Texture IconFor(PartData def)
        {
            if (def == null) return null;
            if (hud == null && hudSearches < 3)
            {
                hudSearches++;
                Entity hudEntity = Entity.Find(hudEntityName);
                hud = hudEntity != null ? hudEntity.GetComponent<MechHud>() : null;
            }
            if (hud == null) return null;
            if (def.IsWeapon)
            {
                switch (def.Id)
                {
                    case "sword":          return hud.iconSword;
                    case "mace":           return hud.iconMace;
                    case "throwing_axe":   return hud.iconThrowingAxe;
                    case "small_crossbow":
                    case "blaster":        return hud.iconCrossbowArm;
                    case "large_crossbow": return hud.iconLargeCrossbow;
                    case "cannon":         return hud.iconCannon;
                    default:               return null;
                }
            }
            return hud.AbilityIconFor(def);   // the ability's own icon, else the slot's
        }

        // Stat names and values, one per line and lined up. Short on purpose: the value column is narrow.
        // A line only appears when the part has that stat. The PartStatName box fits about seven lines.
        static void BuildStats(PartData def, out string names, out string values)
        {
            names = values = string.Empty;
            if (def == null) return;
            var n = new StringBuilder();
            var v = new StringBuilder();
            Action<string, string> add = (label, value) =>
            {
                if (n.Length > 0) { n.Append('\n'); v.Append('\n'); }
                n.Append(label);
                v.Append(value);
            };

            RarityTier rarity = WeaponRarity.Of(def);
            if (rarity != null) add("Rarity", InRarityColour(rarity, rarity.Name));
            if (def.IsWeapon)
            {
                if (def.Health > 0f) add("Health", "+" + Num(def.Health));
                if (def.Damage > 0f)
                {
                    // Per bullet; an attack that fires several says how many ("25 x 6": a shotgun's pellets).
                    int bullets = 1;
                    if (def.Bullet != null)
                    {
                        var weapon = new MechWeapon(def);
                        bullets = Math.Max(1, def.Bullet.BulletsPerAttack(WeaponMechanic.AmmoFor(weapon, WeaponMechanic.ShotsFor(weapon))));
                    }
                    add("Damage", bullets > 1 ? Num(def.Damage) + " x " + bullets : Num(def.Damage));
                }
                if (def.SplashDamage > 0f) add("Splash", Num(def.SplashDamage));
                if (def.Magazine > 0)      add("Mag size", def.Magazine.ToString());
                if (def.FireRate > 0f)     add("Fire rate", Num(def.FireRate) + "/s");
                if (def.Reload > 0f)       add("Reload", Num(def.Reload) + "s");
                if (def.RangeGolems > 0f)  add("Range", Num(def.Range) + "m");
                if (def.Speed != 0f)       add("Move", Signed(def.Speed) + "%");
            }
            else
            {
                if (def.Health > 0f) add("Health", "+" + Num(def.Health));
                if (def.Speed != 0f)
                {
                    // Legs set a speed in m/s; every other part is a percentage on the mech's speed.
                    if (def.Kind == MechPartKind.Legs) add("Speed", Num(def.Speed) + " m/s");
                    else add("Move", Signed(def.Speed) + "%");
                }
                if (def.Ability != MechAbilityKind.None)
                {
                    add("Ability", AbilityName(def.Ability));
                    if (def.AbilityPower > 0f) add("Power", AbilityPower(def));
                    if (def.AbilityDuration > 0f) add("Duration", Num(def.AbilityDuration) + "s");
                    if (def.AbilityCooldown > 0f) add("Cooldown", Num(def.AbilityCooldown) + "s");
                }
            }
            names = n.ToString();
            values = v.ToString();
        }

        static string AbilityName(MechAbilityKind kind)
        {
            switch (kind)
            {
                case MechAbilityKind.Heal:      return "Heal";
                case MechAbilityKind.DamageAmp: return "Dmg Amp";
                case MechAbilityKind.Jump:      return "Jump";
                case MechAbilityKind.Spin:      return "Spin";
                case MechAbilityKind.SpeedBoost: return "Speed Boost";
                case MechAbilityKind.Dome:      return "Dome Shield";
                default:                        return string.Empty;
            }
        }

        // What AbilityPower means depends on the ability (see MechAbilityKind).
        static string AbilityPower(PartData def)
        {
            switch (def.Ability)
            {
                case MechAbilityKind.Heal:      return Num(def.AbilityPower) + "%/s";
                case MechAbilityKind.DamageAmp: return "+" + Num(def.AbilityPower) + "%";
                case MechAbilityKind.Jump:      return Num(def.AbilityPower) + " golem";
                case MechAbilityKind.Spin:      return Num(def.AbilityDuration) + " s";
                case MechAbilityKind.SpeedBoost: return "+" + Num(def.AbilityPower) + "% speed";
                case MechAbilityKind.Dome:      return Num(def.AbilityPower) + "m radius";
                default:                        return Num(def.AbilityPower);
            }
        }

        static string Num(float value) { return value.ToString("0.##"); }
        static string Signed(float value) { return (value > 0f ? "+" : string.Empty) + Num(value); }
    }
}
