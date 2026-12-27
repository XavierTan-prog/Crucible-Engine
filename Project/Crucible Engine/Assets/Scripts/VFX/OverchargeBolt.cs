/*************************************************************************
* \file:         OverchargeBolt.cs
* \date          28 December 2026
* \version       1.1
* \brief         The Overcharge rune's bolt, from the last hit on: an orb
*                gathers over the mech, shoots up, and the bolt strikes the
*                golem that was hit and those around it.
*
* \details
*    The order, in seconds: the orb grows until 0.15, is squashed until
*    0.21 and leaves. The bolt strikes at Delay (0.47) and flashes three
*    times, each time in a new shape, for 0.34.
*
*    It follows its golem until it strikes. If that one dies first, it falls
*    where the golem was last and still hurts the others there.
*
*    Every bolt that is called deals its damage. Only the looks have a
*    limit: the lines are Beam.Shoot streaks, and the engine keeps 128 of
*    those for the whole game and drops the oldest. A streak loses most of
*    its light in the first half of its life, so each one here lives for a
*    single frame and the flash is drawn again every frame.
*
*    The damage does not go through ConfirmHit (WeaponEffect.cs): it would
*    count as a hit itself and call the next bolt.
*
* \history
*    -v1.0 First version.
*    -v1.1 The flashes keep their light until they end, a wider glow, and
*          the orb's glow goes up with it.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class OverchargeBolt
    {
        // The orb. Metres and seconds.
        const float Gather = 0.15f, Squash = 0.06f, OrbHalf = 0.42f, FlatWide = 1.5f, FlatLow = 0.5f;   // squashed: this much wider and lower
        const float Pull = 390f;                                       // half its acceleration, m/s2: 35 m up after FlySeconds
        const float FlySeconds = 0.3f, Tail = 0.075f, LongestBall = 4.5f;   // the bottom follows Tail later, which stretches it
        const float ThinHalf = 0.15f, ThinIn = 0.09f;                  // it gets this thin on its way
        const float TrailWidth = 1f, OrbLamp = 16f;

        // The bolt.
        static readonly float[] FlashAt = { 0f, 0.12f, 0.22f, 0.34f };   // the last is the end
        static readonly float[] FlashPower = { 1.7f, 1.2f, 0.95f };
        const float Height = 24f, LeanX = 2.4f, LeanZ = 1.5f, Corner = 0.62f;
        const int Trunk = 16, Glows = 4, Forks = 6, ForkPieces = 3;

        const float OneFrame = 0.0001f;    // a streak's seconds: seen once, at full light
        const float Glow = 2.4f, Core = 0.6f;   // metres across, before the flash's power

        const int MostOrbs = 3;     // orbs at once
        const int MostFull = 1;     // bolts at once with side branches: 38 lines each, 20 without
        const int MostBolts = 2;    // bolts at once that are seen at all. The lines of the frame before still count, so 2 x (38 + 20) of the 128

        static readonly List<OverchargeBolt> bolts = new List<OverchargeBolt>();
        static readonly Random random = new Random();

        OverchargeRune rune;
        MechPlayer user;
        MechCombatTargets.Target target;   // null = it is dead
        Vector3 at, from, orbAt;           // the golem's middle, the mech at the hit, the orb's place
        float strike, time;
        int flash = -1;                    // the one of FlashPower that is seen now
        Vector3[] trunk;
        readonly List<Vector3[]> forks = new List<Vector3[]>();
        readonly List<float> forkWidths = new List<float>();
        bool struck, seen, full;
        Entity orb;
        Transform ball, glow;
        Beam trail;
        Light lamp;

        /// <summary>The last hit of the count landed: a bolt for the golem that was hit. strike: with the rune's Power in it.</summary>
        public static void Call(MechPlayer user, OverchargeRune rune, RuneHit hit, float strike)
        {
            var bolt = new OverchargeBolt
            {
                user = user, rune = rune, strike = strike, at = hit.Point, from = user.Transform.WorldPosition,
                target = hit.Victim != null && hit.Victim.IsAlive ? MechCombatTargets.Owning(hit.Victim) : null
            };
            int orbs = 0;
            foreach (OverchargeBolt other in bolts) if (other.orb != null) orbs++;
            if (orbs < MostOrbs) bolt.MakeOrb();
            bolts.Add(bolt);
        }

        /// <summary>Every frame.</summary>
        public static void Update(float deltaTime)
        {
            for (int i = bolts.Count - 1; i >= 0; i--)
                if (!bolts[i].Step(deltaTime)) { bolts[i].DropOrb(); bolts.RemoveAt(i); }
        }

        /// <summary>The player is going away, usually with the scene: bolts that were called no longer fall.</summary>
        public static void Clear()
        {
            foreach (OverchargeBolt bolt in bolts) bolt.DropOrb();
            bolts.Clear();
        }

        // False when it is over.
        bool Step(float deltaTime)
        {
            time += deltaTime;
            StepOrb();
            if (!struck)
            {
                if (target != null && target.Entity.IsAlive && MechCombatTargets.All.Contains(target)) at = target.AimPosition;
                else target = null;
                if (time < rune.Delay) return true;
                struck = true;
                Strike();
            }
            float since = time - rune.Delay;
            if (since >= FlashAt[FlashAt.Length - 1]) return false;
            if (!seen) return true;
            int now = 0;
            while (now + 1 < FlashPower.Length && since >= FlashAt[now + 1]) now++;
            if (now != flash) { flash = now; ShapeBolt(); }
            // Without time passing, the lines of the last frame are still there: more on top would only get brighter.
            if (deltaTime > 0f) DrawBolt(FlashPower[now], 1f - (since - FlashAt[now]) / (FlashAt[now + 1] - FlashAt[now]));
            return true;
        }

        // ---- Strike ------------------------------------------------------------------------

        void Strike()
        {
            Hurt();   // first: it measures from the golem's middle, and at moves to the ground below
            int others = 0;
            foreach (OverchargeBolt other in bolts) if (other != this && other.struck && other.seen) others++;
            seen = others < MostBolts;
            full = others < MostFull;
            if (!seen) return;

            RaycastHit under;
            if (Physics.Raycast(at + Vector3.Up * 1.5f, new Vector3(0f, -1f, 0f), out under, 8f, LayerMask.GetMask(PhysicsLayer.NonMoving), user.Entity))
            {
                at = under.Point;
                CombatVfx.HeavyBlowLanded(rune.Burst, null, at + Vector3.Up * 0.2f, rune.Radius, user.Entity);
                // The mark is made here and not by GroundMark.Place, which would only freshen a mace's brown mark that lies there already.
                if (rune.Mark != null && GroundMark.Count < GroundMark.Most)
                {
                    Entity mark = rune.Mark.Instantiate(at, Quaternion.AngleAxis(Mix(0f, 360f), Vector3.Up));
                    if (mark != null) mark.Transform.Scale = new Vector3(2f * rune.Radius, mark.Transform.Scale.Y, 2f * rune.Radius);
                }
            }
            CombatVfx.ShakeCamera(rune.Shake, rune.ShakeSeconds);
            if (rune.Sound == null) return;
            Entity voice = Audio.PlayClipAtPoint(rune.Sound, at, MechMath.Clamp01(rune.SoundVolume));
            if (voice == null) return;
            voice.AudioSource.MinDistance = 15f;   // the one-shot plays later this frame, with these
            voice.AudioSource.MaxDistance = 60f;
        }

        void Hurt()
        {
            foreach (MechCombatTargets.Target one in new List<MechCombatTargets.Target>(MechCombatTargets.All))   // a copy: a kill takes itself out of the list
            {
                if (one.Entity == null || !one.Entity.IsAlive || !one.Entity.IsActive) continue;
                bool main = ReferenceEquals(one, target);
                Vector3 offset = one.AimPosition - at;
                if (!main && (MechMath.Flat(offset).Length > rune.Radius || Math.Abs(offset.Y) > 3f)) continue;
                float damage = strike * (main ? rune.MainPercent : rune.NearPercent) / 100f;
                if (!(damage > 0f)) continue;
                Vector3 away = MechMath.Flat(main ? one.AimPosition - from : offset);   // the bolt stands on the main one, so that one goes away from the mech
                away = away.Length > 0.05f ? away.Normalized : new Vector3(0f, 0f, -1f);
                // With no push at all, a front shield would block from every side: it reads the side from the push.
                Vector3 push = away * Math.Max(0.02f, rune.PushSpeed);
                var golem = CombatHealth.Find(one.Entity) as IMeleeHitReceiver;
                if (golem != null) golem.ApplyMeleeHit(damage, push, away * rune.KillPush + Vector3.Up * rune.KillLift, rune.PushSpeed > 0f ? rune.PushSeconds : 0f);
                else if (one.OnDamage != null) one.OnDamage(damage, from);
            }
        }

        // ---- The bolt's lines ----------------------------------------------------------------

        // A new shape for the next flash: the trunk and its side branches.
        void ShapeBolt()
        {
            Camera camera = Camera.Main;
            Vector3 right = camera != null ? MechMath.Flat(camera.Entity.Transform.Right) : new Vector3(1f, 0f, 0f);   // corners go sideways on the screen, or half of them would not be seen
            right = right.Length > 0.01f ? right.Normalized : new Vector3(1f, 0f, 0f);
            trunk = Zigzag(at + new Vector3(LeanX, Height, LeanZ), at + Vector3.Up * 0.05f, Trunk, Corner, right);
            forks.Clear();
            forkWidths.Clear();
            if (!full) return;
            for (int f = 0; f < Forks; f++)
            {
                Vector3 a = trunk[8 + random.Next(7)];   // points 8 to 14 of 16 are 12 m to 3 m high
                float size = Mix(1.8f, 4f), side = f % 2 == 0 ? 1f : -1f;
                Vector3 b = a + right * (side * size * Mix(0.5f, 0.85f)) - Vector3.Up * Math.Min(a.Y - at.Y - 0.3f, size * Mix(0.45f, 0.75f));   // never into the ground
                forks.Add(Zigzag(a, b, ForkPieces, Corner * 0.5f, right));
                forkWidths.Add(Mix(0.4f, 0.6f));
            }
        }

        // This frame of the flash: a trunk of white pieces in a wide glow, and the side branches. left: 1 at its start, 0 at its end.
        void DrawBolt(float power, float left)
        {
            left = MechMath.Clamp01(left);
            float now = power * (0.5f + 0.5f * (float)Math.Pow(left, 0.7)), light = Math.Min(1f, 0.25f + 1.5f * left);   // thinner all the time, darker only at the end
            float core = Core * now * rune.BoltWidth, halo = Glow * (0.6f + 0.4f * now) * rune.BoltWidth;
            // The glow is wider than a corner: as many short pieces, their overlaps would show as blots.
            int step = Trunk / Glows;
            for (int i = 0; i < Trunk; i += step)
                Beam.Shoot(trunk[i], trunk[i + step], rune.BoltColor, halo, OneFrame, 1.2f * (0.3f + 0.7f * left));
            for (int i = 0; i < Trunk; i++)
            {
                // A bit past both corners, or each would have a notch on its outer side.
                Vector3 past = (trunk[i + 1] - trunk[i]).Normalized * (core * 0.2f);
                Beam.Shoot(trunk[i] - past, trunk[i + 1] + past, Color.White, core, OneFrame, 9f * light);
            }
            for (int f = 0; f < forks.Count; f++)
                for (int i = 0; i < ForkPieces; i++)
                    Beam.Shoot(forks[f][i], forks[f][i + 1], rune.BoltColor, core * forkWidths[f] * (1f - 0.3f * i), OneFrame, 7f * light, i == ForkPieces - 1 ? 0.1f : 0.7f);
        }

        // From a to b with a corner between each two pieces, mostly to the other side than the one before.
        static Vector3[] Zigzag(Vector3 a, Vector3 b, int pieces, float corner, Vector3 right)
        {
            var points = new Vector3[pieces + 1];
            float side = random.Next(2) == 0 ? -1f : 1f;
            for (int i = 0; i <= pieces; i++)
            {
                bool end = i == 0 || i == pieces;
                points[i] = a + (b - a) * ((i + (end ? 0f : Mix(-0.3f, 0.3f))) / pieces);
                if (end) continue;
                if (random.NextDouble() < 0.8) side = -side;
                points[i] = points[i] + right * (side * corner * Mix(0.45f, 1.15f));
            }
            return points;
        }

        // ---- The orb ---------------------------------------------------------------------------

        void MakeOrb()
        {
            PlaceOrb();
            orb = Effect.Play(rune.Orb, orbAt);   // it has no EffectLife: DropOrb gives it back
            if (orb == null) return;
            // It may be a copy that was used before, so everything is put back to the start.
            Entity part = orb.FindChild("Ball");
            ball = part != null ? part.Transform : null;
            if (ball != null) ball.Scale = Vector3.One * 0.01f;
            trail = Beam.Of(orb.FindChild("Trail"));
            if (trail != null) trail.On = false;
            part = orb.FindChild("Lamp");
            lamp = part != null && part.HasComponent<Light>() ? part.Light : null;
            if (lamp != null) lamp.Intensity = 0f;
            part = orb.FindChild("Glow");
            glow = part != null ? part.Transform : null;
            if (glow != null) glow.Position = Vector3.Zero;
            if (part != null && part.HasComponent<ParticleEmitter>()) part.ParticleEmitter.Restart();
        }

        // Over the mech while there is one, otherwise it stays where it was.
        void PlaceOrb()
        {
            if (user != null && user.Entity.IsAlive && !user.Health.IsDead) orbAt = user.Feet + Vector3.Up * rune.OrbHeight;
        }

        void DropOrb()
        {
            if (orb != null && orb.IsAlive) Effect.Stop(orb);
            orb = null;
        }

        void StepOrb()
        {
            if (orb == null) return;
            float fly = time - Gather - Squash;   // seconds since it left
            if (!orb.IsAlive || fly > FlySeconds) { DropOrb(); return; }
            if (fly < 0f) { PlaceOrb(); orb.Transform.Position = orbAt; }

            float grow = Math.Min(1f, time / Gather), pop = grow < 1f ? 1.12f * (float)Math.Sin(grow * 2.02f) : 1f;   // a bit too big on the way
            float flat = fly < 0f ? MechMath.SmoothStep01((time - Gather) / Squash) : Math.Max(0f, 1f - fly / 0.03f);
            float f = Math.Max(0f, fly), late = Math.Max(0f, f - Tail), up = Pull * f * f, low = Pull * late * late;
            float half = OrbHalf * pop * (1f + (FlatWide - 1f) * flat);
            half += (ThinHalf - half) * MechMath.SmoothStep01(f / ThinIn);
            float high = OrbHalf * pop * (1f + (FlatLow - 1f) * flat);
            float top = high + up, tall = Math.Min(LongestBall, top - (low - high));
            float middle = top - tall * 0.5f;
            if (ball != null)
            {
                ball.Position = Vector3.Up * middle;
                ball.Scale = new Vector3(half * 2f, tall, half * 2f);   // the built-in Sphere is 1 m across
            }
            if (glow != null) glow.Position = Vector3.Up * middle;
            if (trail != null && fly > 0f)
            {
                // Wide at the ball. The prefab's End Width 0 makes it a point at the bottom, which stays where the orb left.
                trail.Start = Vector3.Up * middle;
                trail.LocalEnd = Vector3.Zero;
                trail.Width = TrailWidth * (1f - MechMath.SmoothStep01((f - 0.1f) / 0.2f));
                if (!trail.On) trail.On = true;
            }
            if (lamp != null) lamp.Intensity = OrbLamp * grow * Math.Max(0f, 1f - up / 9f);   // it stays below, so it goes out as the orb leaves
        }

        static float Mix(float a, float b) { return a + (b - a) * (float)random.NextDouble(); }
    }
}
