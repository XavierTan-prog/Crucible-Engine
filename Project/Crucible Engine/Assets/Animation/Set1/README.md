# Set 1 animation controllers

Written by `Tools/make_controllers.py`. Naming: `AC_` + the model's file name, so `AC_LEGS_Biped` drives `LEGS_Biped.glb`. Change a controller in the script OR in the Animator panel, not both: the panel shows a notice on a file the script wrote, a Save there makes it yours, and the script then leaves it alone (`--force` writes over it). Run the script again after every model re-export (controllers store clip numbers, and the numbers move when a model gains a clip; each state also names its clip, which the engine uses first).

Scripts only set parameters (`SetTrigger`, `SetBool`, `SetInteger`, `SetFloat`). A part that does not have a parameter returns false and ignores it, so the same calls can be sent to legs, torso, head and weapon alike.

## A melee hit

1. On every body part (legs, torso, head): `SetInteger("Weapon", 1 sword / 2 mace / 3 axe)`, `SetInteger("Side", 0 left / 1 right)`, `SetInteger("Combo", 1..3)`, then `SetTrigger("Attack")`.
2. The part plays the attack, then its recovery, then goes back to idle by itself.
3. To chain, set the next `Combo` and fire `Attack` again. It cuts in at once, so wait for the clip's `cancel` marker (see `<MODEL>.clips.json`).
4. Only fire `Attack` with a Weapon the part knows (1, 2, 3). A trigger nothing answers stays set and goes off later.
5. The same goes for a blaster's `Fire` and `Spin`: they only start from idle, so one fired mid-attack waits and plays when the part is idle again. Call `ResetTrigger` if that is not wanted. `ShoulderFire` on the torsos plays at once, on top of whatever the torso does: its recoil is on the torso's `Recoil` layer (animation plan step 6).

Mace on the Specialist: Combo 1 = slam 1, 2 = slam 2, 3 = slam 1 again straight after slam 2 (so loop 2, 3, 2, 3...). Mace on the Spinner: fire `Attack` once and hold `AttackHeld` true; it hits once a second until `AttackHeld` goes false.

## AC_LEGS_Biped

Model: `LEGS_Biped.glb`. Legs. Pose and Speed are what MechPlayer sends, as with the old "Mech Legs" controller, but the cycle plays slower for the same speed (see the tiers in make_controllers.py); the rest is new.

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `Pose` | Integer | 0 | 0 stand, 1 move, 2 boost, 3 boost stop, 4 in the air (MechPlayer.LegPose) |
| `Speed` | Float | 0.0 | ground speed in m/s; picks how fast the jog plays |
| `Strafe` | Float | 0.0 | above 0.6 = moving left, below -0.6 = moving right, else forward |
| `Attack` | Trigger |  | start the melee move chosen by Weapon / Combo / Side |
| `Weapon` | Integer | 0 | 1 = sword, 2 = mace, 3 = throwing axe |
| `Combo` | Integer | 1 | which hit of the combo: 1, 2 or 3 |
| `Side` | Integer | 0 | which arm holds the weapon: 0 = left, 1 = right |
| `PowerUp` | Trigger |  | play the power-up clip once |
| `Forward` | Float | 1.0 | +1 moving straight ahead, -1 straight back, 0 sideways (MechAnimation.Ahead); 1 when standing |
| `AttackSpeed` | Float | 1.0 | x the speed of every melee state (1 = as authored): an attack-speed buff |

States: Neutral, Locomotion, Strafe Left, Strafe Right, Backward, Back Left, Back Right, Boost, BoostStop, Jump, PowerUp, SwordSlash1_Attack_L, SwordSlash1_Recover_L, SwordSlash2_Attack_L, SwordSlash2_Recover_L, SwordThrust3_Attack_L, SwordThrust3_Recover_L, MaceSlam1_Attack_L, MaceSlam1_Recover_L, MaceSlam2_Attack_L, MaceSlam2_Recover_L, MaceSlam1_AttackChain_L, AxeThrow_L, SwordSlash1_Attack_R, SwordSlash1_Recover_R, SwordSlash2_Attack_R, SwordSlash2_Recover_R, SwordThrust3_Attack_R, SwordThrust3_Recover_R, MaceSlam1_Attack_R, MaceSlam1_Recover_R, MaceSlam2_Attack_R, MaceSlam2_Recover_R, MaceSlam1_AttackChain_R, AxeThrow_R.

