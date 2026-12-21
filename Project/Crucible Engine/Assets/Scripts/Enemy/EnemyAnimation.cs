using System;
using System.Collections.Generic;   // List (mscorlib); not HashSet, which is in System.Core: the engine's Mono does not load it for the game scripts
using Crucible;

namespace Crucible.Scripts
{
    // Enemy, part 5: the body's animation (and a weapon's, if it has one). Unity-style: this
    // script only sets the Animator's parameters; the controllers decide which clip plays
    // and how it blends (Assets/Animation/Enemy Fodder.animcontroller for the body,
    // Shoulder Cannon.animcontroller for the cannon).
    //
    // Every frame:
    //   Speed   - how fast it is really moving, m/s (the body's velocity for a dynamic golem).
    //             The controller: idle under 0.3, walk under 2.9 (the walk clip is made for
    //             1.6 m/s), jog above (made for 4.2 m/s).
    //   Strafe  - how sideways that movement is, -1..1: +1 straight to its left (+X, the way
    //             the strafe-left clips go), -1 to its right. Past +-0.6 the strafe clips play.
    //             Crossbows and cannons walk sideways a lot (they face the player while they
    //             reposition); maces mostly face where they walk.
    // On a hit:   Hit, with HitDirection 0 front, 1 back, 2 left, 3 right - the side the hit came
    //             from, taken as the direction to its target (the player is almost always who hit it).
    // On attacks, by attackAnimation:
    //   "Slash"   - Attack when the swing starts (Fodder_MeleeSlash, the sword slashes or slam). A
    //               melee move's damage lands on its clip's Hit event (animation plan step 5), and
    //               the slash starts late enough for that Hit to meet the move's Release At (none
    //               of the Set 1 moves needs it: their clips strike at 0.42 / 0.57 s). A clip with
    //               no Hit keeps the move's own timing, and the Console says so once.
    //   "Cannon"  - Charge when the attack starts, Fire when the shot leaves.
    // The body, head and animated weapon each consume the parameters their controller defines.
    //   "None"    - nothing (the crossbow: there is no crossbow clip yet).
    //   A cancelled attack sends Cancel, so a charge doesn't hang in its loop.
    // Every part's clip events also play their cues: a sound or an effect prefab dropped on an
    // event in the Animator's Timeline (AnimationCues.cs, animation plan step 8).
    //
    // Not ported 1:1: Unity blended walk and strafe by angle in a blend tree, and sped the
    // clips up to match the golem's speed. Crucible's Animator has neither yet, so it switches
    // clips at the thresholds above (with a 0.25 s crossfade), and a mace running at 6 m/s
    // plays the 4.2 m/s jog - its feet slide a little.
    public sealed partial class Enemy
    {
        public string attackAnimation = "Slash";   // "Slash", "Cannon" or "None" - see above
        // "Slash" only, with AC_ENEMY_Fodder: which melee clip each attack plays, in turn. Empty = the claw slash
        // (0). "1,2" alternates the sword slashes left / right; 3 is the overhead sword slam.
        public string attackTypes = "";
        int attackTypeIndex;

        int NextAttackType()
        {
            if (string.IsNullOrEmpty(attackTypes)) return 0;
            string[] types = attackTypes.Split(',');
            int type;
            return int.TryParse(types[attackTypeIndex++ % types.Length].Trim(), out type) ? type : 0;
        }

        // Everything with an Animator that moves with the golem: the "Body", and the parts
        // mounted on it, found by name - "Head" (the melee golems' ENEMYPART_Head, which carries
        // the same 16 clips as the body and runs the body's controller, so it stays in step)
        // and the equipped weapon. Every parameter goes to all of them; a part whose controller lacks one
        // just ignores it (the cannon has no Speed), as Unity's Animator does.
        Entity[] animatedParts = new Entity[0];
        Animator equippedWeaponAnimator;
        bool warnedNoAnimator;

        void CreateAnimation()
        {
            var found = new System.Collections.Generic.List<Entity>();
            Entity weapon = eliteWeapon ?? Entity.FindChild("Weapon Model") ?? Entity.FindChild("Cannon");
            // An elite's legs are a part of their own (a player's legs model and controller).
            foreach (Entity part in new[] { body, Entity.FindChild("Head"), weapon, eliteLegs })
                if (part != null && part.HasComponent<Animator>()) found.Add(part);
            animatedParts = found.ToArray();
            if (weapon != null && weapon.HasComponent<Animator>()) equippedWeaponAnimator = weapon.Animator;
        }

