using System;
using System.Collections.Generic;
using System.Reflection;

namespace Crucible.Scripts
{
    // Run in the Zoo: Run.ps1 -Probe DataAssetsProbe -Label DataAssets -TimeoutSeconds 120
    // 1. Parity: every part asset (Assets/Data/Parts) has exactly the values of the C# catalogue it
    //    replaced (copied below from git, renamed Old*), and each mechanic asset the numbers that
    //    were hard-coded in MechPlayer.
    // 2. Sharing: Load / LoadAll / a field all give the one object per file.
    // 3. Enemies: every EnemyData names its prefab and a real weapon; a spawned golem takes its
    //    stats from its EnemyData (health, ranges, walking speed, cadence from the weapon,
    //    multipliers 1); waves cost what EnemyData says; SuggestTarget is the enemy's choice.
    // 4. Player: maximum health = the parts' sum x GameBalance.PlayerHealthMultiplier; the
    //    shotgun / salvo mechanics give the shots and ammo the old code did.
    public sealed class DataAssetsProbe : EntityScript
    {
        int failures, step;
        float age, mark;
        bool finished;
        Entity spawned;

        void Check(bool ok, string text)
        {
            if (!ok) failures++;
            Log.Info("[DataQA] " + (ok ? "PASS " : "FAIL ") + text);
        }

        void Finish()
        {
            finished = true;
            Log.Info("[DataQA] END failures=" + failures);
            string result = Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT");
            if (!string.IsNullOrEmpty(result)) System.IO.File.WriteAllText(result, failures.ToString());
        }

        static bool Same(float a, float b) { return a == b || Math.Abs(a - b) <= 1e-6f * Math.Max(1f, Math.Abs(b)); }

        static string MechanicClassFor(OldMechanic m)
        {
            switch (m)
            {
                case OldMechanic.Hook: return "HookMechanic";
                case OldMechanic.Shotgun: return "ShotgunMechanic";
                case OldMechanic.Scythe: return "LifestealMechanic";
                case OldMechanic.PunchyArm: return "PunchComboMechanic";
                case OldMechanic.Shield: return "ShieldMechanic";
                case OldMechanic.RockRing: return "RockRingMechanic";
                case OldMechanic.Mortar: return "ArcMechanic";
                case OldMechanic.Katyusha: return "SalvoMechanic";
                case OldMechanic.Tentacles: return "TentacleMechanic";
                case OldMechanic.Tesla: return "ChainLightningMechanic";
                default: return null;
            }
        }