## AC_LEGS_Ball

Model: `LEGS_Ball.glb`. Legs (ball). As AC_LEGS_Biped, but the lean goes by Forward: ahead (Forward above 0.3) leans forward, sideways (between -0.3 and 0.3) strafes, backwards (below -0.3) leans back. The ball rolls by RollingBall.cs.

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `Pose` | Integer | 0 | 0 stand, 1 move, 2 boost, 3 boost stop, 4 in the air (MechPlayer.LegPose) |
| `Speed` | Float | 0.0 | ground speed in m/s; picks how fast the jog plays |
| `Strafe` | Float | 0.0 | above 0.6 = moving left, below -0.6 = moving right, else forward |
| `Attack` | Trigger |  | start the melee move chosen by Weapon / Combo / Side |
| `Weapon` | Integer | 0 | 1 = sword, 2 = mace, 3 = throwing axe |
| `Combo` | Integer | 1 | which hit of the combo: 1, 2 or 3 |
| `Side` | Integer | 0 | which arm holds the weapon: 0 = left, 1 = right |
| `PowerUp` | Trigger |  | play the power-up clip once |
| `Forward` | Float | 1.0 | +1 moving straight ahead, -1 straight back, 0 sideways (MechAnimation.Ahead); 1 when standing |
| `AttackSpeed` | Float | 1.0 | x the speed of every melee state (1 = as authored): an attack-speed buff |

States: Neutral, Locomotion, Strafe Left, Strafe Right, Backward, Boost, BoostStop, Jump, PowerUp, SwordSlash1_Attack_L, SwordSlash1_Recover_L, SwordSlash2_Attack_L, SwordSlash2_Recover_L, SwordThrust3_Attack_L, SwordThrust3_Recover_L, MaceSlam1_Attack_L, MaceSlam1_Recover_L, MaceSlam2_Attack_L, MaceSlam2_Recover_L, MaceSlam1_AttackChain_L, AxeThrow_L, SwordSlash1_Attack_R, SwordSlash1_Recover_R, SwordSlash2_Attack_R, SwordSlash2_Recover_R, SwordThrust3_Attack_R, SwordThrust3_Recover_R, MaceSlam1_Attack_R, MaceSlam1_Recover_R, MaceSlam2_Attack_R, MaceSlam2_Recover_R, MaceSlam1_AttackChain_R, AxeThrow_R.

## AC_TORSO_Specialist

Model: `TORSO_Specialist.glb`. Specialist torso.

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `Attack` | Trigger |  | start the melee move chosen by Weapon / Combo / Side |
| `Weapon` | Integer | 0 | 1 = sword, 2 = mace, 3 = throwing axe |
| `Combo` | Integer | 1 | which hit of the combo: 1, 2 or 3; 4 and 5 = the hits of the finishers (sword and mace); 6 to 9 = the four clicks of two swords, Side is the arm that leads; 10 = two maces on the Spinner |
| `Side` | Integer | 0 | which arm holds the weapon: 0 = left, 1 = right |
| `ShoulderFire` | Trigger |  | recoil when the shoulder weapon fires |
| `ShoulderSide` | Integer | 0 | which shoulder fired: 0 = left, 1 = right |
| `PowerUp` | Trigger |  | play the power-up clip once |
| `AttackSpeed` | Float | 1.0 | x the speed of every melee state (1 = as authored): an attack-speed buff |
| `RunPhase` | Float | 0.0 | run swing: the legs' place in their run cycle, 0..1 (0 = the left foot lands); RunSwing.cs sets it every frame |
| `Strafe` | Float | 0.0 | run swing: +1 = moving to the left, -1 = to the right (as the legs get it) |
| `Forward` | Float | 1.0 | run swing: +1 = moving ahead, -1 = backwards (as the legs get it) |

