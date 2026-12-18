using System;
using Crucible;

namespace Crucible.Scripts
{
    // Enemy, part 3: the attack. Port of Gam3333's EnemyAttack (with the graph asking for
    // attacks: "externalRequests") and EnemyWeaponTelegraph.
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
    // = clip frame 15 of Fodder_MeleeSlash at speed 1.19). The equipped weapon has its own
    // short Fire clip (MaceArm_Fire / SwordArm_Fire, 0.375 s); weaponContactSeconds says how
    // far into that clip it connects, and the swing is started that long before the release,
    // so the weapon, the body and the damage meet on the same frame. 0 keeps the old
    // behaviour (the weapon swings as the attack starts).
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
        const float GroundSteepest = 1.5f;           // the steepest a box is tilted: metres up for a metre along
        const float GroundStill = 0.05f;             // metres a warning may move before the ground is looked for again
        const int LaneStationsMost = 13;             // places along a lane; a wide lane is looked at three abreast
        const int GroundProbesMost = LaneStationsMost * 3;
        readonly float[] probeAlong = new float[GroundProbesMost];    // what the looks down found: where (metres along,
        readonly float[] probeAcross = new float[GroundProbesMost];   // metres across) and
        readonly float[] probeHeight = new float[GroundProbesMost];   // how high the ground is there
        // The lane as it was last laid: the ground is looked for again only when the lane has moved.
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
        [NonSerialized] public Prefab boltPrefab;                 // shared MechProjectile or a legacy Bolt
        public bool telegraph = true;             // the orange warning lane during the wind-up
        [NonSerialized] public string equippedWeaponId = "";
        [NonSerialized] public float weaponDamageMultiplier = 1f;
        [NonSerialized] public float projectileSpeedMultiplier = 1f;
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
        float telegraphThickness = 0.02f;

        public bool AttackInProgress { get { return attacking; } }
        public float CooldownRemaining { get { return cooldownLeft; } }
        /// <summary>Seconds from the start of an attack to its hit / shot.</summary>
        public float ReleaseTime { get { return fireDuration * releaseFrame; } }
        /// <summary>Seconds from the start of an attack to the weapon's own swing animation.</summary>
        public float WeaponSwingTime { get { return melee && weaponContactSeconds > 0f ? Math.Max(0f, ReleaseTime - weaponContactSeconds) : 0f; } }
        /// <summary>Where the current ranged attack is committed to (valid while AttackInProgress).</summary>
        public Vector3 CommittedAim { get { return aim; } }
        /// <summary>The current shot is a Cannon ground shot (aim is on the ground at the target's feet).</summary>
        public bool CommittedToGround { get { return attacking && groundTargeted; } }
        /// <summary>Hits and shots released so far (QA).</summary>
        public int Releases { get; private set; }
        public float AttackAge { get { return attacking ? age : 0f; } }
        public bool WeaponSwingStarted { get { return attacking && weaponSwung; } }

        void CreateWeapon()
        {
            if (!string.IsNullOrEmpty(equippedWeaponId))
            {
                equippedWeapon = PartData.Find(equippedWeaponId);
                // A special weapon (shield, tentacles...) or a mechanic needing a mech body (hook) can't be used.
                invalidWeapon = equippedWeapon == null || !equippedWeapon.IsWeapon || equippedWeapon.Attack == MechAttackType.Special
                    || !WeaponMechanic.Usable(equippedWeapon, this);
                if (invalidWeapon) Log.Warning("[Enemy] " + Entity.Name + ": invalid equipped weapon " + equippedWeaponId);
                else
                {
                    melee = equippedWeapon.Attack == MechAttackType.Melee;
                    weaponState = new MechWeapon(equippedWeapon);
                    // A shot reaches as far as the weapon's range; a melee box is the enemy's own.
                    if (!melee && equippedWeapon.Range > 0f) weaponReach = equippedWeapon.Range;
                }
            }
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
        }

