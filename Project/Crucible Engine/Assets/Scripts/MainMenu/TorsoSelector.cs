/*************************************************************************
* \file:         TorsoSelector.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          25 November 2026
* \version       1.1   Rush(): a skip fast-forwards the drop or a turn; a whole set
*                      stands back from the title's logo (setStepBack)
* \brief         The main menu's torso carousel: a ring of torso copies whose
*                front slot is the golem's own torso. The arrows turn the
*                ring, dragging spins the front torso, Confirm puts the
*                front one back on the golem and remembers it for the game.
*
* \details
*    Goes on the scene's "manager" entity; MainMenuFlow drives it:
*      Open()     when the camera reaches the torso view: the golem's torso
*                 hides behind its copy and the other torsos drop from above into the ring.
*      Close()    a tween MainMenuFlow runs before the ground slides home:
*                 the other torsos lift back up out of view, then the golem shows the
*                 equipped torso again.
*      Confirm()  the front slot becomes the equipped one (shown on the
*                 golem after the lift) and the choice is stored in the
*                 statics below for MechPlayer.
*
*    The ring: the front slot sits exactly on the golem's torso and the
*    ring extends AWAY from the torso view's camera (viewFrom), so the other
*    torsos stand behind the golem. Every copy turns with the ring, so the
*    front one always faces the way the golem's torso does. Scripts can't
*    reparent entities, so "taking the torso off" is done by hiding the
*    golem's torso and standing a copy in the same spot.
*
*    While the ring is out the golem's head rises headLift metres (it is a
*    child of the golem's "Torso", not of the torso mesh, so the copies
*    would clip through it) and drops back down as the others lift away.
*
*    A whole set the golem wears (the Spinner) stands setStepBack metres
*    further back once the ring is away: its blade reaches 2.7 m forward, at
*    the height of the title's logo, which sits 1.2 to 1.6 m in front of the
*    golem. It steps back as the others lift away, and forward again as they
*    drop in. The golem's own torso (1.15 m forward) clears the logo as it is.
*
*    The head light (its glow and falling sparks) follows the worn torso. On the
*    golem's own it stays where the scene has it, in front of the golem's eye. A
*    whole set has its own place for it: an empty child "Set Head Light" in its
*    slot prefab, moved like any other child (turning it turns the sparks). A
*    set without that child has no head light.
*
*    One copy per slot prefab (torso1..torso6, empty ones skipped), spawned
*    once at start and kept hidden until Open.
*
*    Unity's version (StarterTorsoPreview) is a single preview you drag to
*    spin; the ring is ours.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class TorsoSelector : EntityScript
    {
        // ---- Set in the Inspector ----
        public Entity golemTorso;            // the golem's "TORSO_Specialist" (needs a MaterialParams for tints)
        public Entity viewFrom;              // camPosition3: the ring extends away from this spot
        public Entity head;                  // lifted while the torsos are out (empty: the "Head" next to golemTorso)
        public Entity golemLegs;             // the golem's legs mesh, hidden while whole sets are out (empty: "LEGS_Biped" under the golem)
        public Entity golemHeadMesh;         // the golem's head mesh, likewise (empty: the first mesh under head)
        public float headLift = 1.5f;        // metres up, so the torsos don't clip through it
        public float headSeconds = 0.4f;
        public Prefab torso1;                // the slots in order: each a torso with a TorsoSlot
        public Prefab torso2;                // and a MaterialParams tint (see TorsoSlot.cs)
        public Prefab torso3;
        public Prefab torso4;
        public Prefab torso5;
        public Prefab torso6;
        public float ringRadius = 2.5f;      // metres from the ring's centre to each torso
        public float dropHeight = 6f;        // metres above the ring the other torsos drop from (and lift back to)
        public float dropSeconds = 0.45f;    // falling into the ring, all together
        public float liftSeconds = 0.4f;     // rising back out on Back / Confirm
        public float setStepBack = 1.7f;     // metres a worn whole set stands behind the golem's spot (see above)
        public float turnSeconds = 0.5f;     // one slot along
        public float dragSpin = 0.4f;        // degrees the front torso turns per pixel dragged
        public float spinBackSeconds = 0.3f; // back to facing forward after a drag

        // ---- Sound (played at the camera on the SFX bus; empty = silent) ----
        public AudioClip swapSound;          // each time the ring turns to the next / previous torso
        public float swapVolume = 1f;

        // ---- The head light: off while the ring is out, on otherwise ----
        // Where it goes on a whole set: that slot prefab's "Set Head Light" child (see above).
        public Entity headLight;             // "MainMenuHeadLight" (empty: MainMenuIntro's, else found by name)

        // ---- The confirmed torso, for the game (MechPlayer reads these when a level starts) ----
        public static bool HasChoice;
        public static string ChosenPartId = "golem_torso";
        public static string ChosenHeadPartId = "";   // the slot's set head / legs (TorsoSlot), empty = the mech's own
        public static string ChosenLegsPartId = "";
        public static Color ChosenTint = Color.White;
        public static Prefab ChosenGameTorso;     // the slot's own rig (TorsoSlot.gameTorso), or null
        public static Prefab ChosenGameSet;       // the slot's whole rig, legs included (TorsoSlot.gameSet), or null
        public static Prefab ChosenGameHead;      // the slot's head part (TorsoSlot.gameHead), or null
        private static int chosenSlot;            // which slot that was, for the next time the menu loads

        /// <summary>True from Open until Close: the ring is out and takes the arrows and drags.</summary>
        public bool IsOpen { get; private set; }

        private readonly List<Entity> slots = new List<Entity>();
        private int selected;                // the slot in front
        private int equipped;                // the slot the golem wears (the last confirmed)
        private float drop;                  // how far above the ring the other torsos are now (0 = in place)
        private float stepBack;              // metres the front torso stands behind the golem's spot now
        private float turn;                  // extra ring angle while a turn runs (degrees)
        private int turnDirection;           // +1 Right, -1 Left
        private float spin;                  // the front torso's own drag spin (degrees)
        private bool dragging;
        private MenuTween dropping;          // ticked here; Close's lift is ticked by MainMenuFlow
        private MenuTween turning;
        private MenuTween spinBack;
        private MenuTween headRise;
        private Vector3 headHome;            // the head's world position before it was lifted

        // The golem's torso pose, taken at each Open (see CapturePose).
        private Vector3 front;               // where the golem's torso stands: the ring's front slot
        private Quaternion frontRotation;
        private Vector3 away;                // flat direction from viewFrom through the torso
        // Whole sets (a slot with "Set Legs" / "Set Head" children): the golem's own legs and head hide
        // while the ring is out, and a set that is not the golem's own stays standing in its place.
        private bool wholeSets;
        private bool headLifted;
        private bool wearingCopy;            // the equipped slot's copy stands in for the golem
        private int wearChosenIn;            // back from a mission: updates until the confirmed torso goes on (0 = nothing to do)
        private Model golemTorsoModel;       // the golem's own torso model, before any swap
        private Vector3 legsHome;            // the golem's feet (its legs mesh), at each Open
        private Quaternion legsRotation = Quaternion.Identity;
        private Entity lightSpot;            // the worn set's "Set Head Light", or null (see PlaceHeadLight)
        private Vector3 lightHome;           // the head light's place on the golem's own head, as the scene has it
        private Quaternion lightHomeRotation = Quaternion.Identity;

        public override void OnCreate()
        {
            if (golemTorso == null) { Log.Warning("TorsoSelector: golemTorso is not set."); return; }
            if (head == null)
            {
                // The head is the torso mesh's sibling (both under the golem's "Torso" entity).
                Entity parent = golemTorso.Transform.Parent;
                head = parent != null ? parent.FindChild("Head") : null;
                if (head == null) Log.Warning("TorsoSelector: no head found to lift (set the head field).");
            }
            FindGolemParts();
            CapturePose();

            foreach (Prefab prefab in new[] { torso1, torso2, torso3, torso4, torso5, torso6 })
            {
                if (prefab == null) continue;
                Entity copy = prefab.Instantiate(front, frontRotation);
                if (copy == null) { Log.Warning("TorsoSelector: a torso prefab could not be spawned."); continue; }
                if (copy.FindChild("Set Legs") != null || copy.FindChild("Set Head") != null) wholeSets = true;
                copy.SetActive(false);   // hidden until Open
                slots.Add(copy);
            }
            if (slots.Count == 0) Log.Warning("TorsoSelector: no torso prefabs set (torso1..torso6).");

            if (headLight == null)
            {
                MainMenuIntro intro = Entity.GetComponent<MainMenuIntro>();
                headLight = intro != null && intro.headLight != null ? intro.headLight : Entity.Find("MainMenuHeadLight");
            }
            if (headLight == null) Log.Warning("TorsoSelector: no head light found (set the headLight field).");
            else
            {
                lightHome = headLight.Transform.Position;
                lightHomeRotation = headLight.Transform.Rotation;
            }

            // The choice is static, so it is still what the next mission starts with: without this the
            // menu came back wearing slot 1 while the game kept the torso confirmed before.
            // On the second update, not now or on the first: that one still runs in this frame, and the
            // copies made above get their scripts in the next. Layout would find no TorsoSlot on them,
            // take legsDrop for 0 and draw the Spinner's ball legs up inside its torso.
            if (HasChoice && chosenSlot > 0 && chosenSlot < slots.Count)
            {
                equipped = chosenSlot;
                wearChosenIn = 2;
                SetHeadLightActive(false);   // nothing glows at the golem's own head until then
            }
        }

        public override void OnUpdate(float deltaTime)
        {
            if (wearChosenIn > 0 && --wearChosenIn == 0) WearChosen();
            FollowLightSpot();
            if (!IsOpen) return;
            if (dropping != null) { dropping.Update(deltaTime); if (dropping.Done) dropping = null; }
            if (spinBack != null) { spinBack.Update(deltaTime); if (spinBack.Done) spinBack = null; }
            if (headRise != null) { headRise.Update(deltaTime); if (headRise.Done) headRise = null; }
            if (turning != null)
            {
                turning.Update(deltaTime);
                if (turning.Done) LandTurn();
            }
            UpdateDrag();
        }

        public override void OnUIAction(string actionId)
        {
            if (!IsOpen || dropping != null) return;   // not out, or still dropping in
            // The arrow buttons' Action Ids (Custom) in Main Menu Scene V2.
            if (actionId == "TorsoNext") Turn(+1);
            else if (actionId == "TorsoPrev") Turn(-1);
        }

        // ------------------------------------------------------------------ MainMenuFlow's calls

        /// <summary>
        /// The camera reached the torso view: take the golem's torso "off" (its copy stands in its
        /// place) and drop the other torsos from above into the ring, all together.
        /// </summary>
        public void Open()
        {
            if (IsOpen || slots.Count == 0) return;
            IsOpen = true;
            // NOW, not at boot: the intro straightens the golem after OnCreate, so a pose taken then
            // put the front copy somewhere else and it jerked into place when the torso swapped.
            CapturePose();
            selected = equipped;
            turn = 0f; spin = 0f; dragging = false;
            foreach (Entity slot in slots) slot.SetActive(true);
            ShowGolem(false);                             // the front copy stands in its place
            SetHeadLightActive(false);                    // no head light while the ring is out
            drop = dropHeight;
            Layout();
            // Ease In: they speed up as they fall, so they land hard instead of floating down.
            // A set standing back from the title (else 0) steps up to the golem's spot meanwhile.
            float fromStep = stepBack;
            dropping = MenuTween.Value(1f, 0f, dropSeconds, k => { drop = dropHeight * k; stepBack = fromStep * k; Layout(); }, Ease.In);
            // The head rises out of the way meanwhile (Ease Out: quick off, gentle stop).
            // Whole sets bring their own head: the golem's is hidden instead of lifted.
            headLifted = head != null && !wholeSets;
            if (headLifted)
            {
                headHome = head.Transform.WorldPosition;
                headRise = MenuTween.Move(head.Transform, headHome + new Vector3(0f, headLift, 0f), headSeconds, Ease.Out);
            }
        }

        /// <summary>
        /// Lifts the other torsos back up out of view. Returns the lift for MainMenuFlow to run
        /// (before the ground slides home); at its end the copies hide and the golem shows the
        /// equipped torso.
        /// </summary>
        public MenuTween Close()
        {
            if (!IsOpen) return null;
            IsOpen = false;   // from now on no turns, drags or arrows
            dragging = false;
            dropping = null; spinBack = null; headRise = null;
            LandTurn();   // a turn in progress lands first, so the lift starts from a clean layout
            float fromSpin = spin;
            // From wherever the head got to (Back pressed before it finished rising, say).
            float fromHead = headLifted ? head.Transform.WorldPosition.Y - headHome.Y : 0f;
            // The set the golem wears steps back, clear of the title's logo. Not a set that was only
            // looked at: PutBack swaps that one for the worn torso.
            float fromStep = stepBack;
            float toStep = selected == equipped && StandsIn(slots[selected]) ? setStepBack : 0f;
            return MenuTween.Value(0f, 1f, liftSeconds, k =>
            {
                drop = dropHeight * k;
                spin = fromSpin * (1f - k);   // the front torso turns back to forward meanwhile
                stepBack = fromStep + (toStep - fromStep) * k;
                Layout();
                // The head drops back onto the torso as the others rise (Ease In: it lands, not floats).
                if (headLifted) head.Transform.WorldPosition = headHome + new Vector3(0f, fromHead * (1f - k), 0f);
                if (k >= 1f) PutBack();   // exactly 1 at the end (Finish writes the end value)
            }, Ease.In);
        }

        /// <summary>
        /// A skip press: what is left of the torsos dropping in, or of the ring turning, takes
        /// `seconds`. False when neither is running. The lift out is MainMenuFlow's to rush.
        /// </summary>
        public bool Rush(float seconds)
        {
            if (!IsOpen || (dropping == null && turning == null)) return false;
            // spinBack with them: the drag spin belongs to the torso leaving the front, so it must be
            // gone by the time the turn lands and another one is there.
            foreach (MenuTween tween in new[] { dropping, headRise, spinBack, turning })
                if (tween != null) tween.Rush(seconds);
            return true;
        }

        /// <summary>The front torso becomes the golem's (shown when the others lift away) and the game's.</summary>
        public void Confirm()
        {
            if (!IsOpen || slots.Count == 0) return;
            LandTurn();   // mid-turn: the torso it was turning to counts as the one in front
            equipped = selected;
            Entity slot = slots[equipped];
            TorsoSlot info = slot.GetComponent<TorsoSlot>();
            HasChoice = true;
            chosenSlot = equipped;
            ChosenPartId = info != null && !string.IsNullOrEmpty(info.partId) ? info.partId : "golem_torso";
            ChosenTint = TintOf(slot);
            ChosenGameTorso = info != null ? info.gameTorso : null;
            ChosenGameSet = info != null ? info.gameSet : null;
            ChosenGameHead = info != null ? info.gameHead : null;
            ChosenHeadPartId = info != null && info.headPartId != null ? info.headPartId : "";
            ChosenLegsPartId = info != null && info.legsPartId != null ? info.legsPartId : "";
            Log.Info("TorsoSelector: confirmed slot " + (equipped + 1) + " (" + ChosenPartId
                + (ChosenHeadPartId.Length > 0 ? " + " + ChosenHeadPartId : "") + (ChosenLegsPartId.Length > 0 ? " + " + ChosenLegsPartId : "")
                + ", tint " + ChosenTint + ")");
        }

        // ------------------------------------------------------------------ the ring

        // Puts every copy on the ring for the current drop, turn and spin.
        private void Layout()
        {
            int count = slots.Count;
            if (count == 0) return;
            float step = 360f / count;
            // The ring's centre is ringRadius behind the golem's torso, so the front slot is exactly on it.
            Vector3 centre = front + away * ringRadius;
            Vector3 centreToFront = away * -ringRadius;
            for (int i = 0; i < count; i++)
            {
                float angle = (i - selected) * step + turn;
                Transform t = slots[i].Transform;
                Vector3 onRing = centre + Quaternion.Euler(0f, angle, 0f) * centreToFront;
                if (i == selected) onRing += new Vector3(0f, 0f, -stepBack);   // the title's camera looks along -Z
                // The torso in front stays on the golem; the others hang `drop` above their spots.
                t.WorldPosition = i == selected ? onRing : onRing + new Vector3(0f, drop, 0f);
                // Each copy turns with the ring (so the front one faces like the golem's torso);
                // the front one also carries the drag spin.
                float own = i == selected ? spin : 0f;
                Quaternion ringTurn = Quaternion.Euler(0f, angle + own, 0f);
                // A whole set stands on its own legs: the torso legsDrop above the golem's feet, the
                // legs straight under it and upright whatever way the torso leans.
                TorsoSlot info = slots[i].GetComponent<TorsoSlot>();
                Entity legs = slots[i].FindChild("Set Legs");
                if (legs != null && info != null && info.legsDrop > 0f)
                {
                    Vector3 p = t.WorldPosition;
                    t.WorldPosition = new Vector3(p.X, p.Y - front.Y + legsHome.Y + info.legsDrop, p.Z);
                }
                t.WorldRotation = ringTurn * frontRotation;
                if (legs != null)
                {
                    Vector3 p = t.WorldPosition;
                    legs.Transform.WorldPosition = new Vector3(p.X, p.Y - (info != null ? info.legsDrop : 0f), p.Z);
                    legs.Transform.WorldRotation = ringTurn * legsRotation;
                }
            }
        }

        // The golem's own legs and head meshes (whole sets hide them with the torso).
        private void FindGolemParts()
        {
            MeshRenderer own = golemTorso.GetComponent<MeshRenderer>();
            golemTorsoModel = own != null ? own.Model : null;
            Entity torsoGroup = golemTorso.Transform.Parent;
            Entity golem = torsoGroup != null ? torsoGroup.Transform.Parent : null;
            if (golemLegs == null && golem != null) golemLegs = golem.FindChild("LEGS_Biped");
            if (golemHeadMesh == null && head != null)
            {
                if (head.HasComponent<MeshRenderer>() && head.MeshRenderer.Model != null) golemHeadMesh = head;
                else golemHeadMesh = head.FindChild("HEAD_Specialist");
            }
        }

        // The golem's own meshes: all hidden while the ring is out (with whole sets) or while a set's
        // copy stands in for it; otherwise only the torso is swapped for its copy.
        private void ShowGolem(bool show)
        {
            golemTorso.SetEnabled<MeshRenderer>(show);
            if (!wholeSets) return;
            if (golemLegs != null) golemLegs.SetEnabled<MeshRenderer>(show);
            if (golemHeadMesh != null) golemHeadMesh.SetEnabled<MeshRenderer>(show);
        }

        // One slot along: the next (Right) or previous (Left) torso swings into the front.
        private void Turn(int direction)
        {
            if (turning != null || slots.Count < 2) return;
            dragging = false;
            if (spin != 0f) SpinBack();   // turns back to forward while the ring moves
            turnDirection = direction;
            float step = 360f / slots.Count;
            // Slot selected+1 sits at +step; turning the ring by -step brings it to the front.
            turning = MenuTween.Value(0f, -direction * step, turnSeconds, a => { turn = a; Layout(); });
            PlaySwapSound();
        }

        /// <summary>The torso swap sound (swapSound), as the ring starts turning to another torso.</summary>
        private void PlaySwapSound()
        {
            if (swapSound == null) return;
            // At the menu camera (MainMenuFlow's viewCamera), else at this entity. PlayClipAtPoint
            // needs no AudioSource, so the manager's own AudioSource is left to the music.
            MainMenuFlow flow = Entity.GetComponent<MainMenuFlow>();
            Entity ear = flow != null && flow.viewCamera != null ? flow.viewCamera : Entity;
            Audio.PlayClipAtPoint(swapSound, ear.Transform.WorldPosition, swapVolume, AudioBus.SFX);
        }

        // Where the golem's torso is right now (the ring's front slot) and which way is "away" from
        // the torso view's camera, flattened so the ring lies level behind the golem.
        private void CapturePose()
        {
            front = golemTorso.Transform.WorldPosition;
            frontRotation = golemTorso.Transform.WorldRotation;
            if (golemLegs != null)
            {
                legsHome = golemLegs.Transform.WorldPosition;
                legsRotation = golemLegs.Transform.WorldRotation;
            }
            else { legsHome = front; legsRotation = Quaternion.Identity; }
            away = new Vector3(0f, 0f, -1f);   // no viewFrom: behind a golem facing +Z
            if (viewFrom == null) return;
            Vector3 d = front - viewFrom.Transform.WorldPosition;
            d = new Vector3(d.X, 0f, d.Z);
            if (d.Length > 1e-3f) away = d.Normalized;
        }

        // Ends a turn (done, or cut short): the slot it was heading for counts as in front, and the
        // turn angle drops to 0. Together those give the same layout as the turn's end, so nothing jumps.
        private void LandTurn()
        {
            if (turning == null) return;
            selected = Wrap(selected + turnDirection);
            turn = 0f;
            turning = null;
            Layout();
        }

        // Hold the left button and drag sideways to spin the front torso; it eases back when let go.
        private void UpdateDrag()
        {
            if (turning == null && dropping == null && Input.IsPressed(KeyCode.MouseLeft) && !Input.IsPointerOverUI
                && !MenuSkip.Used)   // the click that skipped the drop doesn't also grab the torso
            {
                dragging = true;   // a press on the arrows or Confirm doesn't start a drag
                spinBack = null;
            }
            if (!dragging) return;
            if (Input.IsDown(KeyCode.MouseLeft))
            {
                spin += Input.MouseDelta.X * dragSpin;
                Layout();
            }
            else
            {
                dragging = false;
                SpinBack();
            }
        }

        private void SpinBack()
        {
            spinBack = MenuTween.Value(spin, 0f, spinBackSeconds, s => { spin = s; Layout(); }, Ease.Out);
        }

        /// <summary>The head light (with its Sprite and Sparks) on or off: off exactly while the torso view's ring is out.</summary>
        private void SetHeadLightActive(bool active)
        {
            if (headLight != null) headLight.SetActive(active);
        }

        // Puts the head light where the worn torso has it, and on: the golem's own place, or the worn
        // set's "Set Head Light". A set without one keeps the light off, not floating where the golem's head was.
        private void PlaceHeadLight()
        {
            lightSpot = wearingCopy ? slots[equipped].FindChild("Set Head Light") : null;
            if (wearingCopy && lightSpot == null)
                Log.Warning("TorsoSelector: '" + slots[equipped].Name + "' has no \"Set Head Light\" child, so it has no head light.");
            if (headLight != null && lightSpot == null)
            {
                headLight.Transform.Position = lightHome;
                headLight.Transform.Rotation = lightHomeRotation;
            }
            FollowLightSpot();
            SetHeadLightActive(!wearingCopy || lightSpot != null);
        }

        // Every update, not once: the light is still a child of the golem's head, and the golem, though
        // hidden, still wakes up and looks up in the intro.
        private void FollowLightSpot()
        {
            if (headLight == null || lightSpot == null) return;
            headLight.Transform.WorldPosition = lightSpot.Transform.WorldPosition;
            headLight.Transform.WorldRotation = lightSpot.Transform.WorldRotation;
        }

        // A whole set that is not the golem's own (the Spinner on its ball legs) cannot be shown by
        // swapping the torso model: worn, its copy stands in for the golem.
        private bool StandsIn(Entity slot)
        {
            MeshRenderer source = slot.GetComponent<MeshRenderer>();
            return wholeSets && source != null && golemTorsoModel != null && source.Model != golemTorsoModel;
        }

        // The lift has ended: copies away, and the golem wears the equipped slot's model and tint.
        private void PutBack()
        {
            if (slots.Count == 0) { ShowGolem(true); SetHeadLightActive(true); return; }
            Entity worn = slots[equipped];
            MeshRenderer target = golemTorso.GetComponent<MeshRenderer>();
            MeshRenderer source = worn.GetComponent<MeshRenderer>();
            wearingCopy = StandsIn(worn);   // its copy stays standing, golem hidden
            // The worn torso is the front one again. If another was in front (looked at, not confirmed)
            // the worn copy has just lifted away with the rest, and would be left hanging up there.
            selected = equipped;
            drop = 0f; spin = 0f;
            stepBack = wearingCopy ? setStepBack : 0f;
            Layout();
            foreach (Entity slot in slots) slot.SetActive(wearingCopy && slot == worn);
            ShowGolem(!wearingCopy);
            PlaceHeadLight();   // the ring is away and the head is back down: light on again
            if (wearingCopy) return;
            // Only swap the model when it differs: setting it also clears the slot's material
            // overrides (the golem's texture), so the same model is left alone.
            if (target != null && source != null && source.Model != null && target.Model != source.Model)
            {
                target.Model = source.Model;
                for (int i = 0; i < source.MaterialCount; i++) target.SetMaterial(i, source.GetMaterial(i));
            }
            MaterialParams tint = golemTorso.GetComponent<MaterialParams>();
            if (tint != null) tint.Tint = TintOf(worn);
            else if (HasChoice) Log.Warning("TorsoSelector: golemTorso has no MaterialParams, so the chosen tint can't show.");
        }

        // The menu has loaded again: the golem wears the torso confirmed before, as when the ring is
        // put away. A whole set stands upright from the start: only the golem's own body can play the
        // intro's waking up, so for the pose it stands in, the golem is straightened for a moment.
        private void WearChosen()
        {
            MainMenuIntro intro = Entity.GetComponent<MainMenuIntro>();
            Transform hunched = intro != null && intro.torso != null ? intro.torso.Transform : null;
            Quaternion now = hunched != null ? hunched.Rotation : Quaternion.Identity;
            if (hunched != null) hunched.Rotation = Quaternion.Euler(intro.torsoUpright, 0f, 0f);
            CapturePose();
            if (hunched != null) hunched.Rotation = now;
            PutBack();
        }

        private static Color TintOf(Entity slot)
        {
            MaterialParams p = slot.GetComponent<MaterialParams>();
            return p != null ? p.Tint : Color.White;
        }

        private int Wrap(int index)
        {
            int count = slots.Count;
            return count == 0 ? 0 : ((index % count) + count) % count;
        }

    }   // TORSOSELECTOR CLASS

}   // NAMESPACE CRUCIBLE.SCRIPTS
