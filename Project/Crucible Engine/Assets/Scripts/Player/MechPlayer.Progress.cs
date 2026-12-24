/*************************************************************************
* \file:         MechPlayer.Progress.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         MechPlayer, part: the mech's side of levels, stat bonuses
*                and weapon runes.
*
* \details
*    The calls in MechPlayer.cs:
*      - UpdateProgress, every frame, also while the mech is dead (burns go
*        on without it). The first one also shows the level display;
*      - NoteRuneHit, from ConfirmHit: every weapon hit;
*      - EndProgress, from OnDestroy.
*    MechStats is read where the numbers are made: RefreshLoadout (health
*    and speed) and DamageMultiplier (attack).
*
*    Not covered: the Spinner's Spin damage from ranged weapons does not go
*    through ConfirmHit, so it sets off no rune. A weapon whose socket has
*    no part model in the scene has none either, since the hit is traced
*    back to its weapon through that part.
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
        // The walking speed's bonus stops here, however many sources add to it: past 1.5 x the stride looks
        // like skating and the camera trail was tuned for these speeds.
        const float MostSpeedBonus = 1.5f;

        /// <summary>The mech in the scene, or null.</summary>
        public static MechPlayer Active { get { return active; } }

        /// <summary>The ground under the mech's middle, for effects around it.</summary>
        public Vector3 Feet { get { return FeetPosition(); } }

        /// <summary>How strongly the mech lights up gold now, 0 = not (LevelReady.cs sets it; drawn in UpdateBuffGlow).</summary>
        public float ReadyFlash { get; set; }

        bool progressStarted;
        int statsVersion;        // MechStats.Version the loadout was last worked out with

        void UpdateProgress(float now)
        {
            if (!progressStarted) StartProgress();
            // The test key gives a level's EXP for free, so it has to be switched on in Level Rules.
            if (LevelRules.Current.TestKeys && GameplayInputActive && Input.IsPressed(KeyCode.L)) PlayerProgress.GiveLevel();
            ApplyNewStats();
            RunRuneHits(now);
            EnemyEffects.Update();
            ExpShards.Update(Transform.WorldPosition, !Health.IsDead, Time.DeltaTime);   // the mech's position is its middle
        }

        void EndProgress()
        {
            runeHits.Clear();
            EnemyEffects.Clear();
            ExpShards.Clear(!LevelRules.Current.RestartEachMission);
        }

        // The first frame of a scene.
        void StartProgress()
        {
            progressStarted = true;
            LevelRules rules = LevelRules.Current;
            // The last mission's level, EXP, runes, boosts and points go. The loadout was just worked out with
            // the old boosts; ApplyNewStats, right after this, does it again without them.
            if (rules.RestartEachMission) PlayerProgress.StartOver();
            Entity hud = rules.Hud != null ? rules.Hud.Instantiate() : null;
            if (hud == null) { Log.Warning("MechPlayer: no level display (Hud in Assets/Data/Level Rules.asset), so no card can be chosen."); return; }
            // Its own script only runs from the next frame on, and would show the empty cards, the big words and the badge for one frame.
            foreach (string part in new[] { "Cards", "Ready Banner", "Points Badge", "Level Up Key" })
            {
                Entity hidden = hud.FindChild(part);
                if (hidden != null) hidden.SetActive(false);
            }
        }

        // ---- Stat bonuses ------------------------------------------------------------------

        // A bonus came or went: health and speed are worked out again. More maximum health also gives that
        // much health, or a health bonus would show up as a bar that suddenly has a piece missing.
        void ApplyNewStats()
        {
            if (statsVersion == MechStats.Version) return;
            float before = Health.Maximum;
            RefreshLoadout(false);   // notes the new version
            Health.Heal(Health.Maximum - before);   // nothing if it went down, or if the mech is dead
        }

        // RefreshLoadout's walking speed, with the bonuses.
        float SpeedWithBonuses(float speed)
        {
            return Math.Min(MechStats.Apply(MechStat.MoveSpeed, speed), speed * MostSpeedBonus);
        }

        // ---- Runes --------------------------------------------------------------------------

        struct RuneHit
        {
            public MechWeapon Weapon;
            public WeaponEffect Rune;
            public Entity Victim;
            public Vector3 Point;
            public float Strike;
        }

        readonly List<RuneHit> runeHits = new List<RuneHit>();
        readonly float[] runeReadyAt = new float[SocketCount];

        // ConfirmHit: one of the mech's weapons hit victim. part: the weapon's part. Only noted here and carried
        // out at the start of the next frame, when the swing or blast is done with all its targets (WeaponEffect.cs).
        void NoteRuneHit(MechPart part, Entity victim)
        {
            MechWeapon weapon = part != null ? part.Weapon : null;
            if (weapon == null || victim == null || !victim.IsAlive) return;
            WeaponEffect rune = PlayerProgress.RuneOf(weapon.Def.Id);
            if (rune == null) return;
            MechCombatTargets.Target target = MechCombatTargets.Owning(victim);   // null if this hit killed it
            runeHits.Add(new RuneHit
            {
                Weapon = weapon, Rune = rune, Victim = victim, Strike = StrikeDamage(weapon) * RankStrength(PlayerProgress.RankOf(weapon.Def.Id)),
                Point = target != null ? target.AimPosition : victim.Transform.WorldPosition + Vector3.Up * 0.5f
            });
        }

        void RunRuneHits(float now)
        {
            if (runeHits.Count == 0) return;
            foreach (RuneHit hit in runeHits)   // a rune's own damage adds no hits, so the list stays as it is
            {
                if (!(hit.Strike > 0f)) continue;   // a weapon that does no damage (the Shield)
                hit.Rune.OnEveryHit(this, hit.Weapon, hit.Victim, hit.Strike);
                int socket = (int)hit.Weapon.Socket;
                if (now < runeReadyAt[socket]) continue;
                runeReadyAt[socket] = now + Math.Max(0f, hit.Rune.CooldownSeconds);
                hit.Rune.OnHit(this, hit.Weapon, hit.Victim, hit.Point, hit.Strike);
            }
            runeHits.Clear();
        }

        // Taking the same rune again makes everything it does stronger: x 1, 1.4, 1.8.
        static float RankStrength(int rank) { return 1f + LevelRules.Current.RuneStrengthPerRank * Math.Max(0, rank - 1); }

        // What a rune takes its share of: one attack, or one second of firing if the weapon attacks more often
        // than that. All the bullets of an attack count (a shotgun's pellets); a splash does not.
        float StrikeDamage(MechWeapon weapon)
        {
            return Math.Max(0f, weapon.Def.Damage) * BulletsPerAttack(weapon) * Math.Max(1f, weapon.Def.FireRate) * DamageMultiplier;
        }

        // Counting the bullets plays the whole firing pattern through, so the answer is kept for each socket's weapon.
        readonly MechWeapon[] countedWeapon = new MechWeapon[SocketCount];
        readonly int[] countedBullets = new int[SocketCount];

        int BulletsPerAttack(MechWeapon weapon)
        {
            if (weapon.Def.Bullet == null) return 1;
            int socket = (int)weapon.Socket;
            if (countedWeapon[socket] != weapon)
            {
                var full = new MechWeapon(weapon.Def);   // with a full magazine: a salvo fires every round that is loaded
                countedBullets[socket] = Math.Max(1, weapon.Def.Bullet.BulletsPerAttack(WeaponMechanic.AmmoFor(full, WeaponMechanic.ShotsFor(full))));
                countedWeapon[socket] = weapon;
            }
            return countedBullets[socket];
        }
    }
}
