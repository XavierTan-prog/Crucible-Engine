/* Start Header ************************************************************************/
/*!
\file       MechAnimation.cs
\brief      The one door the mech's scripts go through for its animation. Gameplay says WHAT
            happened (an attack, a shoulder shot, Spin, a catch); which animator parameter of
            which controller that means is decided here. Every parameter name of the mech's
            controllers (Assets/Animation/Set1, made by Tools/make_controllers.py; its README
            lists them) is written in this file and nowhere else in gameplay.

            If the combat scripts are rewritten, these are the calls to make again, each on
            the part's Animator (null = that part has none, and the call does nothing):

                MechAnimation.Legs(legs, pose, speed, strafe, ahead);     // every frame: stand / move / boost / brake / air, how sideways, how far ahead
                MechAnimation.BodyAttack(torsoOrHead, weapon, side, combo);   // a sword, mace or axe move starts
                MechAnimation.WeaponSide(weaponModel, side);              // which arm holds it (the axe throws left / right)
                MechAnimation.MaceSlam(maceModel, combo, side);           // the mace plays the body's slam
                MechAnimation.MaceSpinCombo(torso, maceModel, side, starting);   // the Spinner's mace combo: start / keep going
                MechAnimation.MaceSpinHeld(animator, false);             // ... and let go
                MechAnimation.SwordSpinOutward(otherArmModel);            // the Spinner's sword hit 3: the other arm's blaster
                MechAnimation.ShoulderRecoil(torso, side);                // a shoulder weapon fired
                MechAnimation.Spin(torso, armModels, on);                 // the Spinner's ability
                MechAnimation.PowerUp(animator);                          // the power-up clip (Damage Amp)
                MechAnimation.WeaponFire(weaponModel);                    // any accepted attack: the weapon's own Fire clip
                MechAnimation.WeaponIdle(weaponModel, playing);           // the weapon's idle
                MechAnimation.AxeCatch(axeModel);                         // the throwing axe came back
                MechAnimation.WeaponSwingsBarrel(weaponModel);            // is the weapon's own clip swinging its barrel? (code aiming it lets go)

            WeaponKind(part) is the controllers' Weapon number of a part (1 sword, 2 mace,
            3 throwing axe, 0 = it moves no body).

            Every call is local to this machine. On a network object the Host's parameters are
            synced (NetAnimator), so a client's copy follows without calling these.

            Not here: the hit stop's freeze (MechHitStop sets Animator.Speed, a property of
            every animator and no parameter name) and the golems (GolemAnimation.cs).

            Animation plan step 2 (19 Dec 2026): a move of the calls that were in
            MechPlayer.cs, MechBodyAnimation.cs, MechAbilityVfx.cs, MechAxeBoomerang.cs,
            MechPart.cs and the network copies NetMechPlayer.cs / NetMechPart.cs, in the same
            order with the same values: nothing plays differently.

            Events (animation plan step 3, 20 Dec 2026): what the clips say back. Every part's
            clips can carry events (Footstep, Fire, Cancel ...: <MODEL>.animevents beside the
            model); a script on the mech hears all its parts' as OnAnimationEvent. Their names are
            in MechAnimation.Events.

            Timing from the clips (step 5, 21 Dec 2026): the torso's attack clips carry Hit,
            Cancel, Trail, Active and Release, and MechPlayer times its melee, the axe's release
            and Spin's blade by them (MechBodyAnimation.cs). AttackState names the torso state a
            BodyAttack plays, so gameplay can ask the animator where its events are
            (Animator.EventTime) and tell its own events apart (AnimationEvent.State).

            Layers (step 6, 21 Dec 2026): the Specialist's and the Spinner's torsos play the
            shoulder recoil on an Additive layer, RecoilLayer, so it goes on top of a swing
            instead of waiting for it. RecoilOnTop(torso) says whether a torso has it. Its
            clips' events arrive with AnimationEvent.Layer 1 (the attacks' are on layer 0).

            Aiming (21 Dec 2026): the ranged weapons' barrels follow the crosshair, turned by code
            on their aim bones (WeaponAim.cs, MechWeaponAim.cs). WeaponSwingsBarrel(model) says
            when the weapon's own clip swings the barrel instead (the blaster's Spin and its swing
            for the Spinner's sword hit 3), so the code lets go of it.
*/
/* End Header **************************************************************************/

