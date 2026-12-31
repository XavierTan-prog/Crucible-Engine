/*************************************************************************
* \file:         MechHud.cs
* \author:       Tok Duan Jie Nelson
* \par:          Email: t.duanjienelson@digipen.edu
* \date          7 November 2026
* \version       1.0
* \brief         The player's combat HUD. Port of the Unity HUD scripts:
*                MechHealthHud (health bar, white track, low tint),
*                MechWeaponsHud + WeaponsHudPod (ammo, key, cooldown sweep,
*                dimming), MechAbilitiesHud + AbilitiesHudPod (cooldown
*                counter and sweep), PlayerDamageVignette (low-health edges)
*                and MechLocomotionDebug (the ` toggled movement readout).
*
* \details
*    Goes on the ScreenSpace UICanvas entity. The layout lives in the scene
*    (Tools/SceneGen builds Unity's Combat HUD prefab layout and sprites);
*    this script finds its pieces by name under the canvas and only changes
*    sizes, colours, textures and text:
*
*        Health HUD/ Glow, Bar Back, Bar White, Bar Front, Health Label (optional)
*        Weapon Q|E|LMB|RMB/ Name, Key, Icon (+ child Sweep Line), Ammo
*        Ability Tab|Ctrl|Spc/ Key, Icon (+ child Sweep Line), Cooldown
*          (these names stay when the player changes a key; only the Key text follows)
*        Vignette Top|Bottom|Left|Right
*        Movement Debug
*        Cursor (the ring), Centre Dot (always at the screen centre; no script)
*
*    Icons: the part / ability Texture fields below (Unity: PartData.icon and
*    abilityIcon). A missing piece is skipped, so the layout can be edited.
*    The player is found by name (playerName) and must have a MechPlayer.
*
*    v1.1  Unity sprites and icons, glow, rising sweep line (HudCooldownSweep).
*    v1.2  The pods' Key texts are the player's own keys, also after a rebind.
*    v1.3  Weapon pods say "Left Click" and "Right Click", in the lower right corner (Hugo).
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class MechHud : EntityScript
    {
        public string playerName = "Player";

        // Health meter (MechHealthHud). Colours are hex "RRGGBB[AA]" (the Inspector cannot edit
        // Color fields); an empty or malformed value keeps the colour in brackets.
        public float lowHealthThreshold = 0.25f;
        public string healthBarColour = "4DF280";      // (0.3, 0.95, 0.5): Unity's healthyColor
        public string lowHealthBarColour = "FF4D40";   // (1, 0.3, 0.25): this HUD's low-health tint
        // Delayed-damage bar ("Bar White", Unity's whiteBar): holds the health just lost, then drains.
        public float trailingBarDelay = 1f;            // seconds without new damage before it drains (Unity 1)
        public float trailingBarDrainTime = 0.65f;     // seconds to drain to the real health (Unity 0.65)
        public string trailingBarColour = "FFFFFF";    // Unity's white BarWhite
        public Color healthyColor = new Color(0.3f, 0.95f, 0.5f);
        public Color lowHealthColor = new Color(1f, 0.3f, 0.25f);

        // Weapon / ability pods
        public float reloadDim = 0.75f;              // sprite and ammo multiplier while unavailable
        public float abilityCooldownAlpha = 0.5f;
        // A Spinner-set ability while its effect runs (its cooldown has not started): the icon goes
        // grey at this brightness, with no countdown and no sweep until the effect ends.
        public float abilityActiveGrey = 0.45f;
        public Color cooldownLineColor = new Color(1f, 0.93f, 0.6f, 1f);
        // Top of a weapon pod's Key text, in pixels from the pod's top: under the ammo, because "Right Click"
        // and a long weapon name do not fit in one row. 0 = where the layout has it.
        public float weaponKeyTop = 61f;

        // Low-health vignette (PlayerDamageVignette)
        public float vignetteStartsAtHealth = 0.5f;
        public float vignetteFullAtHealth = 0.01f;
        public float vignetteMaximumAlpha = 0.8f;
        public Color vignetteTint = new Color(0.65f, 0.015f, 0.015f);

        public bool showMovementDebug = false;       // ` (backquote) toggles it

        // Unity's PartData icons (Assets/Textures/HUD/PartIcons) and ability icons (AbilityIcons).
        public Texture iconSword;
        public Texture iconMace;
        public Texture iconThrowingAxe;
        public Texture iconCrossbowArm;
        public Texture iconLargeCrossbow;
        public Texture iconCannon;
        public Texture abilityIconHead;     // Golem Head: Heal
        public Texture abilityIconTorso;    // Golem Torso: Damage Amp
        public Texture abilityIconLegs;     // Golem / Fast Legs: Jump (Heavy Legs has none in Unity)
        // One icon per ABILITY, whatever part carries it. An empty one falls back to the part's slot icon above.
        public Texture abilityIconHeal;
        public Texture abilityIconDome;
        public Texture abilityIconDamageAmp;
        public Texture abilityIconSpin;
        public Texture abilityIconJump;
        public Texture abilityIconSpeedBoost;

        // Unity's LockOnCursor sprites: free camera, an automatically locked enemy, camera lock (Z).
        public Texture cursorFree;
        public Texture cursorLockOn;
        public Texture cursorCamLock;
        public bool showCursorWhenUnlocked = true;   // LockOnCursor.showAtScreenCenterWhenUnlocked
        public float cursorSize = 110f;              // the crosshair's width and height in reference pixels (1920 x 1080); 0 = as laid out in the prefab
        public float ringGlideTime = 0.15f;          // seconds the ring takes to slide to a new target, or back to the centre. 0 = jumps

        UIRect cursorRect;
        UIImage cursorImage;
        Color cursorBase;
        MechCombatTargets.Target ringTarget;         // what the ring is on (null = the screen centre)
        Vector2 ringPosition, glideFrom;
        float glideLeft;

        // LockOnCursor.LateUpdate: on the selected enemy's aim point while it is on screen, else the
        // screen centre. Camera lock outranks the automatic lock for the sprite.
        void RefreshCursor(float deltaTime)
        {
            if (cursorRect == null) return;
            MechTargetLock targeting = player.Targeting;
            Camera camera = Camera.Main;
            Vector2 size = Camera.ScreenSize;
            Vector2 position = Vector2.Zero;
            bool visibleTarget = false;
            if (targeting != null && !player.IsDead && targeting.CurrentTarget != null && camera != null && size.X > 0f && size.Y > 0f)
            {
                Vector2 screen; float depth;
                if (camera.WorldToScreenPoint(targeting.CurrentTarget.AimPosition, out screen, out depth)
                    && depth >= camera.NearClip && screen.X >= 0f && screen.Y >= 0f && screen.X <= size.X && screen.Y <= size.Y)
                {
                    // Screen pixels -> this canvas's reference pixels (UI::CanvasScale), relative to the centre.
                    float scale = Math.Min(size.X / 1920f, size.Y / 1080f);
                    if (scale > 0f) position = (screen - size * 0.5f) * (1f / scale);
                    visibleTarget = true;
                }
            }
            // On a change the ring slides over from where it is, fast at first, and is exactly on the
            // target once the time is up. A spring would always trail a running enemy.
            MechCombatTargets.Target shown = visibleTarget ? targeting.CurrentTarget : null;
            if (shown != ringTarget) { ringTarget = shown; glideFrom = ringPosition; glideLeft = ringGlideTime; }
            glideLeft = Math.Max(0f, glideLeft - deltaTime);
            float behind = ringGlideTime > 0f ? MechMath.Clamp01(glideLeft / ringGlideTime) : 0f;   // 1 = just changed, 0 = there
            ringPosition = position + (glideFrom - position) * (behind * behind);
            cursorRect.Position = ringPosition;
            if (cursorImage == null) return;
            cursorImage.Color = WithAlpha(cursorBase, visibleTarget || showCursorWhenUnlocked ? cursorBase.A : 0f);
            Texture wanted = targeting != null && targeting.IsHardLockMode ? cursorCamLock
                           : visibleTarget ? cursorLockOn : cursorFree;
            if (wanted != null && cursorImage.Texture != wanted) cursorImage.Texture = wanted;
        }

        Texture WeaponIcon(string partId)
        {
            switch (partId)
            {
                case "sword":          return iconSword;
                case "mace":           return iconMace;
                case "throwing_axe":   return iconThrowingAxe;
                case "small_crossbow":
                case "blaster":        return iconCrossbowArm;
                case "large_crossbow": return iconLargeCrossbow;
                case "cannon":         return iconCannon;
                default:               return null;
            }
        }

        /// <summary>The icon of a part's ability: the ability's own, else the part's slot icon.</summary>
        public Texture AbilityIconFor(PartData def)
        {
            if (def == null) return null;
            Texture icon = null;
            switch (def.Ability)
            {
                case MechAbilityKind.Heal:       icon = abilityIconHeal; break;
                case MechAbilityKind.Dome:       icon = abilityIconDome; break;
                case MechAbilityKind.DamageAmp:  icon = abilityIconDamageAmp; break;
                case MechAbilityKind.Spin:       icon = abilityIconSpin; break;
                case MechAbilityKind.Jump:       icon = abilityIconJump; break;
                case MechAbilityKind.SpeedBoost: icon = abilityIconSpeedBoost; break;
            }
            return icon != null ? icon : AbilityIcon(def.Id);
        }

        Texture AbilityIcon(string partId)
        {
            switch (partId)
            {
                case "golem_head":
                case "shield_head":   return abilityIconHead;    // placeholder icon until the set has art
                case "golem_torso": return abilityIconTorso;
                case "spinner_torso": return abilityIconTorso;
                case "golem_legs":
                case "fast_legs":
                case "big_ball_legs": return abilityIconLegs;    // placeholder
                default:            return null;
            }
        }

        sealed class Bar
        {
            public UIRect Rect; public UIImage Image; public Vector2 FullSize;
            public static Bar Find(Entity parent, string name)
            {
                Entity e = parent != null ? parent.FindChild(name) : null;
                if (e == null) return null;
                var bar = new Bar { Rect = e.GetComponent<UIRect>(), Image = e.GetComponent<UIImage>() };
                if (bar.Rect == null) return null;
                bar.FullSize = bar.Rect.Size;
                return bar;
            }
            public void SetFill(float amount) { Rect.Size = new Vector2(FullSize.X * MechMath.Clamp01(amount), FullSize.Y); }
        }

        sealed class Pod
        {
            public Entity Root;
            public UIText Name, Key, Ammo, Cooldown;
            public UIImage Icon;
            public Color IconBase, IconPlaceholder, AmmoBase, CooldownBase;
            public Bar Sweep, SweepLine;
            public float SweepTop;
            public float IconHeight;
            public Color LineBase;
            public MechWeapon Weapon;
            public MechAbility Ability;
            public MechSocket Socket;       // whose key the Key text names
            public string DefaultKey;       // the Key text if that key can't be looked up
        }

        MechPlayer player;
        float nextPlayerSearch;
        Entity healthGroup;
        UIImage barFront, barWhite;
        readonly MechTrailingBar trailing = new MechTrailingBar();
        /// <summary>The delayed-damage bar's state (QA reads it).</summary>
        public MechTrailingBar TrailingBar { get { return trailing; } }
        Bar barGlow;
        UIText healthLabel;
        UIText debugText;
        UIText controlsText;            // the help lines in the corner
        readonly List<Pod> pods = new List<Pod>();
        readonly Dictionary<string, Pod> podCache = new Dictionary<string, Pod>();
        int boundLoadout = -1;
        float nextKeyCheck;             // when RefreshKeys looks at the bindings again
        readonly List<UIImage> vignette = new List<UIImage>();

        bool healthVisible = true;

        public override void OnCreate()
        {
            healthGroup = Entity.FindChild("Health HUD");
            barFront = healthGroup?.FindChild("Bar Front")?.GetComponent<UIImage>();
            barWhite = healthGroup?.FindChild("Bar White")?.GetComponent<UIImage>();
            barGlow = Bar.Find(healthGroup, "Glow");
            healthLabel = TextOf(healthGroup, "Health Label");
            foreach (var side in new[] { "Top", "Bottom", "Left", "Right" })
            {
                Entity e = Entity.FindChild("Vignette " + side);
                UIImage image = e != null ? e.GetComponent<UIImage>() : null;
                if (image != null) vignette.Add(image);
            }
            debugText = TextOf(Entity, "Movement Debug");
            controlsText = TextOf(Entity, "Controls");
            Entity cursor = Entity.FindChild("Cursor");
            cursorRect = cursor != null ? cursor.GetComponent<UIRect>() : null;
            cursorImage = cursor != null ? cursor.GetComponent<UIImage>() : null;
            if (cursorRect != null && cursorSize > 0f) cursorRect.Size = new Vector2(cursorSize, cursorSize);
            cursorBase = cursorImage != null ? cursorImage.Color : Color.White;
            FindPlayer();
        }

        public override void OnUpdate(float deltaTime)
        {
            if (Input.IsPressed(KeyCode.GraveAccent)) showMovementDebug = !showMovementDebug;
            if (player == null)
            {
                // The player may be spawned after the HUD: keep looking, twice a second.
                if (Time.ElapsedTime >= nextPlayerSearch) { nextPlayerSearch = Time.ElapsedTime + 0.5f; FindPlayer(); }
                SetHealthVisible(false);
                return;
            }
            float now = Time.ElapsedTime;
            if (player.LoadoutVersion != boundLoadout) BindPods();
            RefreshHealth();
            foreach (var pod in pods) RefreshPod(pod, now);
            RefreshKeys(now);
            RefreshVignette();
            RefreshCursor(deltaTime);
            RefreshDebug();
        }

        void FindPlayer()
        {
            Entity found = Entity.Find(playerName);
            player = found != null ? found.GetComponent<MechPlayer>() : null;
            if (player == null || player.Health == null) { player = null; return; }   // not created yet
            boundLoadout = -1;   // bound on the next update, once the player has equipped its parts
        }

        // ---------------------------------------------------------------------------- //
        // Health: crop the green sprite (real health) over the white delayed-damage sprite,
        // which is cropped to the trailing ratio (MechTrailingBar); Bar Back shows the rest.
        // ---------------------------------------------------------------------------- //

        void RefreshHealth()
        {
            MechHealth health = player.Health;
            SetHealthVisible(!health.IsDead);
            float now = Time.ElapsedTime;
            trailing.Delay = Math.Max(0f, trailingBarDelay);
            trailing.DrainDuration = Math.Max(0.01f, trailingBarDrainTime);
            trailing.Observe(health.Current, health.Maximum, health.IsDead, now);
            trailing.Tick(now, Time.DeltaTime);
            float ratio = health.Normalized;

            healthyColor = MechMath.ColourOr(healthBarColour, healthyColor);
            lowHealthColor = MechMath.ColourOr(lowHealthBarColour, lowHealthColor);
            if (barFront != null)
            {
                barFront.HorizontalFill = ratio;
                barFront.Color = ratio <= lowHealthThreshold ? lowHealthColor : healthyColor;
            }
            if (barWhite != null)
            {
                barWhite.HorizontalFill = trailing.Trailing;
                barWhite.Color = MechMath.ColourOr(trailingBarColour, Color.White);
            }
            if (barGlow != null) barGlow.SetFill(ratio);
            if (healthLabel != null)
                healthLabel.Text = "HEALTH  " + (int)Math.Ceiling(health.Current) + " / " + (int)Math.Ceiling(health.Maximum);
        }

        void SetHealthVisible(bool visible)
        {
            if (healthGroup == null || visible == healthVisible) return;
            healthVisible = visible;
            healthGroup.SetActive(visible);
        }

        // ---------------------------------------------------------------------------- //
        // Weapon and ability pods
        // ---------------------------------------------------------------------------- //

        // One pod per socket, found by its key ("Weapon Q", "Ability Tab"). Rebuilt when the
        // loadout changes (MechWeaponsHud / MechAbilitiesHud rebuild on EquipmentChanged).
        void BindPods()
        {
            pods.Clear();
            boundLoadout = player.LoadoutVersion;
            nextKeyCheck = 0f;
            for (int i = 0; i < MechLoadout.WeaponSockets.Length; i++)
            {
                MechSocket socket = MechLoadout.WeaponSockets[i];
                Pod pod = FindPod("Weapon " + MechWeapon.KeyLabelFor(socket));
                if (pod == null) continue;
                pod.Weapon = player.Weapons[i];
                // Unity's MechWeaponsHud only builds rows for equipped weapons: an empty socket has no pod.
                pod.Root.SetActive(pod.Weapon != null);
                if (pod.Name != null) pod.Name.Text = pod.Weapon != null ? pod.Weapon.Name : "EMPTY";
                pod.Socket = socket;
                pod.DefaultKey = MechWeapon.KeyLabelFor(socket);
                // The part's own Icon (PartData), else the HUD's icon for that id.
                SetIcon(pod, pod.Weapon == null ? null : pod.Weapon.Def.Icon ?? WeaponIcon(pod.Weapon.Def.Id));
                pods.Add(pod);
            }
            for (int i = 0; i < MechLoadout.AbilitySockets.Length; i++)
            {
                MechSocket socket = MechLoadout.AbilitySockets[i];
                Pod pod = FindPod("Ability " + MechAbility.KeyLabelFor(socket));
                if (pod == null) continue;
                pod.Ability = player.Abilities[i];
                pod.Root.SetActive(pod.Ability != null);
                if (pod.Name != null) pod.Name.Text = pod.Ability != null ? pod.Ability.Name : string.Empty;
                pod.Socket = socket;
                pod.DefaultKey = MechAbility.KeyLabelFor(socket);
                SetIcon(pod, pod.Ability != null ? AbilityIconFor(pod.Ability.Def) : null);
                pods.Add(pod);
            }
        }

        // Twice a second, not every frame: each look builds strings, and a key only changes in the
        // options menu or when the player moves between the keyboard and a pad.
        void RefreshKeys(float now)
        {
            if (now < nextKeyCheck) return;
            nextKeyCheck = now + 0.5f;
            foreach (var pod in pods)
            {
                if (pod.Key == null) continue;
                string label = ShortKey(PartSwapWindow.KeyLabel(InputFor(pod.Socket), pod.DefaultKey), pod.Weapon != null);
                if (pod.Key.Text != label) pod.Key.Text = label;
            }
            if (controlsText == null) return;
            string help = ControlsHelp();
            if (controlsText.Text != help) controlsText.Text = help;
        }

        // The help lines, with the keys the player has now (the prefab's text names the default ones).
        string ControlsHelp()
        {
            string help = MoveKeys() + " move  |  " + KeyOf(player.quickBoostInput) + " dodge  |  "
                + KeyOf(player.jumpInput) + " jump  |  walk 5 s to auto-run\n"
                + KeyOf(player.fireLeftInput) + " / " + KeyOf(player.fireRightInput) + " arms  |  "
                + KeyOf(player.shoulderLeftInput) + " / " + KeyOf(player.shoulderRightInput) + " shoulders  |  "
                + KeyOf(player.reloadInput) + " reload  |  " + KeyOf(player.cycleAimModeInput) + " lock-on mode  |  "
                + KeyOf(player.headAbilityInput) + " / " + KeyOf(player.torsoAbilityInput) + " abilities\n"
                + "Near parts: " + KeyOf(player.interactInput) + " swap, hold "
                + ShortKey(PartSwapWindow.KeyLabel(player.ScrapAction, null), false) + " scrap, "
                + KeyOf(player.cyclePartInput) + " next  |  " + (MenuPad.InUse ? "Start" : "Esc") + " pause";   // neither can be changed
            // The debug keys work in the editor only: their map is off in the built game.
            if (player.debugHealInput != null && player.debugHealInput.Action.ActionMap.Enabled)
                help += "  |  " + KeyOf(player.debugDamageInput) + " damage  |  " + KeyOf(player.debugHealInput) + " heal  |  ` debug";
            return help;
        }

        static string KeyOf(InputActionReference input) { return ShortKey(PartSwapWindow.KeyLabel(input, null), false); }

        // "WASD", or "Up/Left/Down/Right" when a name is longer than a letter.
        string MoveKeys()
        {
            if (MenuPad.InUse) return "Left stick";
            if (player.moveInput == null) return "-";
            foreach (InputBinding binding in player.moveInput.Action.Bindings)
            {
                if (!binding.IsComposite) continue;
                string[] names = { "Up", "Left", "Down", "Right" };
                bool letters = true;
                for (int i = 0; i < names.Length; i++)
                {
                    names[i] = ShortKey(binding.GetKeyText(names[i]), false);
                    letters &= names[i].Length == 1;
                }
                return string.Join(letters ? "" : "/", names);
            }
            return "-";
        }

        // The action that fires a socket's part (MechPlayer: the Legs' ability is the jump).
        InputActionReference InputFor(MechSocket socket)
        {
            switch (socket)
            {
                case MechSocket.ShoulderL: return player.shoulderLeftInput;
                case MechSocket.ShoulderR: return player.shoulderRightInput;
                case MechSocket.ArmL:      return player.fireLeftInput;
                case MechSocket.ArmR:      return player.fireRightInput;
                case MechSocket.Head:      return player.headAbilityInput;
                case MechSocket.Torso:     return player.torsoAbilityInput;
                case MechSocket.Legs:      return player.jumpInput;
                default:                   return null;
            }
        }

        // A key's name, short enough for a pod: "Ctrl+Space" is "Ctrl+Spc". "-" for an action with no key.
        // wide: a weapon pod, which has room for "Left Click". An ability pod is half as wide and says "LMB".
        public static string ShortKey(string text, bool wide)
        {
            if (string.IsNullOrEmpty(text)) return "-";
            // Several keys, "GamepadLB/GamepadRB": each one's short name. (The key "/" itself is named "Slash".)
            if (text.IndexOf('/') >= 0) return string.Join("/", Array.ConvertAll(text.Split('/'), one => ShortKey(one, wide)));
            int modifiers = text.LastIndexOf('+') + 1;
            string key = text.Substring(modifiers);
            switch (key)
            {
                case "LMB":                          // MechWeapon.KeyLabelFor, if the action can't be looked up
                case "MouseLeft":    key = wide ? "Left Click" : "LMB";   break;
                case "RMB":
                case "MouseRight":   key = wide ? "Right Click" : "RMB";  break;
                case "MouseMiddle":  key = wide ? "Middle Click" : "MMB"; break;
                case "MouseScrollUp":   key = wide ? "Wheel Up" : "WhUp";   break;
                case "MouseScrollDown": key = wide ? "Wheel Down" : "WhDn"; break;
                case "LeftControl":  key = "Ctrl";  break;
                case "RightControl": key = "RCtrl"; break;
                case "LeftShift":    key = "Shift"; break;
                case "RightShift":   key = "RShift"; break;
                case "LeftAlt":      key = "Alt";   break;
                case "RightAlt":     key = "RAlt";  break;
                case "Space":        key = "Spc";   break;
                case "Backspace":    key = "Bksp";  break;
                case "CapsLock":     key = "Caps";  break;
                case "PageUp":       key = "PgUp";  break;
                case "PageDown":     key = "PgDn";  break;
                case "Insert":       key = "Ins";   break;
                case "Delete":       key = "Del";   break;
                case "GraveAccent":  key = "`";     break;
                case "Apostrophe":   key = "'";     break;
                case "Comma":        key = ",";     break;
                case "Minus":        key = "-";     break;
                case "Period":       key = ".";     break;
                case "Slash":        key = "/";     break;
                case "Backslash":    key = "\\";    break;
                case "Semicolon":    key = ";";     break;
                case "Equal":        key = "=";     break;
                case "LeftBracket":  key = "[";     break;
                case "RightBracket": key = "]";     break;
                case "GamepadLeftStick":  key = "L3"; break;   // the stick pressed in
                case "GamepadRightStick": key = "R3"; break;
                case "GamepadDpad":       key = "D-pad"; break;   // left and right together
                case "GamepadDpadUp":     key = wide ? "D-pad Up" : "D-Up";       break;
                case "GamepadDpadDown":   key = wide ? "D-pad Down" : "D-Dn";     break;
                case "GamepadDpadLeft":   key = wide ? "D-pad Left" : "D-Left";   break;
                case "GamepadDpadRight":  key = wide ? "D-pad Right" : "D-Right"; break;
                default:
                    if (key.StartsWith("MouseButton")) key = "M" + key.Substring(11);
                    else if (key.StartsWith("Gamepad")) key = key.Substring(7);         // "GamepadLB"
                    else if (key.Length == 4 && key.StartsWith("Num")) key = key.Substring(3);   // "Num1"
                    break;
            }
            return text.Substring(0, modifiers) + key;
        }

        // Unity: the part's sprite at full white; without art the faint empty slot the prefab was
        // authored with (its Image colour) stays.
        void SetIcon(Pod pod, Texture icon)
        {
            if (pod.Icon == null) return;
            pod.Icon.Texture = icon;
            pod.IconBase = icon != null ? Color.White : pod.IconPlaceholder;
            pod.Icon.Color = pod.IconBase;
        }

        // Cached: a pod's base colours are read once, before any dimming.
        Pod FindPod(string name)
        {
            Pod cached;
            if (podCache.TryGetValue(name, out cached)) return cached;
            Entity root = Entity.FindChild(name);
            if (root == null) { podCache[name] = null; return null; }
            var pod = new Pod
            {
                Root = root,
                Name = TextOf(root, "Name"), Key = TextOf(root, "Key"),
                Ammo = TextOf(root, "Ammo"), Cooldown = TextOf(root, "Cooldown"),
                Sweep = Bar.Find(root, "Sweep"), SweepLine = Bar.Find(root, "Sweep Line"),
            };
            Entity icon = root.FindChild("Icon");
            pod.Icon = icon != null ? icon.GetComponent<UIImage>() : null;
            pod.IconBase = pod.IconPlaceholder = pod.Icon != null ? pod.Icon.Color : Color.White;
            UIRect iconRect = icon != null ? icon.GetComponent<UIRect>() : null;
            pod.IconHeight = iconRect != null ? iconRect.Size.Y : 0f;
            pod.AmmoBase = pod.Ammo != null ? pod.Ammo.Color : Color.White;
            pod.CooldownBase = pod.Cooldown != null ? pod.Cooldown.Color : Color.White;
            if (pod.Sweep != null) pod.SweepTop = pod.Sweep.Rect.Position.Y;
            pod.LineBase = cooldownLineColor;
            // From here and not in the layout, which is copied into every scene with a HUD.
            UIRect keyRect = pod.Key != null && weaponKeyTop > 0f && name.StartsWith("Weapon ") ? pod.Key.Entity.GetComponent<UIRect>() : null;
            if (keyRect != null) keyRect.Position = new Vector2(keyRect.Position.X, weaponKeyTop);
            podCache[name] = pod;
            return pod;
        }

        void RefreshPod(Pod pod, float now)
        {
            bool cooling;
            float progress;
            if (pod.Weapon == null && pod.Ability == null)
            {
                // Hidden (see BindPods); kept faint in case a layout shows it anyway.
                // Empty socket: a faint pod with no ammo.
                if (pod.Ammo != null) { pod.Ammo.Text = "-"; pod.Ammo.Color = Dim(pod.AmmoBase, 0.4f); }
                if (pod.Icon != null) pod.Icon.Color = Dim(pod.IconBase, 0.3f);
                if (pod.Cooldown != null) pod.Cooldown.Text = string.Empty;
                SetSweep(pod, false, 1f);
                return;
            }
            if (pod.Weapon != null)
            {
                MechWeapon weapon = pod.Weapon;
                cooling = weapon.IsCoolingDown(now);
                progress = weapon.CooldownProgress(now);
                if (pod.Ammo != null)
                {
                    pod.Ammo.Text = weapon.IsReloading(now) ? "RELOAD" : weapon.AmmoText;
                    pod.Ammo.Color = Dim(pod.AmmoBase, cooling || weapon.IsEmpty ? reloadDim : 1f);
                }
                if (pod.Icon != null) pod.Icon.Color = Dim(pod.IconBase, cooling || weapon.IsEmpty ? reloadDim : 1f);
            }
            else
            {
                MechAbility ability = pod.Ability;
                if (ability.IsWaitingForEffect(now))
                {
                    // Still running (Spinner set): greyed out; the countdown starts when it ends.
                    if (pod.Icon != null) pod.Icon.Color = Grey(pod.IconBase, abilityActiveGrey);
                    if (pod.Cooldown != null) { pod.Cooldown.Text = string.Empty; pod.Cooldown.Color = WithAlpha(pod.CooldownBase, 0f); }
                    SetSweep(pod, false, 1f);
                    return;
                }
                float remaining = ability.Remaining(now);
                cooling = remaining > 0f;
                progress = ability.Progress(now);
                if (pod.Icon != null) pod.Icon.Color = WithAlpha(pod.IconBase, pod.IconBase.A * (cooling ? abilityCooldownAlpha : 1f));
                if (pod.Cooldown != null)
                {
                    pod.Cooldown.Text = cooling ? ((int)Math.Ceiling(remaining)).ToString() : string.Empty;
                    pod.Cooldown.Color = WithAlpha(pod.CooldownBase, cooling ? 1f : 0f);
                }
            }
            SetSweep(pod, cooling, progress);
        }

        // Unity's HudCooldownSweep: a thin line that rises from the bottom of the icon to its top as
        // the cooldown runs out, hidden while ready. "Sweep Line" is a child of "Icon" anchored to the
        // icon's top edge (so +y down from there). An optional "Sweep" shade covers what is left.
        static void SetSweep(Pod pod, bool cooling, float progress)
        {
            float remaining = cooling ? 1f - MechMath.Clamp01(progress) : 0f;
            if (pod.SweepLine != null)
            {
                pod.SweepLine.Rect.Position = new Vector2(pod.SweepLine.Rect.Position.X, pod.IconHeight * remaining);
                if (pod.SweepLine.Image != null) pod.SweepLine.Image.Color = WithAlpha(pod.LineBase, cooling ? pod.LineBase.A : 0f);
            }
            if (pod.Sweep != null)
                pod.Sweep.Rect.Size = new Vector2(pod.Sweep.FullSize.X, pod.Sweep.FullSize.Y * remaining);
        }

        // ---------------------------------------------------------------------------- //
        // Vignette and debug readout
        // ---------------------------------------------------------------------------- //

        void RefreshVignette()
        {
            MechHealth health = player.Health;
            float alpha = health.IsDead ? 0f
                : MechMath.Clamp01((vignetteStartsAtHealth - health.Normalized) / Math.Max(0.001f, vignetteStartsAtHealth - vignetteFullAtHealth))
                  * MechMath.Clamp01(vignetteMaximumAlpha);
            foreach (var image in vignette) image.Color = WithAlpha(vignetteTint, alpha);
        }

        void RefreshDebug()
        {
            if (debugText == null) return;
            if (!showMovementDebug) { if (debugText.Text.Length > 0) debugText.Text = string.Empty; return; }
            Vector3 v = player.Velocity;
            float planar = (float)Math.Sqrt(v.X * v.X + v.Z * v.Z);
            debugText.Text =
                "MOVEMENT  (` to hide)\n" +
                "State        " + player.State + "\n" +
                "Grounded     " + (player.IsGrounded ? "yes" : "no") + "\n" +
                "Speed        " + planar.ToString("0.0") + " m/s  (walk " + player.WalkSpeed.ToString("0.0") +
                ", run " + player.RunSpeed.ToString("0.0") + ")\n" +
                "Auto run     " + (player.IsAutoRunning ? "RUNNING" : ((int)(player.AutoRunProgress * 100f)) + "%") + "\n" +
                "Quick boost  " + (player.IsQuickBoosting ? "BOOSTING " + ((int)(player.QuickBoostProgress * 100f)) + "%"
                                  : player.QuickBoostCooldownRemaining > 0f ? "cooldown " + player.QuickBoostCooldownRemaining.ToString("0.00") + "s"
                                  : "ready") + "\n" +
                "Input        " + (player.GameplayInputActive ? "captured" : "released (click the game view)");
        }

        // ---------------------------------------------------------------------------- //

        static UIText TextOf(Entity parent, string name)
        {
            Entity e = parent != null ? parent.FindChild(name) : null;
            return e != null ? e.GetComponent<UIText>() : null;
        }

        static Color Dim(Color c, float dim) { return new Color(c.R * dim, c.G * dim, c.B * dim, c.A * dim); }
        static Color WithAlpha(Color c, float a) { return new Color(c.R, c.G, c.B, a); }
        static Color Grey(Color c, float brightness)
        {
            float l = (c.R * 0.3f + c.G * 0.59f + c.B * 0.11f) * MechMath.Clamp01(brightness);
            return new Color(l, l, l, c.A);
        }
    }
}