        void CheckParts()
        {
            // Zoo-only test parts (Assets/Data/Zoo, ids "zoo_...") are not in the old catalogue.
            PartData[] all = Array.FindAll(PartData.All, p => p.Id == null || !p.Id.StartsWith("zoo_"));
            Check(all.Length == OldCatalogue.parts.Length, "one asset per catalogue part (" + all.Length + " / " + OldCatalogue.parts.Length + ")");
            int exact = 0;
            foreach (OldPartDef o in OldCatalogue.parts)
            {
                PartData p = PartData.FindQuiet(o.Id);
                if (p == null) { Check(false, o.Id + ": has an asset"); continue; }
                var wrong = new List<string>();
                if (p.Name != o.Name) wrong.Add("Name");
                if (p.Kind != o.Kind) wrong.Add("Kind");
                if (p.Attack != o.Attack) wrong.Add("Attack");
                if (!Same(p.Health, o.Health)) wrong.Add("Health");
                if (!Same(p.Speed, o.Speed)) wrong.Add("Speed");
                // Moved to Bullet assets on purpose: the shotgun's damage is per pellet now (150 / 6).
                float oldDamage = o.Id == "shotgun" ? o.Damage / 6f : o.Damage;
                if (!Same(p.Damage, oldDamage)) wrong.Add("Damage");
                if (!Same(p.SplashDamage, o.SplashDamage)) wrong.Add("SplashDamage");
                if (!Same(p.SplashRadius, o.SplashRadius)) wrong.Add("SplashRadius");
                if (p.Ammo != o.Ammo) wrong.Add("Ammo");
                if (p.Magazine != o.Magazine) wrong.Add("Magazine");
                if (!Same(p.FireRate, o.FireRate)) wrong.Add("FireRate");
                if (!Same(p.Reload, o.Reload)) wrong.Add("Reload");
                if (!Same(p.RangeGolems, o.RangeGolems)) wrong.Add("RangeGolems");
                // The shot's speed, size and piercing are its Bullet now (Data/Bullets/Weapons). The katyusha's
                // rockets fly slower on purpose (45 m/s, so they can turn onto the target after climbing).
                if (o.ProjectileSpeed > 0f)
                {
                    BulletSpec shot = p.Bullet != null ? p.Bullet.Main : null;
                    if (shot == null) wrong.Add("Bullet (none)");
                    else
                    {
                        if (!Same(shot.Speed, o.Id == "katyusha" ? 45f : o.ProjectileSpeed)) wrong.Add("Bullet Speed");
                        if (!Same(shot.Size, o.ProjectileSize)) wrong.Add("Bullet Size");
                        if (shot.Piercing != o.Piercing) wrong.Add("Bullet Piercing");
                    }
                }
                if (!Same(p.MeleeWidth, o.MeleeWidth)) wrong.Add("MeleeWidth");
                if (p.Ability != o.Ability) wrong.Add("Ability");
                if (!Same(p.AbilityCooldown, o.AbilityCooldown)) wrong.Add("AbilityCooldown");
                if (!Same(p.AbilityPower, o.AbilityPower)) wrong.Add("AbilityPower");
                if (!Same(p.AbilityDuration, o.AbilityDuration)) wrong.Add("AbilityDuration");
                if (p.CooldownAfterEffect != o.CooldownAfterEffect) wrong.Add("CooldownAfterEffect");
                // The shotgun's pellets and the mortar's arc are their Bullet assets now (no mechanic).
                string expected = o.Id == "shotgun" || o.Id == "mortar" ? null : MechanicClassFor(o.Mechanic);
                string actual = p.Mechanic != null ? p.Mechanic.GetType().Name : null;
                if (expected != actual) wrong.Add("Mechanic (" + (actual ?? "none") + ", wanted " + (expected ?? "none") + ")");
                if (p.ExtraMechanic != null) wrong.Add("ExtraMechanic");
                if (!p.IsAsset) wrong.Add("IsAsset");
                if (wrong.Count == 0) exact++;
                else Check(false, o.Id + " (" + p.AssetName + "): differs in " + string.Join(", ", wrong.ToArray()));
            }
            Check(exact == OldCatalogue.parts.Length, exact + " of " + OldCatalogue.parts.Length + " parts match the old catalogue exactly");

            // The pickups and icons that came over.
            Check(PartData.Find("cannon").Pickup != null && PartData.Find("cannon").Pickup.Name == "Part Cannon", "the cannon's pickup is Part Cannon");
            Check(PartData.Find("sword").Icon != null, "the sword has its HUD icon");
            Check(PartData.FindQuiet("no_such_part") == null, "an unknown id finds nothing");
        }