namespace Crucible.Scripts
{
    public static class MechAnimation
    {
        // ---- events on the mech's clips (step 3) ------------------------------------------ //
        /// <summary>
        /// The names of the events on the mech's clips, as Tools/animation_events.py writes them from
        /// the Blender markers and the legs' feet. Heard as EntityScript.OnAnimationEvent by a script on
        /// the mech, from every part below it: <c>if (e.Is(MechAnimation.Events.Footstep)) ...</c>
        /// (e.Source is the part, e.Text the foot).
        /// </summary>
        public static class Events
        {
            public const string Footstep = "Footstep";       // a foot touched down (the legs' walk / jog / run / strafe / back clips, or a step on the spot); Text "L" or "R"
            public const string Fire = "Fire";               // a shot leaves (Cannon_Fire, Torso_CannonFire_L / _R, Blaster_Fire)
            public const string Cancel = "Cancel";           // the move may be cut from here (Dash, JumpLand, PowerUp, the cannon's fire)
            public const string ChargeStart = "ChargeStart"; // a shoulder cannon starts to charge (Cannon_ChargeStart)
            public const string Release = "Release";         // the power-up lets go (PowerUp: legs, torso, head)
            public const string Boost = "Boost";             // the dash pushes off (LegsBiped_Dash) ...
            public const string Brake = "Brake";             // ... and brakes
            public const string TakeOff = "TakeOff";         // a jump leaves the ground (LegsBiped_JumpStart)
            public const string Land = "Land";               // ... and lands (LegsBiped_JumpLand)
            // The torso's attack clips (step 5; Tools/animation_events.py "timing" put them where the old timing was):
            public const string Hit = "Hit";                 // a melee hit lands: the sword and mace swings, each hit of the Spinner's mace combo
            public const string Trail = "Trail";             // a window: the weapon's trail is lit for the fast part of the swing
            public const string Active = "Active";           // a window: a hit area stays live (the Spinner's sword hit 3; SpinStart: from when the blade moves)
            // Cancel (above) is where the next attack may start; Release (above) where the throwing axe leaves the hand (AxeThrow_L / _R).
        }

        // ---- which torso state plays an attack (step 5) ----------------------------------- //
        /// <summary>
        /// The torso state a BodyAttack(torso, weapon, side, combo) plays, as the AC_TORSO_ controllers name them
        /// (Tools/make_controllers.py): "SwordSlash1_Attack_L", "MaceSlam1_AttackChain_R", "AxeThrow_L" ... A torso
        /// with the Spinner's states gets its sword hit 3 ("SwordSpin3_Attack_") and its mace combo's start
        /// ("MaceSpin_Start_"). "" for no body move. Its clip's events say when the attack hits and is over
        /// (Animator.EventTime), and an event's State says which attack it belongs to.
        /// </summary>
        public static string AttackState(Animator torso, int weapon, int side, int combo)
        {
            string arm = side == 1 ? "_R" : "_L";
            if (combo == FinisherSwing && weapon == Sword) return "SwordSkewer_Attack" + arm;
            if (combo == FinisherSwing && weapon == Mace) return "MaceCrush_Attack" + arm;
            if (combo == BonkSwing && weapon == Mace) return "MaceBonk_Attack" + arm;
            if (combo == TwinMaceSwing && weapon == Mace) return "MaceTwin_Attack" + arm;
            if (weapon == Sword && combo >= JabsSwing && combo <= TwinSpinSwing) return PairSwings[combo - JabsSwing] + arm;
            switch (weapon)
            {
                case Sword:
                    if (combo == 3) return torso != null && torso.HasState("SwordSpin3_Attack" + arm) ? "SwordSpin3_Attack" + arm : "SwordThrust3_Attack" + arm;
                    return (combo == 2 ? "SwordSlash2_Attack" : "SwordSlash1_Attack") + arm;
                case Mace:
                    if (torso != null && torso.HasState("MaceSpin_Start" + arm)) return "MaceSpin_Start" + arm;
                    return (combo == 2 ? "MaceSlam2_Attack" : combo == 3 ? "MaceSlam1_AttackChain" : "MaceSlam1_Attack") + arm;
                case ThrowingAxe:
                    return "AxeThrow" + arm;
                default:
                    return "";
            }
        }

        /// <summary>
        /// The Combo number of a weapon's hit in the finisher "Crush and skewer" (MechPlayer.DualMelee.cs): the mace's crush,
        /// the sword's stab. On the Spinner's torso the mace's state has the sword's hit in it too. Ask HasSwing first.
        /// </summary>
        public const int FinisherSwing = 4;

