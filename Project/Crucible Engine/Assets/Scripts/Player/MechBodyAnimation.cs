/*************************************************************************
* \file:         MechBodyAnimation.cs
* \date          29 November 2026
* \version       2.1 (22 Dec 2026: the clips' cues, AnimationCues.cs)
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
*        attacks keep coming (hold the button), then winds down. Each hit
*        lands on the torso clip's Hit (MechMaceCombo.cs follows the
*        animator), and it cannot start again until its wind-down has
*        played, so a new combo always plays in step.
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
*    Melee timing (meleeFollowsAnimation; from the clips since animation
*    plan step 5, 21 Dec 2026): a sword or mace hit lands on its clip's Hit
*    event instead of at the click, and the next attack is free at its
*    Cancel instead of after 1 / FireRate. Its trail is lit through its
*    Trail window, the Spinner's sword hit 3 stays live through its Active
*    window, the throwing axe leaves the hand on its throw's Release and
*    Spin's blade hits from SpinStart's Active. The events are the torso's
*    (TORSO_Specialist / TORSO_Spinner.animevents, moved in the Animator
*    panel's Timeline with no change here); MechAnimation.AttackState names
*    the state each attack plays, and an event goes to the attack whose
*    state sent it. A clip without the event gets a stand-in time
*    (a share of its state, swordSpinHitSeconds, trailLead / TailSeconds,
*    axeReleaseSeconds, SpinContactDelay) and the Console says so once; one
*    that has not come EventSlack after its time (its state was cut short)
*    happens then. What is timed this way runs on the body's own clock,
*    which stands still while a hit stop holds the mech's animations, as
*    their events do.
*
*    One body move at a time (19 Dec 2026). The legs, torso and head are
*    shared by both arms, so a sword, mace or axe attack from either arm
*    waits until the body's current move reaches its Cancel (after its hit):
*    bodyMoveFreeAt, on the body's clock. A press that comes earlier is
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
        public bool meleeFollowsAnimation = true;   // sword / mace: the hit lands on the clip's Hit and the next attack is free at its Cancel (no FireRate wait)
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
        // The Spinner's sword hit 3: its all-round hit area stays active from its Hit to the end of its clip's Active
        // window, and hits whatever is, or comes, within reach in that time, each target once. Only for a clip
        // without that window: this long after the hit (its disc spins from frame 12 to 24: 0.4 s). 0 = one moment only.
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
        float spinRadius, spinNextTick;
        readonly float[] spinVisualAt = new float[SocketCount];
        // Spin, melee on contact: when each weapon may next hit each target, the hit sound's own
        // timing, and the weapon parts whose trails Spin switched on.
        readonly MechSpinContacts spinContacts = new MechSpinContacts();
        readonly float[] spinSoundAt = new float[SocketCount];
        readonly int[] spinSoundAttack = new int[SocketCount];
        readonly List<MechPart> spinTrailParts = new List<MechPart>();
        // SpinStart winds back before the disc turns: nothing is touched before the blade moves, where SpinStart's
        // Active window begins (frame 14). Only for a clip without it: this long after Spin starts.
        const float SpinContactDelay = 0.47f;
        // The torso goes into SpinStart only from rest, so a Spin begun mid-swing waits for the swing: its blade's
        // Active may come this much after its clip time before the hits start without it.
        const float SpinBladeWait = 1.5f;
        bool spinBladeLive, spinBladeOnEvent; float spinBladeBy;   // Spin's blade turns; it is waited for from SpinStart's Active (else by spinBladeBy)
        // The Spinner's sword hit 3 while its hit area is active (see swordSpinHitSeconds); allRoundState: the state
        // whose Active window ends it (null: allRoundUntil).
        PendingMelee allRoundLog;   // what Log Swings says about it (null: not logging)
        MechWeapon allRoundWeapon; MechPart allRoundPart; int allRoundAttack; float allRoundUntil; string allRoundState;
        readonly List<Entity> allRoundHit = new List<Entity>();
        // How late an event the torso's clip has may come before what waits for it goes ahead anyway (a hit stop
        // holds the clips for MechHitStop.MaximumStop at most; a state cut short never sends it).
        const float EventSlack = 0.25f;
        // Each missing or late event is said once. A List, not a HashSet: HashSet is in System.Core, which the
        // engine's Mono does not load for the game scripts (a script that uses it cannot even be created).
        readonly List<string> warnedEvents = new List<string>();

        // One body move at a time: when the body's current move reaches its Cancel (body clock: the latest, with
        // bodyMoveCancelState the state whose Cancel event frees it, due at bodyMoveCancelAt), whose move it is,
        // and the one attack kept until then (with when it was pressed, body clock).
        float bodyMoveFreeAt = -100f, bodyMoveCancelAt; MechWeapon bodyMoveWeapon; string bodyMoveCancelState;
        MechWeapon bufferedMelee; float bufferedMeleeAt; bool bufferedHeld;   // bufferedHeld: by a button still down, not by a click

        // A melee hit still to land: on the Hit of State (or AltState) when the torso's clip sends it (due At),
        // Due at the latest (body clock); with no State, at Due. An all-round hit then stays live for ActiveFor,
        // or until ActiveState's Active window ends (ActiveEnded: it ended before the hit was dealt).
        sealed class PendingMelee
        {
            public MechWeapon Weapon; public float Due, At; public bool AllRound;
            public string State, AltState; public bool Combo;
            public bool HitCame;   // the clip's Hit has played: a dash no longer cancels it (MechPlayer.DashAttacks.cs)
            public float ActiveFor; public string ActiveState; public bool ActiveEnded;
            public MechSwing Swing; public string SwingState; public float ClickedAt;   // its motion values, null for none (MechPlayer.Swings.cs)
            public float? Nudge;           // it pushes only this many metres, because its combo goes on; null = it knocks back (MechPlayer.Swings.cs)
            public PendingMelee Together;   // lands with this one: the other arm's half of a hit of both weapons (MechPlayer.DualMelee.cs)
        }
        readonly List<PendingMelee> pendingMelee = new List<PendingMelee>();
        bool maceHeld; float maceHeldUntil; Animator maceHeldModel; MechWeapon maceHeldWeapon;
        readonly MechMaceCombo maceCombo = new MechMaceCombo();   // the Spinner's mace combo, following the torso's clips
        // The combo's states and where their hits are (seconds into a pass), read as it starts; a fallback share
        // of 0..1 for a state whose clip has no Hit (the old timeline's frame), -1 when its Hit events are heard.
        string maceStart, maceLoop, maceEnd;
        float maceStartPass, maceStartHit, maceLoopPass, maceLoopHit, maceStartFallback = -1f, maceLoopFallback = -1f;
        // The body's own clock, for everything timed against a clip (pending hits, trails, the mace
        // combo): seconds like Time.ElapsedTime, but it stands still while a hit stop holds the mech's
        // animations (MechHitStop sets their speed to 0), so those timers stop and go with the clips.
        float bodyClock, bodyClockStep; bool bodyClockHeld;
        // Melee trails, switched on for the fast part of each swing (its clip's Trail window): particle
        // emitters "Trail 1..3" on the weapon part (along a blade; they emit in world space, so the swing
        // leaves a streak) and every ribbon under the part (an entity with a Trail component; off at all
        // other times, see MechPart.SetMounted). Only for a clip without a Trail window:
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
            public float Width = 1f;                                      // the swing's Hit Width (MechPlayer.Swings.cs)
            public string State;                                          // lit through this state's Trail window (null: From to Until)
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

        // MechPlayer.UpdateLegsAnimation: the torso plays nothing of its own (no swing, mace combo, Spin or power-up,
        // and none just ended), so its arms may swing with the run (RunSwing.cs).
        bool TorsoFreeForRunSwing()
        {
            return !spinning && !maceCombo.Running && Time.ElapsedTime >= torsoBusyUntil && bodyClock >= bodyMoveFreeAt;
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


        // TryUseWeapon, once an attack is accepted (after the part's own PlayAttack).
        void AnimateBodyAttack(MechWeapon weapon, MechPart mounted, float now)
        {
            if (weapon == null || spinning) return;   // during Spin the spin clips own the torso and the arms
            Animator torso = AnimatorOf(TorsoVisual());
            MechSocket socket = weapon.Socket;
            if (socket == MechSocket.ShoulderL || socket == MechSocket.ShoulderR)
            {
                // A torso with the Recoil layer (animation plan step 6) adds the kick on top of a swing. One without plays it
                // only from rest: it would otherwise wait for the swing to end and play late.
                if (torso == null || (!MechAnimation.RecoilOnTop(torso) && (now < torsoBusyUntil || maceCombo.Running))) return;
                MechAnimation.ShoulderRecoil(torso, socket == MechSocket.ShoulderR ? 1 : 0);
                return;
            }
            if (socket != MechSocket.ArmL && socket != MechSocket.ArmR) return;

            int side = socket == MechSocket.ArmR ? 1 : 0;
            int kind = MechAnimation.WeaponKind(weapon.Def);
            Animator model = mounted != null ? AnimatorOf(mounted.Entity.FindChild("Model")) : null;
            MechAnimation.WeaponSide(model, side);   // the axe's own throw is left- or right-handed
            if (kind == 0) return;

            ComboMove pairMove = dualStepSet ? MoveOf(dualStep) : null;   // a move only two melee weapons have
            if (torsoRig != null && kind == 2 && pairMove == null)
            {
                // Spinner + mace: one Attack starts the spin combo; AttackHeld keeps it hitting while the
                // attacks keep coming (UpdateMaceCombo lets go when none comes in time).
                bool starting;
                if (meleeFollowsAnimation)
                {
                    // Each attack is owed the next hit the clips play, and it lands on the torso's Hit
                    // (MechMaceCombo). The next may come from just after that hit, before the clip in play ends.
                    starting = maceCombo.Attack(bodyClock);
                    if (starting) StartMaceCombo(torso, side);
                    float hitIn = starting ? maceStartHit
                                : MechMaceCombo.NextHitIn(ReadMaceCombo(torso), maceStartPass, maceStartHit, maceLoopPass, maceLoopHit);
                    WaitForHit(weapon, maceStart, maceLoop, hitIn, true);
                    TieHitToSwing(weapon, null, starting ? maceStart : maceLoop);   // no motion values yet, only its name for Log Swings
                    weapon.SetReadyIn(now, hitIn + MechMaceCombo.AcceptAfterHit);   // what the HUD counts down; the combo decides (BodyMoveBlocks)
                    torsoBusyUntil = now + 1f;                                       // the combo keeps the torso until it is back at rest
                    bodyMoveWeapon = weapon;                                         // the other arm waits for that too (BodyMoveBlocks)
                }
                else
                {
                    starting = !maceHeld;
                    maceCombo.Stop();
                    maceHeldUntil = now + weapon.ShotInterval + 0.25f;
                    torsoBusyUntil = maceHeldUntil + 1f;
                }
                maceHeld = true;
                maceHeldModel = model;
                maceHeldWeapon = weapon;
                MechAnimation.MaceSpinCombo(torso, model, side, starting);   // kind is the mace here
                // With a sword on the other arm each turn of it is a step towards their finisher.
                if (dualStepSet) { NudgeBeforeFinisher(weapon); TakeMaceTurn(now); }
                else NudgeSingle(weapon, kind, 1);
                lastAttackDual = dualStepSet;
                return;
            }

            if (dualStepSet)
            {
                // A melee weapon on both arms: a move of the pair, or this weapon's own next swing.
                keptComboStep = 0;                       // the pair keeps its combo itself (DashDualCombo)
                lastAttackDual = true;
                if (pairMove != null) BeginDualMove(pairMove, dualStep, now);
                else
                {
                    PlaySwing(weapon, side, kind, Math.Max(1, dualStep.Swing), null, now);
                    NudgeBeforeFinisher(weapon);
                }
                // For as long as it plays and then comboResetSeconds; EndSwing counts it again from when the hit really lands.
                dualCombo.Take(dualStep, now + lastBodyInterval + EventSlack + Math.Max(0f, comboResetSeconds));
                return;
            }
            bool afterPair = lastAttackDual;             // the other arm has lost its sword or mace since: this weapon starts anew
            lastAttackDual = false;

            int combo = 1;
            bool continues = !afterPair && kind != 3 && side == lastBodySide && kind == lastBodyKind
                             && now - lastBodyAttackAt <= lastBodyInterval + Math.Max(0f, comboResetSeconds);
            if (continues) combo = NextComboStep(kind, lastBodyCombo);
            int kept = TakeKeptComboStep(side, kind, now);           // a dash came in between (MechPlayer.DashAttacks.cs)
            if (kept > 0) combo = kept;
            PlaySwing(weapon, side, kind, combo, null, now);
            NudgeSingle(weapon, kind, combo);
        }

        // One swing (or the axe's throw) of the torso, the head and the weapon's own model, with its hit, its trail and
        // when the body is free again. swing: its numbers; null = the motion values' row for it, if it has one.
        void PlaySwing(MechWeapon weapon, int side, int kind, int combo, MechSwing swing, float now)
        {
            Animator torso = AnimatorOf(TorsoVisual());
            MechPart mounted = mountedParts[(int)weapon.Socket];
            Animator model = PartModelAnimator(weapon.Socket);
            lastBodySide = side; lastBodyKind = kind; lastBodyCombo = combo; lastBodyAttackAt = now;
            lastBodyInterval = weapon.ShotInterval;
            torsoBusyUntil = now + 1f;
            if (meleeFollowsAnimation && ClipTimed(kind))
            {
                // The damage lands on the clip's Hit, from where the mech is then. The Spinner's sword hit 3 is a
                // full turn, so it hits all round instead of in front, for as long as its Active window lasts.
                bool allRound = torsoRig != null && kind == 1 && combo == 3;
                string state = MechAnimation.AttackState(torso, kind, side, combo);
                EndSwing();                              // only a safeguard: the last swing ended at its hit, at least a frame ago, so this clip's times are read at its own speed
                MoveClip clip = ReadMoveClip(torso, state, allRound);
                // This swing's own numbers (MechPlayer.Swings.cs), or null: then everything below is as it was.
                if (swing == null) swing = FindSwing(state, kind, combo);
                if (swing != null)
                {
                    clip = PaceSwing(swing, torso, model, clip);
                    torsoBusyUntil = Math.Max(torsoBusyUntil, now + clip.Cancel + EventSlack);   // a long wind-up: Damage Amp's power-up must not take the torso before the hit
                }
                bool around = allRound || (swing != null && swing.AllRound);   // a move of a pair can hit all round too, for the one moment
                WaitForHit(weapon, clip.HitState, null, clip.Hit, false, around, clip.ActiveFor, clip.ActiveState);
                TieHitToSwing(weapon, swing, state);
                weapon.SetReadyIn(now, clip.Cancel);     // and the next attack is free at its Cancel (the HUD counts down to it)
                bodyMoveWeapon = weapon;                 // for either arm (BodyMoveBlocks): the Cancel event frees it, or this
                bodyMoveCancelState = clip.CancelState;
                bodyMoveCancelAt = bodyClock + clip.Cancel;
                // At the latest. A swing with its own numbers frees the body itself, Recovery after its hit lands (EndSwing).
                bodyMoveFreeAt = bodyMoveCancelAt + (clip.CancelState != null || swing != null ? EventSlack : 0f);
                lastBodyInterval = clip.Cancel;
                // The trail stays on for as long as the hit area does (hit 3 keeps spinning after its hit).
                StartTrail(mounted, weapon, around, clip.TrailState, bodyClock + clip.TrailFrom, bodyClock + clip.TrailUntil,
                           swing != null ? Math.Max(0.1f, swing.HitWidth) : 1f);
            }

            // The Spinner's head stays put; the Specialist's follows its torso.
            Animator head = torsoRig == null ? PartModelAnimator(MechSocket.Head) : null;
            MechAnimation.BodyAttack(torso, kind, side, combo);
            MechAnimation.BodyAttack(head, kind, side, combo);
            if (kind == MechAnimation.Mace) MechAnimation.MaceSlam(model, combo, side, torsoRig != null);   // the mace plays the same slam as the torso, not always slam 1
            if (torsoRig != null && kind == 1 && combo == 3)
            {
                // The Spinner's sword hit 3 is the triple spin: a blaster on the other arm points outward for it.
                MechAnimation.SwordSpinOutward(PartModelAnimator(side == 0 ? MechSocket.ArmR : MechSocket.ArmL));
            }
        }

        // Which attacks are timed by their clip: the sword's and the mace's swings (the axe's throw has its Release).
        static bool ClipTimed(int kind) { return kind == MechAnimation.Sword || kind == MechAnimation.Mace; }

        // A clip without its Hit or Cancel (22 Dec 2026). The Set 1 clips' old frames used to be typed in here
        // (MoveTiming: a second copy of what the clips' events say, to be kept in step by hand); they are gone.
        // So that a swing still lands and the next attack still comes, a missing Hit counts as this share of the
        // state's length and a missing Cancel as that one, the same for every move, and the Console says once, as
        // an error, which clip needs its event. Not timing to keep.
        const float MissingHitShare = 0.7f, MissingCancelShare = 0.9f;
        const float MissingStateSeconds = 0.8f;   // a state the torso does not have at all: as if it lasted this long

        // A sword, mace or axe on an arm: an attack that moves the whole body (AnimateBodyAttack).
        bool IsBodyMoveWeapon(MechWeapon weapon)
        {
            return weapon != null && weapon.Def != null && (weapon.Socket == MechSocket.ArmL || weapon.Socket == MechSocket.ArmR)
                   && MechAnimation.WeaponKind(weapon.Def) != MechAnimation.NoBodyMove;
        }

        // TryUseWeapon: true while the body's current move has not reached its Cancel, so this attack must
        // wait (it would cut a swing whose hit is still to land). The Spinner's mace combo keeps the body until
        // it is back at rest, and only its own mace carries it on, when the combo wants the next attack. Off
        // without meleeFollowsAnimation (no clip timing) and during Spin.
        bool BodyMoveBlocks(MechWeapon weapon)
        {
            if (!meleeFollowsAnimation || spinning || !IsBodyMoveWeapon(weapon)) return false;
            if (maceCombo.Running) return weapon != maceHeldWeapon || finisherWaits || !maceCombo.Accepts(bodyClock);
            return bodyClock < bodyMoveFreeAt || DualMoveGoesOn;   // between two hits of one move too
        }

        // ---- timing from the torso's clips (step 5) ----------------------------------------- //

        // A body move's moments from the clip its torso state plays: seconds from the state's start (at its
        // speed), each with the state whose event it waits for, or null where the clip lacks it and the old
        // number is used (said once in the Console: Decision 19).
        struct MoveClip
        {
            public float Hit, Cancel, TrailFrom, TrailUntil, ActiveFor;
            public string HitState, CancelState, TrailState, ActiveState;
        }

        MoveClip ReadMoveClip(Animator torso, string state, bool allRound)
        {
            var clip = new MoveClip();
            // One pass of the state at its speed now (its attack speed included), for an event the clip lacks.
            float pass = torso != null && !string.IsNullOrEmpty(state) ? torso.StateLength(state) : -1f;
            if (!(pass > 0f)) pass = MissingStateSeconds;
            float hit = EventIn(torso, state, MechAnimation.Events.Hit, false);
            clip.HitState = hit >= 0f ? state : null;
            clip.Hit = hit >= 0f ? hit : MissingHitShare * pass;
            if (hit < 0f) WarnMissing(torso, state, MechAnimation.Events.Hit, "its hit lands 70% of the way through the state");
            float cancel = EventIn(torso, state, MechAnimation.Events.Cancel, false);
            clip.CancelState = cancel >= 0f ? state : null;
            clip.Cancel = cancel >= 0f ? cancel : Math.Max(clip.Hit, MissingCancelShare * pass);
            if (cancel < 0f) WarnMissing(torso, state, MechAnimation.Events.Cancel, "the next attack is free 90% of the way through the state");
            if (allRound)
            {
                float until = EventIn(torso, state, MechAnimation.Events.Active, true);
                clip.ActiveState = until >= 0f ? state : null;
                clip.ActiveFor = until >= 0f ? Math.Max(0f, until - clip.Hit) : Math.Max(0f, swordSpinHitSeconds);
                if (until < 0f) WarnMissing(torso, state, MechAnimation.Events.Active, "its hit area stays live for swordSpinHitSeconds");
            }
            float trail = EventIn(torso, state, MechAnimation.Events.Trail, false);
            if (trail >= 0f)
            {
                clip.TrailState = state;
                clip.TrailFrom = trail;
                clip.TrailUntil = Math.Max(trail, EventIn(torso, state, MechAnimation.Events.Trail, true));
            }
            else
            {
                // No Trail window (a look, so no warning): lit round the hit as before, as long as the hit area lasts.
                clip.TrailFrom = Math.Max(0f, clip.Hit - trailLeadSeconds);
                clip.TrailUntil = clip.Hit + clip.ActiveFor + Math.Max(0f, trailTailSeconds);
            }
            return clip;
        }

        // The torso plays `state` (or `alt`), or is blending to it.
        bool TorsoPlays(string state, string alt)
        {
            Animator torso = AnimatorOf(TorsoVisual());
            return torso != null && (torso.IsInState(state) || (!string.IsNullOrEmpty(alt) && torso.IsInState(alt)));
        }

        // Where `state`'s clip has its first event `name` (its window's end with `end`), seconds from the state's start; -1 if none.
        static float EventIn(Animator torso, string state, string name, bool end)
        {
            if (torso == null || string.IsNullOrEmpty(state)) return -1f;
            return end ? torso.EventEnd(state, name) : torso.EventTime(state, name);
        }

        // Where `state`'s clip has its Hit (seconds into its pass); a clip without one: `fallback`, said once.
        float ClipHit(Animator torso, string state, float fallback, out bool onEvent)
        {
            float hit = EventIn(torso, state, MechAnimation.Events.Hit, false);
            onEvent = hit >= 0f;
            if (!onEvent) WarnMissing(torso, state, MechAnimation.Events.Hit, "the combo hits at a fixed share of each turn (MechMaceCombo)");
            return onEvent ? hit : fallback;
        }

        // A clip without an event gameplay waits for: something stands in for it (so the game goes on) and the
        // Console says so once, as an error: the clip needs the event (Decision 19, made an error on 22 Dec 2026).
        void WarnMissing(Animator torso, string state, string eventName, string instead)
        {
            if (torso == null || string.IsNullOrEmpty(state) || !FirstTime("missing " + state + " " + eventName)) return;
            Log.Error("MechPlayer: " + (torso.HasState(state) ? "the torso's " + state + " has no " + eventName + " event on its clip"
                                                                 : "the torso has no state " + state)
                        + ": " + instead + ". Put one on it in the Animator panel's Timeline (or run Tools/animation_events.py).");
        }

        // True the first time `key` is asked about (so each warning is said once).
        bool FirstTime(string key)
        {
            if (warnedEvents.Contains(key)) return false;
            warnedEvents.Add(key);
            return true;
        }

        // An event the clip has did not come EventSlack after its time. Normal when its state was cut short (said
        // nothing); said once when the state (or `alt`) is still playing, as that should not happen.
        void WarnLate(string state, string eventName, string instead, string alt = null)
        {
            if (string.IsNullOrEmpty(state) || !TorsoPlays(state, alt)) return;
            if (!FirstTime("late " + state + " " + eventName)) return;
            Log.Warning("MechPlayer: the torso's " + state + " has not sent its " + eventName + " " + EventSlack + " s after its clip has it: "
                        + instead + ".");
        }

        // TryUseWeapon, for an attack that has to wait: kept (one at a time, the latest click wins). A button that is only
        // still held down never takes the place of what is kept: it would swallow the other hand's click.
        void BufferMelee(MechWeapon weapon, bool held)
        {
            if (meleeBufferSeconds <= 0f || (held && bufferedMelee != null)) return;
            bufferedMelee = weapon; bufferedMeleeAt = bodyClock; bufferedHeld = held;
        }

        // UpdateAttacks, every frame before the attack buttons: the kept attack starts once the body and its
        // weapon are free, or is dropped when it has waited longer than meleeBufferSeconds (body clock, so a
        // hit stop does not use it up).
        void UpdateBufferedMelee(float now)
        {
            MechWeapon weapon = bufferedMelee;
            finisherWaits = false;
            if (weapon == null) return;
            // With a melee weapon on both arms a click is kept for the whole swing: its time only runs once the body is free.
            if (!bufferedHeld && BodyMoveBlocks(weapon) && KeepsClickForSwing(weapon)) bufferedMeleeAt = bodyClock;
            if (bodyClock - bufferedMeleeAt > meleeBufferSeconds || !IsStillEquipped(weapon)) { bufferedMelee = null; return; }
            MeleeStep step; MeleePair pair;
            MechWeapon striking = DualStep(weapon, now, out step, out pair) ? StrikingWeapon(step) : weapon;   // the arm whose turn it is
            if (DashBlocksMelee) return;
            // The Spinner's mace combo stops for the finisher at the end of the turn it is in (CutsMaceCombo). Until then a
            // mace button that is held down must not ask for one more turn.
            finisherWaits = maceCombo.Running && !bufferedHeld && pair == MeleePair.Mixed && step.Finisher && weapon != maceHeldWeapon;
            if (!CutsMaceCombo(weapon, step, pair) && (BodyMoveBlocks(weapon) || striking.CooldownRemaining(now) > 0f)) return;
            if (MechHitStop.BlocksNewActions(Entity)) return;   // a hit stop refuses it: keep it for when the stop ends (it was dropped here)
            bufferedMelee = null;
            TryUseWeapon(weapon, now, false, bufferedHeld);
        }

        // AnimateBodyAttack: the swing's trail. With a state: lit through that state's Trail window (its events:
        // OnTrailEvent), and off by `until` (+ EventSlack) at the latest; without one, lit from `from` to `until`.
        void StartTrail(MechPart part, MechWeapon weapon, bool allRound, string state, float from, float until, float width = 1f)
        {
            if (part == null) return;
            // The particle trail is spawned at the first swing. A part without one still gets its run:
            // it may have a ribbon (a Trail component) instead, or as well.
            if (part.Entity.FindChild("Trail 1") == null && part.trailVfx != null) part.trailVfx.Instantiate(part.Entity);
            for (int i = trailRuns.Count - 1; i >= 0; i--)
                if (trailRuns[i].Part == part) { if (trailRuns[i].On) SetTrail(part, false); trailRuns.RemoveAt(i); }
            trailRuns.Add(new TrailRun { Part = part, Weapon = weapon, AllRound = allRound, State = state, Width = width,
                                         From = state != null ? float.MaxValue : from, Until = until + (state != null ? EventSlack : 0f) });
        }

        // The torso's Trail window of `state` began or ended: its swing's trail goes on or off this frame.
        void OnTrailEvent(string state, bool began)
        {
            foreach (TrailRun run in trailRuns)
            {
                if (run.State != state) continue;
                if (began) run.From = bodyClock;
                else run.Until = bodyClock;
            }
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
                if (run.AllRound) ahead = Math.Max(1f, weapon.Def.Range) * 1.1f * run.Width;      // AllRoundMeleeHit's circle
                else if (weapon.Def.MeleeWidth > 0f)                                  // ResolveAuthoredMelee's box
                {
                    ahead = weapon.Def.Range;
                    side = weapon.Def.MeleeWidth * 0.5f;
                }
                else                                                                  // MeleeHit's box
                {
                    ahead = (meleeCenterZ + meleeSizeZ * 0.5f) * unityScale;
                    side = meleeSizeX * 0.5f * unityScale * run.Width;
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

        // ResolveHit: a melee attack was accepted. It lands at once unless AnimateBodyAttack (later in the same
        // TryUseWeapon) gives it to its clip's Hit (WaitForHit).
        void QueueMelee(MechWeapon weapon)
        {
            pendingMelee.Add(new PendingMelee { Weapon = weapon, Due = bodyClock });   // times of pending hits are on the body's clock
        }

        // AnimateBodyAttack: the hit QueueMelee just queued for this weapon lands on the Hit of `state` (or `alt`)
        // when the torso's clip sends it, EventSlack after `seconds` at the latest; with no state, `seconds` from
        // now (the old timing). An all-round hit (the Spinner's sword hit 3) then stays live for activeFor, or
        // until activeState's Active window ends. combo: a hit of the Spinner's mace combo.
        void WaitForHit(MechWeapon weapon, string state, string alt, float seconds, bool combo,
                        bool allRound = false, float activeFor = 0f, string activeState = null)
        {
            for (int i = pendingMelee.Count - 1; i >= 0; i--)
            {
                PendingMelee pending = pendingMelee[i];
                if (pending.Weapon != weapon) continue;
                pending.At = bodyClock + Math.Max(0f, seconds);
                pending.Due = pending.At + (state != null ? EventSlack : 0f);
                pending.State = state; pending.AltState = alt; pending.Combo = combo;
                pending.AllRound = allRound; pending.ActiveFor = activeFor; pending.ActiveState = activeState; pending.ActiveEnded = false;
                return;
            }
        }

        // A Hit came from the torso's `state` (null: any): the oldest hit waiting for it (of `weapon`, or any) lands this frame.
        void LandWaitingHit(MechWeapon weapon, string state)
        {
            foreach (PendingMelee pending in pendingMelee)
            {
                if (pending.State == null || (weapon != null && pending.Weapon != weapon)) continue;
                if (state != null && pending.State != state && pending.AltState != state) continue;
                foreach (PendingMelee hit in pendingMelee)
                {
                    if (hit != pending && hit.Together != pending) continue;
                    hit.Due = bodyClock;
                    hit.State = null; hit.AltState = null; hit.HitCame = true;
                }
                return;
            }
        }

        void UpdatePendingMelee(float now)
        {
            for (int i = 0; i < pendingMelee.Count; )
            {
                PendingMelee pending = pendingMelee[i];
                // Due, or its swing was cut short (another state took the torso) and its time has come: its Hit will not.
                bool due = now >= pending.Due || (pending.State != null && now >= pending.At && !TorsoPlays(pending.State, pending.AltState));
                if (!due || meleeWeapon != null) { i++; continue; }   // not yet, or an assisted swing is still sliding in
                pendingMelee.RemoveAt(i);
                if (pending.Swing != null && pending.Swing == activeSwing)
                {
                    EndSwing();   // its wind-up is over, whether the hit lands or not
                    dualMoveLanded = dualMove != null;
                }
                if (Health.IsDead || !IsStillEquipped(pending.Weapon)) continue;   // swapped off before it landed
                if (pending.State != null) WarnLate(pending.State, MechAnimation.Events.Hit, "the hit landed without it", pending.AltState);
                UseHitSoundOf(pending.Weapon);
                BeginSwingHit(pending);   // its damage, push, freeze, shake and width, for as long as the hit is dealt
                if (pending.AllRound) BeginAllRoundHit(pending.Weapon, now, pending.ActiveEnded ? 0f : pending.ActiveFor,
                                                       pending.ActiveEnded ? null : pending.ActiveState);
                else StartMelee(pending.Weapon, Transform.WorldPosition, meleeFollowsAnimation);   // on the clip's Hit: no slide after it
                StickWeapon(pending.Weapon);   // a finisher's mace stays in the floor (MechPlayer.StuckMace.cs)
                PlayFinisherEffects(pending.Weapon);   // chips and the skewer's light (MechPlayer.FinisherEffects.cs)
                EndSwingHit();
                hitSoundPart = null;
            }
        }

        // The Spinner's sword hit 3 lands: everything within reach is hit now, and the hit area stays active
        // while the disc goes on spinning (its clip's Active window, of `activeState`; or activeFor), for
        // whatever comes within reach.
        void BeginAllRoundHit(MechWeapon weapon, float now, float activeFor, string activeState)
        {
            allRoundHit.Clear();
            allRoundWeapon = weapon;
            allRoundPart = hitSoundPart;        // UseHitSoundOf: this attack's part and number, for its hit sound
            allRoundAttack = hitSoundAttack;
            allRoundLog = loggedHit;
            allRoundState = activeState;
            allRoundUntil = now + Math.Max(0f, activeFor) + (activeState != null ? EventSlack : 0f);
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
            loggedHit = allRoundLog;
            AllRoundMeleeHit(allRoundWeapon, allRoundHit);
            loggedHit = null;
            hitSoundPart = null;
            if (now >= allRoundUntil) allRoundWeapon = null;
        }

        // A melee hit on everything within the weapon's range, whichever way the mech faces (a spinning attack).
        // Targets in "already" are left alone, and whatever is hit is added to it: each target once per attack.
        void AllRoundMeleeHit(MechWeapon weapon, List<Entity> already)
        {
            Vector3 origin = Transform.WorldPosition;
            float reach = Math.Max(1f, weapon.Def.Range) * 1.1f * SwingWidthScale;    // 1 for the sword's hit 3, which has no swing values
            float damage = weapon.Def.Damage * SwingDamageScale * DamageMultiplier;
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
                if (!ApplyMeleeDamage(target, damage, origin, away)) continue;
                LogSwingHit(target.Entity, damage);
                ConfirmHit(target.Entity, MechHitKind.Melee);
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
            UpdateSwingLog();      // MechPlayer.Swings.cs
            UpdateTrails(clock);
            UpdateBuffGlow(now);   // MechAbilityVfx.cs
            // The Spinner's mace combo follows the torso (UpdateMaceCombo); without meleeFollowsAnimation it is
            // let go a moment after the weapon's interval.
            if (maceCombo.Running) UpdateMaceCombo(now, clock, held ? 0f : Math.Max(0f, Time.DeltaTime));
            else if (maceHeld && now > maceHeldUntil)
            {
                LetGoMace(AnimatorOf(TorsoVisual()));
                torsoBusyUntil = now + 1f;
                maceHeldWeapon = null;
            }
            // A move whose Cancel will not come frees the body by itself (BodyMoveBlocks): at its time if the move was cut
            // short, at the latest if it is still playing (and then the Console says so).
            if (bodyMoveCancelState != null && (clock >= bodyMoveFreeAt || (clock >= bodyMoveCancelAt && !TorsoPlays(bodyMoveCancelState, null))))
            {
                WarnLate(bodyMoveCancelState, MechAnimation.Events.Cancel, "the next attack was let start without it");
                bodyMoveFreeAt = Math.Min(bodyMoveFreeAt, clock);
                bodyMoveCancelState = null;
            }
            UpdatePendingMelee(clock);
            UpdateDualMove(now);   // the next hit of a two-weapon move (MechPlayer.DualMelee.cs)
            UpdateAllRoundHit(clock);
            UpdateAxeFlights(now, Time.DeltaTime);   // MechAxeBoomerang.cs
            UpdateStuckWeapon();   // MechPlayer.StuckMace.cs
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
                if (active && (maceHeld || maceCombo.Running))
                {
                    // Spin takes the torso (MechAnimation.Spin lets AttackHeld go): the combo is over; a hit it still owes
                    // lands on its Hit if the clip gets there, else at its latest.
                    maceHeld = false; maceHeldUntil = 0f; maceHeldModel = null; maceHeldWeapon = null; maceCombo.Stop();
                }
                SetSpinAnimation(active);
                if (!active) { torsoBusyUntil = now + 1.2f; EndSpinTrails(); }   // the wind-down clip
            }
            if (!spinning) return;
            if (!wasSpinning)
            {
                spinRadius = SpinRadius(); spinNextTick = now;
                for (int k = 0; k < spinVisualAt.Length; k++) { spinVisualAt[k] = now; spinSoundAt[k] = now; }
                spinContacts.Clear();
                allRoundWeapon = null;   // a sword hit 3 still active gives way to Spin
                ForgetDualCombo();
                StartSpinBlade(now);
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
            if (!spinBladeLive)
            {
                if (now < spinBladeBy) return;   // still winding up: the blade has not moved yet (SpinStart's Active)
                spinBladeLive = true;            // waited long enough (or no Active on the clip): the hits start
            }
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
            MechAnimation.Spin(AnimatorOf(TorsoVisual()),
                               new[] { PartModelAnimator(MechSocket.ArmL), PartModelAnimator(MechSocket.ArmR) }, on);
        }

        // Spin starts: its melee hits wait for the blade to turn, where SpinStart's Active window begins (the torso
        // only goes into SpinStart from rest, so up to SpinBladeWait later), or SpinContactDelay on a clip without it.
        void StartSpinBlade(float now)
        {
            Animator torso = AnimatorOf(TorsoVisual());
            float blade = EventIn(torso, MechAnimation.SpinStartState, MechAnimation.Events.Active, false);
            spinBladeOnEvent = blade >= 0f;
            spinBladeLive = false;
            if (!spinBladeOnEvent) WarnMissing(torso, MechAnimation.SpinStartState, MechAnimation.Events.Active, "Spin's melee hits start SpinContactDelay after it does");
            spinBladeBy = now + (spinBladeOnEvent ? blade + SpinBladeWait : SpinContactDelay);
        }

        // --- the torso's events (animation plan step 5) ------------------------------------- //

        // Every part below the mech sends its clips' events here (legs, arms, head); only the torso's time the attacks.
        // Every part's events play the cues dropped on them in the Animator's Timeline (AnimationCues.cs: a sound, an effect).
        public override void OnAnimationEvent(AnimationEvent e)
        {
            base.OnAnimationEvent(e);
            AnimationCues.Play(e);
            Entity torso = TorsoVisual();
            // The attacks are on the torso's base layer: its layers' clips (the recoil, step 6) time nothing here.
            if (torso == null || e.Source != torso || e.Layer != 0 || Health.IsDead) return;
            string state = e.State;
            if (e.Is(MechAnimation.Events.Hit))
            {
                if (maceCombo.Running && (state == maceStart || state == maceLoop)) OnMaceHit(Time.ElapsedTime);
                else LandWaitingHit(null, state);
            }
            else if (e.Is(MechAnimation.Events.Cancel))
            {
                if (bodyMoveCancelState != null && state == bodyMoveCancelState) { bodyMoveFreeAt = bodyClock; bodyMoveCancelState = null; }
            }
            else if (e.Name == MechAnimation.Events.Trail) OnTrailEvent(state, e.Began);
            else if (e.Name == MechAnimation.Events.Active) OnActiveEvent(state, e.Ended);
            else if (e.Is(MechAnimation.Events.Release)) ReleaseAxeOnEvent(state);   // MechAxeBoomerang.cs
        }

        // An Active window began (SpinStart: the blade turns, Spin's hits start) or ended (hit 3's area goes).
        void OnActiveEvent(string state, bool ended)
        {
            if (!ended)
            {
                if (spinning && state == MechAnimation.SpinStartState) spinBladeLive = true;
                return;
            }
            if (allRoundWeapon != null && allRoundState == state) { allRoundUntil = bodyClock; allRoundState = null; return; }   // UpdateAllRoundHit ends it this frame
            foreach (PendingMelee pending in pendingMelee)
                if (pending.AllRound && pending.ActiveState == state) pending.ActiveEnded = true;   // over before its hit was dealt (a long frame)
        }

        // --- the Spinner's mace combo, following the torso (MechMaceCombo) ------------------ //

        // The first attack of a combo: its states (by arm) and where their hits are, read from the torso once.
        void StartMaceCombo(Animator torso, int side)
        {
            MechAnimation.MaceSpinStates(side, out maceStart, out maceLoop, out maceEnd);
            maceStartPass = torso != null ? Math.Max(0f, torso.StateLength(maceStart)) : 0f;
            maceLoopPass = torso != null ? Math.Max(0f, torso.StateLength(maceLoop)) : 0f;
            bool heard;
            maceStartHit = ClipHit(torso, maceStart, MechMaceCombo.StartHitFallback * maceStartPass, out heard);
            maceStartFallback = heard ? -1f : MechMaceCombo.StartHitFallback;
            maceLoopHit = ClipHit(torso, maceLoop, MechMaceCombo.LoopHitFallback * maceLoopPass, out heard);
            maceLoopFallback = heard ? -1f : MechMaceCombo.LoopHitFallback;
        }

        // Where the torso is in the combo, from its animator (as the last update left it).
        MechMaceCombo.Reading ReadMaceCombo(Animator torso)
        {
            var reading = new MechMaceCombo.Reading();
            if (torso == null) return reading;
            string current = torso.StateName, next = torso.NextStateName;
            MechMaceCombo.Part playing = MacePart(current), coming = MacePart(next);
            reading.Part = coming != MechMaceCombo.Part.Other ? coming : playing;   // the newest; blending out of the combo still counts as in it
            reading.Settled = next.Length == 0 && playing != MechMaceCombo.Part.Other;
            if (reading.Settled)
            {
                reading.Cycles = torso.NormalizedTime;
                reading.PassSeconds = playing == MechMaceCombo.Part.Start ? maceStartPass
                                    : playing == MechMaceCombo.Part.Loop ? maceLoopPass : torso.StateLength(current);
            }
            return reading;
        }

        MechMaceCombo.Part MacePart(string state)
        {
            if (string.IsNullOrEmpty(state)) return MechMaceCombo.Part.Other;
            if (state == maceStart) return MechMaceCombo.Part.Start;
            if (state == maceLoop) return MechMaceCombo.Part.Loop;
            if (state == maceEnd) return MechMaceCombo.Part.End;
            return MechMaceCombo.Part.Other;
        }

        // UpdateBodyAnimation, every frame of a combo, before the animator's update: lets go when no attack came in time
        // (so the clip in play is the last, with no smash that does nothing), and frees everything once at rest.
        // advance: how far the clips move in this frame's update (0 in a hit stop).
        void UpdateMaceCombo(float now, float clock, float advance)
        {
            Animator torso = AnimatorOf(TorsoVisual());
            MechMaceCombo.Reading reading = ReadMaceCombo(torso);
            int fallbackHits;
            bool letGo = maceCombo.Update(clock, reading, advance, maceStartFallback, maceLoopFallback, out fallbackHits);
            for (int i = 0; i < fallbackHits; i++) OnMaceHit(now);   // a clip without Hit events: the old timeline's moments
            if (letGo)
            {
                LetGoMace(torso);
                // The mace waits for the wind-down: what is left of this pass, MaceSpin_End, and its blend back to rest.
                float rest = MechMaceCombo.PassLeft(reading) + (torso != null ? Math.Max(0f, torso.StateLength(maceEnd)) : 0f) + 0.15f;
                if (maceHeldWeapon != null) maceHeldWeapon.SetReadyIn(now, rest);   // what the HUD counts down
            }
            if (maceCombo.Running) return;
            // Back at rest (or given up): the mace and the other arm are free, and the shoulders may recoil again.
            if (maceHeld) LetGoMace(torso);
            torsoBusyUntil = now;
            if (maceHeldWeapon != null)
            {
                if (bodyMoveWeapon == maceHeldWeapon) bodyMoveFreeAt = clock;
                if (maceHeldWeapon.CooldownRemaining(now) > 0f) maceHeldWeapon.SetReadyIn(now, 0f);
            }
            maceHeldWeapon = null;
        }

        // A hit of the combo came from the torso (its Hit event, or a fallback moment): the attack it is owed lands now.
        void OnMaceHit(float now)
        {
            if (!maceCombo.Hit(bodyClock) || maceHeldWeapon == null) return;   // none owed: the clips went round once more than asked
            LandWaitingHit(maceHeldWeapon, null);
            maceHeldWeapon.SetReadyIn(now, MechMaceCombo.AcceptAfterHit);
            if (lastAttackDual) KeepMaceTurns(now);   // MechPlayer.DualMelee.cs
        }

        void LetGoMace(Animator torso)
        {
            maceHeld = false;
            MechAnimation.MaceSpinHeld(torso, false);
            MechAnimation.MaceSpinHeld(maceHeldModel, false);
            maceHeldModel = null;
        }
    }
}
