using System;
using System.Collections.Generic;
using Crucible;

namespace Crucible.Scripts
{
    // Enemy, part 3: the attack. Port of Gam3333's EnemyAttack (with the graph asking for
    // attacks: "externalRequests") and EnemyWeaponTelegraph.
    //
    // Moves (EnemyMoves.cs): the enemy's EnemyData lists what it can do. TryAttack picks one of
    // the moves it can use now - in range, facing, a clear line, off its own cooldown - weighted,
    // and plays it as below with that move's timing and shape; its Attack (Weapon Attack, Melee
    // Swing, Fire Bullet, or any new EnemyAttack class) does the hit or the shot. Between moves
    // the enemy's attack fields hold its first move's, so its positioning keeps a steady shape.
    //
    // An attack: the graph's Request node calls TryAttack. It winds up for fireDuration
    // seconds; at releaseFrame of the way through, melee hits whatever is in the box in
    // front (as the swing began, so a sidestep dodges it) and ranged fires a bolt at the
    // point it aimed at when it started (bolts never home). The cooldown starts with the
    // attack. During the wind-up a lane on the ground warns the player (UpdateShapedTelegraph: a
    // rim, and an inner shape that reaches the far end as the hit lands), drawn on the ground as it
    // is - slopes and bumps - by a projected material (LayLaneOverGround).
    //
    // Melee contact timing: the body's MeleeSlash lunge lands at releaseFrame (0.6 of 0.7 s
    // = clip frame 15 of Fodder_MeleeSlash at speed 1.19). Since animation plan step 5 the
    // damage of a melee slash lands on that clip's Hit event (EnemyAnimation.cs: HitDue), and
    // the slash is started so that its Hit meets the move's Release At; a clip without a Hit
    // keeps this timing. An equipped weapon with its own short Fire clip (MaceArm_Fire /
    // SwordArm_Fire, 0.375 s; no Set 1 golem has one): weaponContactSeconds says how far into
    // that clip it connects, and the swing is started that long before the release, so the
    // weapon, the body and the damage meet on the same frame. 0 keeps the old behaviour (the
    // weapon swings as the attack starts).
    //
    // Heavy Cannon (groundTargetSplash): the shot is committed at the start of the attack
    // to a point on the ground just in front of the target's feet (straight down from its
    // centre against the level, so jumps, slopes and steps are handled), shown by a splash
    // disc. The shell flies there in a straight line (no homing) and bursts on the first
    // thing it hits - the ground, a wall, or the target if it steps into the path - and the
    // splash is centred on that actual impact point.
    //
    // The weapon is a PartData (the same asset the player picks up), named by the enemy's
    // EnemyData: its damage, range and projectile come from there, times the
    // EnemyData's multipliers, and it fires through the shared WeaponShots, so a weapon's
    // mechanics (shotgun pellets, a salvo, a mortar arc) work for enemies too. The enemy
    // owns its attack timing, aim and melee box. The fields marked [NonSerialized] below are
    // filled from the EnemyData at spawn (Enemy.ApplyData) and are not edited on the prefab.
    public sealed partial class Enemy
    {
        [NonSerialized] public bool melee = true;                 // true: hits a box in front; false: fires boltPrefab
        [NonSerialized] public float damage = 12.5f;              // melee damage (a bolt's damage is on the bolt prefab)
        [NonSerialized] public float cooldown = 1.05f;            // seconds from one attack's start to the next
        [NonSerialized] public float fireDuration = 0.7f;         // length of one attack
        [NonSerialized] public float releaseFrame = 0.6f;         // 0..1: when in the attack the hit lands / the bolt flies
        [NonSerialized] public float facingAngle = 70f;           // degrees either side of straight ahead it can attack
        [NonSerialized] public float verticalReach = 2.5f;        // melee only: metres above or below it can hit
        [NonSerialized] public float weaponReach = 3.85f;         // melee: depth of the hit box; ranged: how far a shot does damage
        [NonSerialized] public float meleeWidth = 5f;             // the melee hit box (Unity's meleeSize x and y)
        [NonSerialized] public float meleeHeight = 3.5f;
        public bool respectAttackRangeAtRelease = true;   // melee: re-check range at the hit, so backing off dodges
        [NonSerialized] public float aimSpreadDegrees = 0f;       // ranged: random cone round the aim point
        public float telegraphOutlineWidth = 0.1f;   // metres: the outline of the whole strike lane, there from the first frame
        public Prefab fireVfx;                       // a one-burst particle prefab spawned at "Weapon Muzzle" when a shot leaves
        readonly Entity[] telegraphEdges = new Entity[4];
        // The see-through fill: an optional child "Telegraph Fill" (a world-space UICanvas, 1 x 1 m) with
        // a "Fill" UIImage. With it the lane's fill is drawn by that image instead of the solid Telegraph
        // box, and goes from faint to strong as the hit comes (meshes cannot be see-through).
        public float telegraphAlphaStart = 0.12f;    // how solid the fill is when the wind-up starts (0..1)
        public float telegraphAlphaEnd = 0.85f;      // and when the hit lands
        public bool telegraphFillGrows = true;       // the fill also grows along the lane; off = the whole lane from the start
        // See-through fill: with a TRANSPARENT material on the Telegraph box (and a MaterialParams on it),
        // the box itself is the fill - nearly invisible at first, close to solid as the hit comes - and
        // the canvas image above is not used. The splash disc does the same. (For a transparent
        // material the MaterialParams' EmissiveScale is the object's opacity; with an additive material
        // the same number is how bright it glows.)
        public bool telegraphGlow = true;
        public float telegraphGlowStart = 0.06f;     // the fill's opacity when the wind-up starts (0 = invisible)
        public float telegraphGlowEnd = 0.85f;       // and when the hit lands (1 = solid)
        public bool telegraphGlowGrows = false;      // false: the glow covers the whole lane from the start and only brightens (growing AND brightening reads as a solid box sliding out)
        bool glowFill;
        float glowNow;
        // The warning drawn by its material's shader graph (Assets/ShaderGraphs/Telegraph: a bright rim,
        // a fill that thins towards the middle, and an inner shape that grows until it meets the rim as
        // the hit lands). The Telegraph box is then the WHOLE lane from the first frame, and its
        // MaterialParams' Custom tells the graph how far the wind-up has got (x, 0..1) and which shape
        // to draw (y: 0 a lane, whose inner shape runs from the golem's end; 1 a circle, whose inner
        // circle grows from the middle - the splash disc). The edge bars and the fill canvas are not
        // used. Needs a material made from that graph (Materials/VFX/Telegraph_*) and a MaterialParams
        // on the Telegraph. Off = the older warnings (telegraphGlow and the fields above).
        public bool telegraphShaped = true;
        bool shaped;
        // The splash circle closes as the shell LANDS, so it outlives the wind-up by the shell's flight.
        bool splashShellOut;                 // the shell has left: the circle runs on to its landing
        float splashProgress, splashFrom;    // how far the inner circle has got (0..1); where it was as the shell left
        float splashLeftAt, splashFlight;    // Time.ElapsedTime as the shell left; the seconds it flies
        Vector3 splashCentre;
        float splashRadius;
        const float SplashDiscFit = 0.97f;   // the graph draws its circle this far inside its mesh
        const float TelegraphFadeIn = 0.1f;  // seconds a warning takes to appear
        // The warning on uneven ground. The Telegraph materials are PROJECTED (Docs/Effects.md): the
        // Telegraph box and the splash box are volumes, and the warning is drawn on the ground inside
        // them. So each box is laid over the ground the attack can reach - found by looking straight
        // down at a few places under the attack (LayLaneOverGround, LaySplashOverGround) - tilted to
        // lie along it, and only as thick as that ground is uneven, so that it takes in the ground and
        // as little as can be of the bodies standing on it. Ground too far under the attack is left
        // out: nobody standing there would be hit.
        public float telegraphHitHeight = 6f;        // a shot: metres below its line that ground still gets the warning (a mech's height and some: be generous)
        public float telegraphGroundMargin = 0.4f;   // metres a warning's box reaches above and below the ground it found
        public float telegraphProbeSpacing = 2.5f;   // metres between the places along a lane where the ground is looked for
        const float ShotGroundAbove = 0.6f;          // a shot: ground this far ABOVE its line still counts (where it meets the ground)
        const float GroundStill = 0.05f;             // metres a warning may move before the ground is looked for again
        // (Where the ground is looked for and the box worked out: VFX/WarningGround.cs.)
        bool laneProbed, laneFound;
        Vector3 laneProbedFrom, laneProbedTo;
        float laneProbedWidth, laneProbedLineFrom, laneProbedLineTo;
        Vector3 laneCentre, laneAlong, laneUp;       // the box: its middle, the way it runs (away from the golem, along the ground) and its up
        float laneRun, laneThickness, laneWiden;     // its length that way and its thickness, in metres; how much wider it is along a side slope
        // The splash circle's box, the same way.
        bool splashProbed;
        Vector3 splashProbedAt, splashBoxCentre, splashBoxUp;
        float splashProbedRadius, splashThickness;
        Entity fillCanvasEntity;
        UICanvas fillCanvas;
        UIImage fillImage;
        Color fillColour = Color.White;
        [NonSerialized] public Prefab boltPrefab;                 // an elite's alternative weapon's projectile (EnemyElite); null = the move's own
        public bool telegraph = true;             // the orange warning lane during the wind-up
        [NonSerialized] public string equippedWeaponId = "";
        [NonSerialized] public float weaponDamageMultiplier = 1f;
        [NonSerialized] public float projectileSpeedMultiplier = 0f;   // an elite's alternative weapon's shot speed (EnemyElite); 0 = the move's own
        [NonSerialized] public int spawnCost = 1;
        [NonSerialized] public float weaponContactSeconds = 0f;   // melee: seconds into the weapon's Fire clip where it connects (0 = swing at attack start)
        [NonSerialized] public float minimumAttackDistance = 0f;  // ranged: never fires closer than this (the weapon's own safe distance)
        [NonSerialized] public bool groundTargetSplash = false;   // splash weapons: aim at the ground at the target's feet (Heavy Cannon)
        public float groundImpactOffset = -1f;    // metres in front of the feet, toward the shooter; < 0 = just clear the target's capsule
        public float groundProbeDepth = 8f;       // metres below the target's centre to look for ground

