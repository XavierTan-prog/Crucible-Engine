/*************************************************************************
* \file:         MechPlayer.RuneSlots.cs
* \date          29 December 2026
* \version       1.7
* \brief         MechPlayer, part: runes sit in slots of the torso and work
*                on the weapons those slots are linked to.
*
* \details
*    The torso's slots and links are data (RuneLayout.cs). Here is which
*    rune is in which slot, and worked out from that, which runes each
*    socket has. A swapped-in weapon gets its socket's runes at once and the
*    one that was taken off has none any more.
*
*    A slot with three weapons gives each its own cooldown, or the first
*    weapon to hit would use it up for the others. The cooldown belongs to
*    the socket, so swapping weapons does not make it ready sooner.
*
*    A shot still in the air during a swap counts for its socket, since a
*    weapon has no runes of its own.
*
*    A battery (BatteryRune.cs) is on no weapon. It makes the runes in the
*    slots its slot is linked to stronger, which is worked out here as well.
*
*    A found rune goes into the best free slot by itself (FindRune). With no
*    slot free for it, it is a spare: kept, but without effect. Runes that
*    are in a slot already are never moved by that, only by MoveRune. Each
*    rune can be owned once: two equal ones on a weapon would not make its
*    burn stronger. Slots and spares last for one scene.
*
*    Golems drop the runes (ExpShards.cs), and a short text says where a
*    found one went (RuneHud.cs). The slot screen (RuneScreen.cs) shows all
*    of this and moves runes. What the runes do is in
*    MechPlayer.Progress.cs.
*
* \history
*    -v1.0 First version.
*    -v1.1 Batteries. The test key goes through more steps and logs the links.
*    -v1.2 Spare runes, moving runes, and a found rune takes a slot by itself.
*    -v1.3 Runes are found in the game, and a text says where they went.
*    -v1.4 The test key also goes through Overcharge.
*    -v1.5 What the slot screen asks for.
*    -v1.6 A rune on the ground is taken with the pickup key.
*    -v1.7 SideText, WeaponsFed and RunesAt, for the golem screen, and the
*          pickup key takes a rune while it is open.
*
**************************************************************************/
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        RuneLayout runeLayout;                                  // the worn torso's, or null
        WeaponEffect[] slotRunes = new WeaponEffect[0];         // for each of its slots: the rune in it, or null
        readonly List<WeaponEffect> spareRunes = new List<WeaponEffect>();     // owned, but in no slot
        readonly FittedRune[][] socketRunes = new FittedRune[SocketCount][];   // worked out from the layout and slotRunes
        int testRunes;                                          // which step the test key is at (TestSteps)
        bool batteryMissing;                                    // the test key has already warned that there is no Battery asset

        /// <summary>Changes with every change of the slots or the spares, so a display knows when to refresh.</summary>
        public int RunesVersion { get; private set; }

        /// <summary>The worn torso's slots and links, or null if it has none.</summary>
        public RuneLayout Runes { get { UpdateRuneLayout(); return runeLayout; } }

        public int RuneSlotCount { get { UpdateRuneLayout(); return slotRunes.Length; } }

        /// <summary>The runes that are in no slot. To look at only, MoveRune changes them.</summary>
        public IList<WeaponEffect> SpareRunes { get { UpdateRuneLayout(); return spareRunes; } }

        FittedRune[] RunesOn(MechWeapon weapon)
        {
            UpdateRuneLayout();
            return socketRunes[(int)weapon.Socket] ?? FittedRune.None;
        }

        // Another torso, or its asset was saved while playing: other slots, which start empty. The spares go too, or a
        // reload of the assets would leave old copies of the runes there.
        void UpdateRuneLayout()
        {
            RuneLayout layout = RuneLayout.Of(equipped[(int)MechSocket.Torso]);
            if (ReferenceEquals(layout, runeLayout)) return;
            runeLayout = layout;
            slotRunes = new WeaponEffect[layout != null ? layout.Slots.Length : 0];
            spareRunes.Clear();
            testRunes = 0;
            LinkRunes();
        }

        // After every change of slotRunes. Every socket gets the runes of all slots linked to it, in the order of the slots. New arrays each time,
        // since a hit may still hold the old one (FittedRune.cs), but a rune that stays keeps its cooldown. A battery works through RunePower only.
        void LinkRunes()
        {
            for (int s = 0; s < SocketCount; s++)
            {
                FittedRune[] before = socketRunes[s] ?? FittedRune.None;
                var runes = new List<FittedRune>();
                for (int i = 0; i < slotRunes.Length; i++)
                {
                    if (slotRunes[i] == null || slotRunes[i] is BatteryRune || !runeLayout.Slots[i].Reaches((MechSocket)s)) continue;
                    var fitted = new FittedRune(slotRunes[i], RunePower(i));
                    foreach (FittedRune old in before)
                        if (ReferenceEquals(old.Rune, fitted.Rune)) fitted.ReadyAt = old.ReadyAt;
                    runes.Add(fitted);
                }
                socketRunes[s] = runes.ToArray();
            }
            RunesVersion++;
        }

        /// <summary>What the strike of the rune in this slot is multiplied by. Batteries add up instead of multiplying each other: two of +50% make x2.</summary>
        public float RunePower(int slot)
        {
            float percent = 0f;
            for (int i = 0; i < slotRunes.Length; i++)
            {
                var battery = slotRunes[i] as BatteryRune;
                if (battery != null && i != slot && runeLayout.Slots[i].Powers(slot)) percent += battery.PowerPercent;
            }
            return 1f + percent / 100f;
        }

        // ---- Slots and spares ----------------------------------------------------------------
        // A place is a slot (from 0) or, counted on after the last slot, a spare.

        /// <summary>The rune in this place, or null if it is empty or there is no such place.</summary>
        public WeaponEffect RuneAt(int place)
        {
            UpdateRuneLayout();
            if (place < 0) return null;
            if (place < slotRunes.Length) return slotRunes[place];
            int spare = place - slotRunes.Length;
            return spare < spareRunes.Count ? spareRunes[spare] : null;
        }

        /// <summary>
        /// Moves the rune in place from to place to; a rune that is there goes the other way. The place after the last
        /// spare is always empty: moving a rune there makes it a spare. False if nothing changed.
        /// </summary>
        public bool MoveRune(int from, int to)
        {
            WeaponEffect moved = RuneAt(from), other = RuneAt(to);
            int empty = slotRunes.Length + spareRunes.Count;
            if (moved == null || from == to || to < 0 || to > empty) return false;
            if (to == empty)
            {
                if (from >= slotRunes.Length) return false;   // it is a spare already
                spareRunes.Add(moved);
            }
            else PutRune(to, moved);
            PutRune(from, other);   // last: a spare that leaves moves the places after it
            LinkRunes();
            return true;
        }

        // null empties the place. There are no empty spares, so a spare is taken out of the list then.
        void PutRune(int place, WeaponEffect rune)
        {
            int spare = place - slotRunes.Length;
            if (spare < 0) slotRunes[place] = rune;
            else if (rune != null) spareRunes[spare] = rune;
            else spareRunes.RemoveAt(spare);
        }

        /// <summary>The mech owns this rune, in a slot or as a spare.</summary>
        public bool HasRune(WeaponEffect rune)
        {
            UpdateRuneLayout();
            return Array.IndexOf(slotRunes, rune) >= 0 || spareRunes.Contains(rune);
        }

        /// <summary>The slot this rune is in, or -1.</summary>
        public int SlotOf(WeaponEffect rune) { UpdateRuneLayout(); return Array.IndexOf(slotRunes, rune); }

        /// <summary>The mech gets this rune: into the best free slot, or to the spares. Returns the slot, or -1 for a spare.</summary>
        public int FindRune(WeaponEffect rune)
        {
            // Owned already: the test key gave it while the same one lay here.
            if (HasRune(rune)) return SlotOf(rune);
            int slot = BestSlotFor(rune);
            if (slot >= 0) slotRunes[slot] = rune;
            else spareRunes.Add(rune);
            LinkRunes();
            Log.Info("MechPlayer: found the rune " + rune.Name + ", " + (slot >= 0 ? "slot " + runeLayout.Slots[slot].Name : "no free slot for it, so it is a spare") + ".");
            LogRunes();
            if (RuneHud.Active != null) RuneHud.Active.Notice(rune);
            return slot;
        }

        // The free slot where the rune does the most right now, the first of equal ones; -1 if it would do nothing in any.
        int BestSlotFor(WeaponEffect rune)
        {
            int best = -1, most = 0;
            for (int i = 0; i < slotRunes.Length; i++)
            {
                if (slotRunes[i] != null) continue;
                int use = RuneUse(i, rune);
                if (use > most) { best = i; most = use; }
            }
            return best;
        }

        // How much the rune would do in this slot, 0 = nothing. Only to compare slots for the same rune.
        int RuneUse(int slot, WeaponEffect rune) { return rune is BatteryRune ? BatteryUse(slot) : WeaponRuneUse(slot); }

        /// <summary>False if the rune would do nothing in this slot, e.g. a battery in a slot without links to others.</summary>
        public bool RuneWorks(int slot, WeaponEffect rune) { UpdateRuneLayout(); return RuneUse(slot, rune) > 0; }

        // 0 = linked to no slot. A slot whose runes are still missing counts a little, it helps once they are there.
        int BatteryUse(int slot)
        {
            int use = 0;
            for (int i = 0; i < slotRunes.Length; i++)
                if (i != slot && runeLayout.Slots[slot].Powers(i))
                    use = Math.Max(use, 1) + (slotRunes[i] != null && !(slotRunes[i] is BatteryRune) ? 1 : 0);
            return use;
        }

        // 0 = reaches no weapon place, 1 = none with a weapon now, 2 = a worn weapon, 3 = the same, in a slot that a
        // battery has no use for: the slots with links to others are kept free for one as long as possible.
        int WeaponRuneUse(int slot)
        {
            RuneSlot place = runeLayout.Slots[slot];
            int use = 0;
            foreach (MechSocket socket in MechLoadout.WeaponSockets)
                if (place.Reaches(socket)) use = Math.Max(use, socketWeapons[(int)socket] != null ? 2 : 1);
            return use == 2 && (place.LinkedSlots == null || place.LinkedSlots.Length == 0) ? 3 : use;
        }

        /// <summary>What the rune in this slot works on: "left shoulder, left arm", or for a battery "powers Left, Right".</summary>
        public string RuneReach(int slot) { return RuneReach(slot, RuneAt(slot)); }

        /// <summary>The same for a rune that is not in the slot. null = what any weapon rune would work on.</summary>
        public string RuneReach(int slot, WeaponEffect rune)
        {
            RuneSlot place = Runes.Slots[slot];
            string linked = "";
            if (rune is BatteryRune)
            {
                linked = PoweredSlots(slot);
                return "powers " + (linked.Length > 0 ? linked : "no slot");
            }
            foreach (MechSocket socket in MechLoadout.WeaponSockets)
                if (place.Reaches(socket)) linked += (linked.Length > 0 ? ", " : "") + SocketText(socket);
            return linked.Length > 0 ? linked : "no weapon";
        }

        /// <summary>The names of the slots a power-up rune in this slot works on, "" if there are none.</summary>
        public string PoweredSlots(int slot)
        {
            RuneSlot place = Runes.Slots[slot];
            string linked = "";
            for (int i = 0; i < slotRunes.Length; i++)
                if (i != slot && place.Powers(i)) linked += (linked.Length > 0 ? ", " : "") + runeLayout.Slots[i].Name;
            return linked;
        }

        /// <summary>The runes on the weapon in this place, "Fire x1.5 + Lightning" or "no rune".</summary>
        public string RunesText(MechSocket socket)
        {
            UpdateRuneLayout();
            return FittedRune.Names(socketRunes[(int)socket] ?? FittedRune.None);
        }

        /// <summary>The runes that work on the weapon in this place, with their power. To look at only.</summary>
        public IList<FittedRune> RunesAt(MechSocket socket) { UpdateRuneLayout(); return socketRunes[(int)socket] ?? FittedRune.None; }

        /// <summary>The weapons that get the rune in this slot now.</summary>
        public List<MechWeapon> WeaponsFed(int slot)
        {
            var fed = new List<MechWeapon>();
            foreach (MechSocket socket in MechLoadout.WeaponSockets)
                if (Runes.Slots[slot].Reaches(socket) && socketWeapons[(int)socket] != null) fed.Add(socketWeapons[(int)socket]);
            return fed;
        }

        /// <summary>
        /// Where this rune would work from this slot, in one or two words: "Left side", "Both arms", "All weapons", for a
        /// battery "Boosts both" or "Boosts Core", and "No effect".
        /// </summary>
        public string SideText(int slot, WeaponEffect rune)
        {
            if (!RuneWorks(slot, rune)) return "No effect";
            RuneSlot place = runeLayout.Slots[slot];
            if (rune is BatteryRune)
            {
                int powered = 0;
                for (int i = 0; i < slotRunes.Length; i++) if (i != slot && place.Powers(i)) powered++;
                return "Boosts " + (powered == 1 ? PoweredSlots(slot) : powered == 2 ? "both" : powered + " slots");
            }

            // Only places this torso has: with one shoulder, that one and both arms are all there is.
            bool shoulderL = Feeds(place, MechSocket.ShoulderL), shoulderR = Feeds(place, MechSocket.ShoulderR);
            bool armL = Feeds(place, MechSocket.ArmL), armR = Feeds(place, MechSocket.ArmR);
            int fed = 0, there = 0;
            foreach (MechSocket socket in MechLoadout.WeaponSockets)
            {
                if (HasSocket(socket)) there++;
                if (Feeds(place, socket)) fed++;
            }
            if (fed == 0) return "No effect";
            if (fed == 1) return shoulderL ? "Left shoulder" : shoulderR ? "Right shoulder" : armL ? "Left arm" : "Right arm";
            if (fed == there) return "All weapons";
            if (fed > 2) return fed + " weapons";
            return shoulderL && armL ? "Left side" : shoulderR && armR ? "Right side" : armL && armR ? "Both arms" : shoulderL && shoulderR ? "Both shoulders" : "2 weapons";
        }

        bool Feeds(RuneSlot slot, MechSocket socket) { return slot.Reaches(socket) && HasSocket(socket); }

        /// <summary>The weapon worn in this place, or null.</summary>
        public MechWeapon WeaponIn(MechSocket socket) { return socketWeapons[(int)socket]; }

        /// <summary>The worn torso has this place at all. The Spinner has one shoulder.</summary>
        public bool HasSocket(MechSocket socket) { return mounts[(int)socket] != null; }

        /// <summary>The sounds of the part swap: both are a menu that opens over the fight.</summary>
        public void PlayRuneScreenSound(bool open)
        {
            if (open) PlaySound2D(swapOpenSound, swapOpenVolume);
            else PlaySound2D(swapCloseSound, swapCloseVolume);
        }

        public static string SocketText(MechSocket socket)
        {
            switch (socket)
            {
                case MechSocket.ShoulderL: return "left shoulder";
                case MechSocket.ShoulderR: return "right shoulder";
                case MechSocket.ArmL: return "left arm";
                case MechSocket.ArmR: return "right arm";
                default: return socket.ToString();
            }
        }

        // ---- Taking one from the ground ------------------------------------------------------

        float nextRuneKey;
        string runeKey;        // the pickup key's name, null if it is not bound

        // UpdatePickups calls it before it looks at the parts. True while a rune is in reach: the pickup key is the rune's
        // then, and no part sees the press. The part's card is hidden meanwhile, so only one thing names the key.
        // It also works with the golem screen open, unlike the part swap, which would need the mouse as well. So there
        // it is always true: no part names a key that does nothing.
        bool OfferRune(bool gameplay)
        {
            if (swapOpen) { ExpShards.StopOffering(); return false; }   // there the key closes the cards
            if (Time.ElapsedTime >= nextRuneKey)   // twice a second: the key can be changed
            {
                nextRuneKey = Time.ElapsedTime + 0.5f;
                runeKey = PartSwapWindow.KeyLabel(interactInput, "F");
                if (runeKey != null) runeKey = runeKey.Replace("Gamepad", "");   // "Y" and not "GamepadY"
            }
            bool onScreen = RuneHud.Active != null && RuneHud.Active.ScreenHasMouse && !MenuOverSwap();
            if (!ExpShards.OfferRune(Transform.WorldPosition, runeKey))
            {
                if (onScreen) LetGoOfPart();
                return onScreen;
            }
            LetGoOfPart();   // a key held for a part must not go on to scrap it
            bool canTake = gameplay || (onScreen && !MechHitStop.BlocksNewActions(Entity));
            if (canTake && interactAction.WasPressedThisFrame() && !MechInputClaims.IsClaimed(interactAction)) ExpShards.TakeRune();
            return true;
        }

        // The first frame of a scene (StartProgress).
        void MakeRuneHud()
        {
            Entity hud = RuneRules.Current.Hud != null ? RuneRules.Current.Hud.Instantiate() : null;
            if (hud == null) { Log.Warning("MechPlayer: no rune display (Hud in Assets/Data/Rune Rules.asset), so nothing says where a found rune went."); return; }
            // Its own script only runs from the next frame on, and would show the empty text and the slot screen for one frame.
            foreach (string part in new[] { "Notice", "Row", "Boxes", "Screen" })
            {
                Entity hidden = hud.FindChild(part);
                if (hidden != null) hidden.SetEnabled<UIRect>(false);
            }
        }

        // ---- The test keys -----------------------------------------------------------------

        // The first rune that is not owned or lying there yet, by file name. A bit out of its pickup range, so it can be seen lying.
        void DropTestRune()
        {
            if (RuneSlotCount == 0) { Log.Info("MechPlayer: this torso has no rune slots (Assets/Data/Rune Layouts)."); return; }
            foreach (WeaponEffect rune in WeaponEffect.All)
                if (!HasRune(rune) && !ExpShards.HasRune(rune))
                {
                    ExpShards.DropRune(Transform.WorldPosition + MechMath.Flat(Transform.Forward).Normalized * (RuneRules.Current.PickupRange + 3f), rune);
                    return;
                }
            Log.Info("MechPlayer: every rune is owned or lies on the ground.");
        }

        // What each press puts in, for a torso with one, two, and three or more slots. One letter per slot:
        // F Fire, L Lightning, B Battery, O Overcharge, a dot nothing. Slots past the third stay empty.
        static readonly string[][] TestSteps =
        {
            new[] { ".", "F", "L", "O" },
            new[] { "..", "F.", "L.", "FB", "LB", ".B", "O." },
            new[] { "...", "F..", "FL.", "..L", "F.B", "FLB", "..B", "B..", "O..", "O.B" }
        };

        void NextTestRunes()
        {
            UpdateRuneLayout();
            if (slotRunes.Length == 0) { Log.Info("MechPlayer: this torso has no rune slots (Assets/Data/Rune Layouts)."); return; }
            WeaponEffect fire = FittedRune.Find<FireRune>(), lightning = FittedRune.Find<LightningRune>(), battery = FittedRune.Find<BatteryRune>(),
                         overcharge = FittedRune.Find<OverchargeRune>();   // null leaves its slot empty
            if (fire == null || lightning == null) { Log.Warning("MechPlayer: the test key needs a Fire and a Lightning rune in Assets/Data/Runes."); return; }
            if (battery == null && !batteryMissing)
            {
                batteryMissing = true;   // once is enough, the other steps still work
                Log.Warning("MechPlayer: no Battery rune in Assets/Data/Runes, so the test key leaves its slot empty.");
            }

            string[] steps = TestSteps[Math.Min(slotRunes.Length, TestSteps.Length) - 1];
            testRunes = (testRunes + 1) % steps.Length;
            string step = steps[testRunes];
            for (int i = 0; i < slotRunes.Length; i++)
            {
                char letter = i < step.Length ? step[i] : '.';
                slotRunes[i] = letter == 'F' ? fire : letter == 'L' ? lightning : letter == 'B' ? battery : letter == 'O' ? overcharge : null;
            }
            spareRunes.Clear();   // a rune is owned once, and this step may just have put a spare one in a slot
            LinkRunes();

            Log.Info("MechPlayer: test runes, step " + (testRunes + 1) + " of " + steps.Length + ".");
            LogRunes();
        }

        // Every slot, spare and weapon place, with its runes.
        void LogRunes()
        {
            for (int i = 0; i < slotRunes.Length; i++) Log.Info("MechPlayer:   slot " + SlotText(i) + ".");
            foreach (WeaponEffect spare in spareRunes) Log.Info("MechPlayer:   spare: " + spare.Name + ".");
            foreach (MechSocket socket in MechLoadout.WeaponSockets)
                Log.Info("MechPlayer:   " + socket + ": " + FittedRune.Names(socketRunes[(int)socket]) + ".");
        }

        // "Left = Fire, reaches left shoulder, left arm" or "Middle = Battery, +50%, powers Left, Right", for the log.
        string SlotText(int slot)
        {
            WeaponEffect rune = slotRunes[slot];
            string name = runeLayout.Slots[slot].Name;
            if (rune == null) return name + " = empty";
            var battery = rune as BatteryRune;
            return name + " = " + rune.Name + (battery != null ? ", +" + battery.PowerPercent.ToString("0.##", CultureInfo.InvariantCulture) + "%, " : ", reaches ") + RuneReach(slot);
        }
    }
}