        /// <summary>The Combo number of the finisher "Big bonk": the mace pulled back, over the top and into the floor. Ask HasSwing first, as above.</summary>
        public const int BonkSwing = 5;

        /// <summary>
        /// The Combo numbers of two swords' four clicks. They are one movement, so their `side` is the arm that LEADS the
        /// combo and not the one that hits (LeadsSide). Ask HasSwing first, as above.
        /// </summary>
        public const int JabsSwing = 6, HeavySwing = 7, WhirlSwing = 8, TwinSpinSwing = 9;
        static readonly string[] PairSwings = { "SwordJabs_Attack", "SwordHeavy_Attack", "SwordWhirl_Attack", "SwordTwinSpin_Attack" };

        /// <summary>The Combo number of one hit of the Spinner's chain with two maces. Only its torso has it: ask HasSwing first.</summary>
        public const int TwinMaceSwing = 10;

        /// <summary>This Combo number's `side` is the arm that leads the combo, not the arm that hits.</summary>
        public static bool LeadsSide(int combo) { return combo >= JabsSwing && combo <= TwinSpinSwing; }

        /// <summary>The torso has a state of its own for this swing.</summary>
        public static bool HasSwing(Animator torso, int weapon, int side, int combo)
        {
            return torso != null && torso.HasState(AttackState(torso, weapon, side, combo));
        }

        /// <summary>The Spinner's mace combo on an arm (0 left, 1 right): its start, its looping hit and its wind-down state.</summary>
        public static void MaceSpinStates(int side, out string start, out string loop, out string end)
        {
            string arm = side == 1 ? "_R" : "_L";
            start = "MaceSpin_Start" + arm; loop = "MaceSpin_Hit" + arm; end = "MaceSpin_End" + arm;
        }

        /// <summary>The Spinner's Spin: the torso state whose Active window begins when the blade starts to turn.</summary>
        public const string SpinStartState = "SpinStart";

        // ---- the controllers' Weapon numbers ------------------------------------------- //
        public const int NoBodyMove = 0, Sword = 1, Mace = 2, ThrowingAxe = 3;

        /// <summary>The Weapon number of the AC_ controllers for a part: 1 sword, 2 mace, 3 throwing axe; 0 = no body move.</summary>
        public static int WeaponKind(PartData def)
        {
            switch (def != null ? def.Id : "")
            {
                case "sword":        return Sword;
                case "mace":         return Mace;
                case "throwing_axe": return ThrowingAxe;
                default:             return NoBodyMove;
            }
        }

        // ---- legs ------------------------------------------------------------------------ //
        /// <summary>
        /// The legs, every frame: pose 0 stand, 1 move, 2 boost, 3 boost stop, 4 in the air
        /// (MechPlayer.LegPose), the ground speed in m/s, and how sideways the mech moves (-1..1,
        /// +1 straight to its left; past +-0.6 the strafe states play). False if the legs'
        /// controller lacks an Integer "Pose" or a Float "Speed". Strafe is only sent to a
        /// controller that has it (the AC_LEGS_ ones; the older "Mech Legs" has none).
        /// ahead (-1..1, +1 straight ahead, -1 straight back; see Ahead) likewise goes only to a
        /// controller with a Float "Forward" (AC_LEGS_Ball: backwards holds the idle pose).
        /// </summary>
        public static bool Legs(Animator legs, int pose, float speed, float strafe, float ahead = 1f)
        {
            if (legs == null) return false;
            bool ok = legs.SetInteger("Pose", pose);
            ok = legs.SetFloat("Speed", speed) && ok;
            if (legs.HasParameter("Strafe")) legs.SetFloat("Strafe", strafe);
            if (legs.HasParameter("Forward")) legs.SetFloat("Forward", ahead);
            return ok;
        }

        /// <summary>
        /// How far ahead a movement goes, for Legs: -1..1, +1 straight along `forward`, -1 straight
        /// back, 0 straight sideways. Standing still counts as ahead (1).
        /// </summary>
        public static float Ahead(Vector3 velocity, Vector3 forward)
        {
            Vector3 flat = new Vector3(velocity.X, 0f, velocity.Z);
            float speed = flat.Length;
            Vector3 along = new Vector3(forward.X, 0f, forward.Z);
            if (speed < 0.01f || along.Length < 1e-4f) return 1f;
            return Vector3.Dot(flat, along.Normalized) / speed;
        }

