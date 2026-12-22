/* Start Header ************************************************************************/
/*!
\file       CritterSpawner.cs
\brief      Keeps a few herds of critters round the players, in any level (22 Dec 2026).

            The levels are generated, so critters cannot be placed by hand in them. One of
            these in a scene (the Critter Spawner prefab) keeps Herds herds alive: each a
            handful of one kind of animal (Critter.cs: sheep, goats, bison), put down on open
            ground some way from a player, and removed again once every player has left it far
            behind, so there are always some about wherever the fight moves and never more
            than a set number in all. Purely for looks; local to each machine (not synced).

            Some herds are flocks of chickens instead (Flock Share): one rooster, two to four
            hens and two to five chicks, close together.

            Out Of Sight (23 Dec): a herd is only put where this machine's player cannot see it
            (SpawnView: off the screen, or behind a hill or the level's geometry), so herds do not
            pop into view. With nowhere hidden to put one, it waits. Not in a scene with no player.

            Each herd gets a leader, and the rest are told whom to follow (Critter.Join, 23 Dec;
            the herd rules themselves are in Critter.cs). A flock: the rooster leads, the hens
            follow it side by side, and the chicks trail after the hens in lines. Any other
            herd: the first grown animal leads and the rest follow it in rows, the young at
            the back.

            A scene with no player in it (a test scene, 23 Dec): after two seconds the herds
            are put close round this entity instead (Solo Radius), on the ground there, or at
            this entity's own height when there is nothing under it to stand on. Should a
            player appear later, those herds go and are made again round the player.
            The Console says once when it does this, when the first herd is placed, and why
            when it has found no room for a herd for ten seconds.

            A herd appears between Ring Min and Ring Max metres from a player, where the
            ground is walkable (when the level has a navigation bake) and within Max Slope of
            the spot's centre. Each animal gets a random facing and size (now and then a
            young one, Young Scale).
*/
/* End Header **************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class CritterSpawner : EntityScript
    {
        [Tooltip("The animals: each herd is one of these, picked at random (leave any empty)")] public Prefab critterA;
        public Prefab critterB;
        public Prefab critterC;
        [Tooltip("Chickens: a flock is one rooster, 2 to 4 hens and 2 to 5 chicks (leave any empty)")] public Prefab rooster;
        public Prefab hen;
        public Prefab chick;
        [Tooltip("How many of the herds are flocks of chickens (0..1)")] public float flockShare = 0.4f;
        [Tooltip("Herds kept alive round the players")] public int herds = 5;
        [Tooltip("Animals in a herd: at least / at most")] public int herdMin = 3;
        public int herdMax = 7;
        [Tooltip("Metres across which a herd is spread")] public float herdSpread = 5f;
        [Tooltip("A herd appears this far from a player: at least / at most (metres)")] public float ringMin = 40f;
        public float ringMax = 75f;
        [Tooltip("A herd is removed when every player is further than this from it (metres)")] public float removeBeyond = 120f;
        [Tooltip("Size of an animal, x its prefab's: at least / at most")] public float scaleMin = 0.85f;
        public float scaleMax = 1.15f;
        [Tooltip("How many of a herd are young (0..1), and their size")] public float youngShare = 0.25f;
        public float youngScale = 0.6f;
        [Tooltip("Ground under a herd may differ this much in height across it (metres)")] public float maxSlope = 2.5f;
        [Tooltip("A herd only appears where the player cannot see it: off screen, or behind a hill or the level")] public bool outOfSight = true;

        const float StartDelay = 3f;     // seconds before the first herd: a generated level builds its ground and bakes its navigation first
        const float SoloAfter = 2f;      // seconds with no player ever seen before herds are put round this entity
        const float SoloRadius = 12f;    // ... within this many metres of it

        sealed class Herd { public Vector3 Centre; public readonly List<Entity> Animals = new List<Entity>(); }
        readonly List<Herd> alive = new List<Herd>();
        readonly List<Vector3> players = new List<Vector3>();
        readonly Random random = new Random();
        float checkIn;
        int turn;
        bool seenPlayer, solo;           // solo: no player in the scene, the herds are round this entity
        float noPlayerFor, lived;
        int misses, triesNoGround, triesNotWalkable, triesCrowded, triesEmpty, triesSeen;
        bool toldFirst, toldStuck, toldNoPrefabs;
        static int groundMask = -1;
        static int herdIds;              // every herd made gets its own number (0 is for critters placed by hand)

        /// <summary>Animals alive now (QA).</summary>
        public int Count { get { int n = 0; for (int i = 0; i < alive.Count; i++) n += alive[i].Animals.Count; return n; } }

        public override void OnUpdate(float deltaTime)
        {
            checkIn -= Math.Max(0f, deltaTime);
            if (checkIn > 0f) return;
            checkIn = 0.5f;
            lived += 0.5f;

            players.Clear();
            Entity[] found = Entity.FindAllWithTag("Player");
            if (found != null)
                for (int i = 0; i < found.Length; i++)
                    if (found[i] != null && found[i].IsAlive) players.Add(found[i].Transform.WorldPosition);
            if (players.Count > 0)
            {
                // The first player to appear: herds put round this entity while there was none go, and are made again round the player.
                if (solo) { for (int i = 0; i < alive.Count; i++) Remove(alive[i]); alive.Clear(); solo = false; misses = 0; }
                seenPlayer = true;
            }
            else
            {
                if (seenPlayer) return;                      // the players are gone for now: leave the herds as they are
                noPlayerFor += 0.5f;
                if (noPlayerFor < SoloAfter) return;         // (a player made a moment after the scene starts)
                if (!solo)
                {
                    solo = true; misses = 0;
                    Log.Info("[CritterSpawner] No entity tagged Player in this scene: the herds are put within " + SoloRadius + " m of this entity instead.");
                }
                players.Add(Transform.WorldPosition);
            }

            // Herds every player has left behind go.
            for (int i = alive.Count - 1; i >= 0; i--)
            {
                bool near = false;
                for (int p = 0; p < players.Count && !near; p++) near = Flat(players[p], alive[i].Centre) <= removeBeyond;
                if (near) continue;
                Remove(alive[i]); alive.RemoveAt(i);
            }
            // One new herd at a time (twice a second), so a level fills in over a few seconds without a hitch.
            // (Not in the first seconds: the navigation bake is what keeps herds inside the map.)
            if (lived < StartDelay || alive.Count >= Math.Max(0, herds)) return;
            if (TrySpawn(players[turn++ % players.Count]))
            {
                misses = 0;
                if (!toldFirst)
                {
                    toldFirst = true;
                    Herd first = alive[alive.Count - 1];
                    Log.Info("[CritterSpawner] First herd placed: " + first.Animals.Count + " animals at (" + first.Centre.X.ToString("0.0") + ", "
                        + first.Centre.Y.ToString("0.0") + ", " + first.Centre.Z.ToString("0.0") + ").");
                }
            }
            else if (++misses == 20 && !toldStuck)
            {
                toldStuck = true;
                Log.Warning("[CritterSpawner] No room found for a herd in 10 seconds. Tries: " + triesNoGround + " had no ground, " + triesNotWalkable
                    + " were not walkable, " + triesCrowded + " were too near a herd or a player, " + triesSeen + " were in the player's view, " + triesEmpty + " had no room for any animal. "
                    + (solo ? "" : "Herds go " + ringMin + " to " + ringMax + " m from a player (Ring Min / Ring Max): lower them for a small level."));
            }
        }

        public override void OnDestroy()
        {
            for (int i = 0; i < alive.Count; i++) Remove(alive[i]);
            alive.Clear();
        }

        // Puts one herd down near `player` (in a scene with none: this entity). False if no room was found this time.
        bool TrySpawn(Vector3 player)
        {
            // Who is in it: a flock of chickens, or a handful of one kind.
            var members = new List<Prefab>();
            Prefab[] kinds = { critterA, critterB, critterC };
            int have = 0;
            for (int i = 0; i < kinds.Length; i++) if (kinds[i] != null) have++;
            bool flock = (rooster != null || hen != null || chick != null) && (have == 0 || random.NextDouble() < flockShare);
            if (flock)
            {
                if (rooster != null) members.Add(rooster);
                if (hen != null) for (int n = random.Next(2, 5); n > 0; n--) members.Add(hen);
                if (chick != null) for (int n = random.Next(2, 6); n > 0; n--) members.Add(chick);
            }
            else
            {
                if (have == 0)
                {
                    if (!toldNoPrefabs) { toldNoPrefabs = true; Log.Warning("[CritterSpawner] No animal prefab is set (Critter A / B / C, Rooster, Hen, Chick): nothing to place."); }
                    return false;
                }
                Prefab kind = null;
                for (int pick = random.Next(have), i = 0; i < kinds.Length; i++)
                    if (kinds[i] != null && pick-- == 0) kind = kinds[i];
                for (int n = random.Next(Math.Max(1, herdMin), Math.Max(herdMin, herdMax) + 1); n > 0; n--) members.Add(kind);
            }
            float spread = flock ? herdSpread * 0.5f : herdSpread;     // small birds keep closer together
            // A scene with no player and nothing under this entity to stand on: the animals live at this entity's height.
            bool bare = solo && float.IsNaN(GroundAt(player.X, player.Z, player.Y));

            for (int attempt = 0; attempt < 6; attempt++)
            {
                double angle = random.NextDouble() * Math.PI * 2.0;
                float distance = solo ? Range(2f, SoloRadius) : Range(ringMin, Math.Max(ringMin, ringMax));
                Vector3 centre = new Vector3(player.X + (float)Math.Cos(angle) * distance, player.Y, player.Z + (float)Math.Sin(angle) * distance);
                float ground = bare ? player.Y : GroundAt(centre.X, centre.Z, player.Y);
                if (float.IsNaN(ground)) { triesNoGround++; continue; }
                centre = new Vector3(centre.X, ground, centre.Z);
                if (Navigation.IsBaked && !Navigation.IsWalkable(centre)) { triesNotWalkable++; continue; }
                bool crowded = false;                    // not on top of another herd, nor nearer another player than the ring
                for (int i = 0; i < alive.Count && !crowded; i++) crowded = Flat(alive[i].Centre, centre) < herdSpread * (solo ? 0.8f : 3f);
                for (int p = 0; p < players.Count && !crowded && !solo; p++) crowded = Flat(players[p], centre) < ringMin * 0.9f;
                if (crowded) { triesCrowded++; continue; }
                if (outOfSight && !solo && InView(centre, spread)) { triesSeen++; continue; }

                var herd = new Herd { Centre = centre };
                var made = new List<Critter>(); var madeFrom = new List<Prefab>(); var madeYoung = new List<bool>();
                for (int n = 0; n < members.Count; n++)
                {
                    double a = random.NextDouble() * Math.PI * 2.0;
                    float r = spread * 0.5f * (float)Math.Sqrt(random.NextDouble());
                    float x = centre.X + (float)Math.Cos(a) * r, z = centre.Z + (float)Math.Sin(a) * r;
                    float y = bare ? centre.Y : GroundAt(x, z, centre.Y);
                    if (float.IsNaN(y) || Math.Abs(y - centre.Y) > maxSlope) continue;
                    if (Navigation.IsBaked && !Navigation.IsWalkable(new Vector3(x, y, z))) continue;
                    Entity animal = members[n].Instantiate(new Vector3(x, y, z), Quaternion.AngleAxis(Range(0f, 360f), Vector3.Up));
                    if (animal == null || !animal.IsAlive) continue;
                    bool young = !flock && random.NextDouble() < youngShare;
                    float size = young ? youngScale : Range(scaleMin, Math.Max(scaleMin, scaleMax));
                    animal.Transform.Scale = animal.Transform.Scale * size;     // before its Critter starts (next frame), which keeps this size
                    herd.Animals.Add(animal);
                    Critter critter = animal.GetComponent<Critter>();
                    if (!ReferenceEquals(critter, null)) { made.Add(critter); madeFrom.Add(members[n]); madeYoung.Add(young); }
                }
                if (herd.Animals.Count > 0) { Link(made, madeFrom, madeYoung, flock); alive.Add(herd); return true; }
                triesEmpty++;
            }
            return false;
        }

        // Who follows whom when all is calm (Critter.Join). A flock: the hens follow the rooster side by side, and the
        // chicks trail after the hens in lines, each behind the last. Any other herd: the first grown animal leads and the
        // rest follow it three abreast, the young in the last rows.
        void Link(List<Critter> made, List<Prefab> from, List<bool> young, bool flock)
        {
            if (made.Count == 0) return;
            int id = ++herdIds;
            if (flock)
            {
                Critter lead = null;
                var hens = new List<Critter>(); var chicks = new List<Critter>();
                for (int i = 0; i < made.Count; i++)
                {
                    if (ReferenceEquals(from[i], rooster) && ReferenceEquals(lead, null)) lead = made[i];
                    else if (ReferenceEquals(from[i], chick)) chicks.Add(made[i]);
                    else hens.Add(made[i]);
                }
                if (ReferenceEquals(lead, null))           // no rooster: a hen leads, else a chick
                {
                    List<Critter> pick = hens.Count > 0 ? hens : chicks;
                    lead = pick[0]; pick.RemoveAt(0);
                }
                lead.Join(id, null, Math.Max(1, hens.Count));
                for (int i = 0; i < hens.Count; i++) hens[i].Join(id, lead, 1);
                var tail = new List<Critter>(hens);        // the last of each line
                if (tail.Count == 0) tail.Add(lead);
                for (int i = 0; i < chicks.Count; i++)
                {
                    int line = i % tail.Count;
                    chicks[i].Join(id, tail[line], 1);
                    tail[line] = chicks[i];
                }
                return;
            }
            var order = new List<Critter>();               // the grown ones first: the first of them leads
            for (int i = 0; i < made.Count; i++) if (!young[i]) order.Add(made[i]);
            for (int i = 0; i < made.Count; i++) if (young[i]) order.Add(made[i]);
            order[0].Join(id, null);
            for (int i = 1; i < order.Count; i++) order[i].Join(id, order[0]);
        }

        // Would the player see a herd put there: its middle, or any of four places round its edge?
        static bool InView(Vector3 centre, float spread)
        {
            if (SpawnView.Sees(centre)) return true;
            float r = spread * 0.5f;
            for (int i = 0; i < 4; i++)
            {
                float x = centre.X + (i == 0 ? r : i == 1 ? -r : 0f), z = centre.Z + (i == 2 ? r : i == 3 ? -r : 0f);
                float y = GroundAt(x, z, centre.Y);
                if (SpawnView.Sees(new Vector3(x, float.IsNaN(y) ? centre.Y : y, z))) return true;
            }
            return false;
        }

        static void Remove(Herd herd)
        {
            for (int i = 0; i < herd.Animals.Count; i++)
                if (herd.Animals[i] != null && herd.Animals[i].IsAlive) Entity.Destroy(herd.Animals[i]);
            herd.Animals.Clear();
        }

        static float GroundAt(float x, float z, float near)
        {
            float h = SpawnGround.HeightAt(x, z);
            if (!float.IsNaN(h)) return h;
            if (groundMask < 0) groundMask = LayerMask.GetMask(PhysicsLayer.NonMoving);
            RaycastHit hit;
            if (Physics.Raycast(new Vector3(x, near + 40f, z), new Vector3(0f, -1f, 0f), out hit, 120f, groundMask)) return hit.Point.Y;
            return float.NaN;
        }

        static float Flat(Vector3 a, Vector3 b) { float x = a.X - b.X, z = a.Z - b.Z; return (float)Math.Sqrt(x * x + z * z); }
        float Range(float a, float b) { return a + (float)random.NextDouble() * (b - a); }
    }
}
