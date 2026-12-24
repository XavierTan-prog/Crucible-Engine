/*************************************************************************
* \file:         MechPlayer.Wreck.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          23 December 2026
* \version       1.1
* \brief         MechPlayer, part: how the player's wreck flies when it dies,
*                and the camera that goes with it.
*
* \details
*    MechDeathRagdoll.cs breaks the mech into its parts (legs, torso, each
*    mounted part). This file says how fast each part leaves:
*
*      Style       what killed it (HitStyle: a cut, a blast, a crush, a bolt, a
*                  whirl) picks one of DeathLook's five styles, or Other. A
*                  style says how much goes into the throw and how much into
*                  the burst, and how the parts tumble.
*      Throw       all parts together, away from the hit. Whoever hurts the
*                  mech says which way with ApplyDamageFrom; plain ApplyDamage
*                  (a debug key) has no direction, and the mech falls backwards.
*      Burst       each part on its own, outwards from the mech's middle. A part
*                  that sits on one side leaves to that side. The legs, torso
*                  and head sit in the middle, so they get the widest gaps left.
*      Tumble      each part turns around its own middle, at its own pace.
*      How hard    by all damage of the last DamageSeconds, not only the last
*                  hit: a small hit that finishes the mech off in a crowd still
*                  throws it properly.
*
*    Coming apart quickly matters for the physics too: two parts only bump into
*    each other once they have been apart (BodyDesc::m_wreck in the engine's
*    PhysicsSystem.h).
*
*    The camera follows the torso. Its pivot moves to a spot above it, and the
*    usual camera code (MechCameraObstacles) keeps the camera itself out of
*    walls and the ground from there.
*
* \history
*    -v1.0 First version.
*    -v1.1 The mech bursts instead of gliding off as a group: a direction and a
*          tumble for each part, by what killed it, and an explosion.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>How the parts leave after one kind of hit.</summary>
    [Serializable]
    public sealed class WreckStyle
    {
        [Range(0f, 1.5f)] [Tooltip("How much of the throw (Small Throw to Big Throw) all parts share, away from the hit. 1 = all of it")]
        public float Along = 0.35f;
        [Min(0f)] [Tooltip("Metres per second each part flies outwards from the mech's middle, each its own way")]
        public float Burst = 4f;
        [Tooltip("Metres per second upwards; the top of the mech gets more. Below 0 the top is slammed down instead")]
        public float Up = 4f;
        [Min(0f)] [Tooltip("Metres per second sideways. Cut: all parts to one side, along the cut. Whirl: each part around the mech. The others do not use it")]
        public float Sideways = 0f;
        [Min(0f)] [Tooltip("Turns per second each part starts to tumble with. The air slows it down")]
        public float Tumble = 1.5f;
    }

    /// <summary>The numbers, as one fold-out on the MechPlayer script.</summary>
    [Serializable]
    public sealed class DeathLook
    {
        [Header("Throw")]
        [Min(0f)] [Tooltip("Metres per second along the ground for a death by Small Damage or less. It never flies slower than this")]
        public float SmallThrow = 5.25f;
        [Min(0f)] [Tooltip("The same for a death by Big Damage or more. It never flies faster than this, apart from its own speed")]
        public float BigThrow = 8f;
        [Min(0f)] [Tooltip("Damage that gives the small throw. A golem's throwing axe does 50")]
        public float SmallDamage = 50f;
        [Min(0f)] [Tooltip("Damage that gives the big throw. A golem's cannon shell does 120 when it bursts at the feet, its usual hit, and 320 when it strikes the mech itself")]
        public float BigDamage = 200f;
        [Min(0f)] [Tooltip("All damage of this many seconds before the death counts, not only the last hit")]
        public float DamageSeconds = 0.5f;
        [Range(0f, 1f)] [Tooltip("How much of its own walking or dash speed the wreck keeps. Never the part that goes against the hit")]
        public float KeepSpeed = 0.6f;
        [Min(0f)] [Tooltip("Most metres per second along the ground, with its own speed")]
        public float MaxSpeed = 12f;

        [Header("Breaking apart, by what killed it")]
        [Tooltip("Sword and axe: the parts spin off to one side, along the cut")]
        public WreckStyle Cut = new WreckStyle { Along = 0.35f, Burst = 3f, Up = 3.5f, Sideways = 4f, Tumble = 1.8f };
        [Tooltip("Cannon: everything flies everywhere")]
        public WreckStyle Blast = new WreckStyle { Along = 0.25f, Burst = 5.5f, Up = 5f, Tumble = 2.2f };
        [Tooltip("Mace and ground slam: slammed down, then outwards low over the ground")]
        public WreckStyle Crush = new WreckStyle { Along = 0.1f, Burst = 5.5f, Up = -6f, Tumble = 1.4f };
        [Tooltip("Crossbow, blaster and sniper: thrown backwards, end over end")]
        public WreckStyle Bolt = new WreckStyle { Along = 0.85f, Burst = 3f, Up = 3.5f, Tumble = 2f };
        [Tooltip("The Spinner: the parts whirl off in a circle")]
        public WreckStyle Whirl = new WreckStyle { Along = 0.3f, Burst = 2.5f, Up = 3.5f, Sideways = 4.5f, Tumble = 2.2f };
        [Tooltip("Anything else")]
        public WreckStyle Other = new WreckStyle();

        [Header("Breaking apart, always")]
        [Min(1f)] [Tooltip("Big Damage bursts and tumbles this many times as hard as Small Damage")]
        public float BigBurst = 1.35f;
        [Range(0f, 1f)] [Tooltip("The torso's share of the burst. Low, because the camera follows it")]
        public float TorsoBurst = 0.5f;
        [Range(0f, 1f)] [Tooltip("How much the parts spring back off the ground and walls")]
        public float Bounce = 0.3f;
        [Range(0f, 1f)] [Tooltip("0 = the limbs trail behind and flail. 1 = every part flies stiff until it lands")]
        public float Stiffness = 0f;
        [Min(0f)] [Tooltip("Camera shake as it breaks, in the same metres as Damage Shake (0.16), which every hit gives. 0 = only that one")]
        public float Shake = 0.2f;

        /// <summary>The numbers for this kind of hit.</summary>
        public WreckStyle Of(HitStyle style)
        {
            WreckStyle found = style == HitStyle.Cut ? Cut : style == HitStyle.Blast ? Blast : style == HitStyle.Crush ? Crush
                             : style == HitStyle.Bolt ? Bolt : style == HitStyle.Whirl ? Whirl : Other;
            return found ?? new WreckStyle();
        }

        [Header("Camera")]
        [Tooltip("On: the camera goes with the wreck's torso. Off: it stays where the mech died")]
        public bool CameraFollows = true;
        [ShowIf("CameraFollows")] [Min(0f)] [Tooltip("The camera turns around a spot this many metres above the torso")]
        public float CameraHeight = 1.2f;
        [ShowIf("CameraFollows")] [Min(0.01f)] [Tooltip("Seconds the camera takes to catch up")]
        public float CameraSeconds = 0.4f;
    }

    public sealed partial class MechPlayer
    {
        public DeathLook deathLook = new DeathLook();

        // --- for QA and debugging ------------------------------------------------------------ //
        /// <summary>The last death's throw: the way it went, and the damage that counted.</summary>
        public Vector3 WreckThrow { get; private set; }
        public float WreckDamage { get; private set; }
        public HitStyle WreckStyleUsed { get; private set; }
        /// <summary>The camera is with the wreck now.</summary>
        public bool CameraFollowsWreck { get { return followsWreck; } }

        const float WreckMiddle = 1.4f;     // metres above the feet: the hips, which the parts are pushed away from
        const float DeepestFall = 25f;      // metres below the place it died: the camera follows no deeper
        const string BurstName = "Burst";   // the corpse kit's child with the explosion's particles
        const float BurstShakeSeconds = 0.3f;
        const float TopHigher = 0.4f;       // how much more of a style's Up the top of the mech gets than its hips, and how much less its feet
        const float ElbowRoom = 0.5f;       // metres free beyond a part's middle, or a wall counts as in its way
        const float BarrelLength = 1.8f;    // metres a weapon reaches ahead of its middle
        const float OwnSide = 0.35f;        // metres off the mech's middle from which a part has a side of its own to leave to
        const float OwnSpeedShare = 0.6f;   // its own speed is at most this much of the throw's, so the hit always decides the direction

        struct RecentHit { public float At, Amount; }
        readonly List<RecentHit> recentHits = new List<RecentHit>();
        Vector3 hitDirection;               // the last hit's, along the ground; zero = nobody said
        float hitDirectionAt;
        HitStyle hitStyle;                  // the last hit's
        float hitStyleAt;

        readonly System.Random wreckRandom = new System.Random();
        Vector3 wreckAway;                  // away from the hit, along the ground, one metre long
        float wreckPower;                   // how hard it breaks: 1 for Small Damage, Big Burst for Big Damage

        Entity wreckTorso;                  // the wreck's piece the camera follows (the torso's copy, else another)
        bool followsWreck;
        Vector3 wreckFollow;                // the point on the mech's level the camera follows, as CameraFollowPoint

        // ---------------------------------------------------------------------------- //
        // What hit it
        // ---------------------------------------------------------------------------- //

        /// <summary>ApplyDamage that also says which way the hit goes and what kind it is (CombatHealth.ApplyDamageFrom).</summary>
        public override bool ApplyDamageFrom(float amount, Vector3 direction, HitStyle style = HitStyle.Other)
        {
            bool alive = !IsDead;
            bool hurt = ApplyDamage(amount);
            // The amount as it was dealt: Health only reports what was left to take, which is little for the last hit.
            // A blast right after the shell that killed the mech still counts for the throw, but no longer turns it.
            if (hurt || (!alive && !ragdollDone && amount > 0f && MechMath.Finite(amount)))
                recentHits.Add(new RecentHit { At = Time.ElapsedTime, Amount = amount });
            if (!hurt) return false;
            float now = Time.ElapsedTime;
            recentHits.RemoveAll(hit => now - hit.At > 5f);   // only so that a long fight does not fill the list
            hitStyle = style;
            hitStyleAt = now;
            direction = MechMath.Flat(direction);
            if (!MechMath.Finite(direction.Length) || direction.Length < 0.001f) return true;
            hitDirection = direction.Normalized;
            hitDirectionAt = now;
            return true;
        }

        // ---------------------------------------------------------------------------- //
        // The throw
        // ---------------------------------------------------------------------------- //

        // Once per death, before the parts are placed.
        void PlanWreckThrow()
        {
            if (deathLook == null) deathLook = new DeathLook();
            float now = Time.ElapsedTime, window = Math.Max(0f, deathLook.DamageSeconds);
            float damage = 0f;
            // The death itself is up to a frame old, and a hit stop can hold that frame.
            foreach (RecentHit hit in recentHits) if (now - hit.At <= window + 0.1f) damage += hit.Amount;
            recentHits.Clear();
            Vector3 away = hitDirection.Length > 0f && now - hitDirectionAt <= window + 0.1f
                         ? hitDirection : MechMath.Flat(Transform.Forward).Normalized * -1f;
            hitDirection = Vector3.Zero;
            WreckStyleUsed = now - hitStyleAt <= window + 0.1f ? hitStyle : HitStyle.Other;
            hitStyle = HitStyle.Other;
            WreckStyle style = deathLook.Of(WreckStyleUsed);

            float size = MechMath.InverseLerp(deathLook.SmallDamage, deathLook.BigDamage, damage);
            float speed = MechMath.Lerp(deathLook.SmallThrow, deathLook.BigThrow, size);
            Vector3 own = MechMath.Flat(Velocity) * deathLook.KeepSpeed;
            float against = Vector3.Dot(own, away);
            if (against < 0f) own = own - away * against;   // running into the hit would cancel the throw
            Vector3 along = MechMath.ClampLength(away * speed + MechMath.ClampLength(own, speed * OwnSpeedShare), deathLook.MaxSpeed);
            WreckThrow = along * style.Along + Vector3.Up * style.Up;
            wreckAway = away;
            wreckPower = MechMath.Lerp(1f, Math.Max(1f, deathLook.BigBurst), size);
            WreckDamage = damage;
        }

        // How each part leaves: fills corpseVelocities and corpseSpins, in the order of corpsePieces.
        void PlanWreckParts()
        {
            corpseVelocities.Clear();
            corpseSpins.Clear();
            WreckStyle style = deathLook.Of(WreckStyleUsed);
            float scale = RigScale;
            // The tutorial's mech is half size. A throw's distance goes with the square of its speed, and a
            // smaller thing has to turn faster to turn as often before it lands.
            float slower = (float)Math.Sqrt(scale), faster = slower > 0.01f ? 1f / slower : 1f;
            Vector3 middle = Transform.WorldPosition + Vector3.Up * (WreckMiddle * scale);
            float cutSide = wreckRandom.Next(2) == 0 ? -1f : 1f;      // a swing does not say from which side it came
            List<Vector3> walls = KeepOutOfWalls(middle, scale);      // first: it moves parts
            List<float> ways = WreckWays(middle, OwnSide * scale);

            for (int i = 0; i < corpsePieces.Count; i++)
            {
                Vector3 outward = new Vector3((float)Math.Sin(ways[i]), 0f, (float)Math.Cos(ways[i]));
                if (walls[i].Length > 0f) outward = walls[i];
                float height = MechMath.Clamp((corpseMiddles[i].Y - middle.Y) / (WreckMiddle * scale), -1f, 1f);   // -1 at the feet, 0 at the hips
                float own = 0.8f + 0.4f * (float)wreckRandom.NextDouble();      // no two parts alike
                bool torso = corpsePieces[i].Name.StartsWith("Torso", StringComparison.Ordinal);

                Vector3 velocity = MechMath.Flat(WreckThrow) + outward * (style.Burst * wreckPower * own * (torso ? deathLook.TorsoBurst : 1f));
                // Slammed down: only what is above the hips has anywhere to go.
                velocity += Vector3.Up * (style.Up < 0f ? style.Up * Math.Max(0f, height) : style.Up * (1f + TopHigher * height));

                // The way it tumbles. Around "across" of a direction, a part rolls head over heels in that direction.
                Vector3 axis = Vector3.Cross(Vector3.Up, outward);
                if (WreckStyleUsed == HitStyle.Cut)
                {
                    velocity += Vector3.Cross(Vector3.Up, wreckAway) * (cutSide * style.Sideways);
                    axis = Vector3.Up * cutSide + outward * 0.35f;               // flat, like the blade, a little askew
                }
                else if (WreckStyleUsed == HitStyle.Whirl)
                {
                    velocity += Vector3.Cross(Vector3.Up, outward) * style.Sideways;
                    axis = Vector3.Up;
                }
                else if (WreckStyleUsed == HitStyle.Bolt) axis = Vector3.Cross(Vector3.Up, wreckAway);
                else if (WreckStyleUsed == HitStyle.Blast)
                    axis += new Vector3((float)wreckRandom.NextDouble() - 0.5f, (float)wreckRandom.NextDouble() - 0.5f, (float)wreckRandom.NextDouble() - 0.5f) * 1.6f;

                float into = Vector3.Dot(velocity, walls[i]);
                if (into < 0f) velocity -= walls[i] * into;      // beside a wall: nothing of the throw may press it in

                corpseVelocities.Add(velocity * slower);
                corpseSpins.Add(axis.Length > 0.01f ? axis.Normalized * (style.Tumble * 2f * (float)Math.PI * wreckPower * own * faster) : Vector3.Zero);
            }
        }

        // The mech itself is never inside a wall, but its arms and weapons can be: they do not collide while it lives.
        // Left there, a part would fly off behind the wall. So look from the mech's middle out to each part, and along
        // each weapon's barrel, and pull back what a wall is in the way of. Twice, for a corner has two walls.
        // Returns, for each part, the way away from the wall it was at (one metre long), or zero.
        List<Vector3> KeepOutOfWalls(Vector3 middle, float scale)
        {
            var walls = new List<Vector3>(new Vector3[corpsePieces.Count]);
            for (int i = 0; i < corpsePieces.Count; i++)
            {
                bool weapon = corpsePieces[i].Name.StartsWith("Part ", StringComparison.Ordinal);
                for (int look = 0; look < 2; look++)
                {
                    Vector3 axis = new Vector3(middle.X, corpseMiddles[i].Y, middle.Z);    // level with the part
                    Vector3 side = MechMath.Flat(corpseMiddles[i] - axis);
                    if (side.Length > 0.05f * scale) PullBack(i, axis, side.Normalized, side.Length + ElbowRoom * scale, walls);
                    if (weapon) PullBack(i, corpseMiddles[i], MechMath.Flat(Transform.Forward).Normalized, BarrelLength * scale, walls);
                }
            }
            return walls;
        }

        // Moves part i back by as much of `length` as a wall leaves no room for.
        void PullBack(int i, Vector3 from, Vector3 along, float length, List<Vector3> walls)
        {
            RaycastHit hit;
            if (!Physics.Raycast(from, along, out hit, length, LayerMask.GetMask(PhysicsLayer.NonMoving))) return;
            Vector3 back = along * (hit.Distance - length);
            corpsePieces[i].Transform.WorldPosition += back;
            corpseMiddles[i] += back;
            Vector3 away = MechMath.Flat(hit.Normal);
            if (away.Length < 0.3f) return;                      // a slope or a step: the part is free to roll over it
            away = away.Normalized;
            if (Vector3.Dot(walls[i], away) < 0.9f) away = walls[i] + away;      // a second wall: out of the corner
            if (away.Length > 0.01f) walls[i] = away.Normalized;
        }

        // The way each part flies outwards: an angle around the mech, no two close together. A part with a side of
        // its own (an arm, a shoulder) leaves to that side; the rest, and any that would follow another, take the
        // middle of the widest gap that is left.
        List<float> WreckWays(Vector3 middle, float ownSide)
        {
            const float Round = 2f * (float)Math.PI;
            int count = corpsePieces.Count;
            float apart = count > 0 ? Round / count * 0.6f : 0f;
            var ways = new List<float>(new float[count]);
            var taken = new List<float>();
            var later = new List<int>();
            for (int i = 0; i < count; i++)
            {
                Vector3 side = MechMath.Flat(corpseMiddles[i] - middle);
                float way = (float)Math.Atan2(side.X, side.Z);
                bool free = side.Length >= ownSide;
                foreach (float other in taken) if (Math.Abs(Math.IEEERemainder(way - other, Round)) < apart) free = false;
                if (free) { ways[i] = way; taken.Add(way); }
                else later.Add(i);
            }
            foreach (int i in later)
            {
                float way = (float)wreckRandom.NextDouble() * Round, widest = -1f;     // the first one, if none has a side: any way
                taken.Sort();
                for (int t = 0; t < taken.Count; t++)
                {
                    float next = t + 1 < taken.Count ? taken[t + 1] : taken[0] + Round;
                    if (next - taken[t] <= widest) continue;
                    widest = next - taken[t];
                    way = (taken[t] + next) * 0.5f;
                }
                ways[i] = way = (float)Math.IEEERemainder(way, Round);
                taken.Add(way);
            }
            return ways;
        }

        // In the frame the parts start to fly: the explosion, and a short shake. No hit stop: MechHitStop refuses
        // the dead, and the parts would hang in the air.
        void PlayBurst()
        {
            StartShake(deathLook.Shake, BurstShakeSeconds);
            Entity burst = corpseRoot != null && corpseRoot.IsAlive ? corpseRoot.FindChild(BurstName) : null;
            if (burst == null) return;
            burst.Transform.WorldPosition = Transform.WorldPosition + Vector3.Up * (WreckMiddle * RigScale);
            for (int i = 0; i < burst.Transform.ChildCount; i++)
            {
                Entity layer = burst.Transform.GetChild(i);
                if (layer == null || !layer.HasComponent<ParticleEmitter>()) continue;
                ParticleEmitter particles = layer.ParticleEmitter;
                if (Math.Abs(RigScale - 1f) > 0.01f)             // particles do not take their entity's size
                {
                    particles.SizeMin *= RigScale;  particles.SizeMax *= RigScale;
                    particles.SpeedMin *= RigScale; particles.SpeedMax *= RigScale;
                    particles.LightRange *= RigScale;
                }
                particles.Restart();
            }
        }

        // ---------------------------------------------------------------------------- //
        // The camera
        // ---------------------------------------------------------------------------- //

        // Every frame while dead, in place of UpdateDashCamera. False = there is no wreck to follow.
        bool UpdateWreckCamera(float deltaTime)
        {
            if (deathLook == null || !deathLook.CameraFollows || orbit == null || pivot == null || !pivot.IsAlive) return false;
            Vector3 torso;
            if (wreckTorso == null || !Ragdoll.TryGetPosition(wreckTorso, out torso)
                || torso.Y < Transform.WorldPosition.Y - DeepestFall * RigScale)
                return followsWreck;   // it is gone, or fell off the level: the camera stays where it was last

            if (!pivotLoose)           // with the camera trail off it hangs under the mech
            {
                if (!pivot.Transform.SetParent(null, true)) return false;
                pivotLoose = true;
            }
            viewYaw = orbit.Yaw;       // the player can still look around

            Vector3 up = Vector3.Up * ((pivotBaseY + lockHeight) * RigScale);   // PlaceCameraPivot adds it again
            Vector3 from = CameraFollowPoint + up;
            Vector3 above = torso + Vector3.Up * RoomAbove(torso, deathLook.CameraHeight * RigScale);
            Vector3 to = from + (above - from) * EaseShare(deathLook.CameraSeconds, deltaTime);
            if (avoidObstacles)
            {
                // It lags behind, so a corner can come between it and the wreck. The torso's own spot is always clear,
                // but it can lie so close to a wall that the camera's ball does not fit: then it stops at the wall.
                cameraObstacles.CameraRadius = cameraRadius;
                float clear = cameraObstacles.ClearShare(above, to, gameplayCamera, Entity);
                if (clear > 0.02f) to = above + (to - above) * clear;
                else to = from + (to - from) * cameraObstacles.ClearShare(from, to, gameplayCamera, Entity);
            }
            wreckFollow = to - up;
            followsWreck = true;
            return true;
        }

        // Metres free above the torso, at most wanted: a low roof or a cave.
        float RoomAbove(Vector3 at, float wanted)
        {
            float ball = cameraRadius * 1.2f;
            RaycastHit hit;
            if (!Physics.Raycast(at, Vector3.Up, out hit, wanted + ball, LayerMask.GetMask(PhysicsLayer.NonMoving))) return wanted;
            return Math.Max(0f, hit.Distance - ball);
        }
    }
}