        /// <summary>
        /// How sideways a movement is, for Legs: -1..1, +1 straight to the left of `forward`
        /// (the strafe-left clips), 0 when standing or moving straight ahead or back.
        /// </summary>
        public static float Strafe(Vector3 velocity, Vector3 forward)
        {
            Vector3 flat = new Vector3(velocity.X, 0f, velocity.Z);
            float speed = flat.Length;
            if (speed < 0.01f) return 0f;
            Vector3 left = Vector3.Cross(Vector3.Up, new Vector3(forward.X, 0f, forward.Z)).Normalized;
            return Vector3.Dot(flat, left) / speed;
        }

        // ---- the body (torso, head) ------------------------------------------------------ //
        /// <summary>A sword, mace or axe move on the torso or head: which weapon, which arm (0 left, 1 right), which hit of the combo.</summary>
        public static void BodyAttack(Animator body, int weapon, int side, int combo)
        {
            if (body == null) return;
            body.SetInteger("Weapon", weapon);
            body.SetInteger("Side", side);
            body.SetInteger("Combo", combo);
            body.SetTrigger("Attack");
        }

        /// <summary>The torsos' layer for the shoulder recoil (step 6), as Tools/make_controllers.py names it.</summary>
        public const string RecoilLayer = "Recoil";

        /// <summary>
        /// True if the torso adds its shoulder recoil on top of whatever it plays (it has the Recoil layer: the Specialist's
        /// and the Spinner's torsos). Without it the recoil is a state of its own, which waits for a swing to end.
        /// </summary>
        public static bool RecoilOnTop(Animator torso)
        {
            return torso != null && torso.GetLayerIndex(RecoilLayer) > 0;
        }

        /// <summary>
        /// The torsos' layer for the arm swing of the out-of-combat run (22 Dec 2026), as Tools/make_controllers.py
        /// names it: the arms' bones only, its clips played where RunPhase says (RunSwing.cs drives it).
        /// </summary>
        public const string RunSwingLayer = "RunSwing";

        /// <summary>How much of the torso's run swing shows (0..1): its layer's weight. `layer` from GetLayerIndex(RunSwingLayer).</summary>
        public static void RunSwingWeight(Animator torso, int layer, float weight)
        {
            if (torso != null && layer >= 1) torso.SetLayerWeight(layer, weight);
        }

        /// <summary>
        /// Where the torso's run swing is and which way it goes: `phase` = the legs' place in their run cycle (0..1,
        /// 0 = the left foot lands), `strafe` and `ahead` as the legs get them (Strafe, Ahead).
        /// </summary>
        public static void RunSwingPlace(Animator torso, float phase, float strafe, float ahead)
        {
            if (torso == null) return;
            torso.SetFloat("RunPhase", phase);
            torso.SetFloat("Strafe", strafe);
            torso.SetFloat("Forward", ahead);
        }

        /// <summary>A shoulder weapon fired (0 left, 1 right): the torso's recoil (on its Recoil layer, if it has one: at once, over anything).</summary>
        public static void ShoulderRecoil(Animator torso, int side)
        {
            if (torso == null) return;
            torso.SetInteger("ShoulderSide", side);
            torso.SetTrigger("ShoulderFire");
        }

        /// <summary>
        /// The Spinner's mace combo, on each attack of it: the torso and the mace are told to keep
        /// hitting, and on its first attack (starting) to begin it.
        /// </summary>
        public static void MaceSpinCombo(Animator torso, Animator mace, int side, bool starting)
        {
            if (torso != null)
            {
                torso.SetBool("AttackHeld", true);
                if (starting) { torso.SetInteger("Weapon", Mace); torso.SetInteger("Side", side); torso.SetInteger("Combo", 1); torso.SetTrigger("Attack"); }   // Combo: a pair's last move may have left its number there
            }
            if (mace != null)
            {
                mace.ResetTrigger("Fire");   // WeaponFire asked for a slam; this is the spin
                mace.SetInteger("Style", 1);
                mace.SetBool("AttackHeld", true);
                if (starting) mace.SetTrigger("Attack");
            }
        }

        /// <summary>The Spinner's mace combo: false = no more attacks came, wind down (torso or mace).</summary>
        public static void MaceSpinHeld(Animator animator, bool held)
        {
            if (animator != null) animator.SetBool("AttackHeld", held);
        }