        void CheckMechanics()
        {
            // The shotgun's pellets are its Bullet asset now: 6 in a 16 degree cone (the old 8 degree half angle).
            PartData shotgunPart = PartData.Find("shotgun");
            Check(shotgunPart.Mechanic == null && shotgunPart.Bullet != null && shotgunPart.Bullet.Main.Count == 6
                  && shotgunPart.Bullet.Main.Layout == VolleyLayout.Random && Same(shotgunPart.Bullet.Main.Spread, 16f),
                  "Shotgun: 6 pellets in a 16 degree cone (its Bullet), 25 damage each");
            var salvo = WeaponMechanic.Find<SalvoMechanic>(PartData.Find("katyusha"));
            Check(salvo != null && PartData.Find("katyusha").Bullet.BulletsPerAttack(10) == 10,
                  "Salvo: the katyusha's attack is the loaded rockets (its Bullet fires one per round: 10 of 10)");
            var hook = WeaponMechanic.Find<HookMechanic>(PartData.Find("hook"));
            Check(hook != null && Same(hook.PullSeconds, 2f) && Same(hook.MaxPullSpeed, 24f) && Same(hook.StopDistance, 2f), "Hook: 2 s pull, 24 m/s, stops 2 m short");
            var shield = WeaponMechanic.Find<ShieldMechanic>(PartData.Find("shield"));
            Check(shield != null && Same(shield.BlockSeconds, .5f), "Shield: blocks 0.5 s");
            var ring = WeaponMechanic.Find<RockRingMechanic>(PartData.Find("giant_rock"));
            Check(ring != null && Same(ring.SweepSeconds, .8f) && Same(ring.DegreesPerSecond, 450f) && Same(ring.HeightReach, 1.5f), "Rock ring: 0.8 s at 450 deg/s");
            var tentacles = WeaponMechanic.Find<TentacleMechanic>(PartData.Find("tentacles"));
            Check(tentacles != null && Same(tentacles.Width, 1.25f) && tentacles.NeedsTarget, "Tentacles: 1.25 m wide, needs a target");
            var chain = WeaponMechanic.Find<ChainLightningMechanic>(PartData.Find("tesla_coil"));
            Check(chain != null && chain.MaxTargets == 5 && Same(chain.JumpRange, 4f) && chain.FiresWhileHeld, "Tesla: 5 targets, 4 m jumps, fires while held");
            var steal = WeaponMechanic.Find<LifestealMechanic>(PartData.Find("scythe"));
            Check(steal != null && Same(steal.Fraction, .1f), "Scythe: 10% lifesteal");
            var punch = WeaponMechanic.Find<PunchComboMechanic>(PartData.Find("punchy_arm"));
            Check(punch != null && punch.FollowUpPunches == 2 && Same(punch.MaxSpacing, .2f), "Punchy arm: 2 follow-up punches");

            // What the old switch gave: shotgun 1 round an attack, katyusha the magazine for the magazine.
            var shotgunWeapon = new MechWeapon(PartData.Find("shotgun"));
            Check(WeaponMechanic.AmmoFor(shotgunWeapon, WeaponMechanic.ShotsFor(shotgunWeapon)) == 1, "shotgun: 1 round an attack");
            var salvoWeapon = new MechWeapon(PartData.Find("katyusha"));
            int shots = WeaponMechanic.ShotsFor(salvoWeapon);
            Check(shots == 10 && WeaponMechanic.AmmoFor(salvoWeapon, shots) == 10, "katyusha: the 10-round magazine at once (" + shots + ")");
            var crossbow = new MechWeapon(PartData.Find("small_crossbow"));
            Check(WeaponMechanic.ShotsFor(crossbow) == 1 && WeaponMechanic.AmmoFor(crossbow, 1) == 1, "crossbow: 1 shot, 1 round");
            Check(new MechWeapon(PartData.Find("tesla_coil")) { Socket = MechSocket.ShoulderL }.RepeatWhileHeld, "tesla coil repeats while held on a shoulder");
            Check(!new MechWeapon(PartData.Find("cannon")) { Socket = MechSocket.ShoulderL }.RepeatWhileHeld, "cannon does not");
        }

        void CheckSharing()
        {
            PartData a = PartData.Find("cannon");
            PartData b = ScriptableObject.Load<PartData>("Data/Parts/Cannon.asset");
            Check(ReferenceEquals(a, b), "Load and the id table give the same Cannon object");
            Check(a.AssetName == "Cannon", "AssetName is the file name (" + a.AssetName + ")");
            Check(ScriptableObject.Load<EnemyData>("Data/Parts/Cannon.asset") == null, "a PartData file is not loaded as an EnemyData");
            PartData copy = a.Copy();
            copy.Damage = 1f;
            Check(a.Damage == 200f && !ReferenceEquals(copy, a), "a loot copy does not change the shared asset");
        }

