/*************************************************************************
* \file:         MechPlayer.cs
* \author:       Tok Duan Jie Nelson
* \par:          Email: t.duanjienelson@digipen.edu
* \author:       Hugo Low Ren Hao (M3: sync with Unity main)
* \par:          Email: low.h@digipen.edu
* \date          8 November 2026
* \version       1.4 (Hugo: keys read through Input Actions, MechPlayerInput.cs)
* \brief         The player mech. Port of the Unity player behaviour:
*                MechPlayerInput (devices -> actions), MechMovementController
*                (camera-relative walking, automatic running, Quick Boost
*                dash, jump, facing), CombatHealth, MechStats, EquipManager /
*                PickupDetector (equip and swap parts) and MechCombat hits.
*
* \details
*    Entity setup (Assets/Scenes/Game/TestFolder/*.scene):
*
*        Player              CharacterController, Script: MechPlayer
*        |- Camera Pivot     CameraOrbit (the mouse turns it - engine side)
*        |  '- Camera        Camera
*        '- Mech Visual      (optional) the model; any depth below the player:
*           '- Legs          MeshRenderer + AnimatedModel (controller with the
*              |             bools Moving / Running / Dashing / Airborne)
*              '- Torso ...  sockets; "Mount ShoulderL|ShoulderR|ArmL|ArmR|Head"
*                            entities hold the equipped MechPart entities
*
*    This script is the controller. A PlayerController component is optional
*    and only marks the entity as the player for enemies and checkpoints
*    (it is switched off at start). The
*    engine still turns the CameraOrbit pivot with the mouse and cancels the
*    mech's own rotation, so the camera orbits freely while this script
*    turns the body (Unity's faceCameraDirection).
*
*    Starting parts: a MechPart under a mount starts there; any other socket
*    takes its start* field (Unity's specialist by default: Golem Torso, Golem
*    Head, Fast Legs, Sword in the left arm; shoulders and right arm empty).
*
*    Controls (Unity's Combat/ControlScheme.md). These are the default keys:
*    the mech reads Input Actions (MechPlayerInput.cs), so the real keys are
*    whatever Assets/Config/Game.inputactions and the player's rebinds say.
*        WASD / left stick   camera-relative move
*        Shift               Quick Boost dodge (cooldown, no energy)
*        Space               legs ability (Fast Legs: jump; other legs: nothing)
*        LMB / RMB (hold)    left arm / right arm attack
*        Q / E               left / right shoulder weapon
*        R                   reload partly empty magazines
*        Tab / Ctrl          head ability (Heal) / torso ability (Damage Amp)
*        V                   cycle the highlighted nearby part
*        1, 2                swap it into the left (or only) / right socket
*        F / right stick     aim mode: Free Aim -> Soft Lock -> Hard Lock (Unity's
*                            lock button; MechAimModes.cs). Not while standing
*                            on a Zoo pad, which uses F itself.
*    Showcase-only debug keys: K take 25 damage, H full heal / revive.
*    Zoo only: a destroyed mech respawns (Zoo/ZooPlayerRespawn.cs, MechRespawn.cs).
*
*    Hits: ranged weapons hit what is under the screen centre (Unity's free
*    aim ray), at full damage up to their Range, where the shot ends, with splash;
*    melee hits targets in a 100 degree arc in front within reach. Targets
*    are scripts registered in MechCombatTargets. There are no projectile
*    visuals yet, and no lock-on / auto-aim.
*
*    Not ported: targeting / lock-on, projectile visuals, hit stop,
*    locomotion modules (hover/tank), weapon animations.
*
*    v1.1  parts and swapping, stats from parts, weapon hits, legs animation.
*    v1.2  Unity main values: run after 3 s at 2x walk, dash in the air,
*          dash FOV pulse +5 (0.05 s up, 0.25 s down), full damage to Range.
*          Abilities: Heal, Damage Amp, Fast Legs jump; Space = legs ability.
*          Melee push: a hit slides a golem about 3 m along the swing, a
*          killing hit throws it (18 m/s forward, 7 m/s up).
*          Dash distance from Unity's curve integral: 8.08 m with no
*          stick input at any frame rate (was 7.3-8.0 m).
*          Camera obstacles (MechCameraObstacles): walls pull the camera
*          in at once, it eases back out over 0.25 s.
*          Melee reach assist (the box slides up to 1 m to the target over
*          0.12 s); camera shake on dash start, grounded dash stop, damage.
*    v1.3  (Hugo) the torso confirmed in the main menu's carousel
*          (TorsoSelector) replaces startTorso, and its tint goes on the
*          torsoEntityName model.
*          Hit stop (MechHitStop): the mech and its victim freeze briefly
*          when its hits land; the mech and a melee attacker when hurt.
*    v1.4  part swap UI: the highlighted dropped part shows a PartSwapWindow over
*          it (PartSwapWorldC, always facing the camera) instead of a WorldText
*          prompt; F (not 1 / 2) opens the PartSwapHUD cards for the sockets the
*          part fits, and clicking a card swaps (CompletePartSwap).
*    v1.5  player sounds (Inspector AudioClip slots, 2D, SFX bus): dodge on Quick
*          Boost, auto-run speed-up, landing after landingMinAirTime in the
*          air, death, and a low-health loop at or below lowHealthLoopThreshold;
*          jump (legs ability) and heal (head ability) when they start.
*    v1.6  Damage Amp start, ability not ready (key pressed on cooldown) and
*          ability ready (cooldown finished) sounds; weapon hit sounds
*          (MechPart.hitSound, 3D at the enemy, once per attack); part swap
*          sounds (swap cards open / cancelled here, MechPart equip / unequip);
*          damaged sound, a random one of three variants.
*    v1.7  target lock sounds: lock on when Hard Lock takes a target (entering
*          Hard Lock, or it moves to another enemy), lock off when Hard Lock
*          ends or loses its target with none to take. Soft Lock is silent.
*    v1.8  the Spinner set's head and legs (MechSetAbilities.cs, Docs/SpinnerSet.md):
*          Dome (Shield head), SpeedBoost (Big Ball legs); their cooldowns start
*          when the effect ends. A menu torso slot can bring its own head and
*          legs (TorsoSlot). The Spinner torso's own ability is a teammate's.
*    v1.9  (Hugo) the mouse wheel cycles the nearby parts both ways (Player/
*          CyclePart is now an Axis: wheel down or V = next, wheel up =
*          previous), wrapping around at either end. The world card shows
*          "< 1/3 >" by the part name and "[F] Swap   [Scroll] Cycle" while two or
*          more parts are in reach (PartSwapWindow.ShowSelection).
*    v1.10 (21 Dec 2026, animation plan) the ranged weapons' barrels follow the
*          crosshair (MechWeaponAim.cs). The point a shot goes to is worked out
*          in FreeAimPoint, which ResolveHit and the barrels both use; shots are
*          unchanged.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public enum MechMovementState { Grounded, GroundBoost, Airborne, QuickBoost }

    // A CombatHealth so the enemies' attacks and bolts find it (CombatHealth.Find). The health
    // itself is MechHealth (the HUD reads it), so the two overrides below hand over to that;
    // CombatHealth's own Maximum Health field does nothing on the mech.
    public sealed partial class MechPlayer : CombatHealth
    {
        // --- Ground locomotion (MechMovementController defaults) ------------------- //
        public float moveSpeed = 5f;           // m/s when the legs have no Speed stat (FullPlayer_mech_specialist: 10)
        // Unity main (8 Nov, FullPlayer_mech_specialist): run after 3 s at twice the walk speed.
        // A multiplier, not a speed, so heavy parts slow running exactly as much as walking.
        public float autoRunSpeedMultiplier = 2f;
        public float autoRunDelay = 3f;         // seconds of uninterrupted walking
        public float autoRunStopGrace = 0.2f;   // seconds without steering or at a standstill until the run ends
        public bool autoRunInAir = true;        // off: a jump or a drop ends the run, a dash still does not
        public float acceleration = 20f;
        public float deceleration = 32f;
        public float boostAcceleration = 28f;   // acceleration while running
        public float rotationSharpness = 12f;
        public bool faceCameraDirection = true; // moving: face the camera's way (strafe), else face the move
        public bool applyPartSpeedModifiers = true;
        // No jumpHeight: jumping is the Fast Legs ability now (PartData.AbilityPower golem lengths).

        // --- Quick Boost (dodge) --------------------------------------------------- //
        // 20 Dec 2026: a little gentler than the original 50 m/s for 0.25 s, the same distance (peak x duration
        // x the curve). Change the two together to keep it.
        public float quickBoostPeakSpeed = 40f;
        public float quickBoostDuration = 0.3125f;
        public float quickBoostRecovery = 0.4f;
        public float quickBoostExitBlendStart = 0.8f;   // normal movement returns over the last 20%
        public float boostStopDeceleration = 64f;       // braking back to walking after a boost
        // Dash FOV pulse (Unity's Main Camera prefab, CameraControlThirdPerson): +5 degrees,
        // eased up over 0.05 s from the dash press, then eased back down over 0.25 s.
        public float quickBoostFovKick = 5f;            // degrees
        public float quickBoostFovRiseTime = 0.05f;     // seconds
        public float quickBoostFovRecoveryTime = 0.25f; // seconds

        // --- Starting loadout (Unity: EquipManager.startingLoadout) ------------------ //
        // Used for a socket with no mount entity, or a mount with no MechPart under it. Part ids
        // PartData Ids (Assets/Data/Parts); empty = the socket starts empty. Defaults = Unity's
        // FullPlayer_mech_specialist: Golem Torso, Golem Head, Fast Legs, Sword in the left arm.
        public string startShoulderL = "";
        public string startShoulderR = "";
        public string startArmL = "sword";
        public string startArmR = "";
        public string startHead = "golem_head";
        public string startTorso = "golem_torso";       // unless the main menu confirmed one (TorsoSelector)
        public string startLegs = "fast_legs";
        public string torsoEntityName = "Torso";        // the torso model the menu's chosen tint goes on
                                                        // (needs a MaterialParams to show it)

        // --- Combat (FullPlayer_mech_specialist's MechCombat / MechWeaponIdle values) ------------ //
        // Unity metres are scaled by unityScale: this mech is 0.55 of the specialist model where Unity's
        // parts are 0.5 (EquipManager.partScale), so Unity distances are 1.1x here.
        public float unityScale = 1.1f;
        public float meleeCenterZ = 2.75f;      // MechCombat.meleeCenter (0, 0, 2.75): ahead of the mech
        public float meleeSizeX = 5f;           // MechCombat.meleeSize (5, 3.5, 5.5)
        public float meleeSizeY = 3.5f;
        public float meleeSizeZ = 5.5f;
        // MechCombat "Melee push on enemies": speeds in m/s, NOT scaled by unityScale (they move
        // the golems, which are Unity-sized). Only Enemy scripts are pushed.
        public bool meleePush = true;
        public float meleeImpulseSpeed = 6.666667f;  // a living golem's slide starts this fast...
        public float meleePushSeconds = 0.9f;        // ...and slows evenly to 0 over this long (about 3 m)
        public float meleeKillImpulseSpeed = 18f;    // a killing hit throws it this fast along the swing...
        public float meleeKillLiftSpeed = 7f;        // ...and this fast upwards
        // MechCombat reach assist (see StartMelee): Unity metres are x unityScale, like the box.
        public float maximumMeleeApproach = 1f;      // the box slides at most this far forward...
        public float maximumMeleeAssistAngle = 30f;  // ...for a target this many degrees off the facing (none at the edge)
        public float meleeApproachDuration = 0.12f;  // seconds the slide takes; the hit lands at its end
        public float muzzleOffsetX = 0.65f;     // MechCombat.muzzleOffset (0.65, 0.5, 0.65): parts without a muzzle
        public float muzzleOffsetY = 0.5f;
        public float muzzleOffsetZ = 0.65f;
        public float armMuzzleMinHeight = 0.2f; // arm weapons: shots start at least this far above the mech's centre (metres; its muzzle hangs lower)
        public float weaponIdleDelay = 3f;      // MechWeaponIdle: stand still this long, then one weapon idles

        // --- Presentation / debug --------------------------------------------------- //
        public string legsEntityName = "Legs";          // the AnimatedModel the movement drives
        public float boostStopDuration = 0.4f;          // LegsBiped_Dash frames 18-30 (Unity's boostStopClip)
        public float movingStopDuration = 0.18f;        // steering cuts the brake short after this
        public float movementVolume = 0.3f;             // the legs' looping walk sound (on the Legs AudioSource)

        // --- Player sounds (drag clips in the Inspector; an empty slot plays nothing) ------- //
        // All 2D (same volume wherever the camera is) on the SFX bus, so the SFX slider controls them.
        public AudioClip dodgeSound;                    // Shift Quick Boost starts (ground or air)
        public float dodgeVolume = 1f;
        public AudioClip autoRunSound;                  // the speed-up after autoRunDelay s of walking (Dashing.wav)
        public float autoRunVolume = 1f;
        public AudioClip landingSound;                  // touching the ground after landingMinAirTime s in the air
        public float landingVolume = 1f;
        public float landingMinAirTime = 0.3f;          // shorter hops (steps, bumps) stay silent
        public AudioClip deathSound;                    // health reaches 0
        public float deathVolume = 1f;
        public AudioClip lowHealthLoop;                 // loops while alive at or below lowHealthLoopThreshold
        public float lowHealthVolume = 1f;
        public float lowHealthLoopThreshold = 0.25f;    // fraction of max health (the HUD's red bar is also 0.25)
        public AudioClip jumpSound;                     // the legs ability's jump (Space, Fast Legs) actually starts
        public float jumpVolume = 1f;
        public AudioClip healSound;                     // the head ability's Heal (Tab) actually starts; plays once
        public float healVolume = 1f;
        public AudioClip damageAmpSound;                // the torso ability's Damage Amp (Ctrl) actually starts
        public float damageAmpVolume = 1f;
        public AudioClip abilityNotReadySound;          // an ability key pressed while it is cooling down or still running
        public float abilityNotReadyVolume = 1f;
        public AudioClip abilityReadySound;             // an ability's cooldown just finished
        public float abilityReadyVolume = 1f;
        public AudioClip damagedSound1;                 // the mech takes damage: one of these at random (never the
        public AudioClip damagedSound2;                 // same one twice in a row); empty slots are skipped. Not on
        public AudioClip damagedSound3;                 // the killing hit (deathSound plays instead).
        public float damagedVolume = 1f;
        public float damagedSoundInterval = 0.2f;       // seconds: rapid hits (minigun, tesla) don't stack voices
        public AudioClip swapOpenSound;                // F opens the part swap cards
        public float swapOpenVolume = 1f;
        public AudioClip swapCloseSound;                // the swap cards close without a swap (F again, walked away)
        public float swapCloseVolume = 1f;
        public AudioClip lockOnSound;                   // Hard Lock takes a target (entering it, or switching enemy)
        public float lockOnVolume = 1f;
        public AudioClip lockOffSound;                  // Hard Lock ends, or loses its target with no other to take
        public float lockOffVolume = 1f;

        public bool debugKeys = true;
        public float debugDamage = 25f;

        // --- Part swap cards (PartSwapWindow) ------------------------------------------------ //
        public string partSwapHudName = "PartSwapHUD";        // screen canvas: RAnchor / LAnchor, each holding a PartSwapWindow
        public string partSwapWorldName = "PartSwapWorldC";   // world canvas: PartSwapWindowWorld > PartSwapWorldSpace
        public float partSwapWorldLift = 0f;                  // metres above the dropped part (the card's own offset is its UIRect position)

        // --- Read by the HUD and other scripts ------------------------------------- //
        public MechHealth Health { get; private set; }
        /// <summary>Target selection and F camera lock (Unity's MechTargetLockController).</summary>
        public MechTargetLock Targeting { get; private set; }
        /// <summary>By MechLoadout.WeaponSockets order (Q, E, LMB, RMB); an entry is null for an empty socket.</summary>
        public MechWeapon[] Weapons { get; private set; }
        /// <summary>Head, torso, legs.</summary>
        public MechAbility[] Abilities { get; private set; }
        /// <summary>Changes whenever a part is equipped, so the HUD knows to rebuild.</summary>
        public int LoadoutVersion { get; private set; }
        public MechMovementState State { get; private set; }
        public Vector3 Velocity { get; private set; }
        public bool IsGrounded { get; private set; }
        public bool IsQuickBoosting { get { return quickBoostTimer > 0f; } }
        public float QuickBoostProgress { get { return IsQuickBoosting ? MechMath.Clamp01(1f - quickBoostTimer / ActiveBoostDuration) : 0f; } }
        public float QuickBoostCooldownRemaining { get { return quickBoostRecoveryTimer; } }
        public bool IsAutoRunning { get; private set; }
        public float AutoRunProgress { get { return autoRunDelay > 0f ? MechMath.Clamp01(uninterruptedMoveTime / autoRunDelay) : IsAutoRunning ? 1f : 0f; } }
        public float WalkSpeed { get { return baseSpeed * speedMultiplier * AbilitySpeedMultiplier * SpinSpeedMultiplier * SwingWalkFactor; } }   // x1.7 during Big Ball's boost; slower in a heavy swing's wind-up (MechPlayer.Swings.cs)
        public float RunSpeed { get { return WalkSpeed * Math.Max(1f, autoRunSpeedMultiplier); } }
        public bool GameplayInputActive { get; private set; }

        public event Action<MechWeapon> WeaponFired;
        public event Action<MechAbility> AbilityActivated;
        public event Action QuickBoostStarted;
        public event Action QuickBoostEnded;

        static MechPlayer active;

        CharacterController body;
        Camera gameplayCamera;
        Entity legsEntity;
        Animator legsAnimator;
        AudioSource legsAudio;
        Entity lowHealthVoice;    // the low-health loop's temporary sound entity, or null
        float airTime;            // seconds since the mech last stood on the ground
        bool hasLanded;           // grounded at least once: the spawn drop is not a landing
        bool legsWarned;
        float legStopAge;
        bool legWasBoosting;
        bool lastMoveInput;
        float baseFov = -1f;
        float baseSpeed = 6f;
        float speedMultiplier = 1f;

        // Equipment, indexed by (int)MechSocket.
        const int SocketCount = 7;
        readonly PartData[] equipped = new PartData[SocketCount];
        readonly MechPart[] mountedParts = new MechPart[SocketCount];
        readonly MechWeapon[] socketWeapons = new MechWeapon[SocketCount];
        readonly Entity[] mounts = new Entity[SocketCount];
        bool loadoutBuilt;
        readonly List<MechPart> nearbyParts = new List<MechPart>();
        int selectedPart;

        // Part swap cards. hudRight / hudLeft are the PartSwapHUD cards under RAnchor / LAnchor.
        PartSwapWindow hudRight, hudLeft, worldCard;
        Entity worldCanvasEntity, worldCardRect;
        bool swapUiBound, worldCardShown, swapOpen, swapKeyUsed;
        int swapBindAttempts;
        float nextSwapBind;
        MechPart swapPart;        // the dropped part the open swap is for
        MechPart worldCardPart;   // the part the world card currently describes
        PartData worldCardDef;    // and what that part was then: a swap changes a pickup's Def in place (BecomePart)

        Vector3 planarVelocity;
        Vector3 externalVelocity;
        float externalRemaining, externalDuration;

        // Same collision-aware motor as walking and boosting. Speed is in world metres/second.
        public bool ApplyKnockback(Vector3 direction, float speed, float duration)
        {
            direction = MechMath.Flat(direction);
            if (IsDead || !MechMath.Finite(direction.Length) || direction.Length < .001f
                || !MechMath.Finite(speed) || !MechMath.Finite(duration) || speed <= 0f || duration <= 0f) return false;
            externalVelocity = direction.Normalized * Math.Min(40f, speed);
            externalDuration = externalRemaining = Math.Min(1f, duration);
            return true;
        }

        Vector3 KnockbackStep(float dt)
        {
            if (externalRemaining <= 0f) return Vector3.Zero;
            float step = Math.Min(dt, externalRemaining);
            float weight = (externalRemaining - .5f * step) / externalDuration;
            externalRemaining -= step;
            return externalVelocity * (step * weight);
        }
        bool brakingAfterBoost;
        float uninterruptedMoveTime;
        float autoRunStoppedTime;   // seconds since the mech last steered and got somewhere
        Vector3 autoRunFrom;        // where that was, to measure the next 5 cm from
        Vector3 quickBoostDirection;
        float quickBoostTimer;
        float quickBoostRecoveryTimer;
        bool attacksArmed;

        float ActiveBoostDuration { get { return Math.Max(0.01f, quickBoostDuration); } }

        public override bool IsDead { get { return Health == null || Health.IsDead; } }

        public override bool ApplyDamage(float amount)
        {
            return Health != null && Health.ApplyDamage(amount);
        }

        public override void OnCreate()
        {
            base.OnCreate();
            active = this;
            body = CharacterController;
            if (body == null)
                Log.Error("MechPlayer on " + Entity.Name + " needs a CharacterController component.");
            // The built-in controller would SimpleMove the mech too and fight this script. Kept on
            // the entity, switched off: it is how enemies and checkpoints know this is the player.
            if (HasComponent<PlayerController>())
                Entity.SetEnabled<PlayerController>(false);
            FindInputActions();   // MechPlayerInput.cs
            Weapons = new MechWeapon[MechLoadout.WeaponSockets.Length];
            Abilities = new MechAbility[MechLoadout.AbilitySockets.Length];
            Health = new MechHealth(250f);
            Health.BlocksDamage = BlocksWeaponDamage;
            Targeting = new MechTargetLock(Entity);
            ApplyAimSettings();
            Targeting.SetMode((MechAimMode)Math.Max(0, Math.Min(2, startAimMode)), null);   // Unity starts in soft lock
            Health.Damaged += amount => NotifyCombatAction();
            Health.Damaged += amount => StartShake(damageShake, damageShakeDuration);   // CombatFeedback.OnDamaged
            Health.Damaged += amount => { if (hitStop) MechHitStop.Request(Entity, damageHitStop); };   // refused if it killed
            MechHitStop.Reset();   // Unity resets its statics on play start: last session's stops and clock are gone
            Health.Died += () => Log.Info("MechPlayer: destroyed. Press H to revive (showcase debug key).");
            Health.Died += () => { StopLowHealthLoop(); PlaySound2D(deathSound, deathVolume); };
            Health.Damaged += amount => PlayDamagedSound();
            State = MechMovementState.Airborne;
        }

        public override void OnDestroy()
        {
            StopLowHealthLoop();
            LowerDome();
            EndDashLook();
            EndProgress();   // burns still running: the list outlives the scene
            if (gameplayCamera != null && baseFov > 0f) gameplayCamera.FieldOfView = baseFov;
            if (active == this) active = null;
        }

        public override void OnUpdate(float deltaTime)
        {
            if (deltaTime <= 0f || body == null) return;
            // Parts are equipped on the first frame, once every MechPart has run its OnCreate.
            if (!loadoutBuilt) BuildLoadout();
            if (gameplayCamera == null) gameplayCamera = Camera.Main;
            if (gameplayCamera != null && baseFov < 0f) baseFov = gameplayCamera.FieldOfView;

            // Cursor rule: gameplay input only while the mouse is captured and no menu is open.
            bool gameplay = Input.IsMouseLocked && !UI.MenuOpen;
            GameplayInputActive = gameplay;
            // Walking and dashing go on while the part swap cards or the rune slots are open: the enemies do not wait.
            // Attacks, abilities and the camera wait, the mouse is on the cards. Asked before UpdatePickups, which may
            // close the cards: a frame without movement there would end a run.
            bool runeScreen = RuneHud.Active != null && RuneHud.Active.ScreenHasMouse;
            bool canMove = gameplay || ((swapOpen || runeScreen) && !MenuOverSwap());
            float now = Time.ElapsedTime;
            UpdateProgress(now);   // stat bonuses, weapon runes, burning golems (MechPlayer.Progress.cs)

            if (debugKeys) UpdateDebugKeys();

            // Hit stop: ends finished stops (their animations play on), then asks whether this mech
            // may start new actions (refused from a stop's second frame).
            MechHitStop.Update();
            bool blocked = MechHitStop.BlocksNewActions(Entity);

            UpdateLowHealthLoop();

            if (Health.IsDead)
            {
                ReleaseWeaponAim();        // the barrels go back to their clips (MechWeaponAim.cs)
                StraightenMech();          // before the wreck copies the models' pose (MechPlayer.DashCamera.cs)
                UpdateDeathRagdoll(now);   // MechDeathRagdoll.cs
                CloseSwap();
                EndAbilityEffects(now);   // running effects stop: the dome, the boost
                lockSoundTarget = null;   // dead: the lock is forgotten silently (no lock-off sound)
                attacksArmed = false;
                meleeWeapon = null;   // a swing still sliding in dies with the mech
                CancelSwing();        // and so does one still winding up (MechPlayer.Swings.cs)
                ClearWeaponEffects();
                planarVelocity = Vector3.Zero;
                externalRemaining = 0f;
                quickBoostTimer = 0f;
                uninterruptedMoveTime = 0f; IsAutoRunning = false;
                body.SimpleMove(Vector3.Zero);
                Velocity = body.Velocity;
                UpdateLegsAnimation();
                ReleaseLockOrbit(deltaTime);         // died in Hard Lock: the player can look around again (MechAimModes.cs)
                if (!UpdateWreckCamera(deltaTime))   // the camera goes with the wreck (MechPlayer.Wreck.cs)
                    UpdateDashCamera(deltaTime);
                PlaceCameraPivot();
                PlaceCamera(deltaTime);   // the camera still orbits the wreck, so it still avoids walls
                UpdateFov(deltaTime);
                return;
            }

            UpdatePickups(gameplay && !blocked);   // no swaps during a hit stop

            // Actions first: a successful attack cancels running before this frame's movement.
            // A hit stop refuses them (Unity's MechPlayerInput: reload, abilities, jump; not buffered).
            if (gameplay && !blocked)
            {
                if (reloadAction.WasPressedThisFrame()) foreach (var weapon in Weapons) if (weapon != null) weapon.TryReload(now);
                if (headAbilityAction.WasPressedThisFrame()) RequestAbility(MechSocket.Head, now);
                if (torsoAbilityAction.WasPressedThisFrame()) RequestAbility(MechSocket.Torso, now);
                // Unity main: Jump never jumps by itself, it asks the legs for their ability (Fast Legs
                // jump; other legs do nothing).
                if (jumpAction.WasPressedThisFrame()) RequestAbility(MechSocket.Legs, now);
            }
            UpdateAbilities(deltaTime, now);
            UpdateAimModeInput(gameplay);   // Z / right stick press: Free Aim -> Soft Lock -> Hard Lock (MechAimModes.cs)
            UpdateAttacks(gameplay, now);

            Vector2 move = canMove ? ReadMove() : Vector2.Zero;
            bool quickBoost = canMove && quickBoostAction.WasPressedThisFrame();
            if (!canMove) hitStopDash = false;   // a menu opened: forget the kept dash (Unity: ClearHitStopInputBuffer)
            // Asked here, not earlier: a hit this frame's attack just landed already holds the movement.
            if (MechHitStop.IsFrozen(Entity))
            {
                // Unity's MechMovementController during a hit stop: no movement at all, and a dash pressed
                // now is kept for the first frame after it. The engine's controller keeps walking at the
                // last speed it was given, so it is told to stand still. The dash timer, the assisted
                // swing and the legs animation all wait (Tick, UpdateMelee, MechLegAnimator).
                hitStopDash |= quickBoost;
                body.SimpleMove(Vector3.Zero);
                Velocity = body.Velocity;
            }
            else
            {
                quickBoost |= hitStopDash;
                hitStopDash = false;
                if (!ApplyHookPull(quickBoost, deltaTime)) Tick(move, quickBoost, deltaTime);
                else SwingLeapStep(deltaTime);   // the hook moves the mech: this frame's part of a leap is lost, not saved up
                UpdateMelee(deltaTime);   // after movement: a dash or a jump this frame cancels an assisted swing
                UpdateWeaponEffects(deltaTime);
                UpdateLegsAnimation();
            }
            UpdateSetAbilities();   // after movement: the Shield head's dome follows the mech
            ApplyAimSettings();
            Targeting.Update(gameplayCamera, deltaTime);
            UpdateLockSound();
            UpdateDashCamera(deltaTime);  // how far the camera trails (MechPlayer.DashCamera.cs); the lock camera looks from there
            UpdateLockCamera(deltaTime);
            PlaceCameraPivot();
            UpdateDashLean(deltaTime);
            UpdateWeaponIdle(deltaTime, now);
            PlaceCamera(deltaTime);
            UpdateFov(deltaTime);
            UpdateWeaponAim(deltaTime);   // last: the barrels turn to this frame's crosshair (MechWeaponAim.cs)
        }

        // ---------------------------------------------------------------------------- //
        // Equipment: EquipManager / MechStats
        // ---------------------------------------------------------------------------- //

        static string MountName(MechSocket socket) { return "Mount " + socket; }

        void BuildLoadout()
        {
            loadoutBuilt = true;
            InstallTorsoRig();   // a torso with its own sockets (the Spinner): MechBodyAnimation.cs
            for (int s = 0; s < SocketCount; s++)
            {
                var socket = (MechSocket)s;
                Entity authored = AuthoredMount(socket);
                mounts[s] = RigMount(socket, authored);
                MechPart part = authored != null ? FirstPartUnder(authored) : null;
                // A rig without this socket (the Spinner has one shoulder): the part that started there is put away.
                if (part != null && mounts[s] == null) { part.Entity.SetActive(false); part = null; }
                part = SetHeadPart(socket, part, mounts[s]);   // a set's own head model (MechBodyAnimation.cs)
                // A menu set's head replaces the head mounted in the scene: same model (a placeholder
                // until the set has its own), the set's part.
                string setPart = MenuSetPart(socket);
                PartData setDef = setPart != null ? PartData.Find(setPart) : null;
                if (part != null && setDef != null && PartData.Fits(setDef.Kind, socket) && (part.Def == null || part.Def.Id != setDef.Id))
                    part.BecomePart(setDef, null);
                if (part != null && part.Def != null && PartData.Fits(part.Def.Kind, socket))
                {
                    // Unity: a part placed under a socket starts in that socket.
                    mountedParts[s] = part;
                    equipped[s] = part.Def;
                    socketWeapons[s] = part.Weapon;
                    part.AttachTo(mounts[s], socket);   // applies its socket pose (Unity: EquipManager.Place)
                    continue;
                }
                string id = StartingPart(socket);
                PartData def = string.IsNullOrEmpty(id) ? null : PartData.Find(id);
                if (def != null && !PartData.Fits(def.Kind, socket))
                {
                    Log.Warning("MechPlayer: starting part " + def.Name + " cannot start in " + socket + ".");
                    def = null;
                }
                equipped[s] = def;
                socketWeapons[s] = def != null && def.IsWeapon ? new MechWeapon(def) : null;
            }
            RefreshLoadout(true);
            ApplyMenuTorsoTint();
        }

        // The colour picked with the main menu's torso carousel, on this mech's torso model. Nothing
        // when no torso was confirmed (the scene's own look stays).
        void ApplyMenuTorsoTint()
        {
            if (!TorsoSelector.HasChoice) return;
            Entity torso = TorsoVisual();
            MaterialParams look = torso != null ? torso.GetComponent<MaterialParams>() : null;
            if (look != null) look.Tint = TorsoSelector.ChosenTint;
            else Log.Warning("MechPlayer: '" + torsoEntityName + "' needs a MaterialParams to show the torso colour picked in the menu.");
        }

        string StartingPart(MechSocket socket)
        {
            switch (socket)
            {
                case MechSocket.ShoulderL: return startShoulderL;
                case MechSocket.ShoulderR: return startShoulderR;
                case MechSocket.ArmL:      return startArmL;
                case MechSocket.ArmR:      return startArmR;
                // The torso confirmed in the main menu's carousel wins over the Inspector's, and so do
                // the head and legs of a torso that comes as a set (the Spinner).
                case MechSocket.Head:      return MenuSetPart(socket) ?? startHead;
                case MechSocket.Torso:     return TorsoSelector.HasChoice ? TorsoSelector.ChosenPartId : startTorso;
                default:                   return MenuSetPart(socket) ?? startLegs;
            }
        }

        // The head / legs the menu's confirmed torso set brings (TorsoSlot.headPartId / legsPartId), or null.
        static string MenuSetPart(MechSocket socket)
        {
            if (!TorsoSelector.HasChoice) return null;
            string id = socket == MechSocket.Head ? TorsoSelector.ChosenHeadPartId
                      : socket == MechSocket.Legs ? TorsoSelector.ChosenLegsPartId : null;
            return string.IsNullOrEmpty(id) ? null : id;
        }

        static MechPart FirstPartUnder(Entity mount)
        {
            for (int i = 0; i < mount.Transform.ChildCount; i++)
            {
                Entity child = mount.Transform.GetChild(i);
                MechPart part = child != null ? child.GetComponent<MechPart>() : null;
                if (part != null) return part;
            }
            return null;
        }

        // Rebuilds the HUD-facing arrays, maximum health and walking speed from the equipped parts.
        void RefreshLoadout(bool refill)
        {
            for (int i = 0; i < MechLoadout.WeaponSockets.Length; i++)
            {
                MechSocket socket = MechLoadout.WeaponSockets[i];
                MechWeapon weapon = socketWeapons[(int)socket];
                if (weapon != null) weapon.Socket = socket;
                Weapons[i] = weapon;
            }
            for (int i = 0; i < MechLoadout.AbilitySockets.Length; i++)
            {
                MechSocket socket = MechLoadout.AbilitySockets[i];
                PartData def = equipped[(int)socket];
                // A part with no ability gets no MechAbility, so the HUD hides its pod. A new part type
                // gets a fresh one, which also ends the old part's running effect (Unity: the effect
                // ends when its part is taken off).
                if (def == null || def.Ability == MechAbilityKind.None) Abilities[i] = null;
                else if (Abilities[i] == null || Abilities[i].Def != def) Abilities[i] = new MechAbility(def, socket);
            }

            // MechStats: health is the sum of the parts; speed is the legs' (or moveSpeed) times every
            // other part's percentage.
            float health = 0f, multiplier = 1f;
            for (int s = 0; s < SocketCount; s++)
            {
                PartData def = equipped[s];
                if (def == null) continue;
                health += Math.Max(0f, def.Health);
                if ((MechSocket)s != MechSocket.Legs) multiplier *= Math.Max(0f, 1f + def.Speed / 100f);
            }
            PartData legs = equipped[(int)MechSocket.Legs];
            baseSpeed = SpeedWithBonuses(legs != null && legs.Speed > 0f ? legs.Speed : moveSpeed);   // MechPlayer.Progress.cs
            speedMultiplier = applyPartSpeedModifiers ? multiplier : 1f;
            // The player's side of the balance (Assets/Data/Game Balance.asset): enemies use their
            // weapons' real numbers, and the mech's health is scaled to match.
            Health.SetMaximum(MechStats.Apply(MechStat.MaxHealth, health) * Math.Max(0.01f, GameBalance.Current.PlayerHealthMultiplier), refill);
            statsVersion = MechStats.Version;
            LoadoutVersion++;
        }

        public PartData EquippedPart(MechSocket socket) { return equipped[(int)socket]; }

        /// <summary>
        /// Puts a part lying in the world into a socket (Unity: EquipManager.TryEquip). With a
        /// mount entity the parts swap physically: the old part is unparented and lands at the
        /// mech's feet. Without one (legs, whose rig carries the torso) only the stats swap and the
        /// pickup turns into the dropped part. An empty socket just takes the part.
        /// </summary>
        public bool Equip(MechPart part, MechSocket socket)
        {
            if (part == null || part.Def == null || part.IsMounted || !PartData.Fits(part.Def.Kind, socket)) return false;
            int s = (int)socket;
            PartData oldDef = equipped[s];
            MechPart old = mountedParts[s];
            Entity mount = mounts[s];
            if (torsoRig != null && mount == null && socket <= MechSocket.ArmR) return false;   // the rig has no such socket
            shieldUntil[s] = 0f;
            RemoveNearbyPart(part);

            if (loadoutBuilt)   // a swap, not the starting loadout: the parts' swap sounds
            {
                if (old != null) old.PlayUnequipSound();
                else if (mount == null && oldDef != null) part.PlayUnequipSound();   // legs: the pickup becomes the old part
                part.PlayEquipSound();
            }

            if (mount != null)
            {
                part.AttachTo(mount, socket);
                mountedParts[s] = part;
                equipped[s] = part.Def;
                socketWeapons[s] = part.Weapon;
                if (old != null)
                {
                    old.Drop(GroundBelow(Transform.WorldPosition), FacingYawDegrees());
                    AddNearbyPart(old);   // it lands at the player's feet: already in reach
                }
            }
            else
            {
                MechWeapon pickedWeapon = part.Weapon;
                PartData pickedDef = part.Def;
                part.BecomePart(oldDef, socketWeapons[s]);
                equipped[s] = pickedDef;
                if (socket == MechSocket.Legs) SwapLegsModel(pickedDef, part);   // MechBodyAnimation.cs
                socketWeapons[s] = pickedWeapon;
                AddNearbyPart(part);
            }
            Log.Info("MechPlayer: equipped " + equipped[s].Name + " in " + socket + (oldDef != null ? ", dropped " + oldDef.Name : "") + ".");
            RefreshLoadout(false);
            return true;
        }

        // The body's heading: the yaw that turns -Z (forward) onto Transform.Forward.
        float FacingYawDegrees()
        {
            Vector3 f = Transform.Forward;
            return (float)(Math.Atan2(-f.X, -f.Z) * 180.0 / Math.PI);
        }

        // Where a dropped part lands: the first surface under the mech (it has no physics of its own).
        Vector3 GroundBelow(Vector3 from)
        {
            RaycastHit hit;
            if (Physics.Raycast(from, new Vector3(0f, -1f, 0f), out hit, 50f, Entity)) return hit.Point;
            float feet = body != null ? body.Height * 0.5f : 1f;
            return new Vector3(from.X, from.Y - feet, from.Z);
        }

        // --- nearby pickups (PickupDetector) ------------------------------------------- //

        public void AddNearbyPart(MechPart part)
        {
            if (part != null && !part.IsMounted && !nearbyParts.Contains(part)) nearbyParts.Add(part);
        }

        public void RemoveNearbyPart(MechPart part)
        {
            int index = nearbyParts.IndexOf(part);
            if (index < 0) return;
            part.SetHighlight(false, null);
            nearbyParts.RemoveAt(index);
            if (selectedPart >= nearbyParts.Count) selectedPart = 0;
        }

        /// <summary>A part being destroyed leaves the player's list.</summary>
        public static void ForgetPart(MechPart part) { if (active != null) active.RemoveNearbyPart(part); }

        public MechPart SelectedPart { get { return nearbyParts.Count > 0 ? nearbyParts[Math.Min(selectedPart, nearbyParts.Count - 1)] : null; } }

        void UpdatePickups(bool gameplay)
        {
            swapKeyUsed = false;
            for (int i = nearbyParts.Count - 1; i >= 0; i--)
                if (nearbyParts[i] == null || !nearbyParts[i].Entity.IsAlive || nearbyParts[i].IsMounted) nearbyParts.RemoveAt(i);
            // The mech may still slide out of reach behind a menu. Closing the cards captures the mouse, which that
            // menu needs, so they wait until it is closed.
            if (swapOpen && MenuOverSwap()) return;
            if (swapOpen && !SwapPartInReach()) CloseSwap();   // walked off, or the part is gone
            if (OfferRune(gameplay)) { UpdateWorldCard(null); return; }   // a rune in reach comes before the parts (MechPlayer.RuneSlots.cs)
            if (nearbyParts.Count == 0)
            {
                selectedPart = 0;
                CloseSwap();
                UpdateWorldCard(null);
                return;
            }
            if (selectedPart >= nearbyParts.Count) selectedPart = 0;

            if (swapOpen)
            {
                // The mouse is free for the cards, so gameplay is off (no attacks, V does nothing); only walking
                // and dashing go on (canMove in OnUpdate). A click on a card swaps (PartSwapWindow ->
                // CompletePartSwap); F backs out.
                UpdateWorldCard(swapPart);
                if (interactAction.WasPressedThisFrame()) { CloseSwap(); swapKeyUsed = true; }
                return;
            }

            // CyclePart is an Axis: +1 = next (V, wheel down), -1 = previous (wheel up). Stepping
            // by its sign and wrapping both ways: adding Count before the % keeps -1 from going
            // negative (C#'s % keeps the sign, so -1 % 3 is -1, not 2).
            if (gameplay && cyclePartAction.WasPressedThisFrame())
            {
                int step = cyclePartAction.ReadValue() < 0f ? -1 : 1;
                selectedPart = (selectedPart + step + nearbyParts.Count) % nearbyParts.Count;
            }
            MechPart selected = nearbyParts[selectedPart];
            ShowScrapPrompt(selected);   // "[Hold F] Scrap" on that card (MechPlayer.Scrap.cs)
            UpdateWorldCard(selected);   // the highlighted part's card, over it (no WorldText prompt any more)

            // F starts the swap (Unity's 1 / 2 are gone): it needs a highlighted part. Without the swap
            // cards in the scene it does nothing here. Z is the camera lock (MechAimModes.cs).
            if (UseInteractKey(selected, gameplay)) swapKeyUsed = true;   // a tap; holding it scraps the part (MechPlayer.Scrap.cs)
        }

        static bool SocketsFor(MechPartKind kind, out MechSocket first, out MechSocket second)
        {
            switch (kind)
            {
                case MechPartKind.Arm:      first = MechSocket.ArmL; second = MechSocket.ArmR; return true;
                case MechPartKind.Shoulder: first = MechSocket.ShoulderL; second = MechSocket.ShoulderR; return true;
                case MechPartKind.Head:     first = second = MechSocket.Head; return false;
                case MechPartKind.Torso:    first = second = MechSocket.Torso; return false;
                default:                    first = second = MechSocket.Legs; return false;
            }
        }

        // --- part swap cards (PartSwapWindow) ------------------------------------------- //
        // The highlighted dropped part gets a world-space card over it (PartSwapWorldC > PartSwapWindowWorld
        // > PartSwapWorldSpace) showing ITS stats. F opens the swap: the PartSwapHUD cards (RAnchor = right
        // sockets, LAnchor = left) show what the mech has in the sockets that part fits, the mouse is freed,
        // and a click on a card swaps the part into that socket (PartSwapWindow -> CompletePartSwap).

        public bool IsSwapOpen { get { return swapOpen; } }

        // A menu opened over the swap cards or the rune slots. The missions' pause menu does not set UI.MenuOpen, it switches the
        // Player keys off.
        bool MenuOverSwap() { return UI.MenuOpen || !interactAction.ActionMap.Enabled; }

        // Found by name, once the scene's scripts have been created (the first updates), a few tries at most.
        void BindSwapUi()
        {
            if (swapUiBound || swapBindAttempts >= 3 || Time.ElapsedTime < nextSwapBind) return;
            swapBindAttempts++;
            nextSwapBind = Time.ElapsedTime + 0.5f;

            Entity hud = Entity.Find(partSwapHudName);
            if (hud != null)
            {
                hudRight = CardUnder(hud, "RAnchor");
                hudLeft = CardUnder(hud, "LAnchor");
            }
            worldCanvasEntity = Entity.Find(partSwapWorldName);
            if (worldCanvasEntity != null)
            {
                worldCardRect = worldCanvasEntity.FindChild("PartSwapWindowWorld");
                Entity panel = worldCanvasEntity.FindChild("PartSwapWorldSpace");
                worldCard = panel != null ? panel.GetComponent<PartSwapWindow>() : null;
                UICanvas canvas = worldCanvasEntity.GetComponent<UICanvas>();
                if (canvas != null) canvas.Billboard = Billboard.FaceCamera;   // the world card always faces the camera
            }
            swapUiBound = hudRight != null || hudLeft != null || worldCard != null;
            if (!swapUiBound)
            {
                if (swapBindAttempts >= 3) Log.Warning("MechPlayer: no PartSwapWindow found under '" + partSwapHudName + "' or '" + partSwapWorldName + "': F will not open a part swap.");
                return;
            }
            // Every card starts Inactive, whatever the scene saved.
            if (hudRight != null) hudRight.SetActive(false);
            if (hudLeft != null) hudLeft.SetActive(false);
            worldCardShown = true;
            HideWorldCard();
        }

        static PartSwapWindow CardUnder(Entity hud, string anchorName)
        {
            Entity anchor = hud.FindChild(anchorName);
            Entity card = anchor != null ? anchor.FindChild("PartSwapWindow") : null;
            return card != null ? card.GetComponent<PartSwapWindow>() : null;
        }

        // The world card follows the highlighted dropped part (null: nothing highlighted, hide it).
        void UpdateWorldCard(MechPart part)
        {
            if (part == null || part.Def == null) { HideWorldCard(); return; }
            BindSwapUi();
            if (worldCard == null) return;
            if (worldCanvasEntity != null)
                worldCanvasEntity.Transform.WorldPosition = part.Transform.WorldPosition + Vector3.Up * partSwapWorldLift;
            // Redrawn for a new pickup, and for the same pickup holding a different part: after a
            // swap the pickup at your feet IS the part you dropped (BecomePart), so comparing the
            // pickup alone would keep the old stats until you walked away and back.
            if (worldCardPart != part || worldCardDef != part.Def)
            {
                worldCard.ShowPart(part.Def);
                worldCardPart = part;
                worldCardDef = part.Def;
            }
            // "HAMMER  < 1/3 >" and "[F] Swap   [Scroll] Cycle" while the wheel has another part to
            // go to; with one part in reach only "[F] Swap" (a scroll prompt would do nothing).
            worldCard.ShowSelection(nearbyParts.IndexOf(part), nearbyParts.Count);
            if (!worldCardShown)
            {
                worldCardShown = true;
                if (worldCardRect != null) worldCardRect.SetEnabled<UIRect>(true);
                worldCard.SetActive(true);
            }
        }

        void HideWorldCard()
        {
            if (!worldCardShown) return;
            worldCardShown = false;
            worldCardPart = null;
            worldCardDef = null;
            if (worldCard != null) worldCard.SetActive(false);
            if (worldCardRect != null) worldCardRect.SetEnabled<UIRect>(false);
        }

        bool SwapPartInReach()
        {
            return swapPart != null && swapPart.Entity.IsAlive && !swapPart.IsMounted && nearbyParts.Contains(swapPart);
        }

        // F on a highlighted part. Two-socket parts (arms, shoulders) fill the left card with the left socket and
        // the right card with the right one; head, torso and legs have one socket, shown on the right card. A torso
        // rig without one of the two sockets (the Spinner has one shoulder) shows only the card Equip would accept.
        bool OpenSwap(MechPart part)
        {
            BindSwapUi();
            PartSwapWindow single = hudRight != null ? hudRight : hudLeft;
            if (single == null) return false;

            MechSocket first, second;
            bool twoSockets = SocketsFor(part.Def.Kind, out first, out second);
            HideSwapCards();
            if (twoSockets)
            {
                if (torsoRig == null || HasSocket(first)) ShowSocketCard(hudLeft, first, part.Def.Kind);
                if (torsoRig == null || HasSocket(second)) ShowSocketCard(hudRight, second, part.Def.Kind);
            }
            else ShowSocketCard(single, first, part.Def.Kind);

            swapPart = part;
            swapOpen = true;
            PlaySound2D(swapOpenSound, swapOpenVolume);
            Input.SetMouseLocked(false);   // the cards are clicked: free the cursor until the swap closes
            return true;
        }

        void ShowSocketCard(PartSwapWindow card, MechSocket socket, MechPartKind kind)
        {
            if (card == null) return;
            card.Bind(this, socket);
            PartData def = equipped[(int)socket];
            if (def != null) card.ShowPart(def);
            else card.ShowEmpty(kind);   // "-EMPTY-", icon alpha 0, no stats
            card.SetActive(true);
        }

        void HideSwapCards()
        {
            if (hudRight != null) hudRight.SetActive(false);
            if (hudLeft != null) hudLeft.SetActive(false);
        }

        // cancelled: closed without swapping (F, walked away, the part is gone, died) - the close sound.
        void CloseSwap(bool cancelled = true)
        {
            if (!swapOpen) return;
            if (cancelled) PlaySound2D(swapCloseSound, swapCloseVolume);
            swapOpen = false;
            swapPart = null;
            HideSwapCards();
            Input.SetMouseLocked(true);   // back to mouse-look
        }

        /// <summary>
        /// A swap card was clicked (PartSwapWindow): the highlighted dropped part goes into that socket, the part
        /// that was there drops at the mech's feet, and the cards close. False if no swap is open.
        /// </summary>
        public bool CompletePartSwap(MechSocket socket)
        {
            // The cards can still be on screen behind a menu: a click there swaps nothing.
            if (!swapOpen || MenuOverSwap() || !SwapPartInReach()) return false;
            MechPart part = swapPart;
            bool swapped = Equip(part, socket);
            CloseSwap(!swapped);   // a swap plays the parts' equip sounds instead
            return swapped;
        }

        // ---------------------------------------------------------------------------- //
        // Movement: MechMovementController.Tick
        // ---------------------------------------------------------------------------- //

        void Tick(Vector2 input, bool quickBoostPressed, float deltaTime)
        {
            bool wasGrounded = IsGrounded;   // last frame's, for the dash-stop shake below
            IsGrounded = body.IsGrounded;
            input = MechMath.ClampLength(input, 1f);

            Vector3 cameraForward, cameraRight;
            GetCameraAxes(out cameraForward, out cameraRight);
            Vector3 moveDirection = MechMath.ClampLength(cameraRight * input.X + cameraForward * input.Y, 1f);
            bool hasMove = MechMath.SqrLength(moveDirection) > 0.001f;
            lastMoveInput = hasMove;   // MechLegAnimator: steering cuts the boost brake short

            // Automatic running: actually-moving ground walking for autoRunDelay seconds. A dash and, with autoRunInAir,
            // time in the air neither count nor interrupt it. Standing still ends it, and so does combat (NotifyCombatAction).
            // Turning round lets go of one key before the next and passes a standstill: autoRunStopGrace bridges both.
            // Standing still is measured from the position: at a wall body.Velocity still reports the speed asked for.
            bool dashing = IsQuickBoosting || quickBoostPressed, walking = hasMove && IsGrounded && !dashing;
            Vector3 place = MechMath.Flat(Transform.WorldPosition);
            if (hasMove && (!walking || MechMath.SqrLength(place - autoRunFrom) > 0.05f * 0.05f))
            { autoRunStoppedTime = 0f; autoRunFrom = place; }
            else autoRunStoppedTime += deltaTime;
            bool wasRunning = IsAutoRunning;
            if (autoRunStoppedTime > autoRunStopGrace || (!IsGrounded && !dashing && !autoRunInAir))
            { uninterruptedMoveTime = 0f; IsAutoRunning = false; }
            else if (walking)
            { uninterruptedMoveTime += deltaTime; IsAutoRunning = uninterruptedMoveTime >= autoRunDelay; }
            if (!wasRunning && IsAutoRunning) PlaySound2D(autoRunSound, autoRunVolume);   // the speed-up kicks in
            if (wasRunning && (!IsAutoRunning || !hasMove) && !IsQuickBoosting)   // letting go brakes from walking speed at once
                planarVelocity = MechMath.ClampLength(planarVelocity, WalkSpeed);
            bool sprint = IsAutoRunning;

            quickBoostRecoveryTimer = Math.Max(0f, quickBoostRecoveryTimer - deltaTime);
            if (quickBoostRecoveryTimer < 0.000001f) quickBoostRecoveryTimer = 0f;   // float crumbs: no extra frame of wait
            // No IsGrounded check: biped legs may dash in the air (Unity: BipedLocomotionModule.
            // CanQuickBoost returns true). Gravity keeps acting, so an air dash still falls.
            bool canQuickBoost = !IsQuickBoosting && quickBoostRecoveryTimer <= 0f;
            bool boostStarted = quickBoostPressed && canQuickBoost;
            if (boostStarted)
            {
                quickBoostFovAge = 0f;   // restarts the FOV pulse (Unity: OnQuickBoost)
                quickBoostDirection = hasMove ? moveDirection.Normalized : cameraForward;
                RebuildBoostIntegral();  // per press, as Unity does: picks up Inspector changes to the blend
                quickBoostTimer = ActiveBoostDuration;
                quickBoostRecoveryTimer = quickBoostTimer + Math.Max(0f, quickBoostRecovery);
                // Unity counts the press frame towards the recovery too, as the dash timer does below,
                // so the next dash is allowed exactly duration + recovery after this press.
                quickBoostRecoveryTimer = Math.Max(0f, quickBoostRecoveryTimer - deltaTime);
                CancelMeleeForDash();    // a swing whose hit has not come is lost (MechPlayer.DashAttacks.cs)
            }

            bool boostEnded;
            Vector3 planarStep = StepPlanarMotion(sprint, moveDirection, deltaTime, out boostEnded);
            if (IsQuickBoosting || boostEnded) HoldMeleeInDash();
            planarStep += KnockbackStep(deltaTime);
            planarStep += SwingLeapStep(deltaTime);   // the thrust's small leap (MechPlayer.Swings.cs)
            UpdateFacing(moveDirection, hasMove, cameraForward, deltaTime);

            // Gravity, the ground and jumping (the legs ability, RequestAbility) belong to the
            // engine's CharacterController; this only sets the planar speed. SimpleMove takes a
            // speed, not a distance (Unity's Move took the distance), so this frame's movement goes
            // in as its average speed. The physics step (60 Hz) then moves that speed x 1/60 s.
            body.SimpleMove(planarStep * (1f / deltaTime));
            Velocity = body.Velocity;

            State = IsQuickBoosting ? MechMovementState.QuickBoost
                  : !IsGrounded ? MechMovementState.Airborne
                  : sprint && hasMove ? MechMovementState.GroundBoost
                  : MechMovementState.Grounded;

            if (boostStarted && QuickBoostStarted != null) QuickBoostStarted();
            if (boostEnded && QuickBoostEnded != null) QuickBoostEnded();
            if (boostStarted) PlaySound2D(dodgeSound, dodgeVolume);

            // Landing: back on the ground after at least landingMinAirTime in the air. The drop
            // onto the ground when the scene starts is skipped (hasLanded).
            if (!IsGrounded) airTime += deltaTime;
            else
            {
                if (!wasGrounded && hasLanded && airTime >= landingMinAirTime) PlaySound2D(landingSound, landingVolume);
                hasLanded = true;
                airTime = 0f;
            }

            // Unity's QuickDashFeedback: a kick on every dash, and a small dip when one ends on the
            // ground. Not when the mech is landing this very frame: that is a landing, not a stop.
            if (boostStarted) StartShake(dashStartShake, dashStartShakeDuration);
            if (boostEnded && IsGrounded && wasGrounded) StartShake(dashStopShake, dashStopShakeDuration);
        }

        /// <summary>
        /// Unity's StepPlanarMotion: this frame's flat movement in metres. Walking is speed x time.
        /// The dash is the exact area under its speed curve between where it was at the start of
        /// the frame and where it is at the end, so its length doesn't depend on the frame rate
        /// (sampling the curve once per frame came up 0.4-0.8 m short at 30-60 fps).
        /// ended is true on the frame the Quick Boost finishes.
        /// </summary>
        Vector3 StepPlanarMotion(bool sprint, Vector3 requested, float deltaTime, out bool ended)
        {
            ended = false;
            if (!IsQuickBoosting)
            {
                UpdatePlanarVelocity(sprint, requested, deltaTime);
                return planarVelocity * deltaTime;
            }
            // Only the part of the frame the dash is still running for (the last frame may be longer).
            float duration = ActiveBoostDuration;
            float active = Math.Min(deltaTime, quickBoostTimer);
            float start = MechMath.Clamp01(1f - quickBoostTimer / duration);
            float finish = MechMath.Clamp01(start + active / duration);

            // The dash keeps its captured direction; walking or running blends back in over its final fraction.
            // The tables hold the area as a fraction of the whole dash, so x speed x duration = metres.
            Vector3 exit = requested * (sprint ? RunSpeed : WalkSpeed);
            Vector3 step = quickBoostDirection * (quickBoostPeakSpeed * duration * (IntegralAt(boostIntegral, finish) - IntegralAt(boostIntegral, start)))
                         + exit * (duration * (IntegralAt(exitIntegral, finish) - IntegralAt(exitIntegral, start)));

            // The speed at the end of the frame: what the next frame, the animation and the walk
            // that follows carry on from.
            float blend = ExitBlend(finish);
            planarVelocity = quickBoostDirection * (quickBoostPeakSpeed * BoostCurve(finish) * (1f - blend)) + exit * blend;
            quickBoostTimer = Math.Max(0f, quickBoostTimer - active);
            if (quickBoostTimer > 0.000001f) return step;

            quickBoostTimer = 0f;
            ended = true;
            brakingAfterBoost = true;
            planarVelocity = exit;
            // The dash finished part-way through this frame: the rest of the frame is walking.
            float remainder = deltaTime - active;
            if (remainder > 0f)
            {
                UpdatePlanarVelocity(sprint, requested, remainder);
                step = step + planarVelocity * remainder;
            }
            return step;
        }

        // Unity's boostIntegral / exitIntegral: running areas under the dash's speed curve (with the
        // exit blend taken out) and under the exit blend, from progress 0 to 1 in 128 slices. Built
        // once per press, so each frame's share is two lookups instead of a fresh integral.
        const int BoostIntegrationSteps = 128;
        readonly float[] boostIntegral = new float[BoostIntegrationSteps + 1];
        readonly float[] exitIntegral = new float[BoostIntegrationSteps + 1];

        void RebuildBoostIntegral()
        {
            boostIntegral[0] = exitIntegral[0] = 0f;
            float previousBlend = ExitBlend(0f);
            float previous = BoostCurve(0f) * (1f - previousBlend);
            for (int i = 1; i <= BoostIntegrationSteps; i++)
            {
                float progress = i / (float)BoostIntegrationSteps;
                float blend = ExitBlend(progress);
                float speed = BoostCurve(progress) * (1f - blend);
                // Trapezoid rule: each slice's area is its width times the average of its two edges.
                boostIntegral[i] = boostIntegral[i - 1] + (previous + speed) * (0.5f / BoostIntegrationSteps);
                exitIntegral[i] = exitIntegral[i - 1] + (previousBlend + blend) * (0.5f / BoostIntegrationSteps);
                previous = speed;
                previousBlend = blend;
            }
        }

        // The running area at any progress: straight-line between the two nearest slices.
        static float IntegralAt(float[] samples, float progress)
        {
            float position = MechMath.Clamp01(progress) * BoostIntegrationSteps;
            int index = Math.Min(BoostIntegrationSteps - 1, (int)Math.Floor(position));
            return samples[index] + (samples[index + 1] - samples[index]) * (position - index);
        }

        void UpdatePlanarVelocity(bool sprint, Vector3 direction, float deltaTime)
        {
            float accel = acceleration, decel = deceleration;
            if (brakingAfterBoost)
            {
                // Recover movement control promptly after a dash; normal tuning resumes at the target.
                accel = Math.Max(accel, boostStopDeceleration);
                decel = Math.Max(decel, boostStopDeceleration);
            }
            Vector3 desired = direction * (sprint ? RunSpeed : WalkSpeed);
            float rate = MechMath.SqrLength(desired) > MechMath.SqrLength(planarVelocity)
                ? (sprint ? boostAcceleration : accel) : decel;
            planarVelocity = MechMath.MoveTowards(planarVelocity, desired, rate * deltaTime);
            if (MechMath.SqrLength(planarVelocity - desired) < 0.0001f)
                brakingAfterBoost = false;
        }

        void UpdateFacing(Vector3 moveDirection, bool hasMove, Vector3 cameraForward, float deltaTime)
        {
            Vector3 facing = IsQuickBoosting ? quickBoostDirection
                           : !hasMove ? Vector3.Zero
                           : faceCameraDirection ? cameraForward : moveDirection;
            // Hard lock turns the whole mech to the target (Unity: UpdateFacing).
            if (Targeting != null && Targeting.IsHardLocked)
                facing = MechMath.Flat(Targeting.CurrentTarget.AimPosition - Transform.WorldPosition);
            if (MechMath.SqrLength(facing) < 0.001f) return;
            Quaternion target = Quaternion.LookRotation(facing.Normalized, Vector3.Up);
            Transform.WorldRotation = Quaternion.Slerp(Transform.WorldRotation, target,
                                                       MechMath.Damp(rotationSharpness, deltaTime));
        }

        // Unity's quickBoostCurve keys (0,.95) (.1,1) (.3,.95) (.5,.75) (.75,.4) (1,0), linearly joined.
        static readonly float[] CurveTimes  = { 0f, .1f, .3f, .5f, .75f, 1f };
        static readonly float[] CurveValues = { .95f, 1f, .95f, .75f, .4f, 0f };
        static float BoostCurve(float t)
        {
            t = MechMath.Clamp01(t);
            for (int i = 1; i < CurveTimes.Length; i++)
                if (t <= CurveTimes[i])
                    return MechMath.Lerp(CurveValues[i - 1], CurveValues[i], MechMath.InverseLerp(CurveTimes[i - 1], CurveTimes[i], t));
            return 0f;
        }
        float ExitBlend(float progress)
        {
            return MechMath.SmoothStep01(MechMath.InverseLerp(MechMath.Clamp(quickBoostExitBlendStart, .5f, .99f), 1f, progress));
        }

        void GetCameraAxes(out Vector3 forward, out Vector3 right)
        {
            if (gameplayCamera != null)
            {
                // The dash tilts the camera, which would skew its right; the pivot it hangs from stays level.
                Transform view = cameraTilt != 0f && pivot != null ? pivot.Transform : gameplayCamera.Entity.Transform;
                // From the camera's right, like the engine: a camera looking straight down still has a level right.
                right = MechMath.Flat(view.Right).Normalized;
                if (MechMath.SqrLength(right) > 0.001f)
                {
                    forward = Vector3.Cross(Vector3.Up, right).Normalized;
                    return;
                }
            }
            forward = MechMath.Flat(Transform.Forward).Normalized;
            if (MechMath.SqrLength(forward) < 0.001f) forward = new Vector3(0f, 0f, -1f);
            right = Vector3.Cross(forward, Vector3.Up).Normalized;
        }

        // Seconds since the last dash started; infinity = no pulse running. Infinity plus a
        // frame time stays infinity, so nothing has to switch the pulse off.
        float quickBoostFovAge = float.PositiveInfinity;

        // Unity's UpdateMovementFeedback. Its pulse curve has keys (0, 0) (0.2, 1) (1, 0) with flat
        // tangents, which is a smoothstep up and a smoothstep down, so SmoothStep01 is that curve
        // exactly. The pulse is timed from the press, not from the dash's own progress, and the FOV
        // is set directly (no damping), as Unity sets lens.FieldOfView.
        void UpdateFov(float deltaTime)
        {
            if (gameplayCamera == null || baseFov <= 0f) return;
            quickBoostFovAge += deltaTime;
            float rise = Math.Max(0.01f, quickBoostFovRiseTime);
            float recovery = Math.Max(0.01f, quickBoostFovRecoveryTime);
            float pulse = 0f;
            if (quickBoostFovAge < rise)
                pulse = MechMath.SmoothStep01(quickBoostFovAge / rise);
            else if (quickBoostFovAge < rise + recovery)
                pulse = 1f - MechMath.SmoothStep01((quickBoostFovAge - rise) / recovery);
            float fov = baseFov + pulse * quickBoostFovKick * CameraMotion;   // the options' Camera Motion: MechPlayer.DashCamera.cs
            if (Math.Abs(fov - gameplayCamera.FieldOfView) > 0.001f) gameplayCamera.FieldOfView = fov;
        }

        // Unity's MechLegAnimator poses. The legs' controller (Assets/Animation/Player/Mech Legs) reads
        // the Integer "Pose" with these values and the Float "Speed" (m/s, for the gait's playback rate).
        public enum LegPose { Neutral = 0, Locomotion = 1, Boost = 2, BoostStop = 3, Jump = 4 }
        public LegPose CurrentLegPose { get; private set; }
        readonly RollingBall legsBall = new RollingBall();
        readonly RunSwing runSwing = new RunSwing();   // the torso's arm swing while auto-running out of combat (RunSwing.cs)

        void UpdateLegsAnimation()
        {
            if (legsEntity == null)
            {
                legsEntity = string.IsNullOrEmpty(legsEntityName) ? null : Entity.FindChild(legsEntityName);
                if (legsEntity == null) return;
                legsAnimator = legsEntity.Animator;
                legsAudio = legsEntity.GetComponent<AudioSource>();
            }
            float dt = Time.DeltaTime;
            float speed = MechMath.Flat(Velocity).Length;
            bool boosting = IsQuickBoosting && !Health.IsDead;

            // ResolvePose: boost, then airborne, then moving / standing.
            LegPose next = boosting ? LegPose.Boost
                         : !IsGrounded ? LegPose.Jump
                         : speed > 0.1f && !Health.IsDead ? LegPose.Locomotion : LegPose.Neutral;
            // BoostStop: right after a boost on the ground, the brake plays out (or is cut short once
            // the player has been steering for movingStopDuration). A mech that runs on does not brake.
            if (CurrentLegPose == LegPose.BoostStop) legStopAge += dt;
            if (IsGrounded && !boosting)
            {
                if (legWasBoosting && boostStopDuration > 0f && !IsAutoRunning) { legStopAge = 0f; next = LegPose.BoostStop; }
                else if (CurrentLegPose == LegPose.BoostStop && legStopAge < boostStopDuration
                         && !(lastMoveInput && legStopAge >= movingStopDuration)) next = LegPose.BoostStop;
            }
            legWasBoosting = boosting;
            CurrentLegPose = next;

            bool ok = MechAnimation.Legs(legsAnimator, (int)next, speed, MechAnimation.Strafe(Velocity, Transform.Forward),
                                        MechAnimation.Ahead(Velocity, Transform.Forward));
            legsBall.Update(legsAnimator, Velocity, IsGrounded, dt);   // the ball legs' ball rolls with the ground (RollingBall.cs)
            // The arms swing with the stride while the mech auto-runs out of combat (22 Dec 2026): on legs that step (not
            // the ball), on the ground, with the torso free of any attack, Spin or power-up.
            bool swing = IsAutoRunning && next == LegPose.Locomotion && legsBall.Steps && !Health.IsDead && TorsoFreeForRunSwing();
            runSwing.Update(AnimatorOf(TorsoVisual()), legsAnimator, swing, MechAnimation.Strafe(Velocity, Transform.Forward),
                            MechAnimation.Ahead(Velocity, Transform.Forward), dt);
            if (!ok && !legsWarned) Log.Warning("MechPlayer: '" + legsEntityName + "' needs an AnimatedModel controller with an Integer 'Pose' and a Float 'Speed'.");
            legsWarned = !ok;

            UpdateMovementAudio(speed);
        }

        // Unity's MechMovementAudio: a looping leg sound while walking on the ground, pitched by speed.
        void UpdateMovementAudio(float speed)
        {
            if (legsAudio == null) return;
            bool walking = IsGrounded && !IsQuickBoosting && !Health.IsDead && speed > 0.1f && movementVolume > 0f;
            if (!walking) { if (legsAudio.IsPlaying) legsAudio.Stop(); return; }
            legsAudio.Loop = true;
            legsAudio.Volume = movementVolume;
            legsAudio.Pitch = MechMath.Clamp(speed / 6f, 0.65f, 1.6f);
            if (!legsAudio.IsPlaying) legsAudio.Play();
        }

        // ---------------------------------------------------------------------------- //
        // Combat: MechPlayerInput attacks, MechCombat hits
        // ---------------------------------------------------------------------------- //

        /// <summary>Successful attacks and incoming damage end the uninterrupted walk.</summary>
        public void NotifyCombatAction()
        {
            uninterruptedMoveTime = 0f;
            IsAutoRunning = false;
            if (!IsQuickBoosting) planarVelocity = MechMath.ClampLength(planarVelocity, WalkSpeed);
            if (State == MechMovementState.GroundBoost) State = IsGrounded ? MechMovementState.Grounded : MechMovementState.Airborne;
        }

        void UpdateAttacks(bool gameplay, float now)
        {
            bool left = fireLeftAction.IsPressed(), right = fireRightAction.IsPressed();
            bool q = shoulderLeftAction.IsPressed(), e = shoulderRightAction.IsPressed();
            if (!gameplay || Input.IsPointerOverUI) { attacksArmed = false; bufferedMelee = null; return; }
            // The click that captures the mouse must not also attack: arm once everything is released.
            if (!attacksArmed) { attacksArmed = !left && !right && !q && !e; return; }
            // During a hit stop nothing starts (Unity's MechCombat.TryAttack), but a sword, mace or axe press is still kept.
            bool stopped = MechHitStop.BlocksNewActions(Entity);
            if (!stopped) UpdateBufferedMelee(now);   // an attack kept until the body was free (MechBodyAnimation.cs)
            foreach (var weapon in Weapons)
            {
                if (weapon == null) continue;
                InputAction attack = AttackAction(weapon.Socket);   // MechPlayerInput.cs
                if (attack == null) continue;
                bool pressed = attack.WasPressedThisFrame();
                bool requested = pressed || (weapon.RepeatWhileHeld && !stopped && attack.IsPressed() && !YieldsToKeptPress(weapon));
                if (requested) TryUseWeapon(weapon, now, true, pressed);
            }
        }

        // buffer: an attack that must wait for the body (MechBodyAnimation.cs) is kept and started when it is
        // free. False when it is that kept attack being started. pressed: the button went down this frame (BufferMelee).
        internal bool TryUseWeapon(MechWeapon weapon, float now, bool buffer = true, bool pressed = false)
        {
            if (!IsStillEquipped(weapon) || Health.IsDead) return false;
            if (MechHitStop.BlocksNewActions(Entity))
            {
                // A sword, mace or axe press during a hit stop is kept, like one during a swing: a combo's own hit
                // stops it, and a press lost here could let the combo go (UpdateBufferedMelee starts it after).
                if (buffer && IsBodyMoveWeapon(weapon)) BufferMelee(weapon, pressed);
                return false;
            }
            // No melee in a dash or just after it (MechPlayer.DashAttacks.cs). The click is kept from the last frame it was
            // pressed, not the first: of two clicks in a dash, the later one is the one that still counts at its end.
            if (weapon.IsMelee && DashBlocksMelee)
            {
                if (buffer) { BufferMelee(weapon, pressed); bufferedMeleeAt = bodyClock; }
                return false;
            }
            // An assisted swing or a punch sequence occupies the mech's melee attack slot.
            if (weapon.IsMelee && (meleeWeapon != null || punchWeapon != null)) return false;
            // One body move at a time: a sword, mace or axe attack waits for the body's current move to reach its
            // cancel frame, from either arm, so it cannot cut a swing whose hit is still to land.
            if (IsBodyMoveWeapon(weapon) && (BodyMoveBlocks(weapon) || weapon.CooldownRemaining(now) > 0f))
            {
                if (buffer) BufferMelee(weapon, pressed);
                return false;
            }

            // The weapon's mechanics (Weapons/Mechanics.cs) decide the shots per attack, the rounds
            // it costs and whether it needs a target in range (the tentacles, the Tesla coil).
            int shotCount = WeaponMechanic.ShotsFor(weapon);
            MechCombatTargets.Target specialTarget = null;
            if (WeaponMechanic.AnyNeedsTarget(weapon.Def))
            {
                specialTarget = FindWeaponTarget(Transform.WorldPosition + Vector3.Up * .5f,
                    weapon.Def.Range, Targeting.CurrentTarget, null);
                if (specialTarget == null) return false;
            }
            if (!weapon.TryAttack(now, WeaponMechanic.AmmoFor(weapon, shotCount))) return false;

            NotifyCombatAction();
            NoteRangedAttack(weapon, now);   // a dash now keeps the model's facing (MechPlayer.DashAttacks.cs)
            MechPart mounted = mountedParts[(int)weapon.Socket];
            hitSoundPart = mounted;   // this attack's hits play its hit sound (ConfirmHit), once
            hitSoundAttack = mounted != null ? mounted.BeginAttack() : 0;
            if (weapon.Def.Attack == MechAttackType.Special) UseSpecialWeapon(weapon, specialTarget, now);
            else ResolveHit(weapon, shotCount);
            hitSoundPart = null;
            if (mounted != null) mounted.PlayAttack();
            StartShake(mounted);
            ResetWeaponIdle();
            WeaponFired?.Invoke(weapon);
            AnimateBodyAttack(weapon, mounted, now);   // MechBodyAnimation.cs
            return true;
        }

        // Free aim (Unity's AimSolver): the point a weapon of this range aims at. The selected enemy's aim point
        // (soft or hard lock) wins; else the point under the screen centre, or the screen-centre ray's end at the
        // range (counted from the mech). aimed / hit: what that ray found within reach. False with no camera.
        // The shot (ResolveHit) and the barrel that follows the crosshair (MechWeaponAim.cs) both aim here.
        bool FreeAimPoint(float range, out Vector3 aimPoint, out bool aimed, out RaycastHit hit)
        {
            aimPoint = Vector3.Zero; aimed = false; hit = default(RaycastHit);
            Ray ray;
            if (gameplayCamera == null || !gameplayCamera.ViewportPointToRay(new Vector2(0.5f, 0.5f), out ray)) return false;
            float cameraToMech = (Transform.WorldPosition - ray.Origin).Length;
            float reach = range + cameraToMech;
            aimed = cameraObstacles.Look(ray.Origin, ray.Direction, out hit, reach, LayerMask.All, Transform.WorldPosition, Entity);   // not at a trunk behind the mech
            aimPoint = aimed ? hit.Point : ray.Origin + ray.Direction.Normalized * reach;
            if (Targeting != null && Targeting.CurrentTarget != null) aimPoint = Targeting.CurrentTarget.AimPosition;
            return true;
        }

        void ResolveHit(MechWeapon weapon, int shotCount)
        {
            Vector3 origin = Transform.WorldPosition;
            if (weapon.IsMelee) { QueueMelee(weapon); return; }   // lands on the clip's hit frame: MechBodyAnimation.cs
            if (BeginAxeThrow(weapon)) return;                    // the throwing axe flies out and back: MechAxeBoomerang.cs

            // Free aim (Unity's AimSolver): the selected enemy, else the point under the screen centre, or the ray's end at range.
            Vector3 aimPoint; bool aimed; RaycastHit hit;
            if (!FreeAimPoint(weapon.Def.Range, out aimPoint, out aimed, out hit)) return;

            // RangedAttack.Fire: a straight projectile from the part's muzzle toward the aim point.
            MechPart part = mountedParts[(int)weapon.Socket];
            if (part != null && part.projectile != null)
            {
                // The part's muzzle, else MechCombat.muzzleOffset in the mech's frame.
                Vector3 forward = MechMath.Flat(Transform.Forward).Normalized;
                Vector3 side = Vector3.Cross(forward, Vector3.Up).Normalized;
                Vector3 muzzle = part.HasMuzzle ? part.MuzzlePosition
                    : origin + (side * muzzleOffsetX + Vector3.Up * muzzleOffsetY + forward * muzzleOffsetZ) * unityScale;
                // An arm weapon hangs at the mech's side with its muzzle near the ground, and a shot from
                // down there skims the terrain and dies on the first bump. Shots leave no lower than this.
                float lowest = origin.Y + armMuzzleMinHeight;
                if ((weapon.Socket == MechSocket.ArmL || weapon.Socket == MechSocket.ArmR) && muzzle.Y < lowest)
                    muzzle = new Vector3(muzzle.X, lowest, muzzle.Z);
                Vector3 direction = (aimPoint - muzzle).Normalized;
                if (MechMath.SqrLength(direction) < 0.0001f) direction = MechMath.Flat(Transform.Forward).Normalized;
                if (FireWeaponProjectiles(weapon, part.projectile, muzzle, direction, aimPoint, shotCount)) return;
                Log.Warning("MechPlayer: could not spawn " + weapon.Name + "'s projectile; using an instant hit.");
            }

            // No projectile prefab: an instant hit on what is under the screen centre. Same rule as a
            // projectile: full damage up to Range, nothing past it (the ray reaches from the camera,
            // so it can find something slightly beyond Range from the mech).
            if (!aimed) return;
            if ((hit.Point - origin).Length > weapon.Def.Range) return;
            float amp = DamageMultiplier;
            bool direct = MechCombatTargets.TryDamage(hit.Entity, weapon.Def.Damage * amp, origin);
            if (direct) ConfirmHit(MechCombatTargets.Owning(hit.Entity)?.Entity, MechHitKind.Projectile);

            // Splash: everyone else inside the radius takes the splash damage.
            if (weapon.Def.Attack != MechAttackType.Splash || weapon.Def.SplashRadius <= 0f) return;
            Entity directEntity = direct ? MechCombatTargets.Owning(hit.Entity)?.Entity : null;
            CombatHealth directHealth = directEntity != null ? CombatHealth.Find(directEntity) : null;
            int kills = directHealth != null && directHealth.IsDead ? 1 : 0;
            var targets = new List<MechCombatTargets.Target>(MechCombatTargets.All);
            foreach (var target in targets)
            {
                if (!target.Entity.IsAlive || (direct && IsHitEntity(target.Entity, hit.Entity))) continue;
                if ((target.Entity.Transform.WorldPosition - hit.Point).Length <= weapon.Def.SplashRadius + 0.5f)
                {
                    CombatHealth health = CombatHealth.Find(target.Entity);
                    bool wasDead = health != null && health.IsDead;
                    target.OnDamage(weapon.Def.SplashDamage * amp, origin);
                    if (!wasDead && health != null && health.IsDead) kills++;
                    ConfirmHit(target.Entity, MechHitKind.Blast);
                }
            }
            ConfirmExplosion(hit.Point, kills);
        }

        static bool IsHitEntity(Entity target, Entity hit)
        {
            for (Entity e = hit; e != null; e = e.Transform.Parent)
                if (MechCombatTargets.Same(e, target)) return true;
            return false;
        }

        // --- melee swing with reach assist (Unity's MeleeAttack) ------------------------------------ //
        // A swing at the current target that is just out of reach doesn't hit at once: the hit box
        // slides forward to it over meleeApproachDuration, then hits. Only the box moves, never the
        // mech, and the target and direction are fixed when the swing starts.
        MechWeapon meleeWeapon;                 // the swing waiting for its box to arrive, or null
        MechCombatTargets.Target meleeTarget;
        Vector3 meleeForward;
        float meleeDamage, meleeExtension, meleeApproachTime;
        float meleeCentreAhead;                 // this swing's hit box: how far ahead its middle is (MeleeCentreAhead, MechGroundImpact.cs)

        // landNow: the swing was timed to its clip's hit frame (MechBodyAnimation's pending hits). The reach assist then
        // reaches its target at once instead of sliding for meleeApproachDuration: the slide would land the damage and
        // the ground impact that long AFTER the weapon is seen to land (20 Dec 2026: "hit detection and particles
        // desynced" against a target just out of reach). The clip's wind-up has already been the wait.
        void StartMelee(MechWeapon weapon, Vector3 origin, bool landNow = false)
        {
            // Fixed at the swing's start, as Unity's strikeDamage / StrikeRotation: a Damage Amp running
            // out, or the mech turning, during the approach changes nothing.
            meleeDamage = weapon.Def.Damage * DamageMultiplier * SwingDamageScale;   // Unity's MeleeAttack: x DamageModifiers.Total; x the swing's own percent
            meleeForward = MechMath.Flat(Transform.Forward).Normalized;
            if (weapon.Def.MeleeWidth > 0f)
            {
                ResolveAuthoredMelee(weapon, origin, meleeForward, DamageMultiplier);
                foreach (WeaponMechanic mechanic in WeaponMechanic.Of(weapon.Def))   // the punchy arm's follow-up punches
                    mechanic.AfterMeleeSwing(this, weapon, meleeForward, DamageMultiplier);
                return;
            }
            // The mace's box (and its ground impact) is centred where its head lands, straight ahead; other weapons keep meleeCenterZ.
            meleeCentreAhead = MeleeCentreAhead(weapon, origin);
            meleeExtension = FindMeleeApproach(origin, meleeForward, out meleeTarget, meleeCentreAhead);
            if (meleeExtension > 0.01f && !landNow) { meleeWeapon = weapon; meleeApproachTime = 0f; return; }
            // On the hit frame: the box reaches as far as the slide would have; the ground breaks where the weapon lands.
            MeleeHit(meleeDamage, origin, meleeForward, landNow ? Math.Max(0f, meleeExtension) : 0f, meleeCentreAhead);
            PlayGroundImpact(weapon, origin, meleeForward, 0f, meleeCentreAhead);
        }

        // Each frame after movement (Unity's MeleeAttack.Tick). The swing is lost, hitting nothing,
        // if the target dies, the weapon is swapped off, or the mech dashes or leaves the ground.
        void UpdateMelee(float deltaTime)
        {
            if (meleeWeapon == null) return;
            bool targetGone = meleeTarget == null || !meleeTarget.Entity.IsAlive || !MechCombatTargets.All.Contains(meleeTarget);
            if (targetGone || socketWeapons[(int)meleeWeapon.Socket] != meleeWeapon || IsQuickBoosting || !IsGrounded)
            {
                meleeWeapon = null;
                return;
            }
            meleeApproachTime += deltaTime;
            if (meleeApproachTime < meleeApproachDuration) return;
            MechWeapon swing = meleeWeapon;
            meleeWeapon = null;
            // From where the mech is now (it may have walked a little), along the swing's own direction.
            UseHitSoundOf(swing);
            MeleeHit(meleeDamage, Transform.WorldPosition, meleeForward, meleeExtension, meleeCentreAhead);
            PlayGroundImpact(swing, Transform.WorldPosition, meleeForward, meleeExtension, meleeCentreAhead);
            hitSoundPart = null;
        }

        // Unity's FindApproach: how far the box must slide forward to reach the current target, or 0
        // for no assist. Uses the same target point as MeleeHit (its centre), so an assisted swing
        // can't miss on a technicality.
        float FindMeleeApproach(Vector3 origin, Vector3 forward, out MechCombatTargets.Target target, float centreAhead = -1f)
        {
            target = null;
            float k = unityScale;
            if (centreAhead < 0f) centreAhead = meleeCenterZ * k;   // the box's middle, metres ahead
            // No assist without a selected target, or while dashing or in the air (Unity's rules).
            if (maximumMeleeApproach <= 0f || maximumMeleeAssistAngle <= 0f || Targeting == null || Targeting.IsFreeAim
                || IsQuickBoosting || !IsGrounded) return 0f;
            MechCombatTargets.Target candidate = Targeting.CurrentTarget;
            if (candidate == null || !candidate.Entity.IsAlive) return 0f;

            Vector3 point = candidate.Entity.Transform.WorldPosition + Vector3.Up * 1f;
            Vector3 offset = point - origin;
            Vector3 flat = MechMath.Flat(offset);
            if (flat.Length < 1e-3f) return 0f;
            // The further off to the side, the less reach: the full metre straight ahead, none at 30 degrees.
            float angle = (float)(Math.Acos(MechMath.Clamp(Vector3.Dot(forward, flat.Normalized), -1f, 1f)) * 180.0 / Math.PI);
            if (angle >= maximumMeleeAssistAngle) return 0f;
            float budget = maximumMeleeApproach * k * (1f - angle / maximumMeleeAssistAngle);

            // Sliding the box forward only helps a target beside or above it if it is already
            // inside the box's width and height; then the gap is how far beyond its front face it is.
            Vector3 right = Vector3.Cross(forward, Vector3.Up).Normalized;
            if (Math.Abs(Vector3.Dot(offset, right)) > meleeSizeX * 0.5f * k * SwingWidthScale || Math.Abs(offset.Y) > meleeSizeY * 0.5f * k) return 0f;
            float gap = Vector3.Dot(offset, forward) - (centreAhead + meleeSizeZ * 0.5f * k);
            if (gap <= 0f || gap + 0.03f > budget) return 0f;     // already in reach, or too far for the assist

            // Never through a wall (Unity's LineBlocked / LimitApproach): a level collider between
            // the mech's chest (MechCombat.MeleeWallOrigin) and the target cancels the assist.
            Vector3 chest = origin + Vector3.Up * (muzzleOffsetY * k);
            Vector3 toTarget = point - chest;
            RaycastHit wall;
            if (Physics.Raycast(chest, toTarget.Normalized, out wall, toTarget.Length,
                                LayerMask.GetMask(PhysicsLayer.NonMoving), Entity)) return 0f;

            target = candidate;
            return gap + 0.03f;   // 3 cm past the face, so the centre is inside, not on the edge
        }

        // Unity's MeleeAttack box: MechCombat.meleeCenter / meleeSize in the mech's own frame (oriented
        // along forward), slid forward by extension (reach assist), each enemy damaged once per
        // swing. Targets count by their centre (feet + 1 m).
        void MeleeHit(float damage, Vector3 origin, Vector3 forward, float extension, float centreAhead = -1f)
        {
            Vector3 right = Vector3.Cross(forward, Vector3.Up).Normalized;
            float k = unityScale;
            if (centreAhead < 0f) centreAhead = meleeCenterZ * k;   // the box's middle, metres ahead
            runeArea = AttackArea.Ahead(origin, forward, centreAhead + extension + meleeSizeZ * 0.5f * k, meleeSizeX * 0.5f * k * SwingWidthScale);   // for a rune's cloud
            var targets = new List<MechCombatTargets.Target>(MechCombatTargets.All);
            foreach (var target in targets)
            {
                if (!target.Entity.IsAlive) continue;
                Vector3 offset = target.Entity.Transform.WorldPosition + Vector3.Up * 1f - origin;
                float side = Vector3.Dot(offset, right), up = offset.Y, ahead = Vector3.Dot(offset, forward);
                if (Math.Abs(side) > meleeSizeX * 0.5f * k * SwingWidthScale || Math.Abs(up) > meleeSizeY * 0.5f * k) continue;
                if (Math.Abs(ahead - (centreAhead + extension)) > meleeSizeZ * 0.5f * k) continue;
                if (!ApplyMeleeDamage(target, damage, origin, forward)) continue;
                LogSwingHit(target.Entity, damage);
                ConfirmHit(target.Entity, MechHitKind.Melee);
            }
            runeArea = null;
        }

        bool ApplyMeleeDamage(MechCombatTargets.Target target, float damage, Vector3 origin, Vector3 forward)
        {
            IMeleeHitReceiver enemy = meleePush ? CombatHealth.Find(target.Entity) as IMeleeHitReceiver : null;   // CombatContracts.cs
            if (enemy == null)
            {
                target.OnDamage(damage, origin);
                return true;
            }
            Vector3 push = forward * Math.Max(0f, SwingPushSpeed);   // meleeImpulseSpeed, or the swing's own Push
            Vector3 killLaunch = forward * Math.Max(0f, meleeKillImpulseSpeed) + Vector3.Up * Math.Max(0f, meleeKillLiftSpeed);
            return enemy.ApplyMeleeHit(damage, push, killLaunch, meleePushSeconds);
        }

        // --- MechWeaponIdle ---        // ------------------------------------------------------------------------------------ //
        // After the mech stands still for weaponIdleDelay, one randomly chosen equipped weapon plays its
        // Neutral clip; the others hold its first frame. Moving, boosting or any weapon still attacking /
        // reloading (its cooldown running) resets it.
        float weaponIdleTime;
        MechPart idleWeapon;
        readonly Random idleRandom = new Random();

        void UpdateWeaponIdle(float deltaTime, float now)
        {
            bool stationary = IsGrounded && !IsQuickBoosting && !Health.IsDead
                              && MechMath.Flat(Velocity).Length < 0.05f && Math.Abs(Velocity.Y) < 0.05f;
            bool busy = false;
            foreach (var weapon in Weapons) if (weapon != null && weapon.IsCoolingDown(now)) busy = true;
            if (!stationary || busy) { ResetWeaponIdle(); return; }
            weaponIdleTime += deltaTime;
            if (weaponIdleTime < weaponIdleDelay || idleWeapon != null) return;
            int candidates = 0;
            foreach (var weapon in Weapons)
            {
                MechPart part = weapon != null ? mountedParts[(int)weapon.Socket] : null;
                if (part == null || !part.CanAnimate) continue;
                if (idleRandom.Next(++candidates) == 0) idleWeapon = part;   // reservoir sampling, as Unity
            }
            if (idleWeapon != null) idleWeapon.SetIdle(true);
        }

        void ResetWeaponIdle()
        {
            weaponIdleTime = 0f;
            if (idleWeapon != null) idleWeapon.SetIdle(false);
            idleWeapon = null;
        }

        // --- camera obstacles (CameraControlThirdPerson "Obstacle Avoidance", MechCameraObstacles) --- //
        public bool avoidObstacles = true;
        public float cameraRadius = 0.35f;          // minimum clearance from walls (grows to protect the near plane)
        public float obstacleReturnDamping = 0.25f; // seconds to ease back out once the wall is out of the way
        readonly MechCameraObstacles cameraObstacles = new MechCameraObstacles();

        // --- camera shake: firing (WeaponVisualSettings.firingShake / firingShakeDuration) ---------- //
        // Unity's QuickDashFeedback and CombatFeedback impulses, played as the same fading wobble as
        // the firing shake: strength in Unity metres (x unityScale), then seconds.
        public float dashStartShake = 0.035f;       // every accepted dash
        public float dashStartShakeDuration = 0.07f;
        public float dashStopShake = 0.018f;        // a dash that ends on the ground (not one landing as it ends)
        public float dashStopShakeDuration = 0.06f;
        public float damageShake = 0.16f;           // the mech takes damage
        public float damageShakeDuration = 0.24f;
        // CombatFeedback "Confirmed hits": one of the mech's attacks lands (x1.15 if it killed),
        // at most once per hitShakeInterval so a shotgun or a splash doesn't stack shakes.
        public float hitShake = 0.12f;
        public float hitShakeDuration = 0.14f;
        public float hitShakeInterval = 0.06f;
        // CombatFeedback "Impact Impulse": one of the mech's splash shots bursts. Full strength on
        // top of the mech, fading to nothing at explosionShakeRange metres; +20% per extra kill (up to 3).
        public float explosionShake = 0.09f;
        public float explosionShakeDuration = 0.14f;
        public float explosionShakeRange = 45f;

        // --- hit stop (CombatFeedback "Confirmed hits and actor hitstop"; MechHitStop) ---------------- //
        public bool hitStop = true;
        public float meleeHitStop = 0.07f;          // seconds: one of the mech's melee swings lands
        public float projectileHitStop = 0.035f;    // a shot hits a target directly
        public float blastHitStop = 0.085f;         // a splash catches a target
        public float damageHitStop = 0.08f;         // the mech takes damage
        bool hitStopDash;                           // a dash pressed during a stop, done the frame it ends

        /// <summary>
        /// One of the mech's attacks landed on victim (Unity's CombatFeedback.OnConfirmedHit): the mech
        /// stops for that kind's hit stop. MechProjectile calls it too, for shots and splashes.
        /// </summary>
        public void ConfirmHit(Entity victim, MechHitKind kind, MechPart soundPart = null, int soundAttack = 0, bool withHitStop = true)
        {
            float now = Time.ElapsedTime;
            // The weapon's hit sound, 3D at the victim. A projectile passes the part that fired it;
            // everything else is resolved while hitSoundPart is set. MechPart plays it once per attack.
            MechPart part = soundPart ?? hitSoundPart;
            int attack = soundPart != null ? soundAttack : hitSoundAttack;
            if (part != null && victim != null && victim.IsAlive)
                part.PlayHitSound(victim.Transform.WorldPosition + Vector3.Up * 1f, attack);

            if (victim != null && now >= nextHitShake)
            {
                CombatHealth health = CombatHealth.Find(victim);
                StartShake(hitShake * SwingShakeScale * (health != null && health.IsDead ? 1.15f : 1f), hitShakeDuration);
                nextHitShake = now + Math.Max(0f, hitShakeInterval);
            }
            NoteRuneHit(part, victim);   // the weapon's rune, if it has one (MechPlayer.Progress.cs)
            if (!hitStop || !withHitStop) return;   // withHitStop false: the Spinner's Spin, whose hits come several a second
            float seconds = kind == MechHitKind.Melee ? (hitSwing != null ? hitSwing.Freeze : meleeHitStop)
                          : kind == MechHitKind.Blast ? blastHitStop : projectileHitStop;
            MechHitStop.Request(Entity, seconds);
            MechHitStop.Request(victim, seconds);   // and the victim (refused if the hit killed it)
        }

        float nextHitShake;

        // The attack being resolved right now, for its hit sound: set around TryUseWeapon's hits
        // and around the delayed ones (assisted swing, punches, rock sweep). Null otherwise.
        MechPart hitSoundPart;
        int hitSoundAttack;

        // A delayed hit belongs to weapon's last attack: that part's current attack number (the
        // melee slot / sweep keeps the weapon from attacking again before the hit).
        void UseHitSoundOf(MechWeapon weapon)
        {
            hitSoundPart = weapon != null ? mountedParts[(int)weapon.Socket] : null;
            hitSoundAttack = hitSoundPart != null ? hitSoundPart.AttackCount : 0;
        }

        /// <summary>
        /// One of the mech's splash shots burst at point, killing "kills" targets (Unity's
        /// CombatFeedback.PlayImpact camera impulse). Weaker the further away it is.
        /// </summary>
        public void ConfirmExplosion(Vector3 point, int kills)
        {
            float range = Math.Max(1f, explosionShakeRange);
            float proximity = MechMath.Clamp01(1f - (point - Transform.WorldPosition).Length / range);
            float strength = Math.Min(0.2f, explosionShake * (1f + Math.Max(0, Math.Min(kills - 1, 3)) * 0.2f));
            StartShake(strength * proximity, explosionShakeDuration);
        }

        /// <summary>
        /// An enemy's melee hit landed on the mech (Unity's CombatFeedback: not a projectile): the
        /// attacker stops for damageHitStop too. The mech's own stop comes from Health.Damaged.
        /// </summary>
        public void ConfirmHurtBy(Entity attacker)
        {
            if (hitStop) MechHitStop.Request(attacker, damageHitStop);
        }
        float shakeAmplitude, shakeDuration, shakeTime;
        Vector3 cameraRest;
        bool cameraRestKnown;

        void StartShake(MechPart part)
        {
            if (part != null) StartShake(part.firingShake, part.firingShakeDuration);
        }

        // Every shake goes through here: strength in Unity metres, then seconds. A new shake takes
        // over only if it is at least as strong as what is left of the running one (which fades),
        // so a small dash dip never cuts a big damage shake short.
        void StartShake(float strength, float duration)
        {
            if (strength <= 0f) return;
            float amplitude = strength * unityScale;
            float left = shakeAmplitude * (shakeDuration > 0f ? shakeTime / shakeDuration : 0f);
            if (amplitude < left) return;
            shakeAmplitude = amplitude;
            shakeDuration = shakeTime = Math.Max(0.01f, duration);
        }

        // The camera's local position each frame: its authored spot, pulled in front of any wall,
        // plus the firing shake. One function writes it, because both move the same transform and
        // the shake must wobble around the corrected spot, not the one inside the wall. After
        // UpdateLockCamera, which raises the pivot the casts start from.
        void PlaceCamera(float deltaTime)
        {
            if (gameplayCamera == null) return;
            Transform view = gameplayCamera.Entity.Transform;
            if (!cameraRestKnown) { cameraRest = view.Position; cameraRestRotation = view.Rotation; cameraRestKnown = true; }

            // Only for the third-person rig: a Camera under a CameraOrbit pivot.
            Vector3 rest = cameraRest;
            Entity rig = view.Parent;
            if (avoidObstacles && rig != null && rig.HasComponent<CameraOrbit>())
            {
                cameraObstacles.CameraRadius = cameraRadius;          // Inspector changes apply live
                cameraObstacles.ReturnDamping = obstacleReturnDamping;
                UseObstacleLook();                                    // MechPlayer.Obstacles.cs
                rest = cameraObstacles.Resolve(rig.Transform, cameraRest, gameplayCamera, Entity, deltaTime, RigScale);
            }

            FadeObstacles(rig, rest, deltaTime);   // MechPlayer.Obstacles.cs

            Vector3 shake = Vector3.Zero;
            if (shakeTime > 0f)
            {
                shakeTime = Math.Max(0f, shakeTime - deltaTime);
                float a = shakeAmplitude * (shakeTime / shakeDuration);
                shake = new Vector3((float)(idleRandom.NextDouble() * 2 - 1) * a,
                                    (float)(idleRandom.NextDouble() * 2 - 1) * a, 0f);
            }
            else shakeAmplitude = 0f;
            view.Position = rest + shake;
            UpdateDashTilt(view, deltaTime);   // MechPlayer.DashCamera.cs
        }

        // --- abilities (Unity main's MechAbilities) ---------------------------------------- //
        // One switch on MechAbilityKind instead of Unity's effect classes: three abilities, and
        // the effects need MechPlayer's own body and health anyway.

        // Unity's MechAbilities.Request. Refused, without spending the cooldown, when the socket has
        // no ability, it is still running or cooling down (ConfirmActivation), or it cannot start
        // here: Jump needs the ground. body.IsGrounded is read directly because this runs before
        // Tick refreshes IsGrounded this frame.
        void RequestAbility(MechSocket socket, float now)
        {
            foreach (var ability in Abilities)
            {
                if (ability == null || ability.Socket != socket) continue;
                if (ability.Kind == MechAbilityKind.Jump && !body.IsGrounded) return;
                if (!ability.ConfirmActivation(now))
                {
                    PlaySound2D(abilityNotReadySound, abilityNotReadyVolume);
                    return;
                }
                // Jump is instant: the engine's own jump, Power golem lengths high. Heal and Damage
                // Amp just run for their duration (UpdateAbilities, DamageMultiplier).
                if (ability.Kind == MechAbilityKind.Jump)
                {
                    body.Jump(ability.Power * PartData.MetresPerGolem);
                    PlaySound2D(jumpSound, jumpVolume);
                }
                if (ability.Kind == MechAbilityKind.Heal) PlaySound2D(healSound, healVolume);
                if (ability.Kind == MechAbilityKind.DamageAmp) PlaySound2D(damageAmpSound, damageAmpVolume);
                if (ability.Kind == MechAbilityKind.Spin) PlaySound2D(damageAmpSound, damageAmpVolume);   // no sound of its own yet
                StartSetAbility(ability);   // SpeedBoost, Dome (MechSetAbilities.cs)
                if (AbilityActivated != null) AbilityActivated(ability);
                return;
            }
        }

        // Unity's ITickingAbilityEffect: Heal restores Power % of maximum health per second while
        // it runs. The other kinds need nothing per frame.
        // Also the ready sound: an ability that was cooling down last frame and isn't now. Compared
        // by object, so swapping to a different part (a fresh, ready ability) plays nothing.
        void UpdateAbilities(float deltaTime, float now)
        {
            for (int i = 0; i < Abilities.Length; i++)
            {
                MechAbility ability = Abilities[i];
                if (ability != null && ability.Kind == MechAbilityKind.Heal && ability.IsActive(now))
                    Health.Heal(Health.Maximum * ability.Power / 100f * deltaTime);
                bool cooling = ability != null && ability.IsCoolingDown(now);
                if (ability != null && ability == coolingAbilities[i] && !cooling)
                    PlaySound2D(abilityReadySound, abilityReadyVolume);
                coolingAbilities[i] = cooling ? ability : null;
            }
            UpdateBodyAnimation(now);   // the Spinner's Spin and mace combo: MechBodyAnimation.cs
        }

        readonly MechAbility[] coolingAbilities = new MechAbility[MechLoadout.AbilitySockets.Length];   // per ability socket: cooling down last frame

        /// <summary>
        /// Weapon damage scale right now: x (1 + Power %) for each running Damage Amp, multiplied
        /// together (Unity: DamageModifiers.Total), on top of the Attack bonuses (MechStats). 1 with neither.
        /// </summary>
        public float DamageMultiplier
        {
            get
            {
                float now = Time.ElapsedTime, total = MechStats.Apply(MechStat.Attack, 1f);   // the bonuses from levels and the like
                foreach (var ability in Abilities)
                    if (ability != null && ability.Kind == MechAbilityKind.DamageAmp && ability.IsActive(now))
                        total *= 1f + ability.Power / 100f;
                return total;
            }
        }

        // --- player sounds -------------------------------------------------------------- //

        // Plays clip once at the mech, 2D (SpatialBlend 0) on the SFX bus, through a temporary
        // Audio.PlayClipAtPoint entity (removed when the sound ends). Returns it, or null when the
        // slot is empty or the volume is 0.
        Entity PlaySound2D(AudioClip clip, float volume)
        {
            if (clip == null || volume <= 0f) return null;
            Entity voice = Audio.PlayClipAtPoint(clip, Entity.Transform.WorldPosition, MechMath.Clamp01(volume), AudioBus.SFX);
            if (voice != null) voice.AudioSource.SpatialBlend = 0f;   // set before the audio system starts it (later this frame)
            return voice;
        }

        // Low health: loops while alive at or below lowHealthLoopThreshold; stops when healed above
        // it, on death (also Health.Died) and when the mech is removed.
        int lastDamagedSound = -1;
        float nextDamagedSound;

        // Health.Damaged: a random filled damagedSound slot, not the last one played (when there is
        // another), at most once per damagedSoundInterval. Damaged runs before Died, so IsDead here
        // means this hit killed: the death sound has it.
        void PlayDamagedSound()
        {
            float now = Time.ElapsedTime;
            if (Health.IsDead || now < nextDamagedSound) return;
            AudioClip[] slots = { damagedSound1, damagedSound2, damagedSound3 };
            var choices = new List<int>(3);
            for (int i = 0; i < slots.Length; i++) if (slots[i] != null && i != lastDamagedSound) choices.Add(i);
            if (choices.Count == 0 && lastDamagedSound >= 0 && slots[lastDamagedSound] != null) choices.Add(lastDamagedSound);
            if (choices.Count == 0) return;
            lastDamagedSound = choices[idleRandom.Next(choices.Count)];
            nextDamagedSound = now + Math.Max(0f, damagedSoundInterval);
            PlaySound2D(slots[lastDamagedSound], damagedVolume);
        }

        void UpdateLowHealthLoop()
        {
            bool low = !Health.IsDead && Health.Normalized <= lowHealthLoopThreshold;
            bool playing = lowHealthVoice != null && lowHealthVoice.IsAlive;
            if (low && !playing)
            {
                lowHealthVoice = PlaySound2D(lowHealthLoop, lowHealthVolume);
                if (lowHealthVoice != null) lowHealthVoice.AudioSource.Loop = true;
            }
            else if (!low && playing) StopLowHealthLoop();
        }

        // Target lock: compared once a frame after Targeting.Update, so a target that dies and is
        // replaced in the same frame plays one lock-on (the new enemy), not a lock-off as well.
        MechCombatTargets.Target lockSoundTarget;

        void UpdateLockSound()
        {
            MechCombatTargets.Target locked = Targeting.IsHardLockMode ? Targeting.CurrentTarget : null;
            if (ReferenceEquals(locked, lockSoundTarget)) return;
            if (locked != null) PlaySound2D(lockOnSound, lockOnVolume);
            else PlaySound2D(lockOffSound, lockOffVolume);
            lockSoundTarget = locked;
        }

        void StopLowHealthLoop()
        {
            if (lowHealthVoice != null && lowHealthVoice.IsAlive) lowHealthVoice.AudioSource.Stop();
            lowHealthVoice = null;
        }

        void UpdateDebugKeys()
        {
            // The Debug map is on only inside the editor, so these do nothing in the built game.
            if (debugDamageAction.WasPressedThisFrame()) Health.ApplyDamage(debugDamage);
            if (debugHealAction.WasPressedThisFrame())
            {
                bool wasDead = Health.IsDead;
                Health.Refill();
                if (wasDead && !Health.IsDead) ShowBodyAfterCorpse();   // revived: the mech shows again, and can break again
            }
        }
    }
}
