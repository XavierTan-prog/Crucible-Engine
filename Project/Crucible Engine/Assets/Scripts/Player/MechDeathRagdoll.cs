/*************************************************************************
* \file:         MechDeathRagdoll.cs
* \brief         The player's death: its body falls apart as a ragdoll.
*
* \details
*    The engine's ragdoll (Ragdoll.Spawn) takes a model over for good and
*    removes it when the pieces have come to rest, and the player's own
*    models must survive for Respawn. So the mech's models are hidden and
*    COPIES fall instead: corpseKit is a prefab holding one plain copy of
*    every body model, found by name under its root -
*
*      "Legs" / "Legs Ball"            the mech's own legs / a set rig's
*      "Torso" / "Torso Spinner"       the mech's own torso / a torso rig's
*      "Part <part id>"                each mounted part ("Part sword", ...)
*
*    each with a MeshRenderer (same model and model root as the real one)
*    and an AnimatedModel. On death every copy that matches a visible piece
*    is stood exactly where that piece is and handed to the engine one
*    frame later; the others are switched off. A piece with no copy in the
*    kit simply disappears. Two of the same weapon: the second one's copy
*    comes out of a second kit. Respawn shows the real models again.
*
*    The copies are one wreck: they bump into each other. How each one
*    leaves, and the camera that follows, is in MechPlayer.Wreck.cs.
*
*    The kit's "Burst" child is the explosion: its particle emitters play in
*    the moment the mech breaks. A kit without one just breaks.
*
*    No corpseKit: the mech stays standing when it dies, as before.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        // --- Death ragdoll (MechDeathRagdoll.cs) ---------------------------------------------- //
        public Prefab corpseKit;                    // "Prefabs/Player/Player Corpse": one copy of every body model (see the file header)
        public float corpseSeconds = 30f;           // the wreck is removed this long after a respawn. Until then it stays

        bool ragdollHooked, ragdollDone;
        int ragdollFrames;
        readonly List<Entity> corpsePieces = new List<Entity>();
        readonly List<Vector3> corpseMiddles = new List<Vector3>();      // one per piece: about where its middle is
        readonly List<Vector3> corpseVelocities = new List<Vector3>();   // one per piece: they leave in different directions
        readonly List<Vector3> corpseSpins = new List<Vector3>();        // one per piece: radians per second, world axes
        readonly List<Entity> hiddenForCorpse = new List<Entity>();
        Entity corpseRoot;                          // the kit all the copies hang under

        // BuildLoadout (first frame): show the mech again when it is respawned.
        void HookDeathRagdoll()
        {
            if (ragdollHooked) return;
            ragdollHooked = true;
            Respawned += ShowBodyAfterCorpse;
        }

        // Every frame while dead (MechPlayer's dead branch).
        void UpdateDeathRagdoll(float now)
        {
            if (corpsePieces.Count > 0 && ++ragdollFrames >= 2)
            {
                // One frame after they were placed, so each copy's animator has a pose to start from.
                uint wreck = Ragdoll.NewWreck();   // the same for all: they bump into each other
                bool torsoFlies = false;
                for (int i = 0; i < corpsePieces.Count; i++)
                {
                    Entity piece = corpsePieces[i];
                    if (piece == null || !piece.IsAlive) continue;
                    if (!Ragdoll.Spawn(piece, corpseVelocities[i], null, deathLook.Stiffness, wreck, corpseSpins[i], deathLook.Bounce)) { Entity.Destroy(piece, 4f); continue; }   // could not be built: it stands a moment, then goes
                    if (torsoFlies) continue;
                    wreckTorso = piece;            // what the camera follows: the torso, or the last piece if there is none
                    torsoFlies = piece.Name.StartsWith("Torso", StringComparison.Ordinal);
                }
                corpsePieces.Clear();
                PlayBurst();              // MechPlayer.Wreck.cs
            }
            if (ragdollDone) return;
            ragdollDone = true;
            EndBuffGlow();
            foreach (TrailRun run in trailRuns) if (run.Part.Entity.IsAlive) SetTrail(run.Part, false);
            trailRuns.Clear();
            EndSpinTrails();          // died in the middle of a Spin
            allRoundWeapon = null;    // or of a sword hit 3
            wreckTorso = null;
            if (corpseKit == null) return;
            PlanWreckThrow();         // MechPlayer.Wreck.cs

            Entity legs = legsEntity != null ? legsEntity
                        : string.IsNullOrEmpty(legsEntityName) ? null : Entity.FindChild(legsEntityName);
            Entity visual = legs != null ? legs.Transform.Parent : null;
            Transform at = visual != null ? visual.Transform : Transform;
            Entity kit = corpseKit.Instantiate(at.WorldPosition, at.WorldRotation);
            if (kit == null) { Log.Warning("MechPlayer: the corpse kit could not be spawned."); return; }
            kit.Transform.Scale = kit.Transform.Scale * RigScale;   // the tutorial's mech is half size, and so is its wreck

            // Where the legs and the torso have their middle, only to push them apart: both models start at the feet.
            Vector3 feet = Transform.WorldPosition, up = Vector3.Up * RigScale;
            var used = new List<Entity>();
            corpsePieces.Clear();         // left over only if the mech came back within a frame of its last death
            corpseMiddles.Clear();
            PlaceCorpsePiece(kit, legs != null && legs.Name == "Legs Ball" ? "Legs Ball" : "Legs", legs, feet + up * 0.8f, used);
            PlaceCorpsePiece(kit, torsoRig != null ? "Torso Spinner" : "Torso", TorsoVisual(), feet + up * 2f, used);
            for (int s = 0; s < SocketCount; s++)
            {
                MechPart part = mountedParts[s];
                if (part == null || part.Def == null || !part.Entity.IsAlive) continue;
                PlaceCorpsePiece(kit, "Part " + part.Def.Id, part.Entity.FindChild("Model"), part.Entity.Transform.WorldPosition, used);
            }
            for (int i = 0; i < kit.Transform.ChildCount; i++)
            {
                Entity child = kit.Transform.GetChild(i);
                if (child != null && !used.Contains(child) && child.Name != BurstName) child.SetActive(false);
            }
            corpsePieces.AddRange(used);
            PlanWreckParts();             // MechPlayer.Wreck.cs: needs them all, to send each a different way
            ragdollFrames = 0;
            corpseRoot = kit;
            Log.Info("MechPlayer: fell apart into " + used.Count + " ragdoll piece(s), thrown at " + WreckThrow + " m/s for "
                   + WreckDamage.ToString("0") + " damage (" + WreckStyleUsed + ").");
        }

        // Stands the kit's copy where the real piece is and hides the real one. middle: about the piece's own middle.
        void PlaceCorpsePiece(Entity kit, string name, Entity real, Vector3 middle, List<Entity> used)
        {
            if (real == null || !real.IsAlive || !real.HasComponent<MeshRenderer>()) return;
            MeshRenderer shown = real.MeshRenderer;
            if (!shown.Visible) return;
            Entity copy = kit.FindChild(name);
            if (copy != null && used.Contains(copy)) copy = SecondCopy(kit, name);
            if (copy != null)
            {
                copy.Transform.WorldPosition = real.Transform.WorldPosition;
                copy.Transform.WorldRotation = real.Transform.WorldRotation;
                used.Add(copy);
                corpseMiddles.Add(middle);   // same order as used
            }
            shown.Visible = false;   // with or without a copy: a dead mech does not stay standing in pieces
            hiddenForCorpse.Add(real);
        }

        // The kit has one copy of each part, and the mech wears two of this one: take it out of a new kit. It goes under
        // the first kit, so that it has the same size and is removed with the rest of the wreck.
        Entity SecondCopy(Entity kit, string name)
        {
            Entity spare = corpseKit.Instantiate();
            if (spare == null) return null;
            Entity copy = spare.FindChild(name);
            if (copy != null && !copy.Transform.SetParent(kit, false)) copy = null;
            Entity.Destroy(spare);        // the rest of it, before this frame is drawn: it is never seen
            return copy;
        }

        // Respawned: the real models come back.
        void ShowBodyAfterCorpse()
        {
            foreach (Entity real in hiddenForCorpse)
                if (real != null && real.IsAlive && real.HasComponent<MeshRenderer>()) real.MeshRenderer.Visible = true;
            hiddenForCorpse.Clear();
            // The engine keeps a wreck for as long as its models are there, so that it does not vanish in front of a
            // player who stays dead. Now nobody is looking at it any more.
            if (corpseRoot != null && corpseRoot.IsAlive) Entity.Destroy(corpseRoot, Math.Max(0.1f, corpseSeconds));
            corpseRoot = null;
            ragdollDone = false;
        }
    }
}
