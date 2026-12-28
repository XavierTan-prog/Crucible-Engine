/*************************************************************************
* \file:         EnemyGuard.cs
* \brief         Guarding: a golem standing between a ranged ally and the
*                player, taking the player's shots for it.
*
* \details
*    The graph's Guard Ally node (AI/EnemyMoveNodes.cs) drives it:
*
*        FindAllyToGuard   the nearest ranged ally nobody else guards (it
*                          keeps the one it has while it can)
*        GuardAlly         walk to the spot Distance in front of that ally,
*                          on the line towards the player, and face the
*                          player there
*        StopGuarding      let the ally go (the node ended)
*
*    A guard claims its ally while the node keeps calling GuardAlly; the claim
*    lapses on its own half a second after it stops (dead, frozen, another
*    state), so two guards never stack in front of one crossbow.
*
*    Its own side's shots pass through a guard (LetsAlliedShotsThrough):
*    it stands in its ally's line of fire on purpose. The player's shots
*    still hit it - that is the point.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed partial class Enemy
    {
        Enemy guarding;          // the ally it stands in front of (see IsGuarding)
        float guardingUntil;     // the claim lapses unless GuardAlly is called again by then
        bool guardInPlace;       // for the bit of slack once it has arrived

        const float GuardClaimSeconds = 0.5f;

        /// <summary>It is standing guard in front of an ally right now (the Guard Ally node).</summary>
        public bool IsGuarding
        {
            get { return guarding != null && Time.ElapsedTime < guardingUntil && !IsDead && Guardable(guarding); }
        }

        /// <summary>The ally it guards, or null.</summary>
        public Enemy GuardedAlly { get { return IsGuarding ? guarding : null; } }

        /// <summary>The golem guarding this one, or null.</summary>
        public Enemy GuardedBy
        {
            get
            {
                foreach (Enemy other in All)
                    if (other != null && other != this && other.guarding == this && other.IsGuarding) return other;
                return null;
            }
        }

        // Worth guarding: a live ranged golem that is not itself out guarding someone.
        static bool Guardable(Enemy e)
        {
            return e != null && e.IsReady && e.IsRanged && !(e.guarding != null && Time.ElapsedTime < e.guardingUntil);
        }

        /// <summary>
        /// The ally it should guard: the one it guards already while it is within 1.5x the radius,
        /// else the nearest ranged ally within `radius` that no other golem guards. Null if none.
        /// Claims nothing (the Ally To Guard condition asks this too).
        /// </summary>
        public Enemy FindAllyToGuard(float radius)
        {
            if (!IsReady) return null;
            if (IsGuarding && Flat(guarding.Position - Position).Length <= radius * 1.5f) return guarding;

            Enemy best = null;
            float nearest = radius;
            foreach (Enemy other in All)
            {
                if (other == this || !Guardable(other)) continue;
                float distance = Flat(other.Position - Position).Length;
                if (distance > nearest) continue;
                Enemy guard = other.GuardedBy;
                if (guard != null && guard != this) continue;     // taken
                best = other;
                nearest = distance;
            }
            return best;
        }

        /// <summary>
        /// Stands guard for `ally`: walks to the spot `distance` in front of it towards the player
        /// (beside it, facing its way, while there is no player) and faces the player there. True once
        /// it is on that spot. Call every frame; it claims the ally while it does.
        /// </summary>
        public bool GuardAlly(Enemy ally, float distance)
        {
            if (ally == null || !IsReady) { StopGuarding(); return false; }
            if (guarding != ally) guardInPlace = false;
            guarding = ally;
            guardingUntil = Time.ElapsedTime + GuardClaimSeconds;
            ClearPressure();                            // it is not in the horde's melee ring while guarding

            Vector3 from = ally.Position;
            bool facingPlayer = detected && target != null;
            Vector3 toward = facingPlayer ? Flat(target.Transform.WorldPosition - from) : ally.Facing;
            float gap = toward.Length;
            Vector3 direction = gap > 0.05f ? toward * (1f / gap) : ally.Facing;
            // Never past halfway to the player, never inside the ally.
            float along = facingPlayer ? Math.Min(distance, gap * 0.5f) : distance;
            along = Math.Max(along, ally.BodyRadius + BodyRadius + 0.2f);
            Vector3 spot = from + direction * along;

            Vector3 standing;
            if (!TryGoal(spot, out standing)) standing = spot;   // not straight there from here: walk round
            float off = Flat(standing - Position).Length;
            guardInPlace = off <= (guardInPlace ? 1.0f : 0.5f);  // a little slack once there, so it doesn't twitch
            if (guardInPlace)
            {
                CurrentAction = "Guard ally";
                Move(facingPlayer ? Intent.HoldFacing : Intent.Hold);
            }
            else
            {
                CurrentAction = "Move to guard ally";
                Move(Intent.Guard, standing);
            }
            return guardInPlace;
        }

        /// <summary>Keeps its claim on the ally while it is busy with a move (it stays where it is).</summary>
        public void KeepGuarding()
        {
            if (guarding != null && Guardable(guarding)) guardingUntil = Time.ElapsedTime + GuardClaimSeconds;
        }

        /// <summary>Lets its ally go.</summary>
        public void StopGuarding() { guarding = null; guardInPlace = false; }

        /// <summary>
        /// Does a shot from the enemies' side pass through this body? Yes for a golem out guarding
        /// (it stands in its ally's line of fire on purpose).
        /// </summary>
        public static bool LetsAlliedShotsThrough(Entity hit)
        {
            if (ReferenceEquals(hit, null) || !hit.IsAlive) return false;
            Enemy e = CombatHealth.Find(hit) as Enemy;
            return e != null && e.IsGuarding;
        }

        /// <summary>How far along a shot from `from` heading `direction` it is clear of this body (for skipping it).</summary>
        public float PastBody(Vector3 from, Vector3 direction)
        {
            float centre = Vector3.Dot(Position - from, direction);
            float sideways = Flat(direction).Length;
            return centre + (BodyRadius + 0.6f) / Math.Max(0.25f, sideways);
        }
    }
}
