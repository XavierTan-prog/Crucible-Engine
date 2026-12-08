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
*      - Spin (Ctrl): for the ability's duration everything inside a circle
*        round the mech takes spinDamagePercent of the equipped weapons'
*        damage per second. The weapons only look like they fire. The circle
*        (MechAbilityVfx.cs draws it) is a little wider than the longest melee
*        range, or a ranged weapon's range capped at spinRangedRadiusGolems.
*
*    Melee timing (meleeFollowsAnimation): a sword or mace hit lands on its
*    clip's hit frame instead of at the click, and the next attack is free at
*    the clip's cancel frame instead of after 1 / FireRate.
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
        public Prefab setRigOverride;               // testing without the menu: a whole set's rig (legs with a "Torso Rig" child); wins over torsoRigOverride
        public Prefab headOverride;                 // testing without the menu: the head part prefab mounted in place of the mech's own
        public float comboResetSeconds = 0.9f;      // after a weapon's own interval, how long the next attack still continues the combo
        public bool meleeFollowsAnimation = true;   // sword / mace: the hit lands on the clip's hit frame and the next attack is free at its cancel frame (no FireRate wait)
        public float spinMeleeRadiusScale = 1.25f;  // Spin with only melee weapons: this x the longest melee range
        public float spinRangedRadiusGolems = 4f;   // Spin with a ranged weapon: its range, but never more than this
        public float spinDamagePercent = 100f;      // Spin: this share of the equipped weapons' damage per second (damage x attacks per second, summed)
        public float spinMoveScale = 0.6f;          // Spin: walking / running speed x this while it runs (1 = no slow-down)
        public float spinTickSeconds = 0.25f;       // Spin: how often that damage is applied   // Spin: a melee weapon hits everything this close (or its own range, if longer)

        Entity torsoRig;                // the spawned torso rig (Spinner), or null with the authored torso
        Entity authoredTorso;           // with a rig: the mech's own torso entity (hidden), whose mounts hold the starting parts
        Entity legsRig;                 // a set rig's own legs (the Spinner set's ball legs), or null with the mech's own
        // Legs picked up in play change the mech's leg MODEL too: a legs rig (the legs with a "Hip Mount"
        // on their hip socket) is stood in place of the current legs and the torso is moved onto it.
        public Prefab legsRigBiped;                 // "Prefabs/Player/Legs Rig Biped": every legs part but the ball
        public Prefab legsRigBall;                  // "Prefabs/Player/Legs Rig Ball": big_ball_legs
        Entity pendingHead; int pendingHeadFrames;
        int lastBodySide = -1, lastBodyKind, lastBodyCombo;
        float lastBodyAttackAt = -100f, lastBodyInterval, torsoBusyUntil;
        float spinRadius, spinNextTick;
        readonly float[] spinVisualAt = new float[SocketCount];

        sealed class PendingMelee { public MechWeapon Weapon; public float Due; public bool AllRound; }
        readonly List<PendingMelee> pendingMelee = new List<PendingMelee>();
        bool maceHeld; float maceHeldUntil; Animator maceHeldModel;
        // Melee trails: particle emitters "Trail 1..3" on the weapon part (along a blade), switched on
        // for the fast part of each swing. They emit in world space, so the swing leaves a streak.
        public float trailLeadSeconds = 0.22f;      // on this long before the hit lands
        public float trailTailSeconds = 0.12f;      // and off this long after it
        sealed class TrailRun { public MechPart Part; public float From, Until; public bool On; }
        readonly List<TrailRun> trailRuns = new List<TrailRun>();
        bool spinning;

        /// <summary>Walking / running speed scale while the Spinner's Spin runs (1 otherwise).</summary>
        public float SpinSpeedMultiplier { get { return spinning ? MechMath.Clamp(spinMoveScale, 0.05f, 1f) : 1f; } }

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
            HookDeathRagdoll(); // MechDeathRagdoll.cs
            Prefab set = setRigOverride != null ? setRigOverride
                       : TorsoSelector.HasChoice ? TorsoSelector.ChosenGameSet : null;
            Prefab rig = set != null ? set
                       : torsoRigOverride != null ? torsoRigOverride
                       : TorsoSelector.HasChoice ? TorsoSelector.ChosenGameTorso : null;
            if (rig == null) return;
            Entity legs = string.IsNullOrEmpty(legsEntityName) ? null : Entity.FindChild(legsEntityName);
            Entity authored = string.IsNullOrEmpty(torsoEntityName) ? null : Entity.FindChild(torsoEntityName);
            if (legs == null || authored == null)
            {
                Log.Warning("MechPlayer: cannot fit torso rig " + rig.Name + " (needs '" + legsEntityName + "' and '" + torsoEntityName + "').");
                return;
            }
            if (set != null)
            {
                // A whole set: its own legs stand where the mech's are (same parent, same pose), with
                // the torso rig on their hip socket. The mech's legs stay as they are, unseen.
                Entity visual = legs.Transform.Parent;
                legsRig = visual != null ? set.Instantiate(visual) : null;
                torsoRig = legsRig != null ? legsRig.FindChild("Torso Rig") : null;
                if (torsoRig == null)
                {
                    Log.Warning("MechPlayer: set rig " + set.Name + " could not be fitted (it needs a 'Torso Rig' child).");
                    if (legsRig != null) Entity.Destroy(legsRig);
                    legsRig = null;
                    return;
                }
                legs.SetEnabled<MeshRenderer>(false);
                legsEntity = legsRig;              // the movement drives these legs from now on
                legsAnimator = legsRig.Animator;
                legsAudio = legs.GetComponent<AudioSource>();
            }
            else torsoRig = rig.Instantiate(legs);   // its SocketAttachment puts it on the legs' hip socket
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

        // Equip (legs): the mech's legs take the look of the part just picked up, and the pickup left on
        // the ground takes the look of the legs it has become.
        void SwapLegsModel(MechPartDef picked, MechPart pickup)
        {
            if (picked == null) return;
            bool wantBall = picked.Id == "big_ball_legs";
            Prefab rig = wantBall ? legsRigBall : legsRigBiped;
            Entity own = string.IsNullOrEmpty(legsEntityName) ? null : Entity.FindChild(legsEntityName);
            Entity current = legsRig != null && legsRig.IsAlive ? legsRig : own;
            if (rig == null || current == null) return;
            if ((current.Name == "Legs Ball") == wantBall) return;   // it looks like that already

            Entity visual = own != null ? own.Transform.Parent : current.Transform.Parent;
            Entity torso = torsoRig != null ? torsoRig : string.IsNullOrEmpty(torsoEntityName) ? null : Entity.FindChild(torsoEntityName);
            if (visual == null || torso == null) return;
            Entity fresh = rig.Instantiate(visual);
            Entity hip = fresh != null ? fresh.FindChild("Hip Mount") : null;
            if (hip == null)
            {
                Log.Warning("MechPlayer: legs rig " + rig.Name + " could not be fitted (it needs a 'Hip Mount' child).");
                if (fresh != null) Entity.Destroy(fresh);
                return;
            }
            Entity pickupModel = pickup != null ? pickup.Entity.FindChild("Model") : null;
            if (pickupModel != null && pickupModel.HasComponent<MeshRenderer>() && current.HasComponent<MeshRenderer>())
                pickupModel.MeshRenderer.Model = current.MeshRenderer.Model;

            // The torso leaves the hip socket it was authored on (once; after that it rides a Hip Mount,
            // which is a plain parent) and goes onto the new legs' hip.
            torso.Transform.DetachSocket(false);
            if (!torso.Transform.SetParent(hip, false))
            {
                Log.Warning("MechPlayer: the torso could not be moved onto " + rig.Name + ".");
                return;
            }
            if (own != null) own.SetEnabled<MeshRenderer>(false);
            if (legsRig != null && legsRig.IsAlive && legsRig != fresh) Entity.Destroy(legsRig);
            legsRig = fresh;
            legsEntity = fresh;
            legsAnimator = fresh.Animator;
            if (legsAudio == null && own != null) legsAudio = own.GetComponent<AudioSource>();
        }

        // BuildLoadout, per socket: a set's head (the Dome head) is mounted in place of the mech's own,
        // so the head that has the ability is the head that is seen.
        MechPart SetHeadPart(MechSocket socket, MechPart own, Entity mount)
        {
            if (socket != MechSocket.Head || mount == null) return own;
            Prefab head = headOverride != null ? headOverride
                        : TorsoSelector.HasChoice ? TorsoSelector.ChosenGameHead : null;
            if (head == null) return own;
            Entity spawned = head.Instantiate(mount);
            MechPart part = spawned != null ? spawned.GetComponent<MechPart>() : null;
            if (part == null)
            {
                // Spawned while the level starts: its MechPart does not exist yet. The mech's own head
                // stays for now and UpdatePendingHead swaps them when it does.
                pendingHead = spawned; pendingHeadFrames = 0;
                return own;
            }
            if (part.Def == null) part.BecomePart(MechPartCatalogue.Find(part.partId), null);   // spawned this frame: its OnCreate may not have run
            if (own != null) own.Entity.SetActive(false);
            return part;
        }

        // UpdateBodyAnimation: the set's head, once its script is there (see SetHeadPart).
        void UpdatePendingHead()
        {
            if (pendingHead == null) return;
            int s = (int)MechSocket.Head;
            MechPart part = pendingHead.IsAlive ? pendingHead.GetComponent<MechPart>() : null;
            if (part == null || part.Def == null)
            {
                if (pendingHead.IsAlive && ++pendingHeadFrames < 300) return;
                Log.Warning("MechPlayer: the set's head could not be mounted (its prefab needs a MechPart).");
                if (pendingHead.IsAlive) Entity.Destroy(pendingHead);
                pendingHead = null;
                return;
            }
            pendingHead = null;
            if (mounts[s] == null) { Entity.Destroy(part.Entity); return; }
            MechPart own = mountedParts[s];
            if (own != null && own != part) own.Entity.SetActive(false);
            part.AttachTo(mounts[s], MechSocket.Head);
            mountedParts[s] = part;
            equipped[s] = part.Def;
            socketWeapons[s] = part.Weapon;
            RefreshLoadout(false);
            Log.Info("MechPlayer: the set's head (" + part.Def.Name + ") is mounted.");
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
                // The spin combo's own rhythm: the start clip is 42 frames with its hit on 30, each loop 30 with its hit on 20.
                float wait = starting ? 42f / 30f : 1f;
                if (meleeFollowsAnimation) { DelayQueuedMelee(weapon, starting ? 1f : 20f / 30f); weapon.SetReadyIn(now, wait); }
                else wait = weapon.ShotInterval;
                maceHeldUntil = now + wait + 0.25f;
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
                             && now - lastBodyAttackAt <= lastBodyInterval + Math.Max(0f, comboResetSeconds);
            if (continues)
                combo = kind == 2 ? (lastBodyCombo == 2 ? 3 : 2)     // slam 1, 2, 1-chained, 2, ...
                                  : lastBodyCombo % 3 + 1;           // sword 1, 2, 3, 1, ...
            lastBodySide = side; lastBodyKind = kind; lastBodyCombo = combo; lastBodyAttackAt = now;
            lastBodyInterval = weapon.ShotInterval;
            torsoBusyUntil = now + 1f;
            float hitAfter, freeAfter;
            if (meleeFollowsAnimation && MoveTiming(torsoRig != null, kind, combo, out hitAfter, out freeAfter))
            {
                // The damage lands on the clip's hit frame, from where the mech is then. The Spinner's sword hit 3
                // is a full turn, so it hits all round instead of in front.
                DelayQueuedMelee(weapon, hitAfter, torsoRig != null && kind == 1 && combo == 3);
                weapon.SetReadyIn(now, freeAfter);     // and the next attack is free at its cancel frame
                lastBodyInterval = freeAfter;
                StartTrail(mounted, now + Math.Max(0f, hitAfter - trailLeadSeconds), now + hitAfter + Math.Max(0f, trailTailSeconds));
            }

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

        // Hit and cancel frames (30 fps) of the Set 1 melee clips, from their markers (<MODEL>.clips.json).
        // Re-check these if the clips are re-timed.
        static bool MoveTiming(bool spinner, int kind, int combo, out float hit, out float free)
        {
            int h = 0, c = 0;
            if (kind == 1 && spinner)  { h = combo == 1 ? 21 : combo == 2 ? 17 : 12; c = combo == 1 ? 28 : combo == 2 ? 26 : 40; }
            else if (kind == 1)        { h = combo == 1 ? 22 : combo == 2 ? 20 : 23; c = combo == 1 ? 27 : combo == 2 ? 25 : 28; }
            else if (kind == 2)        { h = 25; c = 31; }     // all three slams
            hit = h / 30f; free = c / 30f;
            return c > 0;
        }

        // ResolveHit: a melee attack was accepted. It lands at once unless AnimateBodyAttack (later in the same
        // TryUseWeapon) moves it to the clip's hit frame.
        void StartTrail(MechPart part, float from, float until)
        {
            if (part == null) return;
            if (part.Entity.FindChild("Trail 1") == null)
            {
                if (part.trailVfx == null || part.trailVfx.Instantiate(part.Entity) == null) return;
            }
            for (int i = trailRuns.Count - 1; i >= 0; i--)
                if (trailRuns[i].Part == part) { if (trailRuns[i].On) SetTrail(part, false); trailRuns.RemoveAt(i); }
            trailRuns.Add(new TrailRun { Part = part, From = from, Until = until });
        }

        void UpdateTrails(float now)
        {
            for (int i = trailRuns.Count - 1; i >= 0; i--)
            {
                TrailRun run = trailRuns[i];
                if (!run.Part.Entity.IsAlive) { trailRuns.RemoveAt(i); continue; }
                if (!run.On && now >= run.From) { run.On = true; SetTrail(run.Part, true); }
                if (now >= run.Until || !run.Part.IsMounted) { SetTrail(run.Part, false); trailRuns.RemoveAt(i); }
            }
        }

        static void SetTrail(MechPart part, bool on)
        {
            for (int i = 1; i <= 3; i++)
            {
                Entity trail = part.Entity.FindChild("Trail " + i);
                if (trail == null || !trail.HasComponent<ParticleEmitter>()) continue;
                if (on) trail.ParticleEmitter.Play(); else trail.ParticleEmitter.Stop();
            }
        }

        void QueueMelee(MechWeapon weapon)
        {
            pendingMelee.Add(new PendingMelee { Weapon = weapon, Due = Time.ElapsedTime });
        }

        void DelayQueuedMelee(MechWeapon weapon, float seconds, bool allRound = false)
        {
            for (int i = pendingMelee.Count - 1; i >= 0; i--)
                if (pendingMelee[i].Weapon == weapon)
                {
                    pendingMelee[i].Due = Time.ElapsedTime + Math.Max(0f, seconds);
                    pendingMelee[i].AllRound = allRound;
                    return;
                }
        }

        void UpdatePendingMelee(float now)
        {
            for (int i = 0; i < pendingMelee.Count; )
            {
                PendingMelee pending = pendingMelee[i];
                if (now < pending.Due || meleeWeapon != null) { i++; continue; }   // not yet, or an assisted swing is still sliding in
                pendingMelee.RemoveAt(i);
                if (Health.IsDead || !IsStillEquipped(pending.Weapon)) continue;   // swapped off before it landed
                UseHitSoundOf(pending.Weapon);
                if (pending.AllRound) AllRoundMeleeHit(pending.Weapon);
                else StartMelee(pending.Weapon, Transform.WorldPosition);
                hitSoundPart = null;
            }
        }

        // A melee hit on everything within the weapon's range, whichever way the mech faces (a spinning attack).
        void AllRoundMeleeHit(MechWeapon weapon)
        {
            Vector3 origin = Transform.WorldPosition;
            float reach = Math.Max(1f, weapon.Def.Range) * 1.1f;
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
        }

        // UpdateAbilities, every frame: lets the Spinner's mace combo wind down, and runs Spin.
        void UpdateBodyAnimation(float now)
        {
            UpdatePendingHead();
            UpdateTrails(now);
            UpdateBuffGlow(now);   // MechAbilityVfx.cs
            if (maceHeld && now > maceHeldUntil)
            {
                maceHeld = false;
                Animator torso = AnimatorOf(TorsoVisual());
                if (torso != null) torso.SetBool("AttackHeld", false);
                if (maceHeldModel != null) maceHeldModel.SetBool("AttackHeld", false);
                maceHeldModel = null;
                torsoBusyUntil = now + 1f;
            }
            UpdatePendingMelee(now);
            UpdateAxeFlights(now, Time.DeltaTime);   // MechAxeBoomerang.cs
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
            bool wasSpinning = spinning;
            if (active != spinning)
            {
                spinning = active;
                if (active && maceHeld) { maceHeld = false; maceHeldUntil = 0f; }
                SetSpinAnimation(active);
                if (!active) torsoBusyUntil = now + 1.2f;   // the wind-down clip
            }
            if (!spinning) return;
            if (!wasSpinning) { spinRadius = SpinRadius(); spinNextTick = now; for (int k = 0; k < spinVisualAt.Length; k++) spinVisualAt[k] = now; }

            // The weapons only LOOK like they fire: ranged ones flash and sound at their own rate, no shot leaves.
            foreach (MechWeapon weapon in Weapons)
            {
                if (weapon == null || weapon.IsMelee || now < spinVisualAt[(int)weapon.Socket]) continue;
                spinVisualAt[(int)weapon.Socket] = now + weapon.ShotInterval;
                MechPart mounted = mountedParts[(int)weapon.Socket];
                if (mounted != null) mounted.PlayAttack();
            }

            // The damage: everything inside the circle takes a share of the equipped weapons' damage per second.
            if (now < spinNextTick) return;
            float tick = Math.Max(0.05f, spinTickSeconds);
            spinNextTick = now + tick;
            float damage = SpinDamagePerSecond() * tick;
            if (damage <= 0f) return;
            Vector3 origin = Transform.WorldPosition;
            var targets = new List<MechCombatTargets.Target>(MechCombatTargets.All);
            foreach (var target in targets)
            {
                if (!target.Entity.IsAlive) continue;
                if (MechMath.Flat(target.Entity.Transform.WorldPosition - origin).Length > spinRadius) continue;
                target.OnDamage(damage, origin);   // no hit stop or hit sound per tick: it would stutter four times a second
            }
        }

        /// <summary>Spin's reach in metres: melee only = a little beyond the longest melee range; with a ranged weapon = its range, capped.</summary>
        float SpinRadius()
        {
            float melee = 0f, ranged = 0f;
            foreach (MechWeapon weapon in Weapons)
            {
                if (weapon == null) continue;
                if (weapon.IsMelee) melee = Math.Max(melee, weapon.Def.Range);
                else ranged = Math.Max(ranged, weapon.Def.Range);
            }
            float reach = melee * Math.Max(1f, spinMeleeRadiusScale);
            if (ranged > 0f) reach = Math.Max(reach, Math.Min(ranged, spinRangedRadiusGolems * MechPartDef.MetresPerGolem));
            return reach > 0f ? reach : MechPartDef.MetresPerGolem;   // no weapons at all: one golem length
        }

        float SpinDamagePerSecond()
        {
            float total = 0f;
            foreach (MechWeapon weapon in Weapons)
                if (weapon != null) total += Math.Max(0f, weapon.Def.Damage) * Math.Max(0f, weapon.Def.FireRate);
            return total * Math.Max(0f, spinDamagePercent) / 100f * DamageMultiplier;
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
    }
}