States: Idle, SwordSlash1_Attack_L, SwordSlash1_Recover_L, SwordSlash2_Attack_L, SwordSlash2_Recover_L, SwordThrust3_Attack_L, SwordThrust3_Recover_L, MaceSlam1_Attack_L, MaceSlam1_Recover_L, MaceSlam2_Attack_L, MaceSlam2_Recover_L, MaceSlam1_AttackChain_L, AxeThrow_L, MaceCrush_Attack_L, SwordSkewer_Attack_L, MaceBonk_Attack_L, SwordJabs_Attack_L, SwordHeavy_Attack_L, SwordWhirl_Attack_L, SwordTwinSpin_Attack_L, SwordSlash1_Attack_R, SwordSlash1_Recover_R, SwordSlash2_Attack_R, SwordSlash2_Recover_R, SwordThrust3_Attack_R, SwordThrust3_Recover_R, MaceSlam1_Attack_R, MaceSlam1_Recover_R, MaceSlam2_Attack_R, MaceSlam2_Recover_R, MaceSlam1_AttackChain_R, AxeThrow_R, MaceCrush_Attack_R, SwordSkewer_Attack_R, MaceBonk_Attack_R, SwordJabs_Attack_R, SwordHeavy_Attack_R, SwordWhirl_Attack_R, SwordTwinSpin_Attack_R, PowerUp.

Layer `RunSwing` (Override, weight 0, bones TorsoUpper, Shoulder.L, Shoulder.R, ArmUpper.L, ArmUpper.R): Forward, Back, Left, Right.

Layer `Recoil` (Additive, weight 1, bones TorsoLower, TorsoUpper, Shoulder.L, Shoulder.R): Empty, CannonFire_L, CannonFire_R.

## AC_HEAD_Specialist

Model: `HEAD_Specialist.glb`. Specialist head: follows the torso through every melee move.

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `Attack` | Trigger |  | start the melee move chosen by Weapon / Combo / Side |
| `Weapon` | Integer | 0 | 1 = sword, 2 = mace, 3 = throwing axe |
| `Combo` | Integer | 1 | which hit of the combo: 1, 2 or 3; 4 and 5 = the hits of the finishers (sword and mace); 6 to 9 = the four clicks of two swords, Side is the arm that leads; 10 = two maces on the Spinner |
| `Side` | Integer | 0 | which arm holds the weapon: 0 = left, 1 = right |
| `PowerUp` | Trigger |  | play the power-up clip once |
| `AttackSpeed` | Float | 1.0 | x the speed of every melee state (1 = as authored): an attack-speed buff |

States: Idle, SwordSlash1_Attack_L, SwordSlash1_Recover_L, SwordSlash2_Attack_L, SwordSlash2_Recover_L, SwordThrust3_Attack_L, SwordThrust3_Recover_L, MaceSlam1_Attack_L, MaceSlam1_Recover_L, MaceSlam2_Attack_L, MaceSlam2_Recover_L, MaceSlam1_AttackChain_L, AxeThrow_L, MaceCrush_Attack_L, SwordSkewer_Attack_L, MaceBonk_Attack_L, SwordJabs_Attack_L, SwordHeavy_Attack_L, SwordWhirl_Attack_L, SwordTwinSpin_Attack_L, SwordSlash1_Attack_R, SwordSlash1_Recover_R, SwordSlash2_Attack_R, SwordSlash2_Recover_R, SwordThrust3_Attack_R, SwordThrust3_Recover_R, MaceSlam1_Attack_R, MaceSlam1_Recover_R, MaceSlam2_Attack_R, MaceSlam2_Recover_R, MaceSlam1_AttackChain_R, AxeThrow_R, MaceCrush_Attack_R, SwordSkewer_Attack_R, MaceBonk_Attack_R, SwordJabs_Attack_R, SwordHeavy_Attack_R, SwordWhirl_Attack_R, SwordTwinSpin_Attack_R, PowerUp.

## AC_TORSO_Spinner

Model: `TORSO_Spinner.glb`. Spinner torso.

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `Attack` | Trigger |  | start the melee move chosen by Weapon / Combo / Side |
| `Weapon` | Integer | 0 | 1 = sword, 2 = mace, 3 = throwing axe |
| `Combo` | Integer | 1 | which hit of the combo: 1, 2 or 3; 4 and 5 = the hits of the finishers (sword and mace); 6 to 9 = the four clicks of two swords, Side is the arm that leads; 10 = two maces on the Spinner |
| `Side` | Integer | 0 | which arm holds the weapon: 0 = left, 1 = right |
| `AttackHeld` | Bool | False | mace only: keep true while the attack button is held; the hits repeat until it goes false |
| `Spin` | Bool | False | special ability: true = spin up and keep spinning, false = wind down |
| `ShoulderFire` | Trigger |  | recoil when the shoulder weapon fires |
| `AttackSpeed` | Float | 1.0 | x the speed of every melee state (1 = as authored): an attack-speed buff |
| `RunPhase` | Float | 0.0 | run swing: the legs' place in their run cycle, 0..1 (0 = the left foot lands); RunSwing.cs sets it every frame |
| `Strafe` | Float | 0.0 | run swing: +1 = moving to the left, -1 = to the right (as the legs get it) |
| `Forward` | Float | 1.0 | run swing: +1 = moving ahead, -1 = backwards (as the legs get it) |