        void UpdateAnimation()
        {
            if (body == null || !IsReady) return;

            // The body's real velocity: physics moves a dynamic golem, the agent a kinematic one.
            Vector3 velocity = HasComponent<RigidBody>() && !RigidBody.IsKinematic
                ? RigidBody.Velocity
                : (agent != null ? agent.Velocity : Vector3.Zero);
            velocity = new Vector3(velocity.X, 0f, velocity.Z);
            float speed = velocity.Length;

            Vector3 left = Transform.WorldRotation * new Vector3(1f, 0f, 0f);
            float strafe = speed > 0.01f ? Vector3.Dot(velocity, left) / speed : 0f;
            float ahead = speed > 0.01f ? Vector3.Dot(velocity, Facing) / speed : 1f;   // the golem faces +Z (Facing)

            GolemAnimation.Moving(animatedParts, speed, strafe, elite, ahead);   // an elite's legs get Pose too
            if (!warnedNoAnimator && !GolemAnimation.HasWalk(body.Animator, speed))
            {
                warnedNoAnimator = true;
                Log.Warning("[Enemy] " + Entity.Name + ": its \"Body\" has no Animator with a Speed parameter - no walk animation");
            }
        }

        // Called from OnDamaged.
        void AnimateHit()
        {
            if (body == null) return;

            // Which side the hit came from: towards its target if it has one, else from
            // opposite the knockback, else the front.
            Vector3 from = Vector3.Zero;
            if (!ReferenceEquals(target, null) && target.IsAlive) from = Flat(target.Transform.WorldPosition - Position);
            else if (LastKnockback.Length > 1e-3f) from = Flat(LastKnockback) * -1f;

            int direction = 0;
            if (from.Length > 1e-3f)
            {
                from = from.Normalized;
                float ahead = Vector3.Dot(from, Facing);
                float side = Vector3.Dot(from, Transform.WorldRotation * new Vector3(1f, 0f, 0f));
                if (ahead >= 0.7071f) direction = 0;          // within 45 degrees of straight ahead
                else if (ahead <= -0.7071f) direction = 1;    // within 45 degrees of straight behind
                else direction = side > 0f ? 2 : 3;
            }
            GolemAnimation.HitReact(animatedParts, direction);
        }

        // Called from EnemyWeapon at the three moments of an attack.
        void AnimateAttackStart()
        {
            ResetSlash();
            if (previewSpinnerWindup)
            {
                if (attackAnimation == "Spinner") GolemAnimation.SpinWindup(animatedParts);
                return;
            }
            if (attackAnimation == "Slash") PlanSlash(NextAttackType());
            else if (attackAnimation == "Cannon") GolemAnimation.Charge(animatedParts);
            if (melee && WeaponSwingTime <= 0f) SwingWeapon();   // else EnemyWeapon starts it so it connects on the hit
        }

        // --- a melee swing timed by its clip (animation plan step 5) ----------------------------- //

        // How late the body's Hit may come before the damage lands without it (a hit stop holds the clip, and a
        // slash cut short by a hit reaction never sends it).
        const float HitEventSlack = 0.25f;
        string slashState;           // the body state this attack's slash plays (its Hit's AnimationEvent.State)
        int slashType;
        float slashAt = -1f;         // attack age the slash is to start at (-1: started, or none to start)
        bool hitOnEvent, hitHeard;   // the damage waits for the body's Hit; it came
        float hitLate;               // how much later than the move's Release At the clip's Hit comes (0 almost always)
        static readonly List<string> warnedSlashes = new List<string>();   // "<enemy kind>/<state>": each said once (per Editor run)

        void ResetSlash() { slashAt = -1f; hitOnEvent = false; hitHeard = false; hitLate = 0f; }

