/*************************************************************************
* \file:         MechBodyAnimation.cs
* \date          29 November 2026
* \version       1.0
* \brief         MechPlayer's Set 1 body animation and the Spinner torso:
*                the torso / head play the move that goes with each arm
*                attack, the torso kicks when a shoulder weapon fires, a
*                torso chosen in the main menu can bring its own rig, and
*                the Spinner's ability (Spin) fires every weapon.
*
* \details
*    The other half of the AC_* controllers in Assets/Animation/Set1 (see the
*    README there for every parameter). Nothing here changes damage, timing or
*    input: MechPlayer decides that an attack happened, this only tells the
*    animators, so removing the calls (TryUseWeapon, RequestAbility,
*    UpdateAbilities, BuildLoadout) takes it all out again.
*
*    Arm attacks. Sword and mace count a combo per arm: an attack soon after
*    the last one (the weapon's interval + comboResetSeconds) plays the next
*    hit, otherwise hit 1 again. Sword: 1, 2, 3, 1 ...  Mace on the Specialist:
*    1, 2, 3, 2, 3 ... (3 is slam 1 again, chained from slam 2). The throwing
*    axe has one throw. The legs keep their walk: they are driven by Pose /
*    Speed and an attack must not root the feet while the mech is moving.
*
*    The Spinner torso (TORSO_Spinner, AC_TORSO_Spinner) has other sockets
*    than the Specialist's, and a script cannot change a model's root node or
*    controller, so it is a prefab of its own ("Torso Spinner Rig": the torso
*    with its Mount Head / ShoulderL / ArmL / ArmR). The torso slot picked in
*    the main menu carries it (TorsoSlot.gameTorso); at the first frame it is
*    spawned under the legs, the authored torso's mesh is hidden and the
*    starting parts move onto the new mounts. It has ONE shoulder socket, so
*    ShoulderR takes no part with it.
*      - sword: hits 1 and 2 are slashes, hit 3 the triple spin; a blaster on
*        the other arm swings outward for it (its SwordSpin trigger).
*      - mace: one attack starts the spin combo and it keeps hitting while
*        attacks keep coming (hold the button), then winds down.
*      - Spin (Ctrl): for the ability's duration every weapon attacks as fast
*        as it can, wherever the mech aims; melee weapons hit everything
*        within spinMeleeReachGolems around the mech instead of in front
*        (MechAbilityVfx.cs shows that circle on the ground).
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        // --- Set 1 body animation / torso rigs ------------------------------------------- //
        public Prefab torsoRigOverride;             // testing without the menu: a torso rig prefab (set startTorso to its part id too)
        public float comboResetSeconds = 0.9f;      // after a weapon's own interval, how long the next attack still continues the combo
        public float spinMeleeReachGolems = 1f;     // Spin: a melee weapon hits everything this close (or its own range, if longer)

        Entity torsoRig;                // the spawned torso rig (Spinner), or null with the authored torso
        Entity authoredTorso;           // with a rig: the mech's own torso entity (hidden), whose mounts hold the starting parts
        int lastBodySide = -1, lastBodyKind, lastBodyCombo;
        float lastBodyAttackAt = -100f, torsoBusyUntil;
        bool maceHeld; float maceHeldUntil; Animator maceHeldModel;
        bool spinning;

        /// <summary>The torso came from a rig prefab (the Spinner) rather than the one authored on the mech.</summary>
        public bool HasTorsoRig { get { return torsoRig != null; } }

        static Animator AnimatorOf(Entity entity)
        {
            return entity != null && entity.IsAlive && entity.HasComponent<Animator>() ? entity.Animator : null;
        }

        Entity TorsoVisual()
        {
            if (torsoRig != null && torsoRig.IsAlive) return torsoRig;
            return string.IsNullOrEmpty(torsoEntityName) ? null : Entity.FindChild(torsoEntityName);
        }

        Animator PartModelAnimator(MechSocket socket)
        {
            MechPart part = mountedParts[(int)socket];
            return part != null ? AnimatorOf(part.Entity.FindChild("Model")) : null;
        }

        // BuildLoadout, before the mounts are looked up: spawn the chosen torso's rig, if it has one.
        void InstallTorsoRig()
        {
            HookAbilityVfx();   // MechAbilityVfx.cs
            Prefab rig = torsoRigOverride != null ? torsoRigOverride
                       : TorsoSelector.HasChoice ? TorsoSelector.ChosenGameTorso : null;
            if (rig == null) return;
            Entity legs = string.IsNullOrEmpty(legsEntityName) ? null : Entity.FindChild(legsEntityName);
            Entity authored = string.IsNullOrEmpty(torsoEntityName) ? null : Entity.FindChild(torsoEntityName);
            if (legs == null || authored == null)
            {
                Log.Warning("MechPlayer: cannot fit torso rig " + rig.Name + " (needs '" + legsEntityName + "' and '" + torsoEntityName + "').");
                return;
            }
            torsoRig = rig.Instantiate(legs);   // its SocketAttachment puts it on the legs' hip socket
            if (torsoRig == null) { Log.Warning("MechPlayer: torso rig " + rig.Name + " could not be spawned."); return; }
            authored.SetEnabled<MeshRenderer>(false);   // its mounts stay where they are, emptied below
            authoredTorso = authored;
            Log.Info("MechPlayer: torso rig " + rig.Name + " fitted.");
        }

        // Where the mech's own mount for a socket is. With a rig fitted there are two "Mount ArmL"s under
        // the legs, so the authored one is looked up under the authored torso, never by a search from the root.
        Entity AuthoredMount(MechSocket socket)
        {
            return (torsoRig != null && authoredTorso != null ? authoredTorso : Entity).FindChild(MountName(socket));
        }

        // The mount a socket uses: the rig's when there is one (null if the rig has no such socket).
        Entity RigMount(MechSocket socket, Entity authored)
        {
            if (torsoRig == null || socket == MechSocket.Torso || socket == MechSocket.Legs) return authored;
            return torsoRig.FindChild(MountName(socket));
        }

        // 1 sword, 2 mace, 3 throwing axe (the Weapon parameter of the AC_ controllers); 0 = no body move.
        static int BodyWeaponKind(MechPartDef def)
        {
            switch (def != null ? def.Id : "")
            {
                case "sword":        return 1;
                case "mace":         return 2;
                case "throwing_axe": return 3;
                default:             return 0;
            }
        }

        // TryUseWeapon, once an attack is accepted (after the part's own PlayAttack).
        void AnimateBodyAttack(MechWeapon weapon, MechPart mounted, float now)
        {
            if (weapon == null || spinning) return;   // during Spin the spin clips own the torso and the arms
            Animator torso = AnimatorOf(TorsoVisual());
            MechSocket socket = weapon.Socket;
            if (socket == MechSocket.ShoulderL || socket == MechSocket.ShoulderR)
            {
                // Only from rest: the recoil would otherwise wait for the swing to end and play late.
                if (torso == null || now < torsoBusyUntil) return;
                torso.SetInteger("ShoulderSide", socket == MechSocket.ShoulderR ? 1 : 0);
                torso.SetTrigger("ShoulderFire");
                return;
            }
            if (socket != MechSocket.ArmL && socket != MechSocket.ArmR) return;

            int side = socket == MechSocket.ArmR ? 1 : 0;
            int kind = BodyWeaponKind(weapon.Def);
            Animator model = mounted != null ? AnimatorOf(mounted.Entity.FindChild("Model")) : null;
            if (model != null) model.SetInteger("Side", side);   // the axe's own throw is left- or right-handed
            if (kind == 0) return;

            if (torsoRig != null && kind == 2)
            {
                // Spinner + mace: one Attack starts the spin combo; AttackHeld keeps it hitting until
                // the attacks stop coming (UpdateBodyAnimation lets go).
                bool starting = !maceHeld;
                maceHeld = true;
                maceHeldUntil = now + weapon.ShotInterval + 0.2f;
                maceHeldModel = model;
                torsoBusyUntil = maceHeldUntil + 1f;
                if (torso != null)
                {
                    torso.SetBool("AttackHeld", true);
                    if (starting) { torso.SetInteger("Weapon", kind); torso.SetInteger("Side", side); torso.SetTrigger("Attack"); }
                }
                if (model != null)
                {
                    model.ResetTrigger("Fire");   // MechPart.PlayAttack asked for a slam; this is the spin
                    model.SetInteger("Style", 1);
                    model.SetBool("AttackHeld", true);
                    if (starting) model.SetTrigger("Attack");
                }
                return;
            }

            int combo = 1;
            bool continues = kind != 3 && side == lastBodySide && kind == lastBodyKind
                             && now - lastBodyAttackAt <= weapon.ShotInterval + Math.Max(0f, comboResetSeconds);
            if (continues)
                combo = kind == 2 ? (lastBodyCombo == 2 ? 3 : 2)     // slam 1, 2, 1-chained, 2, ...
                                  : lastBodyCombo % 3 + 1;           // sword 1, 2, 3, 1, ...
            lastBodySide = side; lastBodyKind = kind; lastBodyCombo = combo; lastBodyAttackAt = now;
            torsoBusyUntil = now + 1f;

            // The Spinner's head stays put; the Specialist's follows its torso.
            Animator head = torsoRig == null ? PartModelAnimator(MechSocket.Head) : null;
            foreach (Animator animator in new[] { torso, head })
            {
                if (animator == null) continue;
                animator.SetInteger("Weapon", kind);
                animator.SetInteger("Side", side);
                animator.SetInteger("Combo", combo);
                animator.SetTrigger("Attack");
            }
            if (kind == 2 && model != null)
            {
                model.ResetTrigger("Fire");   // the mace plays the same slam as the torso, not always slam 1
                model.SetInteger("Style", 0);
                model.SetInteger("Combo", combo);
                model.SetTrigger("Attack");
            }
            if (torsoRig != null && kind == 1 && combo == 3)
            {
                // The Spinner's sword hit 3 is the triple spin: a blaster on the other arm points outward for it.
                Animator other = PartModelAnimator(side == 0 ? MechSocket.ArmR : MechSocket.ArmL);
                if (other != null) other.SetTrigger("SwordSpin");
            }
        }

        // UpdateAbilities, every frame: lets the Spinner's mace combo wind down, and runs Spin.
        void UpdateBodyAnimation(float now)
        {
            if (maceHeld && now > maceHeldUntil)
            {
                maceHeld = false;
                Animator torso = AnimatorOf(TorsoVisual());
                if (torso != null) torso.SetBool("AttackHeld", false);
                if (maceHeldModel != null) maceHeldModel.SetBool("AttackHeld", false);
                maceHeldModel = null;
                torsoBusyUntil = now + 1f;
            }
            UpdateSpin(now);
            UpdateSpinRing();   // MechAbilityVfx.cs
        }

        // --- the Spinner's ability: Spin ---------------------------------------------------- //

        MechAbility ActiveSpin(float now)
        {
            foreach (MechAbility ability in Abilities)
                if (ability != null && ability.Kind == MechAbilityKind.Spin && ability.IsActive(now)) return ability;
            return null;
        }

        void UpdateSpin(float now)
        {
            bool active = ActiveSpin(now) != null && !Health.IsDead;
            if (active != spinning)
            {
                spinning = active;
                if (active && maceHeld) { maceHeld = false; maceHeldUntil = 0f; }
                SetSpinAnimation(active);
                if (!active) torsoBusyUntil = now + 1.2f;   // the wind-down clip
            }
            if (!spinning || MechHitStop.BlocksNewActions(Entity)) return;
            foreach (MechWeapon weapon in Weapons)
            {
                if (weapon == null) continue;
                if (weapon.IsMelee) SpinMelee(weapon, now);
                else TryUseWeapon(weapon, now);
            }
        }

        void SetSpinAnimation(bool on)
        {
            Animator torso = AnimatorOf(TorsoVisual());
            if (torso != null)
            {
                torso.SetBool("Spin", on);
                if (on) torso.SetBool("AttackHeld", false);
            }
            foreach (MechSocket socket in new[] { MechSocket.ArmL, MechSocket.ArmR })
            {
                Animator model = PartModelAnimator(socket);
                if (model == null) continue;
                model.SetBool("Spin", on);                 // the blaster swings out along the arm
                model.SetBool("AttackHeld", false);
                if (!on) model.ResetTrigger("Fire");       // shots asked for mid-spin must not replay afterwards
            }
        }

        // A melee weapon during Spin: everything around the mech, once per its own attack interval.
        void SpinMelee(MechWeapon weapon, float now)
        {
            if (!IsStillEquipped(weapon) || !weapon.TryAttack(now)) return;
            MechPart mounted = mountedParts[(int)weapon.Socket];
            hitSoundPart = mounted;
            hitSoundAttack = mounted != null ? mounted.BeginAttack() : 0;
            Vector3 origin = Transform.WorldPosition;
            float reach = Math.Max(weapon.Def.Range, spinMeleeReachGolems * MechPartDef.MetresPerGolem);
            float damage = weapon.Def.Damage * DamageMultiplier;
            var targets = new List<MechCombatTargets.Target>(MechCombatTargets.All);
            foreach (var target in targets)
            {
                if (!target.Entity.IsAlive) continue;
                Vector3 offset = MechMath.Flat(target.Entity.Transform.WorldPosition - origin);
                if (offset.Length > reach) continue;
                Vector3 away = offset.Length > 1e-3f ? offset.Normalized : MechMath.Flat(Transform.Forward).Normalized;
                if (ApplyMeleeDamage(target, damage, origin, away)) ConfirmHit(target.Entity, MechHitKind.Melee);
            }
            hitSoundPart = null;
            StartShake(mounted);
            NotifyCombatAction();
        }
    }
}
