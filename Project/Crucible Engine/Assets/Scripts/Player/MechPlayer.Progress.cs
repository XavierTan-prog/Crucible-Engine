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
*      - NoteRuneHit, from ConfirmHit: every weapon hit. runeArea is set by the
*        attack around it: where it hits;
*      - ShowRuneBlast, from MechProjectile: a splash shot bursts;
*      - PaintRuneOn, from MechAxeBoomerang: the flying axe;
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
*    -v1.1 A rune gets all targets of an attack at once and where it hit; it
*          shows on the weapon.
*    -v1.2 The worn passives (MechPlayer.Passives.cs).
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
            if (LevelRules.Current.TestKeys && GameplayInputActive && Input.IsPressed(KeyCode.P)) PlayerProgress.TryNextPassive();
            HoldHealth();
            UpdatePassives(now);
            ApplyNewStats();
            NoteHealth();
            RunRuneHits(now);
            FireCloud.Update(Time.DeltaTime);
            EnemyEffects.Update();
            UpdateRuneLooks(Time.DeltaTime);
            ExpShards.Update(Transform.WorldPosition, !Health.IsDead, Time.DeltaTime);   // the mech's position is its middle
        }

        void EndProgress()
        {
            runeHits.Clear();
            FireCloud.Clear();
            EnemyEffects.Clear();
            foreach (WeaponLook look in runeLooks) look.TakeOff();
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
            // Its own script only runs from the next frame on, and would show the empty cards, the words and the orb for one frame.
            foreach (string part in new[] { "Upgrade Menu", "Ready Banner", "Orb" })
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

        struct NotedHit
        {
            public MechWeapon Weapon;
            public WeaponEffect Rune;
            public RuneHit Hit;
            public float Strike;
        }

        readonly List<NotedHit> runeHits = new List<NotedHit>();
        readonly List<RuneHit> attackHits = new List<RuneHit>();
        readonly float[] runeReadyAt = new float[SocketCount];

        AttackArea runeArea;       // the attack being dealt right now; null = a shot at one target
        AttackArea burstArea;      // the splash shot that burst last, and whose it was. Its hits follow in the same frame
        MechPart burstPart;
        int burstFrame = -1;

        // ConfirmHit: one of the mech's weapons hit victim. part: the weapon's part. Only noted here and carried
        // out at the start of the next frame, when the swing or blast is done with all its targets (WeaponEffect.cs).
        void NoteRuneHit(MechPart part, Entity victim)
        {
            MechWeapon weapon = part != null ? part.Weapon : null;
            if (weapon == null || victim == null || !victim.IsAlive) return;
            WeaponEffect rune = PlayerProgress.RuneOf(weapon.Def.Id);
            if (rune == null) return;
            MechCombatTargets.Target target = MechCombatTargets.Owning(victim);   // null if this hit killed it
            runeHits.Add(new NotedHit
            {
                Weapon = weapon, Rune = rune, Strike = StrikeDamage(weapon) * RankStrength(PlayerProgress.RankOf(weapon.Def.Id)),
                Hit = new RuneHit
                {
                    Victim = victim, Point = target != null ? target.AimPosition : victim.Transform.WorldPosition + Vector3.Up * 0.5f,
                    Area = runeArea ?? (burstFrame == Time.FrameCount && burstPart == part ? burstArea : null)
                }
            });
        }

        /// <summary>MechProjectile: one of part's splash shots burst at point. True: its rune shows the explosion.</summary>
        public bool ShowRuneBlast(MechPart part, Vector3 point, float radius, float groundSnap)
        {
            MechWeapon weapon = part != null ? part.Weapon : null;
            WeaponEffect rune = weapon != null ? PlayerProgress.RuneOf(weapon.Def.Id) : null;
            if (rune == null) return false;
            burstArea = AttackArea.Around(point, radius, true);
            burstPart = part;
            burstFrame = Time.FrameCount;
            return rune.ShowBlast(this, point, radius, groundSnap);
        }

        void RunRuneHits(float now)
        {
            if (runeHits.Count == 0) return;
            // A rune's own damage adds no hits, so the list stays as it is.
            for (int i = 0; i < runeHits.Count; i++)
            {
                NotedHit first = runeHits[i];
                if (!(first.Strike > 0f)) continue;   // a weapon that does no damage (the Shield)
                int socket = (int)first.Weapon.Socket;
                if (now < runeReadyAt[socket]) continue;
                runeReadyAt[socket] = now + Math.Max(0.01f, first.Rune.CooldownSeconds);   // never 0: the other hits of this attack come right after
                attackHits.Clear();
                for (int j = i; j < runeHits.Count; j++)
                    if (runeHits[j].Weapon == first.Weapon && !AlreadyHit(runeHits[j].Hit.Victim)) attackHits.Add(runeHits[j].Hit);
                first.Rune.OnHit(this, first.Weapon, attackHits, first.Strike);
            }
            foreach (NotedHit hit in runeHits)
                if (hit.Strike > 0f) hit.Rune.OnEveryHit(this, hit.Weapon, hit.Hit.Victim, hit.Strike);
            runeHits.Clear();
        }

        // The Cannon's shell hits its target twice: directly and with its splash.
        bool AlreadyHit(Entity victim)
        {
            foreach (RuneHit hit in attackHits) if (hit.Victim == victim) return true;
            return false;
        }

        // ---- The rune's look on the weapon (WeaponLook.cs) ------------------------------------

        readonly WeaponLook[] runeLooks = NewLooks();

        static WeaponLook[] NewLooks()
        {
            var looks = new WeaponLook[SocketCount];
            for (int i = 0; i < looks.Length; i++) looks[i] = new WeaponLook();
            return looks;
        }

        void UpdateRuneLooks(float deltaTime)
        {
            for (int s = 0; s < SocketCount; s++)
            {
                MechPart part = mountedParts[s];
                MechWeapon weapon = part != null && part.Entity.IsAlive ? part.Weapon : null;
                runeLooks[s].Show(weapon != null ? part : null, weapon != null ? PlayerProgress.RuneOf(weapon.Def.Id) : null, !Health.IsDead, Velocity, deltaTime);
            }
        }

        // MechAxeBoomerang: the axe that flies looks like the one on the arm.
        void PaintRuneOn(Entity flyer, MechPart part)
        {
            WeaponEffect rune = part != null && part.Def != null ? PlayerProgress.RuneOf(part.Def.Id) : null;
            if (rune != null) WeaponLook.Paint(flyer, part.Def, rune);
        }

        // ---- Strength --------------------------------------------------------------------------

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