        void CheckEnemyData()
        {
            EnemyData[] all = ScriptableObject.LoadAll<EnemyData>();
            Check(all.Length == 13, "13 enemy data assets (" + all.Length + ")");
            string[,] golems = {
                { "Golem Sword", "sword", "1" }, { "Golem Mace", "mace", "1" }, { "Golem Throwing Axe", "throwing_axe", "1" },
                { "Golem Crossbow", "small_crossbow", "2" }, { "Golem Cannon", "cannon", "10" }, { "Golem Heavy Crossbow", "large_crossbow", "10" },
                { "Golem Elite Melee", "sword", "12" }, { "Golem Elite Ranged", "cannon", "12" }, { "Spinner Wind-up Test", "", "2" },
                { "Golem Shield Bearer", "mace", "1" } };
            for (int i = 0; i < golems.GetLength(0); i++)
            {
                EnemyData d = EnemyData.ForPrefabName(golems[i, 0]);
                if (d == null) { Check(false, golems[i, 0] + ": has EnemyData"); continue; }
                string weapon = d.Weapon != null ? d.Weapon.Id : "";
                Check(weapon == golems[i, 1] && d.SpawnCost.ToString() == golems[i, 2]
                      && Same(d.DamageMultiplier, 1f),
                      golems[i, 0] + ": weapon " + weapon + ", cost " + d.SpawnCost + ", multipliers 1");
                Check(EnemyData.SpawnCostOf(d.Prefab, null) == d.SpawnCost, golems[i, 0] + ": a wave finds its cost through the prefab");
            }
            EnemyData cannon = EnemyData.ForPrefabName("Golem Cannon");
            Check(cannon != null && cannon.Weapon != null && cannon.Weapon.Pickup != null && cannon.Weapon.Pickup.Name == "Part Cannon"
                  && cannon.Drops != null && cannon.Drops.Length == 1 && cannon.Drops[0].Item == null,
                  "the cannon golem drops its weapon's pickup (a Drops row with no item)");
            Check(EnemyData.SpawnCostOf(null, "No Such Enemy") == 0, "an unknown enemy costs 0 (never spawned)");
            Check(Same(GameBalance.Current.PlayerHealthMultiplier, 6.7f), "player health multiplier " + GameBalance.Current.PlayerHealthMultiplier);
        }

        void SpawnGolem()
        {
            EnemyData crossbow = EnemyData.ForPrefabName("Golem Crossbow");
            spawned = crossbow != null && crossbow.Prefab != null ? crossbow.Prefab.Instantiate(new Vector3(140f, 30f, 140f), Quaternion.Identity) : null;
            Check(spawned != null, "a Golem Crossbow spawned from its EnemyData's prefab");
        }

        void CheckSpawned()
        {
            Enemy e = spawned != null ? spawned.GetComponent<Enemy>() : null;
            if (e == null) { Check(false, "the spawned golem has an Enemy"); return; }
            EnemyData d = e.data;
            Check(d != null && d.AssetName == "Golem Crossbow", "its Enemy names Golem Crossbow.asset");
            if (d == null) return;
            Check(Same(e.MaximumHealth, d.MaxHealth) && Same(e.CurrentHealth, d.MaxHealth), "health " + e.MaximumHealth + " from the asset");
            Check(Same(e.attackRange, d.AttackRange) && Same(e.detectRadius, d.DetectRadius) && Same(e.arriveRadius, d.ArriveRadius), "ranges from the asset");
            FlowFieldAgent legs = spawned.GetComponent<FlowFieldAgent>();
            // Full speed, or its wander speed (a fraction of it) while no player is near.
            Check(legs != null && (Same(legs.Speed, d.WalkSpeed) || Same(legs.Speed, d.WalkSpeed * e.wanderSpeedFraction))
                  && Same(legs.Acceleration, d.Acceleration) && Same(legs.AngularSpeed, d.TurnSpeed),
                  "walking speed " + (legs != null ? legs.Speed : 0f) + " (asset " + d.WalkSpeed + ", wander x" + e.wanderSpeedFraction + "), acceleration and turn speed from the asset");
            Check(e.EquippedWeapon == PartData.Find("small_crossbow"), "its weapon is the Crossbow Arm asset");
            // Its pace is its move's own (EnemyData.Moves; the crossbow golem has one, its weapon's shot).
            float moveCooldown = d.Moves != null && d.Moves.Length > 0 ? d.Moves[0].Cooldown : -1f;
            Check(Same(e.cooldown, moveCooldown) && Same(moveCooldown, 16f / 3f), "it keeps its own pace: an attack every " + e.cooldown + " s (as before)");
            Check(Same(e.weaponReach, PartData.Find("small_crossbow").Range), "its shots reach the weapon's range (" + e.weaponReach + " m)");
            Check(Same(e.weaponDamageMultiplier, 1f), "damage multiplier 1");
            Check(e.spawnCost == d.SpawnCost, "spawn cost " + e.spawnCost);

            // Its target is its own choice: a suggestion is taken, withdrawing it goes back to the nearest player.
            e.SuggestTarget(Entity, this);
            Check(e.ChosenTarget == Entity, "a suggested target is taken");
            e.SuggestTarget(null, this);
            Check(e.ChosenTarget == null, "withdrawn: back to the nearest player");
        }

