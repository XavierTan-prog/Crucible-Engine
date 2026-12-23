/* Start Header ************************************************************************/
/*!
\file       Critter.cs
\brief      A small animal that decorates the level: it hops about where it lives, keeps
            with its herd, and hops away from players and golems (22 Dec 2026).

            Purely for looks: no collider, no health, nothing in gameplay knows it is there.
            The models have no bones or clips (Models/Critters/PROP_Critter_*.glb); all the
            movement is made here: each hop is an arc from where it stands to a spot on the
            ground ahead, with a nose-up, nose-down tilt and a squash as it lands, so a herd
            reads as lively and a little silly, and shows how big the golems are.

            - At rest it waits a few seconds, then bobs on the spot or strolls a few hops to
              somewhere near its home (where it was placed or spawned).
            - When a player or a golem comes within Flee Radius it runs: longer, quicker hops
              away from whoever is near, until all of them are Calm Radius away. One that is
              very near (Panic Radius) makes it jump higher and faster.
            - It stays on the ground (the generated terrain's height if there is one, else a
              ray down onto the level's static geometry), will not hop up or down a step
              higher than Max Step, and turns aside from walls.
            - It keeps to ground that can be walked on (Keep To Walkable, 23 Dec): where the level
              has baked its navigation, a hop never lands on a cell enemies cannot stand on
              (a cliff, a terrain wall, an obstacle) nor crosses one. One that finds itself
              on such ground may hop anywhere, to get off it.
            - It lies along the ground it stands on (Tilt To Ground, 23 Dec): on a slope its
              body leans with the slope, so the uphill half of it is not buried.
            - When all is calm it wanders back toward its home.
            - With nothing under it where it starts (a scene with no ground to hit, 23 Dec) it
              lives on a flat plane at that height, rather than standing frozen.

            The herd (23 Dec; "boids": each one looks only at those near it, and the herd's
            movement comes out of that). Every critter knows of the others (a list kept here).
            - Room: no two stand on each other. A hop never lands where another critter is or
              is about to land, one that is crowded steps apart, and every hop is steered a
              little away from those too close. Nor does a hop land at a player's or golem's
              feet; a calm critter does not hop to within their Flee Radius at all, so a herd
              waits rather than walk up to a golem and bolt again.
            - Running together: one that sees danger sets its herd-mates within Alarm Radius
              running too, though they have seen nothing. Each then runs away from the danger,
              turned toward the way its neighbours run (Alignment; its leader counts double),
              kept in with them (Cohesion) and off them (Separation), so a herd leaves as a
              herd, not as a burst in all directions.
            - Follow the leader: CritterSpawner gives each herd a leader and tells the rest
              whom to follow (Join). When all is calm a follower keeps to a place of its own
              behind its leader: rows of a few abreast behind the first of a herd, a line of
              chicks behind each hen. The leader's strolls and its walk home after a scare
              take the rest along. One left far behind comes after it at a run.
            - A critter placed by hand has no leader: it takes whichever hand-placed critters
              are near as its herd, runs with them, and strolls toward them when it has
              drifted off.

            Put the script on an entity with a MeshRenderer (the Critter prefabs), or let a
            CritterSpawner make herds round the players. Local to each machine (not synced).
*/
/* End Header **************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class Critter : EntityScript
    {
        [Header("Running away")]
        [Tooltip("A player or golem this near (metres) makes it run")] public float fleeRadius = 9f;
        [Tooltip("It keeps running until everyone is this far away")] public float calmRadius = 14f;
        [Tooltip("Someone this near: it jumps higher and faster")] public float panicRadius = 3.5f;
        [Tooltip("Metres covered by one hop when running")] public float hopLength = 0.9f;
        [Tooltip("How high a running hop goes (metres)")] public float hopHeight = 0.3f;
        [Tooltip("Seconds one running hop takes")] public float hopSeconds = 0.26f;
        [Header("At rest")]
        [Tooltip("Metres from where it was placed that it wanders")] public float homeRadius = 4f;
        public float idleHopLength = 0.35f;
        public float idleHopHeight = 0.12f;
        public float idleHopSeconds = 0.3f;
        [Tooltip("Seconds it stands still between idle hops: at least / at most")] public float idleWaitMin = 1.5f;
        public float idleWaitMax = 5f;
        [Header("Look")]
        [Tooltip("How much it flattens on landing (0.2 = a fifth shorter for a moment)")] public float squash = 0.2f;
        [Tooltip("Degrees its nose tips up at take-off and down at landing")] public float tilt = 14f;
        [Tooltip("Degrees a second it can turn")] public float turnSpeed = 720f;
        [Header("Ground")]
        [Tooltip("It will not hop onto ground this much higher or lower (metres)")] public float maxStep = 0.8f;
        [Tooltip("It keeps off ground that enemies cannot walk on: cliffs, terrain walls, obstacles (needs the level's navigation bake)")] public bool keepToWalkable = true;
        [Tooltip("It leans with the slope it stands on, so its uphill side does not sink into the ground")] public bool tiltToGround = true;
        [Header("Herd")]
        [Tooltip("How much room it takes: metres from its middle that other critters keep out of (at size 1)")] public float bodyRadius = 0.3f;
        [Tooltip("How hard it steers away from critters that are too close (0 = it takes no notice)")] public float separation = 1.5f;
        [Tooltip("Running: how much it turns to run the way its herd runs (0 = straight away from the danger)")] public float alignment = 0.8f;
        [Tooltip("Running: how much it keeps in with its herd (0 = it does not care)")] public float cohesion = 0.35f;
        [Tooltip("Herd-mates within this many metres are the neighbours it runs with")] public float neighbourRadius = 5f;
        [Tooltip("A herd-mate within this many metres that runs from something sets it running too")] public float alarmRadius = 8f;
        [Tooltip("Following: how far behind its leader it keeps, in body widths")] public float followSpacing = 2f;

        // Who to run from: every player and golem, looked up a few times a second for all critters together.
        static readonly List<Vector3> threats = new List<Vector3>();
        static float threatsAt = -1f;
        const float ThreatRefresh = 0.2f;
        static readonly Random shared = new Random(20261222);
        static int groundMask = -1;

        // Every critter alive, for the herd rules. Each puts itself in on its first update. A new Play session (the clock
        // went back) empties the list: last session's critters are gone, whether or not they were told so.
        static readonly List<Critter> all = new List<Critter>();
        static int session;
        static float clock = -1f;
        const float Room = 1.3f;             // two critters like this many times their bodies' widths between their middles
        const float ThreatRoom = 1.5f;       // a hop does not land this near a player or golem (metres)

        Random random;
        Vector3 home, place, from, to;       // place: where it stands (on the ground)
        Vector3 baseScale;
        float hopT = -1f, hopTime, hopArc;   // hopT < 0: standing
        float wait, landed = 1f, yaw;
        float after;                         // how long it stands after the hop it is on
        bool fleeing;                        // it has itself seen something to run from
        bool spooked;                        // it runs because a herd-mate does
        float thinkIn;
        bool sized;
        bool flat;                           // nothing under it where it started: it lives on a flat plane at that height
        bool gone;
        float slopeX, slopeZ, slopeFromX, slopeFromZ;   // how the ground rises (metres a metre) along world X and Z where it stands, and where its hop began
        int listed = -1;                     // the session it put itself in the list for

        int herd;                            // 0: placed by hand (those near it are its herd); else the herd CritterSpawner made
        Critter leader;                      // whom it follows when all is calm (null: it leads, or is on its own)
        int slot;                            // which place behind its leader is its own (0 = the first)
        int followers;                       // how many follow it
        int abreast = 3;                     // how many of them stand side by side
        Vector3 heading = new Vector3(0f, 0f, -1f);   // the way its last hop went (its followers line up behind this)
        Vector3 runWay;                      // running: the way it chose
        Vector3 strollTo;                    // a stroll: where to, and how many more hops it may take
        int strollHops;
        float swayX, swayZ;                  // its place behind the leader is a little off the exact spot, so a herd is no grid

        /// <summary>
        /// CritterSpawner: which herd it is in and whom it follows when all is calm (null: it leads). side: how many of ITS
        /// followers stand side by side behind it. Call it straight after Instantiate.
        /// </summary>
        public void Join(int herdId, Critter follow, int side = 3)
        {
            herd = herdId;
            abreast = Math.Max(1, side);
            leader = ReferenceEquals(follow, this) ? null : follow;
            if (!ReferenceEquals(leader, null)) slot = leader.followers++;
        }

        /// <summary>The herd it is in (0: placed by hand) (QA).</summary>
        public int HerdId { get { return herd; } }
        /// <summary>Whom it follows; null when it leads or is on its own (QA).</summary>
        public Critter Leader { get { return Following(); } }
        /// <summary>True while it runs, from something it saw or because its herd runs (QA).</summary>
        public bool Running { get { return fleeing || spooked; } }
        /// <summary>Where it stands, or is about to land (QA).</summary>
        public Vector3 Where { get { return hopT >= 0f ? to : place; } }
        /// <summary>The room it takes, in metres, at the size it was made (QA).</summary>
        public float Radius { get { return Math.Max(0.01f, bodyRadius) * (sized ? Math.Abs(baseScale.X) : 1f); } }

        public override void OnCreate()
        {
            lock (shared) random = new Random(shared.Next());
            place = Transform.WorldPosition;
            float ground = GroundAt(place.X, place.Z, place.Y);
            if (!float.IsNaN(ground)) place = new Vector3(place.X, ground, place.Z);
            else flat = true;
            home = place;
            Vector3 f = Transform.Forward;
            yaw = faceTarget = (float)(Math.Atan2(-f.X, -f.Z) * 180.0 / Math.PI);
            heading = Facing();
            Slope(place, out slopeX, out slopeZ);
            swayX = Range(-0.15f, 0.15f); swayZ = Range(-0.15f, 0.15f);
            wait = Range(0f, Math.Max(0.1f, idleWaitMax));      // a herd does not move as one
            thinkIn = Range(0f, ThreatRefresh);
        }

        public override void OnDestroy()
        {
            gone = true;
            all.Remove(this);
        }

        public override void OnUpdate(float deltaTime)
        {
            float dt = Math.Max(0f, deltaTime);
            if (dt <= 0f) return;
            Enlist();
            // Its size as it was made: read on the first update, after whoever spawned it has set it (CritterSpawner).
            if (!sized) { baseScale = Transform.Scale; sized = true; }
            landed += dt;

            if (hopT >= 0f)
            {
                hopT += dt / Math.Max(0.05f, hopTime);
                if (hopT >= 1f)
                {
                    place = to; hopT = -1f; landed = 0f;
                    wait = after;
                    thinkIn = 0f;                      // look round on landing
                }
            }

            if (hopT < 0f)
            {
                thinkIn -= dt;
                if (thinkIn <= 0f)
                {
                    thinkIn = ThreatRefresh;
                    Vector3 away; float nearest;
                    Look(out away, out nearest);
                    if (nearest < fleeRadius) fleeing = true;
                    else if (nearest > calmRadius) fleeing = false;
                    // The herd's alarm: one that has seen nothing runs with those that have.
                    Vector3 theirs = Vector3.Zero;
                    spooked = !fleeing && Alarmed(out theirs);
                    if (fleeing) Run(away, nearest);
                    else if (spooked) Run(Flat(theirs + away * 0.5f).Normalized, nearest);
                    else
                    {
                        // Calm, and its leader has moved on (or it is crowded): it does not stand its whole wait out.
                        Critter lead = Following();
                        if (wait > 0.4f && ((!ReferenceEquals(lead, null) && Apart(Spot(lead), place) > Slack() * 1.5f) || Crowd().Length > 0.3f))
                            wait = Range(0.05f, 0.4f);
                    }
                }
                if (hopT < 0f && !Running)
                {
                    wait -= dt;
                    if (wait <= 0f) Calm();
                }
            }
            Show(hopT, dt);
        }

        // ---- the list of critters ----------------------------------------------------- //

        void Enlist()
        {
            float now = Time.ElapsedTime;
            if (now < clock - 0.5f) { all.Clear(); session++; threatsAt = -1f; }      // a new Play session
            clock = now;
            if (listed != session) { all.Add(this); listed = session; }
        }

        static bool Lost(Critter c) { return ReferenceEquals(c, null) || c.gone || c.Entity == null || !c.Entity.IsAlive; }

        // Whom it follows, if that one is still there.
        Critter Following()
        {
            if (!ReferenceEquals(leader, null) && (leader.gone || (leader.sized && Lost(leader)))) leader = null;
            return leader;
        }

        // ---- deciding: danger --------------------------------------------------------- //

        // The way straight away from everyone near (weighted to the nearest), and how far the nearest is.
        void Look(out Vector3 away, out float nearest)
        {
            RefreshThreats();
            away = Vector3.Zero; nearest = float.MaxValue;
            for (int i = 0; i < threats.Count; i++)
            {
                Vector3 d = new Vector3(place.X - threats[i].X, 0f, place.Z - threats[i].Z);
                float distance = d.Length;
                if (distance < nearest) nearest = distance;
                if (distance > calmRadius) continue;
                if (distance < 0.05f) { d = Turned(new Vector3(0f, 0f, -1f), Range(0f, 360f)); distance = 0.05f; }
                away = away + d * (1f / (distance * distance));
            }
            away = away.Normalized;
        }

        static void RefreshThreats()
        {
            float now = Time.ElapsedTime;
            if (threatsAt >= 0f && now >= threatsAt && now - threatsAt < ThreatRefresh) return;   // (a new Play session: the clock went back)
            threatsAt = now;
            threats.Clear();
            Entity[] players = Entity.FindAllWithTag("Player");
            if (players != null)
                for (int i = 0; i < players.Length; i++)
                    if (players[i] != null && players[i].IsAlive) threats.Add(players[i].Transform.WorldPosition);
            for (int i = 0; i < Enemy.All.Count; i++)
            {
                Enemy enemy = Enemy.All[i];
                if (!ReferenceEquals(enemy, null) && enemy.Entity != null && enemy.Entity.IsAlive) threats.Add(enemy.Transform.WorldPosition);
            }
            // (The same few times a second: critters that have gone leave the list.)
            for (int i = all.Count - 1; i >= 0; i--) if (Lost(all[i])) all.RemoveAt(i);
        }

        // A herd-mate near enough has itself seen something to run from: the way they run.
        bool Alarmed(out Vector3 way)
        {
            way = Vector3.Zero; bool any = false;
            for (int i = 0; i < all.Count; i++)
            {
                Critter other = all[i];
                if (ReferenceEquals(other, this) || other.herd != herd || !other.fleeing) continue;
                if (Apart(other.Where, place) > alarmRadius) continue;
                way = way + other.runWay; any = true;
            }
            way = Flat(way).Normalized;
            return any;
        }

        // Running. Boids: away from the danger, turned toward the way the herd runs (alignment), kept in with the herd
        // (cohesion) and off those too close (separation).
        void Run(Vector3 away, float nearest)
        {
            Vector3 steer = away;
            Critter lead = Following();
            Vector3 way = Vector3.Zero, middle = Vector3.Zero; int mates = 0;
            for (int i = 0; i < all.Count; i++)
            {
                Critter other = all[i];
                if (ReferenceEquals(other, this) || other.herd != herd) continue;
                Vector3 at = other.Where;
                if (Apart(at, place) > neighbourRadius) continue;
                mates++; middle = middle + at;
                if (other.Running) way = way + other.runWay * (ReferenceEquals(other, lead) ? 2f : 1f);
            }
            float behind = 0f;
            if (mates > 0)
            {
                steer = steer + Flat(way).Normalized * alignment;
                Vector3 inward = Flat(middle * (1f / mates) - place);
                float off = inward.Length;
                if (off > 0.01f) steer = steer + inward * (1f / off) * (cohesion * Math.Min(1f, off / Math.Max(0.1f, neighbourRadius * 0.5f)));
                behind = Vector3.Dot(inward, Flat(steer).Normalized);        // the herd is this far ahead of it
            }
            steer = Flat(steer + Crowd() * separation).Normalized;
            if (steer.Length < 1e-4f) steer = away.Length > 1e-4f ? away : Facing();
            runWay = steer;
            strollHops = 0;
            bool panic = fleeing && nearest < panicRadius;
            float keepUp = behind > 1f ? 1.15f : 1f;                           // a straggler stretches out
            after = 0f;
            Hop(Turned(steer, Range(-12f, 12f)), hopLength * (panic ? 1.25f : keepUp), hopHeight * (panic ? 1.7f : 1f), hopSeconds * (panic ? 0.85f : 1f), 160f);
        }

        // ---- deciding: when all is calm ----------------------------------------------- //

        void Calm()
        {
            // Too close to another: step apart first.
            Vector3 crowd = Crowd();
            if (crowd.Length > 0.3f)
            {
                after = Range(0.3f, 1.2f);
                if (Hop(Turned(crowd.Normalized, Range(-20f, 20f)), Math.Max(idleHopLength * 0.7f, Radius), idleHopHeight, idleHopSeconds, 100f)) return;
            }
            Critter lead = Following();
            if (!ReferenceEquals(lead, null)) Follow(lead);
            else Roam();
        }

        // Its own place behind its leader: rows of `abreast` behind the way the leader last went, the first straight behind.
        Vector3 Spot(Critter lead)
        {
            float gap = (Radius + lead.Radius) * Math.Max(1f, followSpacing);
            int row = slot / lead.abreast, column = slot % lead.abreast;
            float side = ((column + 1) / 2) * ((column & 1) == 1 ? -1f : 1f);          // 0, -1, 1, -2, 2 ...
            Vector3 back = lead.heading * -1f;
            Vector3 right = new Vector3(-back.Z, 0f, back.X);
            return lead.Where + back * (gap * (row + 1 + swayZ)) + right * (gap * (side * 0.9f + swayX));
        }

        // How far off its place a follower may be and still count as in it.
        float Slack() { return Math.Max(Radius * 0.8f, idleHopLength * 0.5f); }

        // Calm, with a leader: keep to its place behind the leader.
        void Follow(Critter lead)
        {
            Vector3 spot = Spot(lead);
            Vector3 d = Flat(spot - place);
            float gap = d.Length;
            if (gap <= Slack())
            {
                // In its place: a bob now and then.
                after = Range(idleWaitMin, Math.Max(idleWaitMin, idleWaitMax));
                if (Range(0f, 1f) >= 0.3f || !Hop(Facing(), 0f, idleHopHeight, idleHopSeconds, 0f)) wait = after * 0.5f;
                return;
            }
            // A little behind: small hops. Further: bigger ones. Left far behind: after it at a run.
            bool far = gap > hopLength * 3f, near = gap <= idleHopLength * 2.5f;
            float step = Math.Min(gap, far ? hopLength : near ? idleHopLength * 1.2f : hopLength * 0.7f);
            float height = far ? hopHeight * 0.7f : near ? idleHopHeight : (idleHopHeight + hopHeight) * 0.4f;
            Vector3 way = Flat(d * (1f / gap) + Crowd() * (separation * 0.5f)).Normalized;
            if (way.Length < 1e-4f) way = d * (1f / gap);
            after = near && !lead.Running ? Range(0.05f, 0.3f) : 0f;
            if (!Hop(way, step, height, near ? idleHopSeconds : hopSeconds * 1.1f, 60f, true, spot)) wait = Range(0.2f, 0.6f);
        }

        // Calm, with no one to follow (a leader, or one on its own): mostly it stands and bobs; now and then it strolls a
        // few hops to somewhere near home, and whoever follows it comes along.
        void Roam()
        {
            Vector3 homeward = Flat(home - place);
            float out_ = homeward.Length;
            bool far = out_ > homeRadius * 2.5f;            // far from home after a run: back at a trot, little rest
            if (strollHops <= 0)
            {
                if (out_ <= homeRadius && Range(0f, 1f) < 0.6f)
                {
                    after = Range(idleWaitMin, Math.Max(idleWaitMin, idleWaitMax));
                    if (!Hop(Facing(), 0f, idleHopHeight, idleHopSeconds, 0f)) wait = after;
                    return;
                }
                strollTo = out_ > homeRadius ? home
                    : home + Turned(new Vector3(0f, 0f, -1f), Range(0f, 360f)) * (homeRadius * (float)Math.Sqrt(Range(0f, 1f)));
                // Placed by hand, with others near: it keeps with them (half way to the middle of them when it has drifted off).
                Vector3 middle;
                if (herd == 0 && Mates(out middle) > 0 && Apart(middle, place) > neighbourRadius * 0.5f) strollTo = (strollTo + middle) * 0.5f;
                float step0 = Math.Max(0.05f, far ? hopLength * 0.8f : idleHopLength);
                strollHops = Math.Min(far ? 60 : 8, 1 + (int)(Apart(strollTo, place) / step0));
            }

            Vector3 d = Flat(strollTo - place);
            float gap = d.Length;
            float step = far ? hopLength * 0.8f : idleHopLength;
            if (gap < step * 0.5f) { strollHops = 0; wait = Range(idleWaitMin, Math.Max(idleWaitMin, idleWaitMax)); return; }
            Vector3 way = Flat(d * (1f / gap) + Crowd() * (separation * 0.5f)).Normalized;
            if (way.Length < 1e-4f) way = d * (1f / gap);
            strollHops--;
            after = far ? 0f : strollHops > 0 ? Range(0.1f, 0.45f) : Range(idleWaitMin, Math.Max(idleWaitMin, idleWaitMax)) * 1.5f;   // a rest after a stroll
            if (!Hop(Turned(way, Range(-15f, 15f)), Math.Min(step, gap), far ? hopHeight * 0.7f : idleHopHeight, far ? hopSeconds * 1.1f : idleHopSeconds, 60f, true, strollTo))
            {
                strollHops = 0; wait = Range(0.3f, 1f);
            }
        }

        // ---- the herd ----------------------------------------------------------------- //

        // Away from every critter that is too close (of any herd): the nearer, the harder. Zero when it has room.
        Vector3 Crowd()
        {
            Vector3 push = Vector3.Zero;
            for (int i = 0; i < all.Count; i++)
            {
                Critter other = all[i];
                if (ReferenceEquals(other, this)) continue;
                Vector3 d = Flat(place - other.Where);
                float room = (Radius + other.Radius) * Room, distance = d.Length;
                if (distance >= room) continue;
                d = distance < 0.01f ? Turned(new Vector3(0f, 0f, -1f), Range(0f, 360f)) : d * (1f / distance);   // on the same spot: any way out
                push = push + d * (1f - distance / room);
            }
            return push;
        }

        // The herd-mates within Neighbour Radius: how many, and the middle of them.
        int Mates(out Vector3 middle)
        {
            middle = Vector3.Zero; int n = 0;
            for (int i = 0; i < all.Count; i++)
            {
                Critter other = all[i];
                if (ReferenceEquals(other, this) || other.herd != herd) continue;
                Vector3 at = other.Where;
                if (Apart(at, place) > neighbourRadius) continue;
                middle = middle + at; n++;
            }
            if (n > 0) middle = middle * (1f / n);
            return n;
        }

        // Would a hop to there land on another critter, or too near a player or golem: at their feet when it runs, and
        // when it is calm anywhere near enough to set it running (so a herd waits rather than walk up to a golem and bolt
        // again)? Getting further from one it is already too close to is always allowed.
        bool Taken(Vector3 target)
        {
            float keep = Running ? ThreatRoom : Math.Max(ThreatRoom, fleeRadius * 1.1f);
            for (int i = 0; i < all.Count; i++)
            {
                Critter other = all[i];
                if (ReferenceEquals(other, this)) continue;
                Vector3 at = other.Where;
                float then = Apart(target, at);
                if (then < Radius + other.Radius && then <= Apart(place, at)) return true;
            }
            for (int i = 0; i < threats.Count; i++)
            {
                float then = Apart(target, threats[i]);
                if (then < keep && then <= Apart(place, threats[i])) return true;
            }
            return false;
        }

        // ---- hopping ------------------------------------------------------------------ //

        // Starts a hop that way if there is ground to land on and room there, trying a little to either side first (as far
        // round as `spread` degrees). False if boxed in. length 0: a bob on the spot.
        bool Hop(Vector3 direction, float length, float height, float seconds, float spread)
        {
            return Hop(direction, length, height, seconds, spread, false, Vector3.Zero);
        }

        // The same, for a hop on the way to somewhere (toward): it must end nearer to `goal` than it starts, so one that
        // cannot get to its place stands and waits rather than hop from side to side in front of what is in its way.
        bool Hop(Vector3 direction, float length, float height, float seconds, float spread, bool toward, Vector3 goal)
        {
            direction = new Vector3(direction.X, 0f, direction.Z).Normalized;
            if (direction.Length < 1e-4f) direction = Facing();
            float[] tries = { 0f, 50f, -50f, 100f, -100f, 160f };
            for (int i = 0; i < tries.Length; i++)
            {
                if (Math.Abs(tries[i]) > spread + 0.5f) break;
                Vector3 way = Turned(direction, tries[i]);
                Vector3 target = place + way * length;
                float ground = GroundAt(target.X, target.Z, place.Y);
                if (float.IsNaN(ground) && flat) ground = home.Y;
                if (float.IsNaN(ground) || Math.Abs(ground - place.Y) > maxStep) { if (length <= 0f) break; continue; }
                if (toward && Apart(target, goal) > Apart(place, goal) - 0.02f) continue;
                if (length > 0f && (Blocked(way, length) || Taken(target) || OffLimits(target))) continue;
                from = place; to = new Vector3(target.X, ground, target.Z);
                slopeFromX = slopeX; slopeFromZ = slopeZ;
                if (length > 0f) Slope(to, out slopeX, out slopeZ);
                hopT = 0f; hopTime = seconds; hopArc = height;
                if (length > 0f)
                {
                    heading = way;
                    faceTarget = (float)(Math.Atan2(-way.X, -way.Z) * 180.0 / Math.PI);
                }
                return true;
            }
            return false;
        }
        float faceTarget;

        // ---- the ground --------------------------------------------------------------- //

        // The ground's height at (x, z): the generated terrain's if there is one, else the level's static geometry
        // under a point a little above `near`. NaN: nothing there.
        static float GroundAt(float x, float z, float near)
        {
            float h = SpawnGround.HeightAt(x, z);
            if (!float.IsNaN(h)) return h;
            if (groundMask < 0) groundMask = LayerMask.GetMask(PhysicsLayer.NonMoving);
            RaycastHit hit;
            if (Physics.Raycast(new Vector3(x, near + 2f, z), new Vector3(0f, -1f, 0f), out hit, 8f, groundMask)) return hit.Point.Y;
            return float.NaN;
        }

        // Ground it may not hop to: not walkable in the level's navigation bake (a cliff, a terrain wall, an obstacle), or
        // with such ground in between. Nothing is off limits with no bake, nor to one already standing on such ground.
        bool OffLimits(Vector3 target)
        {
            if (!keepToWalkable || !Navigation.IsBaked || !Navigation.IsWalkable(place)) return false;
            return !Navigation.IsWalkable(target) || !Navigation.IsPathClear(place, target);
        }

        // How the ground rises round a spot, in metres a metre along world X and Z (from the ground a body's width either
        // side). Level where there is no ground to ask.
        void Slope(Vector3 at, out float alongX, out float alongZ)
        {
            alongX = 0f; alongZ = 0f;
            if (!tiltToGround) return;
            float r = Math.Max(0.12f, bodyRadius);
            float x0 = GroundAt(at.X - r, at.Z, at.Y), x1 = GroundAt(at.X + r, at.Z, at.Y), z0 = GroundAt(at.X, at.Z - r, at.Y), z1 = GroundAt(at.X, at.Z + r, at.Y);
            if (!float.IsNaN(x0) && !float.IsNaN(x1)) alongX = (x1 - x0) / (2f * r);
            if (!float.IsNaN(z0) && !float.IsNaN(z1)) alongZ = (z1 - z0) / (2f * r);
        }

        // A wall in the way of a hop (static geometry at chest height).
        bool Blocked(Vector3 way, float length)
        {
            if (groundMask < 0) groundMask = LayerMask.GetMask(PhysicsLayer.NonMoving);
            RaycastHit hit;
            return Physics.Raycast(place + Vector3.Up * 0.5f, way, out hit, length + 0.3f, groundMask);   // above a gentle rise in the ground
        }

        // ---- showing it --------------------------------------------------------------- //

        void Show(float t, float dt)
        {
            Vector3 position = place; float pitch = 0f, stretch = 0f;
            float riseX = slopeX, riseZ = slopeZ;
            if (t >= 0f)
            {
                float u = Math.Min(1f, t);
                riseX = slopeFromX + (slopeX - slopeFromX) * u; riseZ = slopeFromZ + (slopeZ - slopeFromZ) * u;
                position = from + (to - from) * u;
                position = new Vector3(position.X, position.Y + hopArc * 4f * u * (1f - u), position.Z);
                pitch = tilt * (1f - 2f * u) * Math.Min(1f, hopArc / 0.15f);
                stretch = 0.5f * squash * (float)Math.Sin(Math.PI * u);          // a little taller in the air
            }
            else if (landed < 0.14f) stretch = -squash * (1f - landed / 0.14f);     // flat for a moment on landing

            float turn = Math.Max(0f, turnSpeed) * dt;
            float off = faceTarget - yaw; off -= 360f * (float)Math.Floor((off + 180f) / 360f);
            yaw += Math.Max(-turn, Math.Min(turn, off));

            Transform.WorldPosition = position;
            // Forward is the entity's -Z: yaw about up, then the nose up (about its right) by the pitch.
            // The ground's lean, seen from the way it faces: nose up where it rises ahead, right side up where it rises to
            // its right (its right is +X when its forward is -Z; a turn about +Z lifts that side).
            Vector3 ahead = Facing();
            float lean = Math.Max(-35f, Math.Min(35f, (float)(Math.Atan(riseX * ahead.X + riseZ * ahead.Z) * 180.0 / Math.PI)));
            float roll = Math.Max(-35f, Math.Min(35f, (float)(Math.Atan(riseX * -ahead.Z + riseZ * ahead.X) * 180.0 / Math.PI)));
            Transform.WorldRotation = Quaternion.AngleAxis(yaw, Vector3.Up) * Quaternion.AngleAxis(pitch + lean, new Vector3(1f, 0f, 0f))
                * Quaternion.AngleAxis(roll, new Vector3(0f, 0f, 1f));
            float wide = 1f - stretch * 0.5f;
            Transform.Scale = new Vector3(baseScale.X * wide, baseScale.Y * (1f + stretch), baseScale.Z * wide);
        }

        Vector3 Facing()
        {
            double r = yaw * Math.PI / 180.0;
            return new Vector3(-(float)Math.Sin(r), 0f, -(float)Math.Cos(r));
        }

        static Vector3 Turned(Vector3 v, float degrees)
        {
            double r = degrees * Math.PI / 180.0; float c = (float)Math.Cos(r), s = (float)Math.Sin(r);
            return new Vector3(v.X * c + v.Z * s, 0f, -v.X * s + v.Z * c);
        }

        static Vector3 Flat(Vector3 v) { return new Vector3(v.X, 0f, v.Z); }

        // Metres between two points, seen from above.
        static float Apart(Vector3 a, Vector3 b) { float x = a.X - b.X, z = a.Z - b.Z; return (float)Math.Sqrt(x * x + z * z); }

        float Range(float a, float b) { return a + (float)random.NextDouble() * (b - a); }
    }
}