States: Idle, SwordSlash1_Attack_L, SwordSlash1_Recover_L, SwordSlash2_Attack_L, SwordSlash2_Recover_L, SwordSpin3_Attack_L, SwordSpin3_Recover_L, AxeThrow_L, MaceSpin_Start_L, MaceSpin_Hit_L, MaceSpin_End_L, SwordSlash1_Attack_R, SwordSlash1_Recover_R, SwordSlash2_Attack_R, SwordSlash2_Recover_R, SwordSpin3_Attack_R, SwordSpin3_Recover_R, AxeThrow_R, MaceSpin_Start_R, MaceSpin_Hit_R, MaceSpin_End_R, SwordJabs_Attack_L, SwordHeavy_Attack_L, SwordWhirl_Attack_L, SwordTwinSpin_Attack_L, MaceBonk_Attack_L, MaceCrush_Attack_L, MaceTwin_Attack_L, SwordJabs_Attack_R, SwordHeavy_Attack_R, SwordWhirl_Attack_R, SwordTwinSpin_Attack_R, MaceBonk_Attack_R, MaceCrush_Attack_R, MaceTwin_Attack_R, SpinStart, SpinLoop, SpinEnd.

Layer `RunSwing` (Override, weight 0, bones Disc_Spin, ArmUpper.L, ArmUpper.R): Forward, Back, Left, Right.

Layer `Recoil` (Additive, weight 1, bones TorsoLower, TorsoUpper): Empty, ShoulderFire.

## AC_ARM_CrystalSword

Model: `ARM_CrystalSword.glb`. Crystal sword. It has no clips of its own (the body swings it), so this only holds the rest pose and accepts what MechPart sends.

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `Fire` | Trigger |  | what MechPart sends when an attack is accepted |
| `Idle` | Bool | False | sent by MechPart; this weapon has no idle clip, so it does nothing |

States: Hold.

## AC_ARM_Blaster

Model: `ARM_Blaster.glb`. Arm blaster.

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `Fire` | Trigger |  | what MechPart sends when an attack is accepted |
| `Idle` | Bool | False | sent by MechPart; this weapon has no idle clip, so it does nothing |
| `Spin` | Bool | False | Spinner's special ability: same value as the torso's Spin |
| `SwordSpin` | Trigger |  | Spinner's sword hit 3: fire it on the OTHER arm's blaster so it points outward |

States: Hold, Fire, SpinStart, SpinLoop, SpinEnd, SwordSpin3_Attack, SwordSpin3_Recover.

## AC_ARM_CrystalMace

Model: `ARM_CrystalMace.glb`. Crystal mace. Fire alone plays slam 1, so it works with MechPart as it is.

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `Fire` | Trigger |  | what MechPart sends when an attack is accepted |
| `Idle` | Bool | False | sent by MechPart; this weapon has no idle clip, so it does nothing |
| `Attack` | Trigger |  | start the move chosen by Style / Combo |
| `Combo` | Integer | 1 | Style 0 only: 1 = slam 1, 2 = slam 2, 3 = slam 1 again straight after slam 2, 4 = the crush and 5 = the big bonk of the finishers with a sword |
| `Side` | Integer | 0 | which arm holds it: 0 = left, 1 = right. Only 4 and 5 ask: the head swings out to the side |
| `Style` | Integer | 0 | 0 = Specialist slams, 1 = Spinner spin combo, 2 = Spinner with a weapon on both arms (Combo 4, 5 and 10) |
| `AttackHeld` | Bool | False | Style 1: keep true while the button is held |
| `AttackSpeed` | Float | 1.0 | x the speed of every melee state (1 = as authored): an attack-speed buff |

States: Hold, Slam1_Attack, Slam1_Recover, Slam2_Attack, Slam2_Recover, Slam1_AttackChain, SlamCrush_Attack_L, SlamBonk_Attack_L, Spin_Crush_Attack_L, Spin_Bonk_Attack_L, Spin_Twin_Attack_L, SlamCrush_Attack_R, SlamBonk_Attack_R, Spin_Crush_Attack_R, Spin_Bonk_Attack_R, Spin_Twin_Attack_R, Spin_Start, Spin_Hit, Spin_End.