        // The slash this attack plays, and when: a melee move's damage lands on its clip's Hit, and the slash starts
        // that much before the move's Release At (at once if the clip cannot strike that soon: everything waits).
        void PlanSlash(int type)
        {
            Animator animator = body != null && body.HasComponent<Animator>() ? body.Animator : null;
            slashType = type;
            slashState = GolemAnimation.SlashState(animator, type);
            float hitIn = melee && animator != null ? animator.EventTime(slashState, GolemAnimation.Events.Hit) : -1f;
            if (hitIn >= 0f)
            {
                hitOnEvent = true;
                float release = fireDuration * releaseFrame;
                hitLate = Math.Max(0f, hitIn - release);
                float wait = release - hitIn;
                if (wait > 1f / 60f) { slashAt = wait; return; }   // less than half a frame early does not show
            }
            else if (melee && animator != null && SayOnce(EnemyKind() + "/" + slashState))
                Log.Warning("[Enemy] " + Entity.Name + ": " + (animator.HasState(slashState) ? "its body's " + slashState + " clip has no Hit event"
                                                                                          : "its body has no state " + slashState)
                            + ", so its melee hits land at the move's Release At. Put one on the clip in the Animator panel's Timeline.");
            GolemAnimation.Slash(animatedParts, type);
        }

        // UpdateWeapon, every frame of an attack: a slash that waits starts now.
        void UpdateSlash(float attackAge)
        {
            if (slashAt < 0f || attackAge < slashAt) return;
            slashAt = -1f;
            GolemAnimation.Slash(animatedParts, slashType);
        }

        // Has the hit's moment come (UpdateWeapon)? A slash with a Hit: when the body's clip sends it; at its time if the
        // slash was cut short (a hit reaction took the body: its Hit will not come), as before; HitEventSlack later at
        // the latest. Otherwise at the move's Release At, as before.
        bool HitDue(float attackAge)
        {
            if (!hitOnEvent) return attackAge >= ReleaseTime;
            if (hitHeard) return true;
            if (attackAge < ReleaseTime) return false;
            Animator animator = body != null && body.HasComponent<Animator>() ? body.Animator : null;
            bool slashing = animator != null && slashAt < 0f && animator.IsInState(slashState);
            if (!slashing) return true;
            if (attackAge < ReleaseTime + HitEventSlack) return false;
            if (SayOnce("late " + EnemyKind() + "/" + slashState))
                Log.Warning("[Enemy] " + Entity.Name + ": its " + slashState + " has not sent its Hit " + HitEventSlack + " s after its clip has it; the hit landed without it.");
            return true;
        }

        // True the first time `key` is asked about, for all enemies (each warning is said once).
        static bool SayOnce(string key)
        {
            if (warnedSlashes.Contains(key)) return false;
            warnedSlashes.Add(key);
            return true;
        }

        // Which kind of enemy, for saying a thing once for all of its kind: its name without a spawned copy's " (3)".
        string EnemyKind()
        {
            string name = Entity.Name ?? "";
            int cut = name.LastIndexOf(" (", StringComparison.Ordinal);
            return cut > 0 && name.EndsWith(")", StringComparison.Ordinal) ? name.Substring(0, cut) : name;
        }

        // The body's clips' events: the slash's Hit lands the damage (UpdateWeapon, this frame). Every part's
        // events also play the cues dropped on them in the Animator's Timeline (AnimationCues.cs: a sound, an effect).
        public override void OnAnimationEvent(AnimationEvent e)
        {
            base.OnAnimationEvent(e);
            AnimationCues.Play(e);
            if (hitOnEvent && !hitHeard && body != null && e.Source == body && e.Is(GolemAnimation.Events.Hit) && e.State == slashState)
                hitHeard = true;
        }

        // The equipped melee weapon's own Fire clip (MaceArm_Fire, SwordArm_Fire). Once per attack.
        void SwingWeapon()
        {
            if (weaponSwung) return;
            weaponSwung = true;
            GolemAnimation.WeaponFire(equippedWeaponAnimator);
        }

        void AnimateAttackRelease()
        {
            if (!melee) SpawnFireVfx();   // EnemyWeapon.cs
            if (attackAnimation == "Cannon") GolemAnimation.CannonFire(animatedParts);
            else if (!melee) GolemAnimation.WeaponFire(equippedWeaponAnimator);
        }

        void AnimateAttackCancel()
        {
            if (attackAnimation == "Slash" || attackAnimation == "Cannon" || attackAnimation == "Spinner") GolemAnimation.Cancel(animatedParts);
        }

    }
}
