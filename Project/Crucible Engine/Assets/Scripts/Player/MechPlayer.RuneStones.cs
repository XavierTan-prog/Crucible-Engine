/*************************************************************************
* \file:         MechPlayer.RuneStones.cs
* \date          27 December 2026
* \version       1.0
* \brief         MechPlayer, part: the rune stones golems rarely leave, and
*                taking one for the golem's own rune slot.
*
* \details
*    The calls:
*      - RollRuneStone, in Enemy.cs: a golem was defeated;
*      - UpdateRuneStones, in MechPlayer.RuneSlot.cs: every frame.
*
*    An empty slot takes a stone as soon as the mech is near: there is
*    nothing to lose. With a rune in the slot the pickup key has to be held,
*    as long as for scrapping a part (Level Rules, ScrapHoldSeconds). The old
*    rune then lies where the new one was, so it can be taken back.
*
*    A stone with the rune that is in the slot already is only turned: it
*    offers nothing.
*
*    The same key swaps (a tap) and scraps (a hold) a part. While a stone is
*    offered a hold takes the rune, and the part's card has no scrap line
*    (CanScrap, MechPlayer.Scrap.cs). A tap still opens the swap. A press
*    counts only for what was offered when the key went down: when the stone
*    on offer changes, the part lets go of the key too.
*
*    A stone is only its prefab's look, without a script or a collider, like
*    the EXP shards (ExpShards.cs). The list belongs to the mech, so it ends
*    with the scene. The numbers are in Golem Rune Slot (GolemRuneSlot.cs).
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        sealed class RuneStone
        {
            public Entity Root;
            public Transform Gem;        // the part that turns; null = the prefab has none
            public WorldText Label;
            public WeaponEffect Rune;
            public Vector3 Position;
            public float Turn;           // degrees
            public string Shown;         // what the label says now
        }

        const float StoneTurnSpeed = 90f;      // degrees a second
        const float HeldTurnFactor = 6f;       // faster while the key is held for it: that press counts
        const float StoneReachUp = 4f;         // metres up or down: none from another floor
        const float StoneAside = 1.2f;         // metres from where the golem died: its part falls straight down
        const float StoneGroundSearch = 12f;   // how far down the ground is looked for: a golem may die in the air
        const float StoneLedge = 2f;           // metres: a bigger step beside the golem counts as a ledge
        const float LabelFar = 1.4f, LabelNear = 3.1f;   // metres over the stone. In reach it goes over the mech's head, or the mech would hide it
        // The cube stands on a corner, like the EXP shards.
        static readonly Quaternion StoneOnCorner = Quaternion.AngleAxis(35.26f, new Vector3(1f, 0f, 0f)) * Quaternion.AngleAxis(45f, new Vector3(0f, 0f, 1f));

        readonly List<RuneStone> runeStones = new List<RuneStone>();   // the oldest first
        readonly Random stoneRandom = new Random(MechPartStatRoll.NewSeed());
        RuneStone offeredStone;                // in reach, with another rune than the slot; null = the key is the part's alone
        RuneStone heldStone;                   // the one the key went down on; null = no press that counts
        float stoneHeldFor, nextStoneKey;
        int stoneFrame;                        // the last frame the key was looked at

        /// <summary>A golem was defeated here (Enemy.cs): rarely it leaves a rune for the golem's own slot.</summary>
        public void RollRuneStone(Vector3 position, bool elite)
        {
            GolemRuneSlot rules = GolemRuneSlot.Current;
            if (stoneRandom.NextDouble() * 100.0 >= (elite ? rules.ElitePercent : rules.OtherPercent)) return;
            double angle = stoneRandom.NextDouble() * Math.PI * 2.0;
            Vector3 aside = new Vector3((float)Math.Cos(angle), 0f, (float)Math.Sin(angle)) * StoneAside;
            DropRuneStone(RuneDrops.RollStone(PlayerProgress.SlotRune), StonePlace(position + aside, position));
        }

        // gameplay: as in UpdateRuneSlot.
        void UpdateRuneStones(bool gameplay)
        {
            // The test key: one on the ground ahead.
            if (LevelRules.Current.TestKeys && GameplayInputActive && Input.IsPressed(KeyCode.U))
            {
                Vector3 mech = Transform.WorldPosition;
                DropRuneStone(RuneDrops.RollStone(PlayerProgress.SlotRune), StonePlace(mech + MechMath.Flat(Transform.Forward).Normalized * 4f, mech));
            }

            RuneStone near = TurnStones(Time.DeltaTime);
            if (near != null && PlayerProgress.SlotRune == null)
            {
                if (GameplayInputActive) TakeStone(near);   // else it waits until the menu or the swap is closed
                near = null;
            }
            OfferStone(near, gameplay);
        }

        // ---- On the ground --------------------------------------------------------------------

        void DropRuneStone(WeaponEffect rune, Vector3 place)
        {
            GolemRuneSlot rules = GolemRuneSlot.Current;
            if (rune == null || rules.Stone == null) return;
            // The oldest goes, but not from under the player's hands while there is another.
            while (runeStones.Count >= Math.Max(1, rules.MostStones))
                RemoveStone(runeStones[runeStones.Count > 1 && runeStones[0] == offeredStone ? 1 : 0]);

            Entity root = rules.Stone.Instantiate(place, Quaternion.Identity);
            if (root == null) return;
            Entity gem = root.FindChild("Stone"), label = root.FindChild("Label");
            if (gem != null && gem.HasComponent<MeshRenderer>() && rune.Crystal != null) gem.MeshRenderer.Material = rune.Crystal;
            var stone = new RuneStone
            {
                Root = root,
                Gem = gem != null ? gem.Transform : null,
                Label = label != null ? label.GetComponent<WorldText>() : null,
                Rune = rune,
                Position = place
            };
            runeStones.Add(stone);
            LabelStone(stone, null);
            Log.Info("MechPlayer: a " + rune.Name + " rune stone lies on the ground.");
        }

        void RemoveStone(RuneStone stone)
        {
            runeStones.Remove(stone);
            Entity.Destroy(stone.Root);
        }

        // Over the ground under place, or under the golem if there is none there or it is much higher or lower: a stone at
        // the foot of a ledge could be out of reach. Level geometry only: the golem's own body is still in the way here.
        static Vector3 StonePlace(Vector3 place, Vector3 golem)
        {
            RaycastHit ground, under;
            var down = new Vector3(0f, -1f, 0f);
            place += Vector3.Up; golem += Vector3.Up;   // some golems' position is at their feet: a ray from there starts in the ground
            int mask = LayerMask.GetMask(PhysicsLayer.NonMoving);
            bool beside = Physics.Raycast(place, down, out ground, StoneGroundSearch, mask);
            bool below = Physics.Raycast(golem, down, out under, StoneGroundSearch, mask);
            if (below && (!beside || Math.Abs(ground.Point.Y - under.Point.Y) > StoneLedge)) ground = under;
            return beside || below ? ground.Point + Vector3.Up * GolemRuneSlot.Current.StoneHeight : golem;   // golem: nothing below at all
        }

        // Turns them all. Returns the nearest one in reach whose rune is not in the slot, or null.
        RuneStone TurnStones(float deltaTime)
        {
            if (runeStones.Count == 0) return null;
            WeaponEffect slot = PlayerProgress.SlotRune;
            Vector3 mech = Transform.WorldPosition;
            RuneStone near = null;
            float range = GolemRuneSlot.Current.TakeRange, nearest = range;
            for (int i = runeStones.Count - 1; i >= 0; i--)   // backwards, because gone ones are taken out on the way
            {
                RuneStone stone = runeStones[i];
                if (!stone.Root.IsAlive) { runeStones.RemoveAt(i); continue; }
                stone.Turn = (stone.Turn + StoneTurnSpeed * (stone == heldStone ? HeldTurnFactor : 1f) * deltaTime) % 360f;
                if (stone.Gem != null) stone.Gem.Rotation = Quaternion.AngleAxis(stone.Turn, Vector3.Up) * StoneOnCorner;

                if (ReferenceEquals(stone.Rune, slot)) continue;
                Vector3 way = stone.Position - mech;
                float distance = MechMath.Flat(way).Length;
                if (distance > range || Math.Abs(way.Y) > StoneReachUp) continue;
                if (stone == heldStone) distance = -1f;   // it stays the one while it is in reach, also with another one nearer
                if (distance > nearest) continue;
                near = stone;
                nearest = distance;
            }
            return near;
        }

        // ---- Taking one -----------------------------------------------------------------------

        // near: the stone a hold would take now, or null.
        void OfferStone(RuneStone near, bool gameplay)
        {
            // Not asked for a while: the mech was destroyed. That press is over, whatever the key does now.
            if (Time.FrameCount - stoneFrame > 1) heldStone = null;
            stoneFrame = Time.FrameCount;

            if (near != offeredStone)
            {
                if (offeredStone != null && offeredStone.Root.IsAlive) LabelStone(offeredStone, null);
                offeredStone = near;
                nextStoneKey = 0f;
                LetGoOfPart();   // a key held for the stone must not go on to scrap the part, nor the other way round
            }
            if (near == null) { heldStone = null; return; }
            if (Time.ElapsedTime >= nextStoneKey)   // twice a second, like the cards: the key can be changed
            {
                nextStoneKey = Time.ElapsedTime + 0.5f;
                LabelStone(near, PartSwapWindow.KeyLabel(interactInput, "F"));
            }

            if (swapOpen || !GameplayInputActive) { heldStone = null; return; }
            if (!gameplay) return;   // a hit stop: a hold waits for its end
            // Only a new press counts, so a key still down after a swap of runes does not swap them back.
            if (interactAction.WasPressedThisFrame()) { heldStone = near; stoneHeldFor = 0f; return; }
            if (heldStone != near || !interactAction.IsPressed()) heldStone = null;
            if (heldStone == null) return;
            stoneHeldFor += Time.DeltaTime;
            if (stoneHeldFor < Math.Max(0.05f, LevelRules.Current.ScrapHoldSeconds)) return;
            TakeStone(near);
            heldStone = null;
            LetGoOfPart();   // or letting go of the key would open the swap of a part beside it
        }

        // The mech was destroyed: the stone no longer says that it can be taken.
        void StopOfferingStone()
        {
            if (offeredStone != null && offeredStone.Root.IsAlive) LabelStone(offeredStone, null);
            offeredStone = heldStone = null;
        }

        // Its rune goes into the slot, and the one that was there lies in its place.
        void TakeStone(RuneStone stone)
        {
            WeaponEffect old = PlayerProgress.SlotRune;
            RemoveStone(stone);
            PlayerProgress.PutInSlot(stone.Rune);
            DropRuneStone(old, stone.Position);   // nothing for an empty slot
            PlaySound2D(GolemRuneSlot.Current.TakeSound, 1f);
        }

        // With a key also what it does. key: null = only its name, for a stone out of reach and for a key that is not bound.
        static void LabelStone(RuneStone stone, string key)
        {
            if (stone.Label == null) return;
            WeaponEffect slot = PlayerProgress.SlotRune;
            string text = Colored(stone.Rune.Name + " rune", stone.Rune.TrailColor.A > 0f ? stone.Rune.TrailColor : Color.White);
            if (key != null && !string.IsNullOrEmpty(stone.Rune.Description)) text += "\n" + stone.Rune.Description;
            if (key != null) text += "\n[Hold " + key + "] Take" + (slot != null ? ", drops " + slot.Name : "");
            if (text == stone.Shown) return;
            stone.Shown = text;
            stone.Label.Text = text;
            stone.Label.Entity.Transform.Position = Vector3.Up * (key != null ? LabelNear : LabelFar);
        }
    }
}