        bool attacking, released, warnedNoBolt;
        bool weaponSwung, groundTargeted;
        float age, cooldownLeft, weaponSwingAt;
        CombatHealth attackTarget;                // who the current attack is aimed at
        Vector3 aim, strikeFacing;                // where the bolt goes; which way the swing faces
        Entity telegraphEntity, splashEntity;
        Entity weaponMuzzle;
        PartData equippedWeapon;
        MechWeapon weaponState;                   // the weapon as the shared shot code sees it (enemies never run out)
        public PartData EquippedWeapon { get { return equippedWeapon; } }
        bool invalidWeapon;
        bool weaponIsMelee = true;

        // ---- Moves (EnemyMoves.cs)
        [NonSerialized] public EnemyMove[] moves;     // from EnemyData.Moves; none = one built from the fields above
        float[] moveCooldowns;
        int currentMove = -1;                         // the move being played (or the one whose shape is set)
        float moveDamageScale = 1f, moveMaxRange = 2.2f, moveMinRange;
        float moveSpeedScale = 1f;                    // x the shot's speed (the move's, or an elite's alternative)
        EnemyAttack currentAttack;                    // what is being played: the move's attack, or a combo's step
        ComboStep[] sequence;                         // a combo's (or a phase opening's) steps, or null
        int sequenceIndex;
        float sequenceDamage = 1f;                    // the combo move's own Damage Multiplier, x each step's
        AttackWarning warning;                        // how the current attack is warned
        float circleRadius;
        bool circleAtTarget;
        [NonSerialized] public ComboStep[] pendingOpening;   // a phase's Opening, played as the next attack (EnemyPhases.cs)
        Bullet moveBullet;                            // the move's own Bullet, or null = the weapon's
        readonly List<int> usableMoves = new List<int>();
        readonly Dictionary<WeaponAttack, MechWeapon> bulletWeapons = new Dictionary<WeaponAttack, MechWeapon>();

        /// <summary>The weapon (EnemyData.Weapon) is a melee one (or there is none).</summary>
        public bool WeaponIsMelee { get { return weaponIsMelee; } }
        /// <summary>It carries a weapon it can attack with.</summary>
        public bool HasUsableWeapon { get { return equippedWeapon != null && !invalidWeapon && weaponState != null; } }
        /// <summary>Who the current move is aimed at (valid while AttackInProgress).</summary>
        public CombatHealth CurrentTarget { get { return attackTarget; } }
        /// <summary>The move being played (or, between moves, the first one), or null.</summary>
        public EnemyMove CurrentMove { get { return moves != null && currentMove >= 0 && currentMove < moves.Length ? moves[currentMove] : null; } }
        /// <summary>The enemy's moves (EnemyData.Moves).</summary>
        public IList<EnemyMove> Moves { get { return moves; } }
        float telegraphThickness = 0.02f;

        public bool AttackInProgress { get { return attacking; } }
        public float CooldownRemaining { get { return cooldownLeft; } }
        /// <summary>Seconds from the start of an attack to its hit / shot.</summary>
        public float ReleaseTime { get { return fireDuration * releaseFrame + hitLate; } }   // hitLate: a slash clip that strikes later (EnemyAnimation.cs)
        /// <summary>Seconds from the start of an attack to the weapon's own swing animation.</summary>
        public float WeaponSwingTime { get { return melee && weaponContactSeconds > 0f ? Math.Max(0f, ReleaseTime - weaponContactSeconds) : 0f; } }
        /// <summary>Where the current ranged attack is committed to (valid while AttackInProgress).</summary>
        public Vector3 CommittedAim { get { return aim; } }
        /// <summary>The current shot is a Cannon ground shot (aim is on the ground at the target's feet).</summary>
        public bool CommittedToGround { get { return attacking && groundTargeted; } }
        /// <summary>Hits and shots released so far (QA).</summary>
        public int Releases { get; private set; }
        /// <summary>Shots its Weapon Attack moves have fired, each of a magazine counted (QA).</summary>
        public int MoveShots { get; private set; }
        /// <summary>Moves started so far (QA: a move that starts the frame the last one ends).</summary>
        public int MovesStarted { get; private set; }
        public float AttackAge { get { return attacking ? age : 0f; } }
        public bool WeaponSwingStarted { get { return attacking && weaponSwung; } }

        /// <summary>Gives it another weapon now (a test, a scripted moment): full magazine, its moves set up again.</summary>
        public void EquipWeapon(PartData weapon)
        {
            if (attacking) CancelAttack();
            equippedWeaponId = weapon != null ? weapon.Id : "";
            equippedWeapon = null;
            weaponState = null;
            invalidWeapon = false;
            bulletWeapons.Clear();
            SetWeapon(weapon);
            if (moves != null) SetUpMoves();
        }

        void CreateWeapon()
        {
            SetWeapon(null);
            CreateWeaponParts();
        }

        // given: this exact part (EquipWeapon: perhaps a changed copy); null = the catalogue's by equippedWeaponId.
        void SetWeapon(PartData given)
        {
            if (given != null || !string.IsNullOrEmpty(equippedWeaponId))
            {
                equippedWeapon = given ?? PartData.Find(equippedWeaponId);
                // A special weapon (shield, tentacles...) or a mechanic needing a mech body (hook) can't be used.
                invalidWeapon = equippedWeapon == null || !equippedWeapon.IsWeapon || equippedWeapon.Attack == MechAttackType.Special
                    || !WeaponMechanic.Usable(equippedWeapon, this);
                if (invalidWeapon) Log.Warning("[Enemy] " + Entity.Name + ": invalid equipped weapon " + equippedWeaponId);
                else
                {
                    melee = weaponIsMelee = equippedWeapon.Attack == MechAttackType.Melee;
                    weaponState = new MechWeapon(equippedWeapon);
                    // A shot reaches as far as the weapon's range; a melee box is the enemy's own.
                    if (!melee && equippedWeapon.Range > 0f) weaponReach = equippedWeapon.Range;
                }
            }
        }

        void CreateWeaponParts()
        {
            weaponMuzzle = eliteMuzzle ?? Entity.FindChild("Weapon Muzzle");
            telegraphEntity = Entity.FindChild("Telegraph");
            // Optional: "Telegraph Edge 1..4", flat boxes like the Telegraph, drawn as its outline.
            for (int i = 0; i < telegraphEdges.Length; i++)
            {
                Entity edge = Entity.FindChild("Telegraph Edge " + (i + 1));
                telegraphEdges[i] = edge != null && edge.HasComponent<MeshRenderer>() ? edge : null;
            }
            if (telegraph && (telegraphEntity == null || !telegraphEntity.HasComponent<MeshRenderer>()))
            {
                Log.Warning("[Enemy] " + Entity.Name + ": no child \"Telegraph\" with a MeshRenderer - no attack warning");
                telegraphEntity = null;
            }
            if (telegraphEntity != null) telegraphThickness = telegraphEntity.Transform.Scale.Y;
            fillCanvasEntity = Entity.FindChild("Telegraph Fill");
            Entity fill = fillCanvasEntity != null ? fillCanvasEntity.FindChild("Fill") : null;
            fillCanvas = fillCanvasEntity != null ? fillCanvasEntity.GetComponent<UICanvas>() : null;
            fillImage = fill != null ? fill.GetComponent<UIImage>() : null;
            if (fillCanvas == null || fillImage == null) { fillCanvas = null; fillImage = null; }
            else fillColour = fillImage.Color;
            glowFill = telegraphGlow && telegraphEntity != null && telegraphEntity.HasComponent<MaterialParams>();
            if (glowFill)
            {
                if (fillCanvas != null) fillCanvas.Enabled = false;
                fillCanvas = null; fillImage = null;
                glowNow = telegraphGlowStart;
            }
            splashEntity = Entity.FindChild("Telegraph Splash");
            if (splashEntity != null && !splashEntity.HasComponent<MeshRenderer>()) splashEntity = null;
            shaped = telegraphShaped && telegraphEntity != null && telegraphEntity.HasComponent<MaterialParams>();
            if (shaped)
            {
                if (fillCanvas != null) fillCanvas.Enabled = false;
                fillCanvas = null; fillImage = null;
            }
            HideTelegraph();
            SetUpMoves();
        }

        // ---- Moves ----------------------------------------------------------------------------