        void CheckPlayer()
        {
            MechPlayer player = null;
            foreach (var candidate in new[] { Entity.Find("Mech Player"), Entity.Find("Player") })
                if (candidate != null && candidate.GetComponent<MechPlayer>() != null) player = candidate.GetComponent<MechPlayer>();
            if (player == null) { Check(false, "a Mech Player in the scene"); return; }
            float sum = 0f;
            for (int s = 0; s < 7; s++) { PartData p = player.EquippedPart((MechSocket)s); if (p != null) sum += p.Health; }
            Check(Same(player.Health.Maximum, sum * GameBalance.Current.PlayerHealthMultiplier),
                  "mech health " + player.Health.Maximum + " = parts " + sum + " x " + GameBalance.Current.PlayerHealthMultiplier);
        }

        public override void OnUpdate(float dt)
        {
            if (finished) return;
            age += dt;
            if (age > 90f) { Check(false, "finished in time (step " + step + ")"); Finish(); return; }
            if (age < 2f) return;
            switch (step)
            {
                case 0: CheckParts(); CheckMechanics(); CheckSharing(); CheckEnemyData(); CheckPlayer(); SpawnGolem(); mark = age; step++; break;
                case 1: if (age - mark < 0.5f) return; CheckSpawned(); Finish(); break;
            }
        }
    }

    // ---- The catalogue as it was in C# (git HEAD), renamed, for the parity check. ----
    public enum OldMechanic { None, Hook, Shotgun, Scythe, PunchyArm, Shield, RockRing, Mortar, Katyusha, Tentacles, Tesla }

    /// <summary>One part type's stats. Unity: a PartData asset.</summary>
    public sealed class OldPartDef
    {
        public string Id, Name;
        public MechPartKind Kind;
        public MechAttackType Attack;
        public float Health;            // added to the mech's maximum health
        public float Speed;             // legs: m/s (0 = mech default); other parts: percent (-20 = x0.8)
        public float Damage, SplashDamage, SplashRadius;
        public int Ammo, Magazine;
        public float FireRate = 1f;     // attacks per second
        public float Reload;            // seconds
        public float RangeGolems;       // Unity's Range stat
        public float ProjectileSpeed;   // m/s (Unity: ProjectileSpeed)
        public float ProjectileSize;    // sphere radius of the shot, m (Unity: ProjectileSize)
        public bool Piercing;
        public float MeleeWidth;        // greybox box width in metres; zero uses the mech's settings
        public OldMechanic Mechanic;
        public float AbilityCooldown;   // head / torso / legs
        public MechAbilityKind Ability; // None = the part has no ability (no HUD pod, its key does nothing)
        public float AbilityPower;      // meaning depends on Ability (see MechAbilityKind)
        public float AbilityDuration;   // seconds; 0 = instant (Jump)
        // false (Unity's parts): the cooldown runs while the effect lasts. true (the Spinner set):
        // the cooldown starts only when the effect ends; the HUD pod is greyed out meanwhile.
        public bool CooldownAfterEffect;

        // Loot: set on a rolled copy (MechPartStatRoll) - the catalogue entry it was rolled from
        // and the seed. Null / 0 on the catalogue's own, authored entries.
        public OldPartDef Base;
        public int RollSeed;
        public bool IsRolled { get { return Base != null; } }

        public OldPartDef Copy() { return (OldPartDef)MemberwiseClone(); }

        public bool IsWeapon { get { return Attack != MechAttackType.None; } }
        public const float MetresPerGolem = 4f;
        /// <summary>Metres. A shot does full damage up to here and disappears at it (Unity: MechCombat's ranged fire).</summary>
        public float Range { get { return RangeGolems * MetresPerGolem; } }

