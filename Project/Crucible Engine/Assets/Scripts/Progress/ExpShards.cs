/*************************************************************************
* \file:         ExpShards.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.1
* \brief         The EXP and the runes lying on the ground: dropped by golems,
*                flying to the mech when it comes near.
*
* \details
*    One list and one update for all of them (MechPlayer.Progress.cs calls
*    it), instead of a script on each: sixty scripts would each ask the
*    engine where the mech is, every frame.
*
*    A shard is only the prefab's look. It has no collider and no physics;
*    this class moves it. Once it flies it keeps coming, faster and faster,
*    so a dash can't shake it off.
*
*    What still lies there when the scene ends is lost with everything else
*    if levels restart each mission (Level Rules). If they carry over it is
*    given to the player, so nobody has to sweep the map before leaving.
*
*    A rune is a larger shard in its own colour, in the same list. It never
*    merges with EXP and does not count for the limit on the ground. Only a
*    rune drops that is neither owned nor lying here already. One that still
*    lies here when the scene ends is lost.
*
*    The numbers are in Level Rules, those of the runes in Rune Rules.
*
* \history
*    -v1.0 First version.
*    -v1.1 Runes.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public static class ExpShards
    {
        sealed class Shard
        {
            public Entity Entity;
            public Vector3 Position;
            public int Worth;
            public WeaponEffect Rune;   // null = EXP
            public float Speed;      // m/s towards the mech; 0 = still lying there
            public float Turn;       // degrees, so they don't all turn in step
        }

        const float ArriveDistance = 1.2f;   // collected this close to the mech's middle: inside its body
        const float TurnSpeed = 120f;        // degrees a second
        const float GroundSearch = 12f;      // how far under a golem the ground is looked for: one may die in the air
        const float LargestGrowth = 2.5f;    // merged shards stop growing here

        static readonly List<Shard> shards = new List<Shard>();
        static readonly Random random = new Random();
        // The cube stands on a corner, so it reads as a crystal and not as a box.
        static readonly Quaternion OnCorner = Quaternion.AngleAxis(35.26f, new Vector3(1f, 0f, 0f)) * Quaternion.AngleAxis(45f, new Vector3(0f, 0f, 1f));

        /// <summary>How many lie or fly now (tests and tuning).</summary>
        public static int Count { get { return shards.Count; } }

        /// <summary>An enemy worth this much EXP died here. The mech hears of it even when it needs no more EXP.</summary>
        public static void Drop(Vector3 position, int worth)
        {
            if (MechPlayer.Active != null) MechPlayer.Active.NoteKill();
            RollRune(position, worth);   // not in Spill: runes also drop at the highest level, and not from scrapped parts
            Spill(position, worth);
        }

        // Now and then a golem leaves a rune: the more it is worth, the more often.
        static void RollRune(Vector3 position, int cost)
        {
            MechPlayer mech = MechPlayer.Active;
            if (mech == null || mech.RuneSlotCount == 0) return;   // nobody to collect it, or nowhere to put it
            if (random.NextDouble() * 100.0 >= RuneRules.Current.DropPercent(cost)) return;
            var missing = new List<WeaponEffect>();
            foreach (WeaponEffect rune in WeaponEffect.All)
                if (!mech.HasRune(rune) && !HasRune(rune)) missing.Add(rune);
            if (missing.Count > 0) DropRune(position, missing[random.Next(missing.Count)]);
        }

        /// <summary>This rune lies or flies here now.</summary>
        public static bool HasRune(WeaponEffect rune)
        {
            foreach (Shard shard in shards) if (ReferenceEquals(shard.Rune, rune)) return true;
            return false;
        }

        /// <summary>This rune comes out of something here. The mech has it at once if it can't be shown.</summary>
        public static void DropRune(Vector3 position, WeaponEffect rune)
        {
            if (rune == null || MechPlayer.Active == null) return;
            LevelRules rules = LevelRules.Current;
            Vector3 place = Beside(position, rules);
            Entity entity = rules.ShardPrefab != null ? rules.ShardPrefab.Instantiate(place, OnCorner) : null;
            if (entity == null) { MechPlayer.Active.FindRune(rune); return; }
            float size = RuneRules.Current.ShardSize;
            entity.Transform.Scale = new Vector3(size, size, size);
            Material material = RuneRules.Current.LookOf(rune).Shard;
            MeshRenderer mesh = entity.GetComponent<MeshRenderer>();
            if (material != null && mesh != null) mesh.Material = material;
            shards.Add(new Shard { Entity = entity, Position = place, Rune = rune });
            Log.Info("ExpShards: a rune dropped, " + rune.Name + ".");
        }

        /// <summary>This much EXP comes out of something here, without a kill (a scrapped part).</summary>
        public static void Spill(Vector3 position, int worth)
        {
            // Without this mech nobody would collect it (the networked test mech is another script).
            if (worth <= 0 || MechPlayer.Active == null || PlayerProgress.AtHighestLevel) return;
            LevelRules rules = LevelRules.Current;
            if (rules.ShardPrefab == null) { PlayerProgress.AddExp(worth); return; }

            Vector3 place = Beside(position, rules);
            Shard near = ExpCount() >= rules.MostShards ? Nearest(place) : null;
            if (near != null)
            {
                near.Worth += worth;
                Resize(near, rules);
                return;
            }
            Entity entity = rules.ShardPrefab.Instantiate(place, OnCorner);
            if (entity == null) { PlayerProgress.AddExp(worth); return; }   // the prefab is broken: the EXP is not lost
            var shard = new Shard { Entity = entity, Position = place, Worth = worth, Turn = (float)(random.NextDouble() * 360.0) };
            shards.Add(shard);
            Resize(shard, rules);
        }

        /// <summary>Once a frame. mech is its middle; collecting false (it is destroyed) leaves everything lying.</summary>
        public static void Update(Vector3 mech, bool collecting, float deltaTime)
        {
            if (shards.Count == 0) return;
            LevelRules rules = LevelRules.Current;
            float expRange = MechStats.Apply(MechStat.PickupRange, rules.PickupRange), runeRange = RuneRules.Current.PickupRange;
            for (int i = shards.Count - 1; i >= 0; i--)   // backwards, because collected ones are taken out on the way
            {
                Shard shard = shards[i];
                if (!shard.Entity.IsAlive) { shards.RemoveAt(i); Collect(shard); continue; }
                float range = shard.Rune != null ? runeRange : expRange;

                Vector3 way = mech - shard.Position;
                // Lying: the flat distance, so the range on the ground is the number in Level Rules.
                if (shard.Speed <= 0f && collecting && MechMath.Flat(way).Length <= range) shard.Speed = Math.Max(1f, rules.FlySpeed);
                if (shard.Speed > 0f && collecting)
                {
                    float step = shard.Speed * deltaTime, distance = way.Length;
                    shard.Speed += rules.FlyAcceleration * deltaTime;
                    if (distance <= ArriveDistance + step)   // this step would reach it, or go past
                    {
                        Entity.Destroy(shard.Entity);
                        shards.RemoveAt(i);
                        Collect(shard);
                        continue;
                    }
                    shard.Position += way * (step / distance);
                    shard.Entity.Transform.Position = shard.Position;
                }
                shard.Turn = (shard.Turn + TurnSpeed * deltaTime) % 360f;
                shard.Entity.Transform.Rotation = Quaternion.AngleAxis(shard.Turn, Vector3.Up) * OnCorner;
            }
        }

        // The mech gets what it held.
        static void Collect(Shard shard)
        {
            if (shard.Rune == null) PlayerProgress.AddExp(shard.Worth);
            else if (MechPlayer.Active != null) MechPlayer.Active.FindRune(shard.Rune);
        }

        /// <summary>The scene ends, and the entities go with it. give: the player gets the EXP that still lies there. Runes last for one scene and are lost.</summary>
        public static void Clear(bool give)
        {
            int left = 0;
            foreach (Shard shard in shards) left += shard.Worth;
            shards.Clear();   // the list is static: old shards would else be waiting in the next mission
            if (give) PlayerProgress.AddExp(left);
        }

        // A little to the side of position: the golem's weapon falls straight down.
        static Vector3 Beside(Vector3 position, LevelRules rules)
        {
            double angle = random.NextDouble() * Math.PI * 2.0;
            return Floating(position + new Vector3((float)Math.Cos(angle), 0f, (float)Math.Sin(angle)), position, rules.ShardHeight);
        }

        // Over the ground under place; over the ground under the golem if there is none (the edge of a cliff).
        static Vector3 Floating(Vector3 place, Vector3 golem, float height)
        {
            RaycastHit ground;
            var down = new Vector3(0f, -1f, 0f);
            place += Vector3.Up; golem += Vector3.Up;   // the crossbow golems' position is at their feet: a ray from there starts in the ground
            int mask = LayerMask.GetMask(PhysicsLayer.NonMoving);
            if (Physics.Raycast(place, down, out ground, GroundSearch, mask) || Physics.Raycast(golem, down, out ground, GroundSearch, mask))
                return ground.Point + Vector3.Up * height;
            return golem;   // nothing below at all
        }

        static int ExpCount()
        {
            int count = 0;
            foreach (Shard shard in shards) if (shard.Rune == null) count++;
            return count;
        }

        // The nearest shard with EXP, or null if there is none.
        static Shard Nearest(Vector3 place)
        {
            Shard best = null;
            foreach (Shard shard in shards)
                if (shard.Rune == null && (best == null || (shard.Position - place).Length < (best.Position - place).Length)) best = shard;
            return best;
        }

        // Worth 8 times as much = twice as large: the cube root, so the volume shows the worth.
        static void Resize(Shard shard, LevelRules rules)
        {
            if (!shard.Entity.IsAlive) return;
            float size = rules.ShardSize * Math.Min(LargestGrowth, (float)Math.Pow(Math.Max(1, shard.Worth), 1.0 / 3.0));
            shard.Entity.Transform.Scale = new Vector3(size, size, size);
        }
    }
}