        // Every frame (Unity's EnemyAttack.Tick in LateUpdate).
        void UpdateWeapon(float deltaTime)
        {
            cooldownLeft = Math.Max(0f, cooldownLeft - deltaTime);

            if (attacking && previewSpinnerWindup)
                TickSpinner(deltaTime);
            else if (attacking)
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
                    if (melee && !weaponSwung && age >= weaponSwingAt) SwingWeapon();
                    bool releasing = !released && age >= fireDuration * releaseFrame;
                    UpdateAttackSound(age, releasing);       // EnemyAudio.cs: starts early enough to peak on the hit
                    if (releasing)
                    {
                        released = true;
                        Releases++;
                        if (melee) StrikeMelee();
                        else FireBolt();
                        AnimateAttackRelease();
                    }
                    if (age >= fireDuration) CancelAttack();
                }
            }

            UpdateTelegraph();
        }

        // Can it attack the target from where it stands, facing the way it faces?
        public bool TargetInReach()
        {
            if (!IsReady || targetHealth == null || targetHealth.IsDead || !targetHealth.Entity.IsActive) return false;
            Entity victim = targetHealth.Entity;
            return CanReach(victim) && ClearPathFrom(Position, victim, melee);
        }

        // Starts an attack if it is off cooldown and can reach. Returns whether it started.
        public bool TryAttack()
        {
            if (!IsReady || asleep || invalidWeapon || attacking || cooldownLeft > 0f) return false;
            if (MechHitStop.BlocksNewActions(Entity)) return false;   // Unity's EnemyAttack: none during a hit stop
            if (targetHealth == null || targetHealth == this || targetHealth.IsDead || !targetHealth.Entity.IsActive) return false;

            Entity victim = targetHealth.Entity;
            if (!CanReach(victim) || !ClearPathFrom(Position, victim, melee)) return false;
            if (previewSpinnerWindup && !PrepareSpinner(victim)) return false;
            if (!previewSpinnerWindup && !AdmitMeleeAttack()) return false;

            attackTarget = targetHealth;
            aim = AimPoint(victim);                  // ranged shots aim once; bolts never home
            groundTargeted = false;
            Vector3 impact;
            if (!melee && groundTargetSplash && TryGroundImpact(victim, out impact)) { aim = impact; groundTargeted = true; }
            if (!melee && aimSpreadDegrees > 0f) aim = Spread(aim);
            strikeFacing = Facing;                   // melee strikes where the swing began
            age = 0f;
            cooldownLeft = previewSpinnerWindup ? spinnerCooldown : cooldown;
            attacking = true;
            released = false;
            weaponSwung = false;
            weaponSwingAt = WeaponSwingTime;
            AnimateAttackStart();                    // EnemyAnimation.cs: the slash, or the cannon's charge
            ScheduleAttackSound(previewSpinnerWindup ? spinnerWindup : ReleaseTime);
            return true;
        }

        // Drops a hit that hasn't landed; the cooldown keeps running (Unity's CancelPendingAttack).
        public void CancelAttack()
        {
            if (attacking && !released) AnimateAttackCancel();
            if (SpinnerStage != SpinnerPhase.Idle) EndSpinner();
            ReleaseMeleeAttack();
            attacking = false;
            released = false;
            groundTargeted = false;
            attackTarget = null;
            HideTelegraph();
            StopAttackSound();                       // EnemyAudio.cs: a wind-up or charge sound still pending
        }

        // Melee: within reach on the flat and no more than verticalReach above or below.
        // Ranged: within weaponReach in a straight line, at any height. Both: no further than
        // attackRange (+0.5) on the flat, and facing the target.
        bool CanReach(Entity victim)
        {
            Vector3 offset = victim.Transform.WorldPosition - Position;
            if (melee && Math.Abs(offset.Y) > verticalReach) return false;

            Vector3 flat = Flat(offset);
            float flatDistance = flat.Length;
            float distance = melee ? flatDistance : offset.Length;
            if (distance > weaponReach + 0.5f || flatDistance > attackRange + 0.5f) return false;
            if (flatDistance < 0.03f) return true;   // on top of it: any facing will do

            float cosine = Vector3.Dot(Facing, flat * (1f / flatDistance));
            return Math.Acos(Math.Max(-1f, Math.Min(1f, cosine))) * 180.0 / Math.PI <= facingAngle;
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

            RaycastHit hit;
            int mask = wallsOnly ? MovementQueryMask : LayerMask.All;
            if (!Physics.Raycast(origin, offset * (1f / distance), out hit, distance, mask, Entity)) return true;
            return !wallsOnly && IsPartOf(hit.Entity, victim);
        }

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
        void StrikeMelee()
        {
            Entity victim = attackTarget.Entity;
            if (respectAttackRangeAtRelease && !CanReach(victim)) return;
            if (!ClearPathFrom(Position, victim, true)) return;

            Vector3 offset = victim.Transform.WorldPosition - Position;
            Vector3 side = Vector3.Cross(Vector3.Up, strikeFacing);
            float ahead = Vector3.Dot(offset, strikeFacing);
            float across = Vector3.Dot(offset, side);
            if (ahead < 0f || ahead > weaponReach) return;
            if (Math.Abs(across) > meleeWidth * 0.5f || Math.Abs(offset.Y) > meleeHeight * 0.5f) return;

            float amount = equippedWeapon != null ? equippedWeapon.Damage * weaponDamageMultiplier : damage;
            float before = attackTarget.CurrentHealth;
            if (!attackTarget.ApplyDamage(amount)) return;
            if (weaponState != null)   // a lifesteal weapon heals the enemy too
                foreach (WeaponMechanic mechanic in WeaponMechanic.Of(equippedWeapon))
                    mechanic.OnDamageDealt(this, weaponState, Math.Max(0f, before - Math.Max(0f, attackTarget.CurrentHealth)));
            // Unity's CombatFeedback: a melee hit that lands on the mech stops the golem that landed
            // it as well (bolts don't). The mech decides, since its hit stop settings are its own.
            IHurtFeedback hurt = attackTarget as IHurtFeedback;   // the mech (CombatContracts.cs)
            if (hurt != null) hurt.ConfirmHurtBy(Entity);
        }

        void FireBolt()
        {
            if (boltPrefab == null)
            {
                if (!warnedNoBolt) Log.Warning("[Enemy] " + Entity.Name + ": a ranged enemy needs a Bolt Prefab");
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
                WeaponShots.Fire(this, weaponState, boltPrefab, start, direction, shotTarget, WeaponMechanic.ShotsFor(weaponState),
                    weaponDamageMultiplier, random, speedMultiplier: projectileSpeedMultiplier, enemyTarget: attackTarget,
                    groundTarget: groundTargeted ? shotTarget : (Vector3?)null);
            }
            else
            {
                // Unarmed with a bolt: a legacy Bolt prefab carries its own damage.
                boltPrefab.Instantiate(start, Quaternion.LookRotation(direction));
            }
            if (shaped && groundTargeted) ShellLeft((shotTarget - start).Length);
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
            bool show = telegraph && attacking && !released && !IsDead;
            MeshRenderer renderer = telegraphEntity.MeshRenderer;
            bool solid = show && fillImage == null;   // the see-through fill replaces the box
            if (renderer.Visible != solid) renderer.Visible = solid;
            if (fillCanvas != null && fillCanvas.Enabled != show) fillCanvas.Enabled = show;
            ShowTelegraphEdges(show);
            UpdateSplashTelegraph(show);
            if (!show) return;

            float groundY = GroundAtFeet() + .06f;
            Vector3 start = new Vector3(Position.X, groundY, Position.Z);
            // Melee: the real strike box (weaponReach deep, meleeWidth wide, from the golem out).
            Vector3 end = previewSpinnerWindup ? start + chargeDirection * (chargeSpeed * chargeDuration)
                : melee ? start + strikeFacing * weaponReach : new Vector3(aim.X, groundY, aim.Z);

            Vector3 lane = end - start;
            float length = lane.Length;
            Vector3 direction = length > 0.01f ? lane * (1f / length) : strikeFacing;
            float progress = Math.Max(0.1f, Math.Min(1f, age / Math.Max(0.01f, fireDuration * releaseFrame)));
            if (glowFill)
            {
                float ramp = Math.Max(0f, Math.Min(1f, (progress - 0.1f) / 0.9f));
                glowNow = telegraphGlowStart + (telegraphGlowEnd - telegraphGlowStart) * ramp * ramp;   // slow at first, a rush at the end
                telegraphEntity.MaterialParams.EmissiveScale = Math.Max(0f, Math.Min(1f, glowNow));
            }
            bool whole = previewSpinnerWindup || (glowFill && !telegraphGlowGrows);
            float filled = Math.Max(0.01f, length * (whole ? 1f : progress));

            telegraphEntity.Transform.WorldPosition = start + direction * (filled * 0.5f);
            telegraphEntity.Transform.WorldRotation = Quaternion.LookRotation(direction);
            // Scale is local and most golem roots are half scale: express the warning in world metres.
            Vector3 scale = Transform.Scale;
            float width = previewSpinnerWindup ? 2f * contactRadius : melee ? meleeWidth : 0.55f;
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
            if (!windingUp)
            {
                if (renderer.Visible) renderer.Visible = false;
                return;
            }

            // The lane on the flat, as the hit is worked out: from the golem to the end of its reach.
            Vector3 start = Position;
            Vector3 end = previewSpinnerWindup ? start + chargeDirection * (chargeSpeed * chargeDuration)
                : melee ? start + strikeFacing * weaponReach : aim;
            Vector3 lane = Flat(end - start);
            float whole = lane.Length;
            Vector3 direction = whole > 0.01f ? lane * (1f / whole) : strikeFacing;
            float length = whole;
            if (SplashAimed) length -= equippedWeapon.SplashRadius;   // up to the circle's rim
            float width = previewSpinnerWindup ? 2f * contactRadius : melee ? meleeWidth : 0.55f;

            // The attack's own line over that lane, and how far above and below it ground is still
            // ground that someone standing on would be hit: that ground gets the warning.
            float lineFrom = GroundAtFeet(), lineTo = lineFrom, above, below;
            if (previewSpinnerWindup) above = below = Math.Max(0.5f, telegraphHitHeight * 0.5f);   // it runs along whatever ground is there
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
            float windup = previewSpinnerWindup ? spinnerWindup : ReleaseTime;
            MaterialParams look = telegraphEntity.MaterialParams;
            look.Custom = new Vector3(MechMath.Clamp01(age / Math.Max(0.01f, windup)), 0f, 0f);
            look.EmissiveScale = MechMath.Clamp01(age / TelegraphFadeIn);   // a Transparent material's opacity
        }

        // A ground shot with a splash is being wound up: its circle is shown.
        bool SplashAimed
        {
            get { return splashEntity != null && groundTargeted && equippedWeapon != null && equippedWeapon.SplashRadius > 0f; }
        }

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
                splashCentre = aim;
                splashRadius = equippedWeapon.SplashRadius;
                splashProgress = age / Math.Max(0.01f, ReleaseTime + ShellFlightSeconds());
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
            Vector3 side = Vector3.Cross(Vector3.Up, direction);
            Vector3 down = new Vector3(0f, -1f, 0f);
            int stations = Math.Max(2, Math.Min(LaneStationsMost, (int)Math.Ceiling(length / Math.Max(0.5f, telegraphProbeSpacing)) + 1));
            int abreast = width > 1.5f ? 3 : 1;
            float step = length / (stations - 1);
            int found = 0;
            float nearest = float.MaxValue, farthest = float.MinValue;
            for (int i = 0; i < stations; i++)
            {
                float along = step * i;
                float line = lineFrom + (lineTo - lineFrom) * (i / (float)(stations - 1));
                for (int k = 0; k < abreast; k++)
                {
                    float across = (k == 0 ? 0f : k == 1 ? -0.45f : 0.45f) * width;
                    Vector3 origin = new Vector3(from.X, line + above, from.Z) + direction * along + side * across;
                    RaycastHit ground;
                    if (!Physics.Raycast(origin, down, out ground, above + below, MovementQueryMask, Entity)) continue;
                    probeAlong[found] = along; probeAcross[found] = across; probeHeight[found] = ground.Point.Y;
                    found++;
                    nearest = Math.Min(nearest, along); farthest = Math.Max(farthest, along);
                }
            }
            if (found == 0) return false;

            // The flat sheet that fits the heights best (least squares): how much it rises for a metre
            // along the lane, and - a wide lane, looked at three abreast - for a metre across it.
            float meanAlong = 0f, meanAcross = 0f, meanHeight = 0f;
            for (int i = 0; i < found; i++) { meanAlong += probeAlong[i]; meanAcross += probeAcross[i]; meanHeight += probeHeight[i]; }
            meanAlong /= found; meanAcross /= found; meanHeight /= found;
            float aa = 0f, cc = 0f, ac = 0f, ah = 0f, ch = 0f;
            for (int i = 0; i < found; i++)
            {
                float a = probeAlong[i] - meanAlong, c = probeAcross[i] - meanAcross, h = probeHeight[i] - meanHeight;
                aa += a * a; cc += c * c; ac += a * c; ah += a * h; ch += c * h;
            }
            float rise = 0f, roll = 0f;
            float fit = aa * cc - ac * ac;
            if (fit > 0.01f) { rise = (ah * cc - ch * ac) / fit; roll = (ch * aa - ah * ac) / fit; }
            else if (aa >= cc && aa > 0.01f) rise = ah / aa;
            else if (cc > 0.01f) roll = ch / cc;
            float steep = (float)Math.Sqrt(rise * rise + roll * roll);
            if (steep > GroundSteepest) { rise *= GroundSteepest / steep; roll *= GroundSteepest / steep; }

            // How far the ground strays above and below that sheet.
            float top = float.MinValue, bottom = float.MaxValue;
            for (int i = 0; i < found; i++)
            {
                float off = probeHeight[i] - (meanHeight + rise * (probeAlong[i] - meanAlong) + roll * (probeAcross[i] - meanAcross));
                top = Math.Max(top, off); bottom = Math.Min(bottom, off);
            }
            float margin = Math.Max(0.05f, telegraphGroundMargin);
            top += margin; bottom -= margin;

            // The stretch with ground under it: to the lane's own ends where they have it, else half a
            // step past the last place that had.
            float begin = nearest <= 0.001f ? 0f : Math.Max(0f, nearest - step * 0.5f);
            float finish = farthest >= length - 0.001f ? length : Math.Min(length, farthest + step * 0.5f);
            float middle = (begin + finish) * 0.5f;
            float slope = (float)Math.Sqrt(1f + rise * rise);   // metres along the sheet for a metre on the flat
            float height = meanHeight + rise * (middle - meanAlong) - roll * meanAcross;   // the sheet under the lane's middle
            laneCentre = new Vector3(from.X, height + (top + bottom) * 0.5f, from.Z) + direction * middle;
            laneAlong = (direction + Vector3.Up * rise) * (1f / slope);
            laneUp = (Vector3.Up - direction * rise - side * roll).Normalized;
            laneRun = Math.Max(0.05f, (finish - begin) * slope);
            laneThickness = (top - bottom) * laneUp.Y;   // measured across the box, not straight up
            // On a side slope the box is wider along the ground, so that from above it is the lane's width.
            Vector3 acrossAxis = Vector3.Cross(laneUp, laneAlong * -1f).Normalized;
            laneWiden = Math.Max(1f, Math.Abs(Vector3.Dot(side + Vector3.Up * roll, acrossAxis)));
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

            // The impact point itself, and twelve looks down round it: eight near the rim, four half way in.
            Vector3 down = new Vector3(0f, -1f, 0f);
            int found = 0;
            probeAlong[found] = 0f; probeAcross[found] = 0f; probeHeight[found] = splashCentre.Y; found++;
            for (int i = 0; i < 12; i++)
            {
                double turn = i < 8 ? i * Math.PI / 4.0 : (i - 8) * Math.PI / 2.0 + Math.PI / 8.0;
                float ring = splashRadius * (i < 8 ? 0.85f : 0.45f);
                float x = (float)Math.Cos(turn) * ring, z = (float)Math.Sin(turn) * ring;
                RaycastHit ground;
                if (!Physics.Raycast(splashCentre + new Vector3(x, splashRadius, z), down, out ground, splashRadius * 2f, MovementQueryMask, Entity)) continue;
                probeAlong[found] = x; probeAcross[found] = z; probeHeight[found] = ground.Point.Y;
                found++;
            }

            // The plane that fits them best (least squares): its rise for a metre east and for a metre north.
            float meanX = 0f, meanZ = 0f, meanHeight = 0f;
            for (int i = 0; i < found; i++) { meanX += probeAlong[i]; meanZ += probeAcross[i]; meanHeight += probeHeight[i]; }
            meanX /= found; meanZ /= found; meanHeight /= found;
            float xx = 0f, zz = 0f, xz = 0f, xh = 0f, zh = 0f;
            for (int i = 0; i < found; i++)
            {
                float x = probeAlong[i] - meanX, z = probeAcross[i] - meanZ, h = probeHeight[i] - meanHeight;
                xx += x * x; zz += z * z; xz += x * z; xh += x * h; zh += z * h;
            }
            float riseX = 0f, riseZ = 0f;
            float fit = xx * zz - xz * xz;
            if (found >= 3 && fit > 0.01f) { riseX = (xh * zz - zh * xz) / fit; riseZ = (zh * xx - xh * xz) / fit; }
            float steep = (float)Math.Sqrt(riseX * riseX + riseZ * riseZ);
            if (steep > GroundSteepest) { riseX *= GroundSteepest / steep; riseZ *= GroundSteepest / steep; }
            float middle = meanHeight - riseX * meanX - riseZ * meanZ;   // the plane's height at the impact point

            float stray = 0f;
            for (int i = 0; i < found; i++)
                stray = Math.Max(stray, Math.Abs(probeHeight[i] - (middle + riseX * probeAlong[i] + riseZ * probeAcross[i])));
            float half = Math.Min(stray + Math.Max(0.05f, telegraphGroundMargin), Math.Max(0.5f, splashRadius));

            splashBoxUp = new Vector3(-riseX, 1f, -riseZ).Normalized;
            splashBoxCentre = new Vector3(splashCentre.X, middle, splashCentre.Z);
            splashThickness = 2f * half * splashBoxUp.Y;   // measured across the box, not straight up
        }

        // How the weapon's shot flies: its Bullet's main bullet (or the plain default).
        BulletSpec ShotSpec()
        {
            Bullet bullet = equippedWeapon != null ? equippedWeapon.Bullet : null;
            return bullet != null && bullet.Main != null ? bullet.Main : Bullet.Default.Main;
        }

        // Seconds the shell of the shot being wound up will fly, from the muzzle to its committed point.
        float ShellFlightSeconds()
        {
            if (equippedWeapon == null) return 0f;
            Vector3 from = weaponMuzzle != null ? weaponMuzzle.Transform.WorldPosition
                : Position + Vector3.Up * 0.5f + strikeFacing * 1.5f;
            Vector3 to = aim + Vector3.Up * Math.Max(0f, ShotSpec().Size);
            return (to - from).Length / Math.Max(0.01f, ShotSpec().Speed * projectileSpeedMultiplier);
        }

        // FireBolt: a ground shot's shell has just left, with this far to fly. Its circle goes on from
        // where it had got to and closes as the shell lands.
        void ShellLeft(float metres)
        {
            if (!SplashAimed) return;
            splashShellOut = true;
            splashFrom = MechMath.Clamp01(splashProgress);
            splashLeftAt = Time.ElapsedTime;
            splashFlight = metres / Math.Max(0.01f, ShotSpec().Speed * projectileSpeedMultiplier);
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
            bool show = laneShown && groundTargeted && equippedWeapon != null && equippedWeapon.SplashRadius > 0f;
            if (splashEntity.MeshRenderer.Visible != show) splashEntity.MeshRenderer.Visible = show;
            if (!show) return;
            Vector3 scale = Transform.Scale;
            float diameter = equippedWeapon.SplashRadius * 2f;
            splashEntity.Transform.WorldPosition = aim + Vector3.Up * 0.04f;
            splashEntity.Transform.WorldRotation = Quaternion.Identity;
            splashEntity.Transform.Scale = new Vector3(diameter / Math.Max(.001f, Math.Abs(scale.X)), 1f,
                                                       diameter / Math.Max(.001f, Math.Abs(scale.Z)));
            if (glowFill && splashEntity.HasComponent<MaterialParams>()) splashEntity.MaterialParams.EmissiveScale = Math.Max(0f, glowNow);
        }
    }
}