        public static bool Fits(MechPartKind kind, MechSocket socket)
        {
            switch (kind)
            {
                case MechPartKind.Arm:      return socket == MechSocket.ArmL || socket == MechSocket.ArmR;
                case MechPartKind.Shoulder: return socket == MechSocket.ShoulderL || socket == MechSocket.ShoulderR;
                case MechPartKind.Head:     return socket == MechSocket.Head;
                case MechPartKind.Torso:    return socket == MechSocket.Torso;
                default:                    return socket == MechSocket.Legs;
            }
        }
    }

    /// <summary>Unity's Assets/PartCatalogue, ids are this port's names.</summary>
    public static class OldCatalogue
    {
        public static readonly OldPartDef[] parts =
        {
            new OldPartDef { Id = "sword", Name = "CRYSTAL SWORD", Kind = MechPartKind.Arm, Attack = MechAttackType.Melee,
                              Damage = 100f, FireRate = .7f, RangeGolems = 1.25f, Speed = -2f },
            new OldPartDef { Id = "mace", Name = "CRYSTAL MACE", Kind = MechPartKind.Arm, Attack = MechAttackType.Melee,
                              Damage = 150f, FireRate = 1f, RangeGolems = 1.25f, Speed = -1f   /* the slow heavy hitter: 1.5 x the sword per hit */ },
            new OldPartDef { Id = "throwing_axe", Name = "THROWING AXE", Kind = MechPartKind.Arm, Attack = MechAttackType.Projectile,
                              Damage = 50f, FireRate = .5f, RangeGolems = 8f, Speed = -2.5f,   // no ammo: it comes back (MechAxeBoomerang.cs)
                              ProjectileSpeed = 100f, ProjectileSize = .18f },
            new OldPartDef { Id = "small_crossbow", Name = "CROSSBOW ARM", Kind = MechPartKind.Arm, Attack = MechAttackType.Projectile,
                              Damage = 70f, Ammo = 80, Magazine = 1, FireRate = .6f, Reload = 1.2f, RangeGolems = 10f, Speed = -1f,
                              ProjectileSpeed = 160f, ProjectileSize = .07f },
            // Unity's PartData_Arm_Blaster has no stats yet (0 damage, no ammo); these are placeholders.
            new OldPartDef { Id = "blaster", Name = "BLASTER", Kind = MechPartKind.Arm, Attack = MechAttackType.Projectile,
                              Damage = 35f, FireRate = 2f, RangeGolems = 8f, ProjectileSpeed = 100f, ProjectileSize = .18f },
            new OldPartDef { Id = "large_crossbow", Name = "SNIPER", Kind = MechPartKind.Shoulder, Attack = MechAttackType.Projectile,
                              Damage = 180f, Ammo = 30, Magazine = 1, FireRate = 1f, Reload = 2.5f,
                              RangeGolems = 20f, Speed = -5f, ProjectileSpeed = 160f, ProjectileSize = .07f, Piercing = true },
            new OldPartDef { Id = "cannon", Name = "CANNON", Kind = MechPartKind.Shoulder, Attack = MechAttackType.Splash,
                              Damage = 200f, SplashDamage = 120f, SplashRadius = 4f, Ammo = 30, Magazine = 1, FireRate = 1f, Reload = 5f,
                              RangeGolems = 10f, Speed = -4f, ProjectileSpeed = 100f, ProjectileSize = .3f },
            // Unity Hung-GreyBox PartCatalogue/GreyboxArms and GreyboxShoulders.
            new OldPartDef { Id = "minigun", Name = "MINIGUN", Kind = MechPartKind.Arm, Attack = MechAttackType.Projectile,
                              Damage = 9f, Ammo = 400, Magazine = 50, FireRate = 10f, Reload = 2f,
                              RangeGolems = 4.5f, Speed = -5f, ProjectileSpeed = 80f, ProjectileSize = .06f },
            new OldPartDef { Id = "hook", Name = "HOOK", Kind = MechPartKind.Arm, Attack = MechAttackType.Projectile,
                              Mechanic = OldMechanic.Hook, Damage = 30f, Ammo = 30, Magazine = 1,
                              FireRate = .2f, Reload = .7f, RangeGolems = 8f, Speed = -3f, ProjectileSpeed = 60f, ProjectileSize = .15f },
            new OldPartDef { Id = "hammer", Name = "HAMMER", Kind = MechPartKind.Arm, Attack = MechAttackType.Melee,
                              Damage = 100f, SplashDamage = 50f, SplashRadius = 3f, FireRate = .7f, RangeGolems = 1f, Speed = -3.5f, MeleeWidth = 1.8f },
            new OldPartDef { Id = "spear", Name = "SPEAR", Kind = MechPartKind.Arm, Attack = MechAttackType.Melee,
                              Damage = 90f, SplashDamage = 90f, SplashRadius = .5f, FireRate = 1f, RangeGolems = 3f, Speed = -4f, MeleeWidth = .7f },
            new OldPartDef { Id = "shotgun", Name = "SHOTGUN", Kind = MechPartKind.Arm, Attack = MechAttackType.Projectile,
                              Mechanic = OldMechanic.Shotgun, Damage = 150f, Ammo = 50, Magazine = 5, FireRate = .8f,
                              Reload = 3f, RangeGolems = 6f, Speed = -3f, ProjectileSpeed = 75f, ProjectileSize = .09f },
            new OldPartDef { Id = "supersword", Name = "SUPERSWORD", Kind = MechPartKind.Arm, Attack = MechAttackType.Melee,
                              Damage = 250f, SplashDamage = 250f, SplashRadius = 2.5f, FireRate = .35f, RangeGolems = 2.5f, Speed = -7f, MeleeWidth = 4.5f },
            new OldPartDef { Id = "scythe", Name = "SCYTHE", Kind = MechPartKind.Arm, Attack = MechAttackType.Melee,
                              Mechanic = OldMechanic.Scythe, Damage = 100f, SplashDamage = 100f, SplashRadius = 1.5f,
                              FireRate = .65f, RangeGolems = 1.5f, Speed = -4f, MeleeWidth = 3.5f },
            new OldPartDef { Id = "punchy_arm", Name = "PUNCHY ARM", Kind = MechPartKind.Arm, Attack = MechAttackType.Melee,
                              Mechanic = OldMechanic.PunchyArm, Damage = 30f, SplashDamage = 30f, SplashRadius = .5f,
                              FireRate = 2f, RangeGolems = .7f, Speed = -1.5f, MeleeWidth = 1f },
            new OldPartDef { Id = "metal_blades", Name = "METAL BLADES", Kind = MechPartKind.Arm, Attack = MechAttackType.Splash,
                              Damage = 60f, SplashDamage = 30f, SplashRadius = .5f, Ammo = 40, Magazine = 3, FireRate = 1f,
                              Reload = 2f, RangeGolems = 8f, Speed = -3f, ProjectileSpeed = 65f, ProjectileSize = .12f },
            new OldPartDef { Id = "shield", Name = "SHIELD", Kind = MechPartKind.Shoulder, Attack = MechAttackType.Special,
                              Mechanic = OldMechanic.Shield, FireRate = .5f, Speed = -4f },
            new OldPartDef { Id = "giant_rock", Name = "GIANT ROCK ON A ROPE", Kind = MechPartKind.Shoulder, Attack = MechAttackType.Special,
                              Mechanic = OldMechanic.RockRing, Damage = 210f, SplashRadius = 1f,
                              FireRate = .33333334f, RangeGolems = 7f, Speed = -6f },
            new OldPartDef { Id = "fishing_line", Name = "FISHING LINE", Kind = MechPartKind.Shoulder, Attack = MechAttackType.Projectile,
                              Damage = 10f, Ammo = 50, Magazine = 10, FireRate = .7f, Reload = 2f, RangeGolems = 7f,
                              Speed = -2f, ProjectileSpeed = 120f, ProjectileSize = .025f },
            new OldPartDef { Id = "mortar", Name = "MORTAR", Kind = MechPartKind.Shoulder, Attack = MechAttackType.Splash,
                              Mechanic = OldMechanic.Mortar, Damage = 100f, SplashDamage = 100f, SplashRadius = 5f,
                              Ammo = 25, Magazine = 1, FireRate = 1f, Reload = 5f, RangeGolems = 20f, Speed = -3f, ProjectileSpeed = 40f, ProjectileSize = .2f },
            new OldPartDef { Id = "katyusha", Name = "KATYUSHA", Kind = MechPartKind.Shoulder, Attack = MechAttackType.Splash,
                              Mechanic = OldMechanic.Katyusha, Damage = 20f, SplashDamage = 20f, SplashRadius = 2f,
                              Ammo = 100, Magazine = 10, FireRate = .2f, Reload = 5f, RangeGolems = 15f, Speed = -7f, ProjectileSpeed = 65f, ProjectileSize = .12f },
            new OldPartDef { Id = "tentacles", Name = "TENTACLES", Kind = MechPartKind.Shoulder, Attack = MechAttackType.Special,
                              Mechanic = OldMechanic.Tentacles, Damage = 50f, FireRate = 1.5f, RangeGolems = 4f, Speed = -3f },
            new OldPartDef { Id = "tesla_coil", Name = "TESLA COIL", Kind = MechPartKind.Shoulder, Attack = MechAttackType.Special,
                              Mechanic = OldMechanic.Tesla, Damage = 4f, Ammo = 70, Magazine = 35,
                              FireRate = 5f, Reload = 3f, RangeGolems = 7f },
            // Abilities from Unity main's PartData_Head / _Torso / _Legs_Fast. Golem Legs and Heavy Legs
            // have a cooldown stat there but no ability, so Space does nothing with them.
            new OldPartDef { Id = "golem_head", Name = "GOLEM HEAD", Kind = MechPartKind.Head, Health = 50f, AbilityCooldown = 10f,
                              Ability = MechAbilityKind.Heal, AbilityPower = 5f, AbilityDuration = 10f },
            new OldPartDef { Id = "golem_torso", Name = "GOLEM TORSO", Kind = MechPartKind.Torso, Health = 150f, AbilityCooldown = 30f,
                              Ability = MechAbilityKind.DamageAmp, AbilityPower = 50f, AbilityDuration = 20f },
            // Set 1 Spinner torso (TORSO_Spinner). Its model and sockets come from a rig prefab: TorsoSlot.gameTorso.
            new OldPartDef { Id = "spinner_torso", Name = "SPINNER TORSO", Kind = MechPartKind.Torso, Health = 150f, AbilityCooldown = 20f,
                              Ability = MechAbilityKind.Spin, AbilityDuration = 4f },
            new OldPartDef { Id = "golem_legs", Name = "GOLEM LEGS", Kind = MechPartKind.Legs, Health = 50f, AbilityCooldown = 6f },
            new OldPartDef { Id = "fast_legs", Name = "FAST LEGS", Kind = MechPartKind.Legs, Health = 50f, Speed = 10f, AbilityCooldown = 4f,
                              Ability = MechAbilityKind.Jump, AbilityPower = 1f },
            new OldPartDef { Id = "heavy_legs", Name = "HEAVY LEGS", Kind = MechPartKind.Legs, Health = 50f, Speed = 5f, AbilityCooldown = 5f },
            // The Spinner set (design sheet: Torso 4 Spinner, Head 4 Shield, Legs 10 Big Ball). The head's
            // and legs' cooldowns start when the effect ends. Placeholder models: the golem's own.
            // The Spinner torso itself (with its Spin ability) is the spinner_torso entry further up.
            new OldPartDef { Id = "shield_head", Name = "SHIELD HEAD", Kind = MechPartKind.Head, Health = 30f,
                              AbilityCooldown = 10f, Ability = MechAbilityKind.Dome, AbilityPower = 6f, AbilityDuration = 10f, CooldownAfterEffect = true },
            new OldPartDef { Id = "big_ball_legs", Name = "BIG BALL LEGS", Kind = MechPartKind.Legs, Health = 50f, Speed = 10f,   // as fast as the Fast Legs; its boost goes on top
                              AbilityCooldown = 4f, Ability = MechAbilityKind.SpeedBoost, AbilityPower = 70f, AbilityDuration = 5f, CooldownAfterEffect = true },
        };

        /// <summary>The part with this id, or null (logs an error).</summary>
            }

}
