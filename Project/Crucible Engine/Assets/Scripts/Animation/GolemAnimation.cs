/* Start Header ************************************************************************/
/*!
\file       GolemAnimation.cs
\brief      The one door the golems' scripts go through for their animation. The enemy says
            WHAT happened (it moves, it was hit, an attack winds up, lands or is called off);
            which parameter of the golems' controllers that means is decided here
            (AC_ENEMY_Fodder / AC_ENEMY_Elite and the older Enemy Fodder, Shoulder Cannon;
            Tools/make_controllers.py writes the Set 1 ones).

            A golem has several animated parts (its "Body", "Head", the weapon model, an
            elite's legs); each call goes to all of them and a part whose controller lacks a
            parameter ignores it, as Unity's Animator does. The calls (Enemy, EnemyAnimation.cs):

                GolemAnimation.Moving(parts, speed, strafe, elite, ahead);   // every frame
                GolemAnimation.HitReact(parts, direction);            // 0 front, 1 back, 2 left, 3 right
                GolemAnimation.Slash(parts, attackType);              // a melee attack winds up
                GolemAnimation.Charge(parts);                         // a cannon attack winds up
                GolemAnimation.CannonFire(parts);                     // ... and fires
                GolemAnimation.SpinWindup(parts);                     // the spinner's wind-up
                GolemAnimation.Cancel(parts);                         // an attack was called off
                GolemAnimation.WeaponFire(weapon);                    // the weapon model's own Fire clip

            Local to this machine, like MechAnimation. Not here: the death freeze
            (Animator.Speed, Enemy.cs).

            Animation plan step 2 (19 Dec 2026): a move of the calls that were in
            EnemyAnimation.cs, same order and values.

            Events (animation plan step 3, 20 Dec 2026): the golems' clips carry events too
            (ENEMY_Fodder.animevents: footsteps, Fire, Impact, Land, Cancel ...); a script on the
            golem hears its parts' as OnAnimationEvent. Their names: GolemAnimation.Events.

            Timing from the clips (step 5, 21 Dec 2026): each melee slash clip has a Hit, and a
            golem's melee damage lands on it (EnemyAnimation.cs). SlashState names the body state
            a Slash plays, so the enemy can ask where its Hit is (Animator.EventTime).
*/
/* End Header **************************************************************************/

namespace Crucible.Scripts
{
    public static class GolemAnimation
    {
        public const int HitFront = 0, HitBack = 1, HitLeft = 2, HitRight = 3;

        /// <summary>
        /// The names of the events on the golems' clips (Tools/animation_events.py: the Blender markers
        /// and the feet), heard as EntityScript.OnAnimationEvent by a script on the golem.
        /// </summary>
        public static class Events
        {
            public const string Footstep = "Footstep";       // a foot touched down (walk, jog, strafes; a plant in the idle; a step on the spot); Text "FL", "FR", "BL" or "BR"
            public const string Fire = "Fire";               // a shot leaves (Fodder_BlasterFire, Fodder_CannonFire)
            public const string ChargeStart = "ChargeStart"; // the cannon starts to charge
            public const string Impact = "Impact";           // a hit reaction's blow (Fodder_HitReact_*)
            public const string Land = "Land";               // it settles again (the hit reactions, the cannon's recoil)
            public const string Cancel = "Cancel";           // the reaction or shot may be cut from here
            public const string Hit = "Hit";                 // a melee swing strikes (Fodder_MeleeSlash, the sword slashes and slam, Elite_MeleeSlash): the damage lands (step 5)
            // The idle's small moves (Fodder_Idle), for sounds: Look (Text "L" / "R"), FootTap (Text "FL"), Sag, JerkUp.
            public const string Look = "Look", FootTap = "FootTap", Sag = "Sag", JerkUp = "JerkUp";
        }

        /// <summary>
        /// Every frame: how fast it really moves (m/s) and how sideways (-1..1, +1 straight to its
        /// left). An elite's legs (a player's legs controller) also get Pose 1 moving / 0 standing.
        /// </summary>
        public static void Moving(Entity[] parts, float speed, float strafe, bool elite, float ahead = 1f)
        {
            SetFloat(parts, "Speed", speed);
            SetFloat(parts, "Strafe", strafe);
            // How far ahead it moves (+1 ahead, -1 back), only to the parts that use it (AC_LEGS_Ball).
            if (parts != null)
                foreach (Entity part in parts)
                    if (part.Animator.HasParameter("Forward")) part.Animator.SetFloat("Forward", ahead);
            if (elite) SetInteger(parts, "Pose", speed > 0.4f ? 1 : 0);   // the players' legs controllers: 0 stand, 1 move
        }

        /// <summary>True if the body's controller has a Float "Speed" (its walk); for a one-time warning.</summary>
        public static bool HasWalk(Animator body, float speed)
        {
            return body != null && body.SetFloat("Speed", speed);
        }

        /// <summary>A hit, from 0 the front, 1 behind, 2 the left, 3 the right.</summary>
        public static void HitReact(Entity[] parts, int direction)
        {
            SetInteger(parts, "HitDirection", direction);
            Trigger(parts, "Hit");
        }

        /// <summary>A melee attack starts: which slash (0 the claw, 1 / 2 sword left / right, 3 the overhead slam).</summary>
        public static void Slash(Entity[] parts, int attackType)
        {
            SetInteger(parts, "AttackType", attackType);
            Trigger(parts, "Attack");
        }

        /// <summary>
        /// The body state a Slash(parts, attackType) plays (AC_ENEMY_Fodder): "MeleeSlash" for 0, "SwordSlash_L" 1,
        /// "SwordSlash_R" 2, "SwordSlam" 3; "MeleeSlash" on a body without that state (AC_ENEMY_Elite has only it).
        /// Its clip's Hit is where the swing strikes (step 5).
        /// </summary>
        public static string SlashState(Animator body, int attackType)
        {
            string state = attackType == 1 ? "SwordSlash_L" : attackType == 2 ? "SwordSlash_R" : attackType == 3 ? "SwordSlam" : "MeleeSlash";
            return body == null || state == "MeleeSlash" || body.HasState(state) ? state : "MeleeSlash";
        }

        /// <summary>A cannon attack starts its charge.</summary>
        public static void Charge(Entity[] parts) { Trigger(parts, "Charge"); }

        /// <summary>The cannon fires.</summary>
        public static void CannonFire(Entity[] parts) { Trigger(parts, "Fire"); }

        /// <summary>The spinner winds up.</summary>
        public static void SpinWindup(Entity[] parts) { Trigger(parts, "Spin"); }

        /// <summary>An attack or a charge was called off, so it does not hang in its loop.</summary>
        public static void Cancel(Entity[] parts) { Trigger(parts, "Cancel"); }

        /// <summary>The equipped weapon model's own Fire clip (the mace's or sword's swing, a crossbow's shot).</summary>
        public static void WeaponFire(Animator weapon)
        {
            if (weapon != null) weapon.SetTrigger("Fire");
        }

        static void SetFloat(Entity[] parts, string name, float value)
        {
            if (parts == null) return;
            foreach (Entity part in parts) part.Animator.SetFloat(name, value);
        }
        static void SetInteger(Entity[] parts, string name, int value)
        {
            if (parts == null) return;
            foreach (Entity part in parts) part.Animator.SetInteger(name, value);
        }
        static void Trigger(Entity[] parts, string name)
        {
            if (parts == null) return;
            foreach (Entity part in parts) part.Animator.SetTrigger(name);
        }
    }
}