        /// <summary>
        /// The Spinner's ability (Spin) on or off: the torso spins, and every arm's model swings
        /// out with it (the blaster). Arm models without the parameters ignore it.
        /// </summary>
        public static void Spin(Animator torso, Animator[] armModels, bool on)
        {
            if (torso != null)
            {
                torso.SetBool("Spin", on);
                if (on) torso.SetBool("AttackHeld", false);
            }
            if (armModels == null) return;
            foreach (Animator model in armModels)
            {
                if (model == null) continue;
                model.SetBool("Spin", on);                 // the blaster swings out along the arm
                model.SetBool("AttackHeld", false);
                if (!on) model.ResetTrigger("Fire");       // shots asked for mid-spin must not replay afterwards
            }
        }

        /// <summary>The power-up clip, on a part that has one (torso, head).</summary>
        public static void PowerUp(Animator animator)
        {
            if (animator != null) animator.SetTrigger("PowerUp");
        }

        // ---- the weapon parts' own models ------------------------------------------------ //
        /// <summary>
        /// An accepted attack: the weapon model's Fire clip. False before the controller's first
        /// update, or without a "Fire" Trigger parameter (MechPart warns once).
        /// </summary>
        public static bool WeaponFire(Animator model)
        {
            return model != null && model.SetTrigger("Fire");
        }

        /// <summary>The weapon model's idle clip, on or off.</summary>
        public static void WeaponIdle(Animator model, bool playing)
        {
            if (model != null) model.SetBool("Idle", playing);
        }

        /// <summary>Which arm holds the weapon (0 left, 1 right): the axe's throw is left- or right-handed.</summary>
        public static void WeaponSide(Animator model, int side)
        {
            if (model != null) model.SetInteger("Side", side);
        }

        /// <summary>
        /// The mace plays the same slam as the body (combo 1, 2, or 3 = slam 1 chained, 4 and 5 = the finishers' crush and big bonk), not always
        /// slam 1. side: the arm that holds it; only the moves of a pair (4 and up) are other clips on each arm.
        /// spinner: it hangs on the Spinner's torso, whose pair moves swing it differently.
        /// </summary>
        public static void MaceSlam(Animator mace, int combo, int side, bool spinner = false)
        {
            if (mace == null) return;
            mace.ResetTrigger("Fire");   // WeaponFire asked for slam 1
            mace.SetInteger("Style", spinner && combo >= FinisherSwing ? 2 : 0);
            mace.SetInteger("Combo", combo);
            mace.SetInteger("Side", side);
            mace.SetTrigger("Attack");
        }

        /// <summary>
        /// How fast a part's melee states play: x their own speed (1 = as authored). The Set 1 controllers'
        /// AttackSpeed parameter (22 Dec 2026), for an attack-speed buff: give every part of the mech the same
        /// value (legs, torso, head and the arm weapons' models), or they fall out of step. The clips' Hit and
        /// Cancel come that much sooner by themselves (the scripts ask the animator when). Held to 0.1 .. 4.
        /// A part without the parameter is left alone. Returns whether it took it.
        /// </summary>
        public static bool AttackSpeed(Animator part, float rate)
        {
            if (part == null || !part.HasParameter("AttackSpeed")) return false;
            return part.SetFloat("AttackSpeed", rate < 0.1f ? 0.1f : rate > 4f ? 4f : rate);
        }

        /// <summary>The Spinner's sword hit 3 is the triple spin: a blaster on the OTHER arm points outward for it.</summary>
        public static void SwordSpinOutward(Animator otherArmModel)
        {
            if (otherArmModel != null) otherArmModel.SetTrigger("SwordSpin");
        }

        /// <summary>The throwing axe was caught on its arm.</summary>
        public static void AxeCatch(Animator axe)
        {
            if (axe != null) axe.SetTrigger("Catch");
        }

        /// <summary>
        /// True while the weapon model plays, or blends into, a move whose clip swings the barrel itself: the
        /// blaster's Spin (SpinStart, SpinLoop, SpinEnd) and its outward swing for the Spinner's sword hit 3
        /// (SwordSpin3_Attack, SwordSpin3_Recover) turn Blaster_AimPitch. Code that aims the barrel lets go of it
        /// then (WeaponAim.cs). The state names are AC_ARM_Blaster's (Tools/make_controllers.py).
        /// </summary>
        public static bool WeaponSwingsBarrel(Animator model)
        {
            return model != null && (SwingsBarrel(model.StateName) || SwingsBarrel(model.NextStateName));
        }

        static bool SwingsBarrel(string state)
        {
            switch (state)
            {
                case "SpinStart":
                case "SpinLoop":
                case "SpinEnd":
                case "SwordSpin3_Attack":
                case "SwordSpin3_Recover":
                    return true;
                default:
                    return false;
            }
        }
    }
}