## AC_ARM_ThrowingAxe

Model: `ARM_ThrowingAxe.glb`. Throwing axe. Fire alone plays the throw, so it works with MechPart as it is.

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `Fire` | Trigger |  | what MechPart sends when an attack is accepted |
| `Idle` | Bool | False | sent by MechPart; this weapon has no idle clip, so it does nothing |
| `Side` | Integer | 0 | which arm holds it: 0 = left, 1 = right |
| `Flying` | Bool | False | for the thrown copy of the axe: true = spin flat in the air |
| `Catch` | Trigger |  | the axe is back: play the catch |

States: Hold, Throw_L, Throw_R, SpinLoop, Catch.

## AC_ARM_ThrowingAxe_Flying

Model: `ARM_ThrowingAxe.glb`. The thrown axe in the air (Prefabs/Player/Projectile Axe Boomerang): just the flat spin loop, no parameters.

| Parameter | Type | Default | What it does |
|---|---|---|---|

States: SpinLoop.

## AC_SHOULDER_Cannon

Model: `SHOULDER_Cannon.glb`. Shoulder weapon. Fire alone works with MechPart; Charge / Cancel are for a charged shot.

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `Fire` | Trigger |  | what MechPart sends when an attack is accepted |
| `Idle` | Bool | False | sent by MechPart; this weapon has no idle clip, so it does nothing |
| `Charge` | Trigger |  | start charging: ChargeStart, then ChargeLoop until Fire or Cancel |
| `Cancel` | Trigger |  | stop charging without firing |

States: Hold, ChargeStart, ChargeLoop, Fire.

## AC_SHOULDER_Sniper

Model: `SHOULDER_Sniper.glb`. Shoulder weapon. Fire alone works with MechPart; Charge / Cancel are for a charged shot.

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `Fire` | Trigger |  | what MechPart sends when an attack is accepted |
| `Idle` | Bool | False | sent by MechPart; this weapon has no idle clip, so it does nothing |
| `Charge` | Trigger |  | start charging: ChargeStart, then ChargeLoop until Fire or Cancel |
| `Cancel` | Trigger |  | stop charging without firing |
| `Reload` | Trigger |  | grow a new bolt |

States: Hold, ChargeStart, ChargeLoop, Fire, Reload.

## AC_ENEMY_Fodder

Model: `ENEMY_Fodder.glb`. Fodder enemy. Behaves like the old "Enemy Fodder" controller; AttackType is new. Needs the NEW ENEMY_Fodder.glb (19 clips).

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `Speed` | Float | 0.0 | m/s |
| `Strafe` | Float | 0.0 | above 0.6 = left, below -0.6 = right |
| `Hit` | Trigger |  | play a hit reaction |
| `HitDirection` | Integer | 0 | 0 front, 1 back, 2 left, 3 right |
| `Charge` | Trigger |  | cannon: start charging |
| `Fire` | Trigger |  | cannon: fire |
| `Cancel` | Trigger |  | stop an attack or a charge |
| `Attack` | Trigger |  | melee attack |
| `AttackType` | Integer | 0 | which melee clip Attack plays: 0 slash (as before), 1 sword slash left, 2 sword slash right, 3 sword slam |

States: Idle, Move, StrafeLeft, StrafeRight, HitFront, HitBack, HitLeft, HitRight, CannonChargeStart, CannonChargeLoop, CannonFire, MeleeSlash, SwordSlash_L, SwordSlash_R, SwordSlam.

## AC_ENEMY_Elite

Model: `ENEMY_Elite.glb`. Elite (Corrupted Helix torso). Takes the same parameters as the fodder, so EnemyAnimation can drive it; it has an idle, a melee slash and a shoulder-fire recoil so far, so Speed / Strafe / Hit / Charge do nothing yet.

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `Speed` | Float | 0.0 | m/s |
| `Strafe` | Float | 0.0 | above 0.6 = left, below -0.6 = right |
| `Hit` | Trigger |  | play a hit reaction |
| `HitDirection` | Integer | 0 | 0 front, 1 back, 2 left, 3 right |
| `Charge` | Trigger |  | cannon: start charging |
| `Fire` | Trigger |  | cannon: fire |
| `Cancel` | Trigger |  | stop an attack or a charge |
| `Attack` | Trigger |  | melee attack |

States: Idle, MeleeSlash, ShoulderFire.

