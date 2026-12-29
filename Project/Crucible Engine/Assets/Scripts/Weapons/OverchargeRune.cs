/*************************************************************************
* \file:         OverchargeRune.cs
* \date          28 December 2026
* \version       1.0
* \brief         Overcharge: a weapon's hits charge the mech, and the last
*                one of the count calls a bolt from the sky.
*
* \details
*    This is the asset with the numbers and the effect prefabs. The rest:
*      - MechPlayer.Overcharge.cs counts the hits of each weapon;
*      - OverchargeAura.cs shows the count as arcs around the mech;
*      - OverchargeBolt.cs is the bolt: the orb, the strike, its damage.
*
*    What counts is an attack that hits, not a hit: a swing through three
*    golems or a shotgun blast is one. A weapon with a Fire Rate above 1
*    needs that many times more, so a Minigun does not call a bolt every
*    second.
*
*    The cooldown is not used. A bolt only comes with the count.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class OverchargeRune : WeaponEffect
    {
        [Header("Count")]
        [Min(2)] [Tooltip("Attacks that hit until the bolt falls. Times the weapon's Fire Rate if that is above 1")] public int Hits = 10;
        [Tooltip("Ids of weapons that fire without a pause (a flamethrower), with commas. They count by time")] public string ContinuousWeapons = "";
        [Min(0.05f)] [Tooltip("For those: this many seconds of hitting are one hit")] public float ContinuousSeconds = 0.5f;

        [Header("Bolt")]
        [Min(0f)] [Tooltip("On the golem that was hit, % of a strike")] public float MainPercent = 300f;
        [Min(0f)] [Tooltip("On the others within Radius, % of a strike")] public float NearPercent = 150f;
        [Min(0.1f)] [Tooltip("Metres. The ring and the cracks are as big")] public float Radius = 3f;
        [Min(0.3f)] [Tooltip("Seconds from the last hit to the bolt")] public float Delay = 0.47f;
        [Min(0f)] [Tooltip("Knock-back: speed at its start, m/s. Any push cancels the attack a golem is winding up; 0 = none")] public float PushSpeed = 4f;
        [Min(0f)] [Tooltip("Knock-back: seconds until it has stopped")] public float PushSeconds = 0.3f;
        [Min(0f)] [Tooltip("A golem killed by it flies this fast, m/s")] public float KillPush = 4f;
        [Min(0f)] [Tooltip("and this fast upwards")] public float KillLift = 5f;

        [Header("Look")]
        [Tooltip("What the arcs hang on, with the light")] public Prefab Aura;
        [Tooltip("One straight piece of an arc")] public Prefab Arc;
        public Prefab Orb;
        [Tooltip("Ring, dust, stones and sparks where the bolt strikes, made for 3 m")] public Prefab Burst;
        [Tooltip("The cracks it leaves")] public Prefab Mark;
        [Tooltip("When the bolt strikes. Empty = silent")] public AudioClip Sound;
        [Range(0f, 1f)] public float SoundVolume = 1f;
        [Min(0)] [Tooltip("Arcs at once just before they start; the number grows from here with the count")] public int ArcsFew = 4;
        [Min(1)] [Tooltip("Arcs at once at full strength")] public int ArcsMost = 11;
        [Min(0f)] [Tooltip("Metres, glow included")] public float ArcWidth = 0.3f;
        [Min(0f)] [Tooltip("The orb's height over the feet, metres")] public float OrbHeight = 3.8f;
        public Color BoltColor = new Color(0.75f, 0.85f, 1f);
        [Min(0f)] [Tooltip("Times the width of the bolt and its glow")] public float BoltWidth = 1.35f;
        [Min(0f)] [Tooltip("Camera shake, times the mech's Unity Scale in metres")] public float Shake = 0.27f;
        [Min(0f)] public float ShakeSeconds = 0.45f;

        public OverchargeRune()
        {
            Name = "Overcharge";
            Description = "Enough hits call a bolt from the sky";
            CooldownSeconds = 0.01f;
        }

        // The number of hits depends on the weapon, so each number names the weapons that need it.
        public override string Explain(float power, IList<MechWeapon> weapons)
        {
            string counts = "";
            var written = new List<int>();
            foreach (MechWeapon first in weapons)
            {
                int needed = HitsNeeded(first.Def);
                if (written.Contains(needed)) continue;
                written.Add(needed);
                var names = new List<string>();
                foreach (MechWeapon weapon in weapons)   // two equal weapons are named once
                    if (HitsNeeded(weapon.Def) == needed && !names.Contains(weapon.Name)) names.Add(weapon.Name);
                counts += (counts.Length > 0 ? ", " + needed : "Every " + needed + " hits") + " with " + string.Join(" or ", names.ToArray());
            }
            if (counts.Length == 0) counts = "Every " + Hits + " hits";
            return counts + ": a bolt strikes for " + Number(MainPercent * power) + "% of the hit.";
        }

        // Counted in MechPlayer.Overcharge.cs instead: neither OnHit nor OnEveryHit is "once per attack". Only here because every rune must have it.
        public override void OnHit(MechPlayer user, MechWeapon weapon, IList<RuneHit> hits, float strike) {}

        /// <summary>This weapon counts by time (Continuous Weapons).</summary>
        public bool IsContinuous(PartData weapon)
        {
            if (string.IsNullOrEmpty(ContinuousWeapons)) return false;
            foreach (string id in ContinuousWeapons.Split(','))
                if (string.Equals(id.Trim(), weapon.Id, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>How many hits this weapon needs for a bolt.</summary>
        public int HitsNeeded(PartData weapon)
        {
            float rate = IsContinuous(weapon) ? 1f : Math.Max(1f, (weapon.Base ?? weapon).FireRate);   // without the random part of a found one
            return Math.Max(2, (int)Math.Round(Hits * rate));
        }

        /// <summary>
        /// How strong the arcs are: none until 80% of the hits, 0.42 from there, 0.7 from 90%, then up to 1.
        /// Rounded up in whole numbers: as a float, 0.8 x 10 can come out just above 8 and be taken for 9.
        /// </summary>
        public static float Level(int count, int needed)
        {
            int eight = (needed * 8 + 9) / 10, nine = (needed * 9 + 9) / 10;
            if (count < eight) return 0f;
            if (count < nine) return 0.42f;
            return 0.7f + 0.3f * (count - nine) / Math.Max(1, needed - nine);
        }
    }
}