        // The moves from EnemyData, or (none there) one made from the attack fields, so an enemy
        // without data attacks as it always did. Their shapes are known from here on.
        void SetUpMoves()
        {
            if ((moves == null || moves.Length == 0) && previewSpinnerWindup)
            {
                // A Spinner with no EnemyData moves: its prefab's charge.
                if (!HasUsableWeapon) damage = chargeDamage;
                var charge = new ChargeAttack { Speed = chargeSpeed, DashSeconds = chargeDuration, HitRadius = contactRadius, KnockbackSpeed = knockbackSpeed,
                                                KnockbackSeconds = knockbackDuration, RecoverySeconds = spinnerRecovery, Spin = true };
                moves = new[] { new EnemyMove { Name = "Charge", Attack = charge, Cooldown = spinnerCooldown, Duration = spinnerWindup,
                                                ReleaseAt = 1f, FacingAngle = facingAngle } };
            }
            if (moves == null || moves.Length == 0)
            {
                bool swing = !HasUsableWeapon || weaponIsMelee;
                var attack = new WeaponAttack { Melee = swing, Ranged = !swing,
                                                Reach = swing ? weaponReach : 3.85f, Width = meleeWidth, Height = meleeHeight,
                                                VerticalReach = verticalReach, ContactSeconds = weaponContactSeconds,
                                                AimSpread = aimSpreadDegrees, GroundTargetSplash = groundTargetSplash };
                moves = new[] { new EnemyMove { Name = "Attack", Attack = attack, Cooldown = cooldown, Duration = fireDuration,
                                                ReleaseAt = releaseFrame, FacingAngle = facingAngle } };
            }
            moveCooldowns = new float[moves.Length];
            ApplyMove(PrimaryMove());
        }

        // Each move has its own cooldown, and its weapon its own pace (fire rate, reload); the enemy's
        // (CooldownRemaining) is the soonest any usable move is ready.
        void RefreshCooldown()
        {
            float soonest = float.MaxValue;
            for (int i = 0; i < moveCooldowns.Length; i++)
                if (moves[i] != null && moves[i].Attack != null && moves[i].Attack.Usable(this))
                    soonest = Math.Min(soonest, Math.Max(moveCooldowns[i], moves[i].Attack.ReadyIn(this)));
            cooldownLeft = soonest == float.MaxValue ? 0f : soonest;
        }

        /// <summary>
        /// Replaces what the enemy can do (a boss changing phase, a scripted moment, a test). A move in
        /// progress is cancelled; every move starts ready. Empty = one attack made from its weapon.
        /// </summary>
        public void SetMoves(EnemyMove[] newMoves)
        {
            if (attacking) CancelAttack();
            moves = newMoves;
            SetUpMoves();
        }

        // The move whose shape the enemy keeps between attacks: the first it can use.
        int PrimaryMove()
        {
            if (moves == null) return -1;
            for (int i = 0; i < moves.Length; i++)
                if (moves[i] != null && moves[i].Attack != null && moves[i].Attack.Usable(this)) return i;
            return moves.Length > 0 ? 0 : -1;
        }

        // Puts a move's timing and shape into the attack fields the rest of the attack code uses.
        void ApplyMove(int index)
        {
            currentMove = index;
            EnemyMove move = moves != null && index >= 0 && index < moves.Length ? moves[index] : null;
            if (move == null || move.Attack == null) return;
            facingAngle = move.FacingAngle;
            cooldown = move.Cooldown;
            moveMaxRange = move.MaxRange > 0f ? move.MaxRange : attackRange;
            moveMinRange = move.MinRange;
            var combo = move.Attack as ComboAttack;
            sequenceDamage = Math.Max(0f, move.DamageMultiplier);
            if (combo != null && combo.Steps != null && combo.Steps.Length > 0 && combo.Steps[0] != null)
            {
                ComboStep first = combo.Steps[0];
                ApplyStep(first.Attack, first.Duration, first.ReleaseAt, sequenceDamage * Math.Max(0f, first.DamageMultiplier));
            }
            else ApplyStep(move.Attack, move.Duration, move.ReleaseAt, sequenceDamage);
        }

        // An attack's shape and timing (a move's, or one step of a combo) into the fields the attack code uses.
        void ApplyStep(EnemyAttack attack, float duration, float releaseAt, float damageMultiplier)
        {
            currentAttack = attack;
            if (attack == null) return;
            AttackShape shape = attack.Shape(this);
            melee = shape.Melee;
            weaponReach = shape.Reach > 0f ? shape.Reach : float.MaxValue;
            verticalReach = shape.VerticalReach;
            meleeWidth = shape.Width;
            meleeHeight = shape.Height;
            weaponContactSeconds = shape.ContactSeconds;
            aimSpreadDegrees = shape.AimSpread;
            groundTargetSplash = shape.GroundSplash;
            warning = shape.Warning;
            circleRadius = shape.CircleRadius;
            circleAtTarget = shape.CircleAtTarget;
            fireDuration = Math.Max(0.05f, duration);
            releaseFrame = Math.Max(0f, Math.Min(1f, releaseAt));
            moveDamageScale = damageMultiplier * phaseDamageScale;   // EnemyPhases.cs
            var charge = attack as ChargeAttack;
            if (charge != null) UseChargeNumbers(charge);
            var weaponAttack = attack as WeaponAttack;
            moveBullet = weaponAttack != null && weaponAttack.Ranged ? weaponAttack.Bullet : null;
            moveSpeedScale = projectileSpeedMultiplier > 0f ? projectileSpeedMultiplier
                           : weaponAttack != null ? Math.Max(0f, weaponAttack.ProjectileSpeedMultiplier) : 1f;
        }

        // Could this move hit the victim from here (ignoring its cooldown)?
        bool MoveReaches(int index, Entity victim)
        {
            EnemyMove move = moves[index];
            if (move == null || move.Attack == null || !move.Attack.Usable(this)) return false;
            AttackShape shape = move.Attack.Shape(this);
            float reach = shape.Reach > 0f ? shape.Reach : float.MaxValue;
            float maxRange = move.MaxRange > 0f ? move.MaxRange : attackRange;
            return CanReachWith(victim, shape.Melee, shape.VerticalReach, reach, maxRange, move.MinRange, move.FacingAngle)
                && ClearPathFrom(Position, victim, shape.Melee);
        }

        // Every frame (Unity's EnemyAttack.Tick in LateUpdate).
        void UpdateWeapon(float deltaTime)
        {
            cooldownLeft = Math.Max(0f, cooldownLeft - deltaTime);
            if (moveCooldowns != null)
            {
                for (int i = 0; i < moveCooldowns.Length; i++) moveCooldowns[i] = Math.Max(0f, moveCooldowns[i] - deltaTime);
                RefreshCooldown();
            }

            if (attacking)
            {
                // A lost or dead target cancels the hit that hasn't landed. A bolt already
                // flying keeps flying.
                if (attackTarget == null || attackTarget.IsDead || !attackTarget.Entity.IsActive)
                {
                    CancelAttack();
                }
                else
                {
                    age += deltaTime;
                    UpdateSlash(age);                        // EnemyAnimation.cs: a slash started so that its Hit lands on the release
                    if (melee && !weaponSwung && age >= weaponSwingAt) SwingWeapon();
                    bool releasing = !released && HitDue(age);   // EnemyAnimation.cs: the slash clip's Hit, or the move's Release At
                    UpdateAttackSound(age, releasing);       // EnemyAudio.cs: starts early enough to peak on the hit
                    if (releasing)
                    {
                        released = true;
                        Releases++;
                        if (currentAttack != null) currentAttack.Release(this);   // the move's hit, shot or ability
                        else if (melee) StrikeMelee(damage, true);
                        else FireWeapon(boltPrefab);
                        AnimateAttackRelease();
                    }
                    // A dash or a leap goes on past the move's Duration until it is done; a hit waiting for its clip, until it lands.
                    bool going = attacking && currentAttack != null && currentAttack.Tick(this, deltaTime, released);
                    if (attacking && age >= fireDuration && (released || !hitOnEvent) && !going && !NextStep()) CancelAttack();
                }
            }
            if (!attacking && !TargetDetected) ReloadWhenIdle();

            UpdateTelegraph();
        }

        // Can it attack the target from where it stands, facing the way it faces?
        public bool TargetInReach()
        {
            if (!IsReady || targetHealth == null || targetHealth.IsDead || !targetHealth.Entity.IsActive) return false;
            Entity victim = targetHealth.Entity;
            if (moves == null) return CanReach(victim) && ClearPathFrom(Position, victim, melee);
            for (int i = 0; i < moves.Length; i++)
                if (MoveReaches(i, victim)) return true;   // any of its moves
            return false;
        }

        // Starts an attack if it is off cooldown and can reach, wherever it stands: any usable move,
        // all equally likely (the graph's Use Any Move). Returns whether it started.
        public bool TryAttack() { return StartMove(null, null); }

        // ---- One move by name, for the behaviour graph (Assets/Scripts/AI/EnemyGraphActions.cs) ----

