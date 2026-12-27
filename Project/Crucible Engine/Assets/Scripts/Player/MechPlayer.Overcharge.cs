/*************************************************************************
* \file:         MechPlayer.Overcharge.cs
* \date          28 December 2026
* \version       1.0
* \brief         MechPlayer, part: counts the hits of weapons with the
*                Overcharge rune and calls its bolt.
*
* \details
*    Called from MechPlayer.Progress.cs: NoteOvercharge for each weapon hit,
*    UpdateOvercharge every frame, EndOvercharge when the mech goes away.
*
*    The count belongs to the weapon and not to the rune: a weapon swapped
*    in starts at 0, and one that is picked up again goes on where it was.
*    The arcs belong to the mech: one set, however many weapons have the
*    rune, as strong as the weapon that is furthest.
*
*    A shot that is still in the air counts with its part's newest attack
*    number. At the end of a burst the last few bullets may add nothing;
*    no attack ever adds two.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        sealed class OverchargeCount
        {
            public int Hits;
            public int Attack = -1;   // MechPart.AttackCount of the last one that counted
            public float NextAt;      // for a weapon that counts by time: when the next one counts
        }

        readonly Dictionary<MechWeapon, OverchargeCount> overchargeCounts = new Dictionary<MechWeapon, OverchargeCount>();
        readonly OverchargeAura overchargeAura = new OverchargeAura();

        // The Overcharge rune among these, or null. Of two the stronger one: an attack still counts once and calls one bolt.
        static OverchargeRune OverchargeOf(FittedRune[] runes, out float power)
        {
            OverchargeRune best = null;
            power = 0f;
            foreach (FittedRune fitted in runes)
            {
                var one = fitted.Rune as OverchargeRune;
                if (one == null || (best != null && fitted.Power <= power)) continue;
                best = one;
                power = fitted.Power;
            }
            return best;
        }

        // The end of NoteRuneHit. At once and not a frame later like the other runes: the bolt has a delay of its own.
        void NoteOvercharge(MechPart part, NotedHit hit)
        {
            float power;
            OverchargeRune rune = OverchargeOf(hit.Runes, out power);
            if (rune == null || !(hit.Strike > 0f) || Health.IsDead) return;
            MechWeapon weapon = hit.Weapon;
            OverchargeCount count;
            if (!overchargeCounts.TryGetValue(weapon, out count)) overchargeCounts[weapon] = count = new OverchargeCount();

            // One attack counts once. The part numbers its attacks, and all pellets, every golem of a swing, a shell's
            // direct hit and its splash, and the axe's way back find the same number.
            float now = Time.ElapsedTime;
            if (rune.IsContinuous(weapon.Def)) { if (now < count.NextAt) return; }
            else if (part.AttackCount == count.Attack) return;
            count.Attack = part.AttackCount;
            count.NextAt = now + rune.ContinuousSeconds;

            int needed = rune.HitsNeeded(weapon.Def);
            count.Hits++;
            // For a fast weapon only every tenth part of the way, or a Minigun fills the log.
            if (LevelRules.Current.TestKeys && (count.Hits * 10 % needed < 10 || count.Hits >= needed))
                Log.Info("MechPlayer: Overcharge, " + weapon.Name + " (" + weapon.Socket + "): hit " + count.Hits + " of " + needed + ".");
            if (count.Hits < needed) return;
            count.Hits = 0;
            overchargeAura.Release(rune);
            OverchargeBolt.Call(this, rune, hit.Hit, hit.Strike * power);
        }

        // Also while the mech is dead: a bolt that was called still falls.
        void UpdateOvercharge(float deltaTime)
        {
            float level = 0f;
            OverchargeRune shown = null;
            if (Health.IsDead) overchargeCounts.Clear();
            else
            {
                foreach (MechWeapon weapon in Weapons)
                {
                    if (weapon == null) continue;
                    float power;
                    OverchargeRune rune = OverchargeOf(RunesOn(weapon), out power);
                    if (rune == null) continue;
                    if (shown == null) shown = rune;   // also at 0: the arcs are made ready as soon as the rune is worn
                    OverchargeCount count;
                    if (!overchargeCounts.TryGetValue(weapon, out count)) continue;
                    float own = OverchargeRune.Level(count.Hits, rune.HitsNeeded(weapon.Def));
                    if (own > level) { level = own; shown = rune; }
                }
            }
            overchargeAura.Update(shown, level, FeetPosition(), MechMath.Flat(Transform.Forward), !Health.IsDead, deltaTime);
            OverchargeBolt.Update(deltaTime);
        }

        void EndOvercharge()
        {
            overchargeCounts.Clear();
            overchargeAura.Clear();
            OverchargeBolt.Clear();
        }
    }
}
