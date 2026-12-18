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
*        the other arm swings outward for it (its SwordSpin trigger). Hit 3
*        hits all round, and its hit area stays active for as long as the
*        disc spins (swordSpinHitSeconds): whatever is, or comes, within
*        reach in that time is hit, each target once.
*      - mace: one attack starts the spin combo and it keeps hitting while
*        attacks keep coming (hold the button), then winds down. Its hits
*        are timed from the combo's own start, on the clips' hit frames
*        (MechMaceCombo.cs), and it cannot start again until its wind-down
*        has played, so a new combo always plays in step.
*      - Spin (Ctrl): for the ability's duration
*          - melee weapons hit what they touch: the disc carries each one
*            past everything within its reach once a turn
*            (spinTurnsPerSecond), and each pass is a hit of that weapon
*            (spinMeleeDamagePercent of its damage, its hit sound, the push;
*            no hit stop). Their trails are on for the whole Spin.
*          - ranged weapons only look like they fire: everything inside the
*            circle takes spinDamagePercent of their damage per second.
*        The circle (MechAbilityVfx.cs draws it) is a little wider than the
*        longest melee range, or a ranged weapon's range capped at
*        spinRangedRadiusGolems.
*
*    Melee timing (meleeFollowsAnimation): a sword or mace hit lands on its
*    clip's hit frame instead of at the click, and the next attack is free at
*    the clip's cancel frame instead of after 1 / FireRate. Everything timed
*    against a clip (the hits, the trails) runs on the body's own clock,
*    which stands still while a hit stop holds the mech's animations, so a
*    hit that lands does not put the ones after it ahead of their clips.
*
*    One body move at a time (19 Dec 2026). The legs, torso and head are
*    shared by both arms, so a sword, mace or axe attack from either arm
*    waits until the body's current move reaches its cancel frame (after its
*    hit): bodyMoveFreeAt, on the body's clock. A press that comes earlier is
*    kept (meleeBufferSeconds) and starts then, so the new swing blends in
*    from the last one's follow-through and its hit is timed from its own
*    start. Before, the other arm's attack started at once and cut the swing
*    whose hit was still to land: its damage, sparks and cracks then came
*    with no swing on screen. The Spinner's mace combo keeps itself going.
*
*    Melee trails. A weapon's trails are on only for the fast part of a swing
*    (trailLeadSeconds before the hit to trailTailSeconds after it): the
*    particle emitters "Trail 1..3" and every ribbon (a Trail component) under
*    the weapon part. A ribbon follows the blade. With trailShowsReach its
*    tip is pushed out to the edge of the swing's hit area instead, so the
*    streak shows what the swing hits: the same box or circle the damage
*    uses, measured from the mech.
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
        public float spinDamagePercent = 100f;      // Spin: this share of the equipped RANGED weapons' damage per second (damage x attacks per second, summed)
        public float spinMoveScale = 0.6f;          // Spin: walking / running speed x this while it runs (1 = no slow-down)
        public float spinTickSeconds = 0.25f;       // Spin: how often that damage is applied
        // Spin: a melee weapon hits what it touches. The disc carries it past everything within its reach
        // (its range x spinMeleeRadiusScale) once a turn, and each pass is a hit of that weapon.
        public float spinMeleeDamagePercent = 100f; // Spin: each of those hits does this share of the melee weapon's damage
        // Spin: turns of the disc a second, which is how often a melee weapon comes round to the same target.
        // Keep it at 2.5 x the speed of the SpinLoop state in AC_TORSO_Spinner (the clip is one turn in 0.4 s; the speed is 1.5).
        public float spinTurnsPerSecond = 3.75f;
        // The Spinner's sword hit 3: its all-round hit area stays active this long after the hit frame,
        // and hits whatever is, or comes, within reach in that time, each target once. The clip's hit
        // frame is 12 and its disc spins until frame 24 (3 turns): 12 frames = 0.4 s. 0 = one moment only.
        public float swordSpinHitSeconds = 0.4f;
        // A sword, mace or axe attack pressed while the body is still in its last move (before that move's
        // cancel frame) is kept this long and starts as soon as the body is free; one pressed earlier than this
        // before the body is free is dropped (hold the button instead: arm weapons repeat while held). 0 = no keeping.
        public float meleeBufferSeconds = 0.5f;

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
        float spinRadius, spinNextTick, spinStartedAt;
        readonly float[] spinVisualAt = new float[SocketCount];
        // Spin, melee on contact: when each weapon may next hit each target, the hit sound's own
        // timing, and the weapon parts whose trails Spin switched on.
        readonly MechSpinContacts spinContacts = new MechSpinContacts();
        readonly float[] spinSoundAt = new float[SocketCount];
        readonly int[] spinSoundAttack = new int[SocketCount];
        readonly List<MechPart> spinTrailParts = new List<MechPart>();
        // SpinStart winds back before the disc turns: nothing is touched before the blade moves (its frame 14).
        const float SpinContactDelay = 0.47f;
        // The Spinner's sword hit 3 while its hit area is active (see swordSpinHitSeconds).
        MechWeapon allRoundWeapon; MechPart allRoundPart; int allRoundAttack; float allRoundUntil;
        readonly List<Entity> allRoundHit = new List<Entity>();

        // One body move at a time: when the body's current move reaches its cancel frame (body clock), whose
        // move it is, and the one attack kept until then (with when it was pressed, body clock).
        float bodyMoveFreeAt = -100f; MechWeapon bodyMoveWeapon;
        MechWeapon bufferedMelee; float bufferedMeleeAt;

        sealed class PendingMelee { public MechWeapon Weapon; public float Due; public bool AllRound; }
        readonly List<PendingMelee> pendingMelee = new List<PendingMelee>();
        bool maceHeld; float maceHeldUntil; Animator maceHeldModel; MechWeapon maceHeldWeapon;
        readonly MechMaceCombo maceCombo = new MechMaceCombo();   // the Spinner's mace combo, as its clips play it
        // The body's own clock, for everything timed against a clip (pending hits, trails, the mace
        // combo): seconds like Time.ElapsedTime, but it stands still while a hit stop holds the mech's
        // animations (MechHitStop sets their speed to 0), so those timers stop and go with the clips.
        float bodyClock, bodyClockStep; bool bodyClockHeld;
        // Melee trails, switched on for the fast part of each swing: particle emitters "Trail 1..3" on
        // the weapon part (along a blade; they emit in world space, so the swing leaves a streak) and
        // every ribbon under the part (an entity with a Trail component; off at all other times, see
        // MechPart.SetMounted).
        public float trailLeadSeconds = 0.22f;      // on this long before the hit lands
        public float trailTailSeconds = 0.12f;      // and off this long after it
        // Unticked (the default): a ribbon follows the blade. Ticked: its tip is pushed out to the
        // edge of the swing's hit area, so the streak shows what the swing really hits and not only
        // where the blade is (Trail.SetReach).
        public bool trailShowsReach = false;
        // The hit area as the ribbon draws it: unticked = the damage's own box (exact; a squared-off
        // sweep), ticked = an arc as far out as the box goes ahead (smoother; it shows a little less
        // than the box's corners and more than its sides).
        public bool trailReachRound = false;
        sealed class TrailRun
        {
            public MechPart Part; public MechWeapon Weapon; public float From, Until; public bool On, AllRound;
            public float Ahead = -1f, Side = -1f; public bool Assisted;   // the reach last given to the ribbons
        }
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
        void SwapLegsModel(PartData picked, MechPart pickup)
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
            if (part.Def == null) part.BecomePart(PartData.Find(part.partId), null);   // spawned this frame: its OnCreate may not have run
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
        static int BodyWeaponKind(PartData def)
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
                maceHeldModel = model;
                maceHeldWeapon = weapon;
                if (meleeFollowsAnimation)
                {
                    // The spin combo's own rhythm (MechMaceCombo): the start clip is 42 frames with its hit on
                    // 30, each loop 30 with its hit on 20. This attack's hit is the next one the clips play,
                    // timed from the combo's start; the next attack may come from one frame after it, and has
                    // to come before the clip in play ends, or the combo is let go (UpdateBodyAnimation).
                    if (starting) maceCombo.Begin(bodyClock);
                    float hitAt = maceCombo.AcceptHit(bodyClock);
                    DelayQueuedMelee(weapon, hitAt - bodyClock);
                    weapon.SetReadyIn(now, Math.Max(0f, maceCombo.NextAcceptFrom - bodyClock));
                    maceHeldUntil = now + Math.Max(0f, maceCombo.ContinueBy - bodyClock);
                    torsoBusyUntil = now + Math.Max(0f, maceCombo.RestAt(maceCombo.ContinueBy) - bodyClock);
                    bodyMoveWeapon = weapon; bodyMoveFreeAt = maceCombo.RestAt(maceCombo.ContinueBy);   // the other arm waits for the wind-down
                }
                else
                {
                    maceCombo.Stop();
                    maceHeldUntil = now + weapon.ShotInterval + 0.25f;
                    torsoBusyUntil = maceHeldUntil + 1f;
                }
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
                bool allRound = torsoRig != null && kind == 1 && combo == 3;
                DelayQueuedMelee(weapon, hitAfter, allRound);
                weapon.SetReadyIn(now, freeAfter);     // and the next attack is free at its cancel frame
                bodyMoveWeapon = weapon; bodyMoveFreeAt = bodyClock + freeAfter;   // for either arm (BodyMoveBlocks)
                lastBodyInterval = freeAfter;
                // The trail stays on for as long as the hit area does (hit 3 keeps spinning after its hit frame).
                float hitFor = allRound ? Math.Max(0f, swordSpinHitSeconds) : 0f;
                StartTrail(mounted, weapon, allRound,
                           bodyClock + Math.Max(0f, hitAfter - trailLeadSeconds), bodyClock + hitAfter + hitFor + Math.Max(0f, trailTailSeconds));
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

        // A sword, mace or axe on an arm: an attack that moves the whole body (AnimateBodyAttack).
        bool IsBodyMoveWeapon(MechWeapon weapon)
        {
            return weapon != null && weapon.Def != null && (weapon.Socket == MechSocket.ArmL || weapon.Socket == MechSocket.ArmR)
                   && BodyWeaponKind(weapon.Def) != 0;
        }

        // TryUseWeapon: true while the body's current move has not reached its cancel frame, so this attack
        // must wait (it would cut a swing whose hit is still to land). The Spinner's mace combo is continued
        // by its own weapon. Off without meleeFollowsAnimation (no clip timing) and during Spin.
        bool BodyMoveBlocks(MechWeapon weapon)
        {
            if (!meleeFollowsAnimation || spinning || !IsBodyMoveWeapon(weapon)) return false;
            if (maceHeld && weapon == bodyMoveWeapon) return false;
            return bodyClock < bodyMoveFreeAt;
        }

        // TryUseWeapon, for an attack that has to wait: kept (one at a time, the latest press wins).
        void BufferMelee(MechWeapon weapon)
        {
            if (meleeBufferSeconds <= 0f) return;
            if (bufferedMelee != weapon) { bufferedMelee = weapon; bufferedMeleeAt = bodyClock; }
        }

        // UpdateAttacks, every frame before the attack buttons: the kept attack starts once the body and its
        // weapon are free, or is dropped when it has waited longer than meleeBufferSeconds (body clock, so a
        // hit stop does not use it up).
        void UpdateBufferedMelee(float now)
        {
            MechWeapon weapon = bufferedMelee;
            if (weapon == null) return;
            if (bodyClock - bufferedMeleeAt > meleeBufferSeconds || !IsStillEquipped(weapon)) { bufferedMelee = null; return; }
            if (BodyMoveBlocks(weapon) || weapon.CooldownRemaining(now) > 0f) return;
            bufferedMelee = null;
            TryUseWeapon(weapon, now, false);
        }

        // ResolveHit: a melee attack was accepted. It lands at once unless AnimateBodyAttack (later in the same
        // TryUseWeapon) moves it to the clip's hit frame.
        void StartTrail(MechPart part, MechWeapon weapon, bool allRound, float from, float until)
        {
            if (part == null) return;
            // The particle trail is spawned at the first swing. A part without one still gets its run:
            // it may have a ribbon (a Trail component) instead, or as well.
            if (part.Entity.FindChild("Trail 1") == null && part.trailVfx != null) part.trailVfx.Instantiate(part.Entity);
            for (int i = trailRuns.Count - 1; i >= 0; i--)
                if (trailRuns[i].Part == part) { if (trailRuns[i].On) SetTrail(part, false); trailRuns.RemoveAt(i); }
            trailRuns.Add(new TrailRun { Part = part, Weapon = weapon, AllRound = allRound, From = from, Until = until });
        }

        void UpdateTrails(float now)
        {
            for (int i = trailRuns.Count - 1; i >= 0; i--)
            {
                TrailRun run = trailRuns[i];
                if (!run.Part.Entity.IsAlive) { trailRuns.RemoveAt(i); continue; }
                if (!run.On && now >= run.From) { run.On = true; SetTrail(run.Part, true); }
                if (run.On) AimTrail(run);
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
            CombatVfx.SwingTrail(part.Entity, on);   // the ribbons: every Trail component under the part
        }

        // Gives the run's ribbons the swing's hit area, so their tip is drawn at its edge: how far ahead
        // of the mech it goes and how far to each side (0 = a circle), the same numbers the damage
        // uses. Every frame of the run, because the reach assist can slide the box forward when the hit
        // lands; the ribbons are only told when a number changes.
        void AimTrail(TrailRun run)
        {
            float ahead = 0f, side = 0f;
            bool assisted = false;
            MechWeapon weapon = run.Weapon;
            if (trailShowsReach && weapon != null)
            {
                if (run.AllRound) ahead = Math.Max(1f, weapon.Def.Range) * 1.1f;      // AllRoundMeleeHit's circle
                else if (weapon.Def.MeleeWidth > 0f)                                  // ResolveAuthoredMelee's box
                {
                    ahead = weapon.Def.Range;
                    side = weapon.Def.MeleeWidth * 0.5f;
                }
                else                                                                  // MeleeHit's box
                {
                    ahead = (meleeCenterZ + meleeSizeZ * 0.5f) * unityScale;
                    side = meleeSizeX * 0.5f * unityScale;
                    // An assisted swing is sliding in: its box is that much further out, along the
                    // direction fixed when it started.
                    assisted = meleeWeapon == weapon;
                    if (assisted) ahead += meleeExtension;
                }
                if (trailReachRound) side = 0f;
            }
            if (ahead == run.Ahead && side == run.Side && assisted == run.Assisted) return;
            run.Ahead = ahead; run.Side = side; run.Assisted = assisted;
            // Along the way the mech faces, followed as it turns (a zero direction), as the damage will
            // be; an assisted swing keeps the direction it started with.
            if (ahead > 0f) Trail.SetReachAll(run.Part.Entity, Entity, assisted ? meleeForward : Vector3.Zero, ahead, side);
            else Trail.ClearReachAll(run.Part.Entity);
        }

        void QueueMelee(MechWeapon weapon)
        {
            pendingMelee.Add(new PendingMelee { Weapon = weapon, Due = bodyClock });   // times of pending hits are on the body's clock
        }

        void DelayQueuedMelee(MechWeapon weapon, float seconds, bool allRound = false)
        {
            for (int i = pendingMelee.Count - 1; i >= 0; i--)
                if (pendingMelee[i].Weapon == weapon)
                {
                    pendingMelee[i].Due = bodyClock + Math.Max(0f, seconds);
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
                if (pending.AllRound) BeginAllRoundHit(pending.Weapon, now);
                else StartMelee(pending.Weapon, Transform.WorldPosition);
                hitSoundPart = null;
            }
        }

        // The Spinner's sword hit 3 lands: everything within reach is hit now, and the hit area stays
        // active while the disc goes on spinning (swordSpinHitSeconds), for whatever comes within reach.
        void BeginAllRoundHit(MechWeapon weapon, float now)
        {
            allRoundHit.Clear();
            allRoundWeapon = weapon;
            allRoundPart = hitSoundPart;        // UseHitSoundOf: this attack's part and number, for its hit sound
            allRoundAttack = hitSoundAttack;
            allRoundUntil = now + Math.Max(0f, swordSpinHitSeconds);
            AllRoundMeleeHit(weapon, allRoundHit);
            if (now >= allRoundUntil) allRoundWeapon = null;
        }

        // UpdateBodyAnimation, every frame: the rest of hit 3's active time.
        void UpdateAllRoundHit(float now)
        {
            if (allRoundWeapon == null) return;
            if (Health.IsDead || spinning || !IsStillEquipped(allRoundWeapon)) { allRoundWeapon = null; return; }   // swapped off, or Spin took over
            hitSoundPart = allRoundPart;
            hitSoundAttack = allRoundAttack;
            AllRoundMeleeHit(allRoundWeapon, allRoundHit);
            hitSoundPart = null;
            if (now >= allRoundUntil) allRoundWeapon = null;
        }

        // A melee hit on everything within the weapon's range, whichever way the mech faces (a spinning attack).
        // Targets in "already" are left alone, and whatever is hit is added to it: each target once per attack.
        void AllRoundMeleeHit(MechWeapon weapon, List<Entity> already)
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
                if (already != null)
                {
                    bool done = false;
                    foreach (Entity hit in already) if (hit == target.Entity) { done = true; break; }
                    if (done) continue;
                    already.Add(target.Entity);
                }
                Vector3 away = offset.Length > 1e-3f ? offset.Normalized : MechMath.Flat(Transform.Forward).Normalized;
                if (ApplyMeleeDamage(target, damage, origin, away)) ConfirmHit(target.Entity, MechHitKind.Melee);
            }
        }

        // UpdateAbilities, every frame: lets the Spinner's mace combo wind down, and runs Spin.
        void UpdateBodyAnimation(float now)
        {
            // The body's clock. A hit stop holds the mech's animations from the moment it is asked for,
            // which is after this step in the frame a hit lands: that frame's step is taken back when
            // the stop is first seen here, since the clips sat that frame out.
            bool held = MechHitStop.IsFrozen(Entity);
            if (!held) { bodyClockStep = Math.Max(0f, Time.DeltaTime); bodyClock += bodyClockStep; }
            else if (!bodyClockHeld && MechHitStop.BlocksNewActions(Entity)) bodyClock -= bodyClockStep;
            bodyClockHeld = held;
            float clock = bodyClock;

            UpdatePendingHead();
            UpdateTrails(clock);
            UpdateBuffGlow(now);   // MechAbilityVfx.cs
            // The Spinner's mace combo is let go when no attack came in time: by the clips' own
            // timeline (so the animator winds down at the end of the clip in play, with no smash that
            // does nothing), or without meleeFollowsAnimation a moment after the weapon's interval.
            if (maceHeld && (maceCombo.Running ? clock >= maceCombo.ContinueBy : now > maceHeldUntil))
            {
                maceHeld = false;
                Animator torso = AnimatorOf(TorsoVisual());
                if (torso != null) torso.SetBool("AttackHeld", false);
                if (maceHeldModel != null) maceHeldModel.SetBool("AttackHeld", false);
                maceHeldModel = null;
                if (maceCombo.Running)
                {
                    // The wind-down only ends back at rest, and a combo only starts from rest: until then
                    // the mace cannot attack, so the next combo's hits are in step with its clips.
                    float rest = Math.Max(0f, maceCombo.RestAt(clock) - clock);
                    torsoBusyUntil = now + rest;
                    if (bodyMoveWeapon == maceHeldWeapon) bodyMoveFreeAt = clock + rest;
                    if (maceHeldWeapon != null) maceHeldWeapon.SetReadyIn(now, rest);
                    maceCombo.Stop();
                }
                else torsoBusyUntil = now + 1f;
                maceHeldWeapon = null;
            }
            UpdatePendingMelee(clock);
            UpdateAllRoundHit(clock);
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
                if (active && maceHeld) { maceHeld = false; maceHeldUntil = 0f; maceHeldWeapon = null; maceCombo.Stop(); }
                SetSpinAnimation(active);
                if (!active) { torsoBusyUntil = now + 1.2f; EndSpinTrails(); }   // the wind-down clip
            }
            if (!spinning) return;
            if (!wasSpinning)
            {
                spinRadius = SpinRadius(); spinNextTick = now; spinStartedAt = now;
                for (int k = 0; k < spinVisualAt.Length; k++) { spinVisualAt[k] = now; spinSoundAt[k] = now; }
                spinContacts.Clear();
                allRoundWeapon = null;   // a sword hit 3 still active gives way to Spin
            }
            UpdateSpinTrails();
            SpinMeleeContacts(now);

            // The weapons only LOOK like they fire: ranged ones flash and sound at their own rate, no shot leaves.
            foreach (MechWeapon weapon in Weapons)
            {
                if (weapon == null || weapon.IsMelee || now < spinVisualAt[(int)weapon.Socket]) continue;
                spinVisualAt[(int)weapon.Socket] = now + weapon.ShotInterval;
                MechPart mounted = mountedParts[(int)weapon.Socket];
                if (mounted != null) mounted.PlayAttack();
            }

            // The ranged weapons' damage: everything inside the circle takes a share of it per second.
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
            if (ranged > 0f) reach = Math.Max(reach, Math.Min(ranged, spinRangedRadiusGolems * PartData.MetresPerGolem));
            return reach > 0f ? reach : PartData.MetresPerGolem;   // no weapons at all: one golem length
        }

        // The ranged weapons' share (the melee ones hit by contact instead: SpinMeleeContacts).
        float SpinDamagePerSecond()
        {
            float total = 0f;
            foreach (MechWeapon weapon in Weapons)
                if (weapon != null && !weapon.IsMelee) total += Math.Max(0f, weapon.Def.Damage) * Math.Max(0f, weapon.Def.FireRate);
            return total * Math.Max(0f, spinDamagePercent) / 100f * DamageMultiplier;
        }

        /// <summary>How far from the mech a melee weapon touches things during Spin: the melee part of SpinRadius, for this weapon.</summary>
        float SpinMeleeReach(MechWeapon weapon)
        {
            return Math.Max(1f, weapon.Def.Range) * Math.Max(1f, spinMeleeRadiusScale);
        }

        // Spin, every frame: melee weapons hit what they touch. The disc carries each one past everything
        // within its reach once a turn; with two, the second is on the far side of the disc and lands half a
        // turn after the first. Each pass is a hit of that weapon: its damage, its push, its hit sound (once
        // a turn) and the camera's shake, but no hit stop, which would freeze the spin at every touch.
        void SpinMeleeContacts(float now)
        {
            if (now < spinStartedAt + SpinContactDelay) return;   // still winding up: the blade has not moved yet
            float turn = 1f / Math.Max(0.25f, spinTurnsPerSecond);
            Vector3 origin = Transform.WorldPosition;
            List<MechCombatTargets.Target> targets = null;
            int order = 0;
            foreach (MechWeapon weapon in Weapons)
            {
                if (weapon == null || !weapon.IsMelee) continue;
                float firstDelay = order++ % 2 == 0 ? 0f : turn * 0.5f;
                float damage = Math.Max(0f, weapon.Def.Damage) * Math.Max(0f, spinMeleeDamagePercent) / 100f * DamageMultiplier;
                if (damage <= 0f) continue;
                int socket = (int)weapon.Socket;
                float reach = SpinMeleeReach(weapon);
                MechPart mounted = mountedParts[socket];
                if (targets == null) targets = new List<MechCombatTargets.Target>(MechCombatTargets.All);
                foreach (var target in targets)
                {
                    if (!target.Entity.IsAlive) continue;
                    Vector3 offset = MechMath.Flat(target.Entity.Transform.WorldPosition - origin);
                    if (offset.Length > reach) continue;
                    if (!spinContacts.Touch(target.Entity.Index, target.Entity.Generation, socket, now, turn, firstDelay)) continue;
                    Vector3 away = offset.Length > 1e-3f ? offset.Normalized : MechMath.Flat(Transform.Forward).Normalized;
                    if (!ApplyMeleeDamage(target, damage, origin, away)) continue;
                    if (mounted != null && now >= spinSoundAt[socket])
                    {
                        spinSoundAttack[socket] = mounted.BeginAttack();   // a new number: the part plays its hit sound once for it
                        spinSoundAt[socket] = now + turn;
                    }
                    ConfirmHit(target.Entity, MechHitKind.Melee, mounted, spinSoundAttack[socket], false);
                }
            }
        }

        // Spin, every frame: the trails of the melee weapons are on for the whole Spin (a weapon picked up
        // in the middle of it joins in). A ribbon follows the blade, or with trailShowsReach its tip rides
        // the circle the weapon reaches.
        void UpdateSpinTrails()
        {
            foreach (MechWeapon weapon in Weapons)
            {
                if (weapon == null || !weapon.IsMelee) continue;
                MechPart mounted = mountedParts[(int)weapon.Socket];
                if (mounted == null || !mounted.Entity.IsAlive || spinTrailParts.Contains(mounted)) continue;
                for (int i = trailRuns.Count - 1; i >= 0; i--)
                    if (trailRuns[i].Part == mounted) trailRuns.RemoveAt(i);   // a swing's own window must not switch it off mid-Spin
                if (mounted.Entity.FindChild("Trail 1") == null && mounted.trailVfx != null) mounted.trailVfx.Instantiate(mounted.Entity);
                if (trailShowsReach) Trail.SetReachAll(mounted.Entity, Entity, SpinMeleeReach(weapon), 0f);
                else Trail.ClearReachAll(mounted.Entity);
                SetTrail(mounted, true);
                spinTrailParts.Add(mounted);
            }
        }

        // Spin is over (or the mech died): its trails go off, and what is laid fades out.
        void EndSpinTrails()
        {
            foreach (MechPart part in spinTrailParts)
                if (part != null && part.Entity.IsAlive) SetTrail(part, false);
            spinTrailParts.Clear();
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