        /// <summary>The index of its move called `name` (any case) among the moves it has now (its phase's); -1 = none.</summary>
        public int MoveIndex(string name)
        {
            if (moves == null || string.IsNullOrEmpty(name)) return -1;
            for (int i = 0; i < moves.Length; i++)
                if (moves[i] != null && string.Equals(moves[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>Seconds until move `index` can be used, range apart: its own Cooldown and its weapon's pace. MaxValue = it can't be (no such move, not usable).</summary>
        public float MoveReadyIn(int index)
        {
            if (moves == null || index < 0 || index >= moves.Length || moves[index] == null || moves[index].Attack == null
                || !moves[index].Attack.Usable(this)) return float.MaxValue;
            float own = moveCooldowns != null && index < moveCooldowns.Length ? moveCooldowns[index] : 0f;
            return Math.Max(own, moves[index].Attack.ReadyIn(this));
        }

        /// <summary>Could move `index` hit its target from where it stands, facing the way it faces?</summary>
        public bool MoveInReach(int index)
        {
            if (!IsReady || moves == null || index < 0 || index >= moves.Length) return false;
            if (targetHealth == null || targetHealth.IsDead || !targetHealth.Entity.IsActive) return false;
            return MoveReaches(index, targetHealth.Entity);
        }

        /// <summary>Starts move `index` if it is ready and reaches (a phase's opening still goes first). Returns whether something started.</summary>
        public bool TryMove(int index) { oneMove[0] = index; return StartMove(oneMove, null); }

        /// <summary>
        /// Starts one of these moves (indices) that can be used now, picked by `weights` (one per index;
        /// null = equally): the graph's Pick Move. Returns whether something started.
        /// </summary>
        public bool TryMoves(IList<int> among, IList<float> weights) { return StartMove(among, weights); }

        readonly int[] oneMove = new int[1];
        readonly List<float> usableWeights = new List<float>();

        // A move it can use now: in range, facing, a clear line, off its own cooldown, its weapon ready.
        bool MoveUsableNow(int i, Entity victim)
        {
            return moves != null && i >= 0 && i < moves.Length && moveCooldowns[i] <= 0f && MoveReaches(i, victim)
                && moves[i].Attack.ReadyIn(this) <= 0f;
        }

        // among: the moves it may pick (null = all of them); weights: one per entry of among (null = equally).
        bool StartMove(IList<int> among, IList<float> weights)
        {
            if (!IsReady || asleep || attacking) return false;
            if (MechHitStop.BlocksNewActions(Entity)) return false;
            if (pendingOpening != null && StartOpening()) return true;   // a phase's opening, whatever the range
            if (among == null && cooldownLeft > 0f) return false;   // Unity's EnemyAttack: none during a hit stop
            if (targetHealth == null || targetHealth == this || targetHealth.IsDead || !targetHealth.Entity.IsActive) return false;

            Entity victim = targetHealth.Entity;
            usableMoves.Clear();
            usableWeights.Clear();
            if (moves != null && among == null)
            {
                for (int i = 0; i < moves.Length; i++) if (MoveUsableNow(i, victim)) usableMoves.Add(i);
            }
            else if (moves != null)
            {
                for (int k = 0; k < among.Count; k++)
                {
                    int i = among[k];
                    if (usableMoves.Contains(i) || !MoveUsableNow(i, victim)) continue;
                    usableMoves.Add(i);
                    usableWeights.Add(weights != null && k < weights.Count ? weights[k] : 1f);
                }
            }
            int pick = EnemyMovePicker.Pick(usableMoves, weights != null ? usableWeights : null, random);
            if (pick < 0) return false;
            ApplyMove(pick);
            var combo = moves[pick].Attack as ComboAttack;
            sequence = combo != null ? combo.Steps : null;
            sequenceIndex = 0;
            attackTarget = targetHealth;
            if (!currentAttack.Begin(this))          // a horde slot, a clear lane...: not now
            {
                attackTarget = null;
                sequence = null;
                ApplyMove(PrimaryMove());
                return false;
            }
            moveCooldowns[pick] = Math.Max(0f, moves[pick].Cooldown);
            MovesStarted++;
            RefreshCooldown();
            BeginAttackOn(victim);
            return true;
        }

        // A phase's opening (EnemyPhases.cs): its steps, at the target, whatever the range or cooldowns.
        bool StartOpening()
        {
            ComboStep[] steps = pendingOpening;
            pendingOpening = null;
            if (steps == null || steps.Length == 0 || steps[0] == null || steps[0].Attack == null) return false;
            if (targetHealth == null || targetHealth == this || targetHealth.IsDead || !targetHealth.Entity.IsActive) return false;
            currentMove = -1;
            sequence = steps;
            sequenceIndex = 0;
            sequenceDamage = 1f;
            ApplyStep(steps[0].Attack, steps[0].Duration, steps[0].ReleaseAt, Math.Max(0f, steps[0].DamageMultiplier));
            attackTarget = targetHealth;
            if (!currentAttack.Usable(this) || !currentAttack.Begin(this)) { attackTarget = null; sequence = null; ApplyMove(PrimaryMove()); return false; }
            BeginAttackOn(targetHealth.Entity);
            return true;
        }

        // The next step of a combo, straight after the last, aimed again. False = there is none (the move ends).
        bool NextStep()
        {
            if (sequence == null || attackTarget == null || attackTarget.IsDead || !attackTarget.Entity.IsActive) return false;
            if (++sequenceIndex >= sequence.Length) return false;
            ComboStep step = sequence[sequenceIndex];
            if (step == null || step.Attack == null || step.Attack is ComboAttack) return false;
            if (currentAttack != null) currentAttack.End(this);
            ApplyStep(step.Attack, step.Duration, step.ReleaseAt, sequenceDamage * Math.Max(0f, step.DamageMultiplier));
            if (!currentAttack.Usable(this) || !currentAttack.Begin(this)) return false;
            BeginAttackOn(attackTarget.Entity);
            return true;
        }

        /// <summary>The name of what it is playing: a combo's step, or the move's.</summary>
        public string CurrentAttackName
        {
            get
            {
                if (sequence != null && sequenceIndex < sequence.Length && sequence[sequenceIndex] != null) return sequence[sequenceIndex].Name;
                EnemyMove move = CurrentMove;
                return move != null ? move.Name : "";
            }
        }

        // The wind-up starts: where it aims, which way it swings, the circle, the animation and sound.
        void BeginAttackOn(Entity victim)
        {
            AimAt(victim);                           // a shot aims as the wind-up starts (a magazine's later shots again)
            strikeFacing = Facing;                   // melee strikes where the swing began
            // A circle (a slam, a leap's landing): at the target's feet or round itself. A leap has
            // already put it where it will land (BeginLeap).
            if (warning == AttackWarning.Circle && !(currentAttack is LeapAttack))
                circleCentre = GroundUnder(circleAtTarget ? victim.Transform.WorldPosition : Position);
            age = 0f;
            attacking = true;
            released = false;
            weaponSwung = false;
            AnimateAttackStart();                    // EnemyAnimation.cs: the slash (timed by its clip's Hit), or the cannon's charge
            weaponSwingAt = WeaponSwingTime;         // after it: a slash clip that strikes later moves the release (ReleaseTime)
            ScheduleAttackSound(ReleaseTime);
        }

        // Where a shot goes: the victim's middle, or the ground at its feet (a splash weapon), spread.
        void AimAt(Entity victim)
        {
            aim = AimPoint(victim);
            groundTargeted = false;
            Vector3 impact;
            if (!melee && groundTargetSplash && TryGroundImpact(victim, out impact)) { aim = impact; groundTargeted = true; }
            if (!melee && aimSpreadDegrees > 0f) aim = Spread(aim);
        }

        // Drops a hit that hasn't landed; the cooldown keeps running (Unity's CancelPendingAttack).
        public void CancelAttack()
        {
            if (attacking && !released) AnimateAttackCancel();
            ResetSlash();                            // EnemyAnimation.cs: a slash still to start, or a Hit still awaited, is dropped
            if (currentAttack != null) currentAttack.End(this);   // a dash, a leap: tidied up
            if (SpinnerStage != SpinnerPhase.Idle) EndSpinner();
            sequence = null;
            ReleaseMeleeAttack();
            attacking = false;
            released = false;
            groundTargeted = false;
            attackTarget = null;
            HideTelegraph();
            StopAttackSound();                       // EnemyAudio.cs: a wind-up or charge sound still pending
            if (moves != null) ApplyMove(PrimaryMove());   // between moves: the first one's shape
        }

        // Melee: within reach on the flat and no more than verticalReach above or below.
        // Ranged: within weaponReach in a straight line, at any height. Both: no further than
        // attackRange (+0.5) on the flat, and facing the target.
        bool CanReach(Entity victim)
        {
            return CanReachWith(victim, melee, verticalReach, weaponReach, moves != null ? moveMaxRange : attackRange,
                                moves != null ? moveMinRange : 0f, facingAngle);
        }

        // The same for any move's shape: maxRange across the ground (a move's MaxRange, else the
        // enemy's attack range), no closer than minRange, within reach and facing.
        bool CanReachWith(Entity victim, bool isMelee, float vertical, float reach, float maxRange, float minRange, float facing)
        {
            Vector3 offset = victim.Transform.WorldPosition - Position;
            if (isMelee && Math.Abs(offset.Y) > vertical) return false;

            Vector3 flat = Flat(offset);
            float flatDistance = flat.Length;
            float distance = isMelee ? flatDistance : offset.Length;
            if (distance > reach + 0.5f || flatDistance > maxRange + 0.5f) return false;
            if (minRange > 0f && flatDistance < minRange) return false;
            if (flatDistance < 0.03f) return true;   // on top of it: any facing will do

            float cosine = Vector3.Dot(Facing, flat * (1f / flatDistance));
            return Math.Acos(Math.Max(-1f, Math.Min(1f, cosine))) * 180.0 / Math.PI <= facing;
        }

        // Unity's ClearPathFrom: nothing between "from" (half a metre up) and the victim's
        // aim point. Unity looked at every hit along the line, skipping the victim (and, for
        // melee's wallsOnly, any body). Here a layer mask does the same with one nearest hit:
        //   wallsOnly - only walls and props are on the mask, so bodies are looked straight
        //               past, and a wall behind one is still seen;
        //   otherwise - every layer; if the nearest thing is the victim, nothing came before it.
        bool ClearPathFrom(Vector3 from, Entity victim, bool wallsOnly)
        {
            Vector3 origin = from + Vector3.Up * 0.5f;
            Vector3 offset = AimPoint(victim) - origin;
            float distance = offset.Length;
            if (distance < 0.01f) return true;

            Vector3 direction = offset * (1f / distance);
            RaycastHit hit;
            if (wallsOnly) return !Physics.Raycast(origin, direction, out hit, distance, MovementQueryMask, Entity);

            // Every body along the line, nearest first: a golem guarding its side (EnemyGuard.cs)
            // lets the shot through, so it doesn't count.
            int count = Physics.RaycastNonAlloc(origin, direction, clearPathHits, distance, LayerMask.All, Entity);
            for (int i = 0; i < count; i++)
            {
                Entity body = clearPathHits[i].Entity;
                if (IsPartOf(body, victim)) return true;
                if (!LetsAlliedShotsThrough(body)) return false;
            }
            return true;
        }

        static readonly RaycastHit[] clearPathHits = new RaycastHit[16];

        // Unity's AimPoint: the middle of the victim's collider (collider.bounds.center), so
        // shots go at its chest, not its feet - the line then clears low cover and other
        // golems' shoulders the way Unity's did. Unity's fallback with no collider: half a
        // metre up. A CharacterController's Center isn't scaled; a Collider's is (local space).
        static Vector3 AimPoint(Entity victim)
        {
            Transform t = victim.Transform;
            if (victim.HasComponent<CharacterController>())
                return t.WorldPosition + t.WorldRotation * victim.CharacterController.Center;
            if (victim.HasComponent<Collider>())
            {
                Vector3 c = victim.Collider.Center, s = t.Scale;
                return t.WorldPosition + t.WorldRotation * new Vector3(c.X * s.X, c.Y * s.Y, c.Z * s.Z);
            }
            return t.WorldPosition + Vector3.Up * 0.5f;
        }

        // Used by the crossbow's firing-position planning: a clear shot from that spot?
        public bool HasClearRangedPathFrom(Vector3 position)
        {
            return targetHealth != null && !targetHealth.IsDead && targetHealth.Entity.IsActive
                && ClearPathFrom(position, targetHealth.Entity, false);
        }

        // Is "part" the entity "whole", or one of its children?
        static bool IsPartOf(Entity part, Entity whole)
        {
            for (Entity e = part; !ReferenceEquals(e, null) && e.IsAlive; e = e.Transform.Parent)
                if (e == whole) return true;
            return false;
        }

        // Unity's StrikeMelee: a box in front, as the swing began - meleeWidth wide,
        // meleeHeight tall, from the golem out to weaponReach - re-checked at the hit.
        /// <summary>A melee move's hit: the box in front (see above) takes `amount` (x the move's damage
        /// multiplier). weaponMechanics: the equipped weapon's on-hit effects run too (lifesteal).</summary>
        public void StrikeMelee(float amount, bool weaponMechanics)
        {
            if (attackTarget == null) return;
            Entity victim = attackTarget.Entity;
            if (respectAttackRangeAtRelease && !CanReach(victim)) return;
            if (!ClearPathFrom(Position, victim, true)) return;

            Vector3 offset = victim.Transform.WorldPosition - Position;
            Vector3 side = Vector3.Cross(Vector3.Up, strikeFacing);
            float ahead = Vector3.Dot(offset, strikeFacing);
            float across = Vector3.Dot(offset, side);
            if (ahead < 0f || ahead > weaponReach) return;
            if (Math.Abs(across) > meleeWidth * 0.5f || Math.Abs(offset.Y) > meleeHeight * 0.5f) return;

            amount *= moveDamageScale;
            float before = attackTarget.CurrentHealth;
            if (!attackTarget.ApplyDamageFrom(amount, Flat(offset).Length > 0.01f ? offset : strikeFacing, HitStyles.Of(equippedWeapon))) return;
            if (weaponMechanics && weaponState != null)   // a lifesteal weapon heals the enemy too
                foreach (WeaponMechanic mechanic in WeaponMechanic.Of(equippedWeapon))
                    mechanic.OnDamageDealt(this, weaponState, Math.Max(0f, before - Math.Max(0f, attackTarget.CurrentHealth)));
            // Unity's CombatFeedback: a melee hit that lands on the mech stops the golem that landed
            // it as well (bolts don't). The mech decides, since its hit stop settings are its own.
            IHurtFeedback hurt = attackTarget as IHurtFeedback;   // the mech (CombatContracts.cs)
            if (hurt != null) hurt.ConfirmHurtBy(Entity);
        }

        /// <summary>
        /// A Ranged weapon move's shot, at the committed aim point: the weapon's own shot (its mechanics:
        /// a shotgun's spread, a salvo...), or the move's own Bullet, or - from a melee weapon - its Bullet
        /// as a plain shot.
        /// </summary>
        // ---- the weapon's own pace: Fire Rate, Magazine and Reload, as for the player -----------
        //
        // A Weapon Attack pulls the trigger of the weapon it fires with (GunFor): the enemy's own
        // MechWeapon, or for a move with its own Bullet a copy of it firing that Bullet. Its
        // TryAttack is the player's: one shot per 1 / Fire Rate, rounds out of the magazine, and the
        // reload starts by itself when the magazine is empty. A weapon with a magazine of more than
        // one keeps firing (aimed again at the target each shot, turning to follow) until it is
        // empty; a single-round or magazine-less weapon fires once per use. Enemies never run out:
        // the reserve refills when it is spent. A melee swing waits out the weapon's Fire Rate.

        WeaponAttack firing;
        bool firingOn;

        /// <summary>Reloading the weapon it fires with (for the behaviour graph, later).</summary>
        public bool Reloading { get { return weaponState != null && weaponState.IsReloading(Time.ElapsedTime); } }
        /// <summary>Rounds left in its weapon's magazine, 0 to 1 (1 with no magazine).</summary>
        public float MagazineFraction
        {
            get
            {
                if (weaponState == null || !weaponState.UsesAmmo || weaponState.Def.Magazine <= 0) return 1f;
                return Math.Max(0f, Math.Min(1f, weaponState.MagazineRounds / (float)weaponState.Def.Magazine));
            }
        }

        /// <summary>Shots a second for a weapon: its Fire Rate (5 with no weapon or no rate).</summary>
        public static float FireRateOf(PartData weapon)
        {
            return weapon != null && weapon.FireRate > 0f ? Math.Max(0.1f, weapon.FireRate) : 5f;
        }

        // The weapon a Weapon Attack fires with.
        MechWeapon GunFor(WeaponAttack attack)
        {
            if (attack.Bullet == null && HasUsableWeapon && !weaponIsMelee) return weaponState;
            return BulletWeaponFor(attack);
        }

        /// <summary>Seconds until this Weapon Attack's weapon is ready: its Fire Rate and reload.</summary>
        public float WeaponReadyIn(WeaponAttack attack)
        {
            float now = Time.ElapsedTime;
            if (attack.Ranged) return GunFor(attack).CooldownRemaining(now);
            return attack.Melee && HasUsableWeapon && weaponIsMelee ? weaponState.CooldownRemaining(now) : 0f;
        }

        /// <summary>A melee swing was made: the next waits for the weapon's Fire Rate.</summary>
        public void PaceSwing()
        {
            if (HasUsableWeapon && weaponIsMelee) weaponState.TryAttack(Time.ElapsedTime);
        }

        /// <summary>A Weapon Attack's release: the first shot.</summary>
        public void StartFiring(WeaponAttack attack)
        {
            firing = attack;
            firingOn = FireRound(attack);
        }

        /// <summary>The next shots while the magazine lasts; true while it is still firing.</summary>
        public bool KeepFiring(WeaponAttack attack, float deltaTime)
        {
            if (firing != attack || !firingOn) return false;
            MechWeapon gun = GunFor(attack);
            float now = Time.ElapsedTime;
            if (!gun.UsesAmmo || gun.Def.Magazine <= 1 || gun.IsReloading(now)) return firingOn = false;   // one shot per use, or emptied
            Entity victim = attackTarget != null ? attackTarget.Entity : null;
            if (victim != null) TurnToward(victim.Transform.WorldPosition, deltaTime);
            if (!gun.IsCoolingDown(now))
            {
                if (victim != null) AimAt(victim);
                strikeFacing = Facing;
                FireRound(attack);
            }
            return firingOn = !gun.IsReloading(now);
        }

        public void StopFiring() { firing = null; firingOn = false; }

        // One pull of the trigger, if the weapon is ready: its rounds out of the magazine, then the shot.
        bool FireRound(WeaponAttack attack)
        {
            MechWeapon gun = GunFor(attack);
            float now = Time.ElapsedTime;
            int cost = WeaponMechanic.AmmoFor(gun, WeaponMechanic.ShotsFor(gun));
            if (!gun.TryAttack(now, cost)) return false;
            // Enemies never run out: the reserve refills with its last round, and the reload starts right then,
            // as after any other magazine. Filled only at the next attack, that attack would aim and not fire.
            if (gun.IsEmpty) gun.RefillAndReload(now);
            FireMoveShot(attack);
            return true;
        }

        // Out of a fight with a part-empty magazine: reload, as a player would.
        void ReloadWhenIdle()
        {
            float now = Time.ElapsedTime;
            if (weaponState != null && !weaponState.IsReloading(now)) weaponState.TryReload(now);
            foreach (MechWeapon gun in bulletWeapons.Values)
                if (!gun.IsReloading(now)) gun.TryReload(now);
        }

        // Turns its body toward a point at its turn speed (a volley tracks the target).
        void TurnToward(Vector3 point, float deltaTime)
        {
            Vector3 want = new Vector3(point.X - Position.X, 0f, point.Z - Position.Z);
            if (want.Length < 0.01f) return;
            want = want.Normalized;
            Vector3 have = Facing;
            double from = Math.Atan2(have.X, have.Z), to = Math.Atan2(want.X, want.Z);
            double delta = Math.IEEERemainder(to - from, 2.0 * Math.PI);
            double step = (agent != null ? Math.Max(0f, agent.AngularSpeed) : 240f) * Math.PI / 180.0 * deltaTime;
            double turned = from + Math.Max(-step, Math.Min(step, delta));
            Vector3 look = new Vector3((float)Math.Sin(turned), 0f, (float)Math.Cos(turned));
            Transform.WorldRotation = Quaternion.LookRotation(look * -1f, Vector3.Up);   // it faces -Forward (Facing)
        }

        public void FireMoveShot(WeaponAttack attack)
        {
            if (attack == null) return;
            MoveShots++;
            Prefab prefab = boltPrefab ?? attack.Projectile;   // an elite's alternative weapon wins
            if (attack.Bullet == null && HasUsableWeapon && !weaponIsMelee) FireWeapon(prefab);
            else FireBullet(attack, prefab);
        }

        void FireWeapon(Prefab prefab)
        {
            if (prefab == null)
            {
                if (!warnedNoBolt) Log.Warning("[Enemy] " + Entity.Name + ": a Ranged move needs a Projectile");
                warnedNoBolt = true;
                return;
            }

            // Unity's fallback muzzle: half a metre up and ahead. 1.5 m ahead here, to start
            // clear of the golem's 1.7 m deep body box.
            Vector3 start = weaponMuzzle != null ? weaponMuzzle.Transform.WorldPosition
                : Position + Vector3.Up * 0.5f + strikeFacing * 1.5f;
            // A ground shot flies at the point one shell radius above the committed ground point, so
            // the shell's sphere touches the ground right there instead of grazing it short.
            Vector3 shotTarget = groundTargeted && equippedWeapon != null
                ? aim + Vector3.Up * Math.Max(0f, equippedWeapon.ShotSize) : aim;
            Vector3 direction = (shotTarget - start).Normalized;
            if (direction.Length < 0.5f) direction = strikeFacing;

            // LookRotation points the bolt's Transform.Forward along direction; Bolt flies that way.
            if (weaponState != null)
            {
                // The shared shot code: the weapon's mechanics decide how many and how they spread.
                WeaponShots.Fire(this, weaponState, prefab, start, direction, shotTarget, WeaponMechanic.ShotsFor(weaponState),
                    weaponDamageMultiplier * moveDamageScale, random, speedMultiplier: moveSpeedScale, enemyTarget: attackTarget,
                    groundTarget: groundTargeted ? shotTarget : (Vector3?)null);
            }
            else
            {
                // Unarmed with a bolt: a legacy Bolt prefab carries its own damage.
                prefab.Instantiate(start, Quaternion.LookRotation(direction));
            }
            if (shaped && groundTargeted) ShellLeft((shotTarget - start).Length);
        }

        // A move's own Bullet (or a melee weapon's) from the muzzle at the committed aim point.
        void FireBullet(WeaponAttack attack, Prefab prefab)
        {
            Bullet bullet = attack.Bullet ?? (equippedWeapon != null ? equippedWeapon.Bullet : null) ?? Bullet.Default;
            prefab = prefab ?? (bullet.Main != null ? bullet.Main.Visual : null);
            if (prefab == null)
            {
                if (!warnedNoBolt) Log.Warning("[Enemy] " + Entity.Name + ": a Ranged move needs a Projectile");
                warnedNoBolt = true;
                return;
            }
            Vector3 start = weaponMuzzle != null ? weaponMuzzle.Transform.WorldPosition
                : Position + Vector3.Up * 0.5f + strikeFacing * 1.5f;
            Vector3 direction = (aim - start).Normalized;
            if (direction.Length < 0.5f) direction = strikeFacing;
            WeaponShots.Fire(this, BulletWeaponFor(attack), prefab, start, direction, aim, 1, weaponDamageMultiplier * moveDamageScale, random,
                speedMultiplier: moveSpeedScale, enemyTarget: attackTarget);
        }

        // The shot code needs a weapon: a copy of the enemy's (its damage, range, splash, fire rate,
        // magazine and reload), or a plain one, firing the move's Bullet. One per move, made the first time.
        MechWeapon BulletWeaponFor(WeaponAttack attack)
        {
            MechWeapon weapon;
            Bullet bullet = attack.Bullet ?? (equippedWeapon != null ? equippedWeapon.Bullet : null) ?? Bullet.Default;
            if (!bulletWeapons.TryGetValue(attack, out weapon))
            {
                PartData part = equippedWeapon != null ? equippedWeapon.Copy()
                    : new PartData { Kind = MechPartKind.Arm, Attack = MechAttackType.Projectile,
                                     RangeGolems = Math.Max(moveMaxRange, 40f) / PartData.MetresPerGolem };
                part.Id = (equippedWeapon != null ? equippedWeapon.Id : "enemy") + " / " + (bullet.AssetName ?? "bullet");
                part.Bullet = bullet;
                part.Mechanic = null;            // the Bullet decides the shot, not a weapon mechanic
                part.ExtraMechanic = null;
                if (part.Attack == MechAttackType.Melee)
                {
                    // A bullet from a melee weapon: a shot's reach (its move's range, at least 40 m), not a sword's.
                    part.Attack = MechAttackType.Projectile;
                    part.RangeGolems = Math.Max(moveMaxRange, 40f) / PartData.MetresPerGolem;
                }
                weapon = new MechWeapon(part);
                bulletWeapons[attack] = weapon;
            }
            return weapon;
        }

        // The Cannon's committed impact point (see the top of this file): the ground straight below
        // the target's centre, moved toward the shooter just far enough that the shell meets the
        // ground before the target's capsule, then the ground again at that spot (a slope or step).
        // With no ground in probe range, or cover between the muzzle and the impact, use the
        // ordinary committed body shot. Only a measured surface gets a ground telegraph.
        bool TryGroundImpact(Entity victim, out Vector3 impact)
        {
            Vector3 centre = AimPoint(victim);
            Vector3 down = new Vector3(0f, -1f, 0f);
            float depth = Math.Max(0.5f, groundProbeDepth);
            float capsuleRadius = 0.5f;
            if (victim.HasComponent<CharacterController>())
            {
                capsuleRadius = victim.CharacterController.Radius;
            }
            float shell = equippedWeapon != null ? Math.Max(0f, equippedWeapon.ShotSize) : 0.3f;
            float offset = groundImpactOffset >= 0f ? groundImpactOffset : capsuleRadius + shell + 0.15f;

            Vector3 toShooter = Flat(Position - centre);
            float apart = toShooter.Length;
            toShooter = apart > 0.01f ? toShooter * (1f / apart) : Facing * -1f;
            Vector3 probe = centre + toShooter * Math.Min(offset, Math.Max(0f, apart - 0.5f));
            RaycastHit ground;
            if (Physics.Raycast(probe, down, out ground, depth, MovementQueryMask, victim))
                impact = ground.Point + Vector3.Up * 0.05f;
            else if (Physics.Raycast(centre, down, out ground, depth, MovementQueryMask, victim))
                impact = ground.Point + Vector3.Up * 0.05f;
            else { impact = centre; return false; }

            Vector3 muzzle = weaponMuzzle != null ? weaponMuzzle.Transform.WorldPosition
                : Position + Vector3.Up * 0.5f + Facing * 1.5f;
            Vector3 line = impact - muzzle;
            float length = line.Length;
            RaycastHit wall;
            if (length > .01f && Physics.Raycast(muzzle, line * (1f / length), out wall, length - .01f, MovementQueryMask, Entity))
                return false;
            return true;
        }

        // The aim point moved by a random amount inside a cone of aimSpreadDegrees.
        Vector3 Spread(Vector3 point)
        {
            Vector3 origin = Position + Vector3.Up * 0.5f;
            Vector3 ray = point - origin;
            Vector3 forward = ray.Normalized;
            Vector3 right = Vector3.Cross(Vector3.Up, forward).Normalized;
            if (right.Length < 0.1f) right = Vector3.Cross(Vector3.Up, Facing).Normalized;
            Vector3 up = Vector3.Cross(forward, right).Normalized;

            // A random point in the unit circle (Unity's insideUnitCircle).
            float x, y;
            do { x = (float)(random.NextDouble() * 2.0 - 1.0); y = (float)(random.NextDouble() * 2.0 - 1.0); } while (x * x + y * y > 1f);

            float scale = (float)Math.Tan(aimSpreadDegrees * Math.PI / 180.0) * ray.Length;
            return point + (right * x + up * y) * scale;
        }

        // Port of EnemyWeaponTelegraph + EnemyThreatMarker.Lane: during the wind-up, a lane
        // on the ground - 3 m by 2 m in front for melee, a thin line to the aim point for a
        // bolt, the committed lane for the Spinner. Unity drew its outline and faded it in;
        // here a flat box grows along the lane as the hit comes, which says the same thing
        // without transparency. A Cannon ground shot also shows its splash disc (the weapon's
        // splash radius) at the committed impact point. Each prefab's Telegraph uses one of the
        // team's existing glow materials so it reads in shade and sun alike: orange for melee
        // (Unity's warning colour), red for shots and splash, violet for the Spinner's charge.
        // Shown only while winding up; a completed, cancelled or dead attack hides it.
        void UpdateTelegraph()
        {
            if (telegraphEntity == null) return;
            if (shaped) { UpdateShapedTelegraph(); return; }
            bool windingUp = telegraph && attacking && !released && !IsDead;
            bool show = windingUp && warning == AttackWarning.Lane;   // a circle or no warning: no lane
            MeshRenderer renderer = telegraphEntity.MeshRenderer;
            bool solid = show && fillImage == null;   // the see-through fill replaces the box
            if (renderer.Visible != solid) renderer.Visible = solid;
            if (fillCanvas != null && fillCanvas.Enabled != show) fillCanvas.Enabled = show;
            ShowTelegraphEdges(show);
            UpdateSplashTelegraph(windingUp);
            if (!show) return;

            float groundY = GroundAtFeet() + .06f;
            Vector3 start = new Vector3(Position.X, groundY, Position.Z);
            // Melee: the real strike box (weaponReach deep, meleeWidth wide, from the golem out).
            Vector3 end = Charging ? start + chargeDirection * (chargeSpeed * chargeDuration)
                : melee ? start + strikeFacing * weaponReach : new Vector3(aim.X, groundY, aim.Z);

            Vector3 lane = end - start;
            float length = lane.Length;
            Vector3 direction = length > 0.01f ? lane * (1f / length) : strikeFacing;
            float progress = Math.Max(0.1f, Math.Min(1f, age / Math.Max(0.01f, ReleaseTime)));
            if (glowFill)
            {
                float ramp = Math.Max(0f, Math.Min(1f, (progress - 0.1f) / 0.9f));
                glowNow = telegraphGlowStart + (telegraphGlowEnd - telegraphGlowStart) * ramp * ramp;   // slow at first, a rush at the end
                telegraphEntity.MaterialParams.EmissiveScale = Math.Max(0f, Math.Min(1f, glowNow));
            }
            bool whole = Charging || (glowFill && !telegraphGlowGrows);
            float filled = Math.Max(0.01f, length * (whole ? 1f : progress));

            telegraphEntity.Transform.WorldPosition = start + direction * (filled * 0.5f);
            telegraphEntity.Transform.WorldRotation = Quaternion.LookRotation(direction);
            // Scale is local and most golem roots are half scale: express the warning in world metres.
            Vector3 scale = Transform.Scale;
            float width = Charging ? 2f * contactRadius : melee ? meleeWidth : 0.55f;
            telegraphEntity.Transform.Scale = new Vector3(width / Math.Max(.001f, Math.Abs(scale.X)),
                telegraphThickness, filled / Math.Max(.001f, Math.Abs(scale.Z)));
            PlaceTelegraphEdges(start, direction, length, width, scale);
            if (fillImage == null) return;

            // The canvas page is 1 x 1 m standing up (x across, y up): laid flat with y along the lane.
            float shown = telegraphFillGrows ? filled : Math.Max(0.01f, length);
            Transform page = fillCanvasEntity.Transform;
            page.WorldPosition = start + direction * (shown * 0.5f) + Vector3.Up * 0.015f;
            page.WorldRotation = Quaternion.LookRotation(direction) * Quaternion.Euler(-90f, 0f, 0f);
            page.Scale = new Vector3(width / Math.Max(.001f, Math.Abs(scale.X)), shown / Math.Max(.001f, Math.Abs(scale.Z)), 1f);
            float t = Math.Max(0f, Math.Min(1f, (progress - 0.1f) / 0.9f));
            float alpha = telegraphAlphaStart + (telegraphAlphaEnd - telegraphAlphaStart) * t;
            fillImage.Color = new Color(fillColour.R, fillColour.G, fillColour.B, Math.Max(0f, Math.Min(1f, alpha)));
        }

        // The warnings in the Telegraph graph's style (telegraphShaped). The lane is whole from the first
        // frame: the strike box for melee, a thin line to the aim point for a shot, the charge's path for
        // the Spinner. Its inner shape runs from the golem's end and reaches the far end as the hit lands
        // or the shot leaves. A Cannon's ground shot also has its splash circle (UpdateShapedSplash): the
        // lane then stops at the circle's rim, and goes when the shell leaves. The Telegraph box is laid
        // over the ground under the lane (LayLaneOverGround), where the projected material draws it.
        void UpdateShapedTelegraph()
        {
            bool windingUp = telegraph && attacking && !released && !IsDead;
            UpdateShapedSplash(windingUp);
            MeshRenderer renderer = telegraphEntity.MeshRenderer;
            if (!windingUp || warning != AttackWarning.Lane)   // a circle or no warning: no lane
            {
                if (renderer.Visible) renderer.Visible = false;
                return;
            }

            // The lane on the flat, as the hit is worked out: from the golem to the end of its reach.
            Vector3 start = Position;
            Vector3 end = Charging ? start + chargeDirection * (chargeSpeed * chargeDuration)
                : melee ? start + strikeFacing * weaponReach : aim;
            Vector3 lane = Flat(end - start);
            float whole = lane.Length;
            Vector3 direction = whole > 0.01f ? lane * (1f / whole) : strikeFacing;
            float length = whole;
            if (SplashAimed) length -= SplashShownRadius;   // up to the circle's rim
            float width = Charging ? 2f * contactRadius : melee ? meleeWidth : 0.55f;

            // The attack's own line over that lane, and how far above and below it ground is still
            // ground that someone standing on would be hit: that ground gets the warning.
            float lineFrom = GroundAtFeet(), lineTo = lineFrom, above, below;
            if (Charging) above = below = Math.Max(0.5f, telegraphHitHeight * 0.5f);   // it runs along whatever ground is there
            else if (melee) above = below = Math.Max(verticalReach, meleeHeight * 0.5f);            // the strike box's own height
            else
            {
                // A shot flies its line from the muzzle to the point it is committed to.
                lineFrom = weaponMuzzle != null ? weaponMuzzle.Transform.WorldPosition.Y : Position.Y + 0.5f;
                lineTo = lineFrom + (aim.Y - lineFrom) * (whole > 0.01f ? Math.Max(0f, length) / whole : 1f);
                above = ShotGroundAbove;
                below = Math.Max(0.5f, telegraphHitHeight);
            }

            // A target inside its own splash circle: the circle alone. No ground in the attack's reach
            // (a shot at something high in the air): nothing to draw a warning on.
            bool show = length > 0.05f && LayLaneOverGround(start, direction, length, width, lineFrom, lineTo, above, below);
            if (renderer.Visible != show) renderer.Visible = show;
            if (!show) return;

            // How far the wind-up has got: the inner shape's front is that share of the way along.
            float windup = ReleaseTime;
            MaterialParams look = telegraphEntity.MaterialParams;
            look.Custom = new Vector3(MechMath.Clamp01(age / Math.Max(0.01f, windup)), 0f, 0f);
            look.EmissiveScale = MechMath.Clamp01(age / TelegraphFadeIn);   // a Transparent material's opacity
        }

        // A ground shot with a splash is being wound up: its circle is shown.
        bool SplashAimed
        {
            get { return CircleWarned || (splashEntity != null && groundTargeted && equippedWeapon != null && equippedWeapon.SplashRadius > 0f); }
        }

        // A move warned with a circle (a slam, a leap's landing) is being wound up.
        bool CircleWarned { get { return splashEntity != null && attacking && warning == AttackWarning.Circle && circleRadius > 0f; } }
        Vector3 SplashShownCentre { get { return CircleWarned ? circleCentre : aim; } }
        float SplashShownRadius { get { return CircleWarned ? circleRadius : equippedWeapon != null ? equippedWeapon.SplashRadius : 0f; } }

        // The splash circle of a Cannon's ground shot, in the Telegraph graph's style: the whole circle
        // from the first frame, with an inner circle that grows from the middle and meets the rim as the
        // shell LANDS. That is the wind-up and then the shell's flight, so the circle stays while the
        // shell is in the air, after the lane has gone. An attack dropped before the shell leaves takes
        // the circle with it; so does the golem's death.
        void UpdateShapedSplash(bool windingUp)
        {
            if (splashEntity == null) return;
            bool aimed = windingUp && SplashAimed;
            float opacity = 1f;
            if (aimed)
            {
                // The share that has passed of the whole wait: the wind-up, then the flight.
                splashShellOut = false;
                splashCentre = SplashShownCentre;
                splashRadius = SplashShownRadius;
                splashProgress = age / Math.Max(0.01f, ReleaseTime + (CircleWarned ? 0f : ShellFlightSeconds()));
                opacity = MechMath.Clamp01(age / TelegraphFadeIn);
            }
            else if (splashShellOut)
            {
                // The shell is on its way: from where the circle had got to, to closed as it lands.
                float flown = (Time.ElapsedTime - splashLeftAt) / Math.Max(0.01f, splashFlight);
                if (flown >= 1f || IsDead) splashShellOut = false;
                else splashProgress = splashFrom + (1f - splashFrom) * flown;
            }

            bool show = aimed || splashShellOut;
            MeshRenderer renderer = splashEntity.MeshRenderer;
            if (renderer.Visible != show) renderer.Visible = show;
            if (!show) return;

            // The graph draws its circle a little inside its mesh, so the box is made that much larger
            // and the circle drawn is the splash radius exactly. The box lies along the ground there.
            LaySplashOverGround();
            Vector3 scale = Transform.Scale;
            float diameter = splashRadius * 2f / SplashDiscFit;
            splashEntity.Transform.WorldPosition = splashBoxCentre;
            splashEntity.Transform.WorldRotation = Quaternion.FromToRotation(Vector3.Up, splashBoxUp);
            splashEntity.Transform.Scale = new Vector3(diameter / Math.Max(.001f, Math.Abs(scale.X)),
                splashThickness / Math.Max(.001f, Math.Abs(scale.Y)), diameter / Math.Max(.001f, Math.Abs(scale.Z)));
            if (!splashEntity.HasComponent<MaterialParams>()) return;
            MaterialParams look = splashEntity.MaterialParams;
            look.Custom = new Vector3(MechMath.Clamp01(splashProgress), 1f, 0f);   // y = 1: a circle
            look.EmissiveScale = opacity;
        }

        // Lays the Telegraph box over the ground under a lane: `length` metres from `from` along
        // `direction` (on the flat), `width` wide. The attack's own line runs over it from the height
        // lineFrom to lineTo; ground counts where it is no more than `above` over that line and `below`
        // under it. The box is the flat sheet that fits that ground best, as thick as the ground
        // strays from it and telegraphGroundMargin more. False: no such ground (nothing is laid).
        bool LayLaneOverGround(Vector3 from, Vector3 direction, float length, float width, float lineFrom, float lineTo, float above, float below)
        {
            Vector3 to = from + direction * length;
            bool moved = !laneProbed || (from - laneProbedFrom).Length > GroundStill || (to - laneProbedTo).Length > GroundStill
                || Math.Abs(width - laneProbedWidth) > GroundStill
                || Math.Abs(lineFrom - laneProbedLineFrom) > GroundStill || Math.Abs(lineTo - laneProbedLineTo) > GroundStill;
            if (moved)
            {
                laneProbed = true;
                laneProbedFrom = from; laneProbedTo = to; laneProbedWidth = width;
                laneProbedLineFrom = lineFrom; laneProbedLineTo = lineTo;
                laneFound = ProbeLane(from, direction, length, width, lineFrom, lineTo, above, below);
            }
            if (!laneFound) return false;

            // Scale is local and most golem roots are half scale: express the warning in world metres.
            // The attacker's end is the box's own +Z, as the graph's inner shape expects.
            Vector3 scale = Transform.Scale;
            Transform box = telegraphEntity.Transform;
            box.WorldPosition = laneCentre;
            box.WorldRotation = Quaternion.LookRotation(laneAlong, laneUp);
            box.Scale = new Vector3(width * laneWiden / Math.Max(.001f, Math.Abs(scale.X)), laneThickness / Math.Max(.001f, Math.Abs(scale.Y)),
                                    laneRun / Math.Max(.001f, Math.Abs(scale.Z)));
            return true;
        }

        // Looks straight down for the ground at places along the lane (three abreast on a wide one) and
        // works out the box that takes it in: laneCentre, laneAlong, laneUp, laneRun, laneThickness, laneWiden.
        bool ProbeLane(Vector3 from, Vector3 direction, float length, float width, float lineFrom, float lineTo, float above, float below)
        {
            WarningGround.LaneBox box;
            if (!WarningGround.LayLane(from, direction, length, width, lineFrom, lineTo, above, below,
                    telegraphProbeSpacing, telegraphGroundMargin, MovementQueryMask, Entity, out box)) return false;
            laneCentre = box.Centre; laneAlong = box.Along; laneUp = box.Up;
            laneRun = box.Run; laneThickness = box.Thickness; laneWiden = box.Widen;
            return true;
        }

        // The splash circle's box (splashBoxCentre, splashBoxUp, splashThickness): over the ground round
        // the committed impact point (splashCentre, which is on the ground), tilted to the slope there
        // and as thick as the ground strays from that slope, and no thicker than the blast is high.
        void LaySplashOverGround()
        {
            if (splashProbed && (splashCentre - splashProbedAt).Length <= GroundStill && Math.Abs(splashRadius - splashProbedRadius) <= GroundStill) return;
            splashProbed = true;
            splashProbedAt = splashCentre; splashProbedRadius = splashRadius;

            WarningGround.SplashBox box = WarningGround.LaySplash(splashCentre, splashRadius, telegraphGroundMargin, MovementQueryMask, Entity);
            splashBoxCentre = box.Centre; splashBoxUp = box.Up; splashThickness = box.Thickness;
        }

        // How the current move's shot flies: its own Bullet, else the weapon's, else the plain default.
        BulletSpec ShotSpec()
        {
            Bullet bullet = moveBullet ?? (equippedWeapon != null ? equippedWeapon.Bullet : null);
            return bullet != null && bullet.Main != null ? bullet.Main : Bullet.Default.Main;
        }

        // Seconds the shell of the shot being wound up will fly, from the muzzle to its committed point.
        float ShellFlightSeconds()
        {
            if (equippedWeapon == null) return 0f;
            Vector3 from = weaponMuzzle != null ? weaponMuzzle.Transform.WorldPosition
                : Position + Vector3.Up * 0.5f + strikeFacing * 1.5f;
            Vector3 to = aim + Vector3.Up * Math.Max(0f, ShotSpec().Size);
            return (to - from).Length / Math.Max(0.01f, ShotSpec().Speed * moveSpeedScale);
        }

        // FireWeapon: a ground shot's shell has just left, with this far to fly. Its circle goes on from
        // where it had got to and closes as the shell lands.
        void ShellLeft(float metres)
        {
            if (!SplashAimed) return;
            splashShellOut = true;
            splashFrom = MechMath.Clamp01(splashProgress);
            splashLeftAt = Time.ElapsedTime;
            splashFlight = metres / Math.Max(0.01f, ShotSpec().Speed * moveSpeedScale);
        }

        // The outline: four thin bars round the WHOLE lane (near, far, left, right), there from the first
        // frame of the wind-up, so the area is readable at once; the box above fills it as the hit comes
        // and the hit lands as it reaches the far bar.
        void PlaceTelegraphEdges(Vector3 start, Vector3 direction, float length, float width, Vector3 rootScale)
        {
            if (telegraphEdges[0] == null && telegraphEdges[1] == null && telegraphEdges[2] == null && telegraphEdges[3] == null) return;
            float line = Math.Max(0.02f, telegraphOutlineWidth);
            float sx = Math.Max(.001f, Math.Abs(rootScale.X)), sz = Math.Max(.001f, Math.Abs(rootScale.Z));
            Vector3 side = Vector3.Cross(direction, Vector3.Up).Normalized;
            Quaternion facing = Quaternion.LookRotation(direction);
            Vector3 lift = Vector3.Up * 0.01f;   // just above the fill, so the two never flicker
            Vector3 middle = start + direction * (length * 0.5f) + lift;
            PlaceTelegraphEdge(telegraphEdges[0], start + lift, facing, width + line, line, sx, sz);
            PlaceTelegraphEdge(telegraphEdges[1], start + direction * length + lift, facing, width + line, line, sx, sz);
            PlaceTelegraphEdge(telegraphEdges[2], middle - side * (width * 0.5f), facing, line, length, sx, sz);
            PlaceTelegraphEdge(telegraphEdges[3], middle + side * (width * 0.5f), facing, line, length, sx, sz);
        }

        void PlaceTelegraphEdge(Entity edge, Vector3 position, Quaternion rotation, float width, float depth, float sx, float sz)
        {
            if (edge == null) return;
            edge.Transform.WorldPosition = position;
            edge.Transform.WorldRotation = rotation;
            edge.Transform.Scale = new Vector3(width / sx, telegraphThickness, depth / sz);
        }

        void ShowTelegraphEdges(bool show)
        {
            foreach (Entity edge in telegraphEdges)
                if (edge != null && edge.MeshRenderer.Visible != show) edge.MeshRenderer.Visible = show;
        }

        // A shot leaves: the muzzle flash, where the weapon's muzzle is.
        void SpawnFireVfx()
        {
            if (fireVfx == null) return;
            Entity at = eliteMuzzle ?? Entity.FindChild("Weapon Muzzle") ?? eliteWeapon ?? Entity.FindChild("Weapon Model") ?? Entity;
            Entity flash = fireVfx.Instantiate(at.Transform.WorldPosition, at.Transform.WorldRotation);
            MechVfx.Play(flash);   // saved stopped (MechAbilityVfx.cs)
            if (flash != null) Entity.Destroy(flash, 3f);
        }

        void HideTelegraph()
        {
            if (telegraphEntity != null && telegraphEntity.MeshRenderer.Visible) telegraphEntity.MeshRenderer.Visible = false;
            if (fillCanvas != null && fillCanvas.Enabled) fillCanvas.Enabled = false;
            ShowTelegraphEdges(false);
            // The circle of a shell already in the air stays until the shell lands (UpdateShapedSplash),
            // though the attack that fired it is over. Not past the golem's death.
            laneProbed = false;   // the next warning looks for its ground afresh
            if (IsDead) splashShellOut = false;
            if (splashShellOut) return;
            if (splashEntity != null && splashEntity.MeshRenderer.Visible) splashEntity.MeshRenderer.Visible = false;
            splashProbed = false;
        }

        // The splash disc (built-in Disc, radius 0.5, facing up) at the committed ground impact,
        // the weapon's splash radius in world metres.
        void UpdateSplashTelegraph(bool laneShown)
        {
            if (splashEntity == null) return;
            bool show = laneShown && SplashAimed;
            if (splashEntity.MeshRenderer.Visible != show) splashEntity.MeshRenderer.Visible = show;
            if (!show) return;
            Vector3 scale = Transform.Scale;
            float diameter = SplashShownRadius * 2f;
            splashEntity.Transform.WorldPosition = SplashShownCentre + Vector3.Up * 0.04f;
            splashEntity.Transform.WorldRotation = Quaternion.Identity;
            splashEntity.Transform.Scale = new Vector3(diameter / Math.Max(.001f, Math.Abs(scale.X)), 1f,
                                                       diameter / Math.Max(.001f, Math.Abs(scale.Z)));
            if (glowFill && splashEntity.HasComponent<MaterialParams>()) splashEntity.MaterialParams.EmissiveScale = Math.Max(0f, glowNow);
        }
    }
}
