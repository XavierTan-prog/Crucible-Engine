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
*    kit simply disappears. Respawn shows the real models again.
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
        public float corpseKick = 3f;               // m/s upwards on every piece as it falls apart
        public float corpseCarry = 0.6f;            // how much of the mech's own speed the pieces keep
        public float corpseSeconds = 30f;           // the copies are removed after this at the latest

        bool ragdollHooked, ragdollDone;
        int ragdollFrames;
        readonly List<Entity> corpsePieces = new List<Entity>();
        readonly List<Entity> hiddenForCorpse = new List<Entity>();
        Vector3 corpseVelocity;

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
                foreach (Entity piece in corpsePieces)
                {
                    if (piece == null || !piece.IsAlive) continue;
                    if (!Ragdoll.Spawn(piece, corpseVelocity)) Entity.Destroy(piece, 4f);   // could not be built: it stands a moment, then goes
                }
                corpsePieces.Clear();
            }
            if (ragdollDone) return;
            ragdollDone = true;
            EndBuffGlow();
            foreach (TrailRun run in trailRuns) if (run.Part.Entity.IsAlive) SetTrail(run.Part, false);
            trailRuns.Clear();
            EndSpinTrails();          // died in the middle of a Spin
            allRoundWeapon = null;    // or of a sword hit 3
            if (corpseKit == null) return;

            Entity legs = legsEntity != null ? legsEntity
                        : string.IsNullOrEmpty(legsEntityName) ? null : Entity.FindChild(legsEntityName);
            Entity visual = legs != null ? legs.Transform.Parent : null;
            Transform at = visual != null ? visual.Transform : Transform;
            Entity kit = corpseKit.Instantiate(at.WorldPosition, at.WorldRotation);
            if (kit == null) { Log.Warning("MechPlayer: the corpse kit could not be spawned."); return; }

            var used = new List<Entity>();
            PlaceCorpsePiece(kit, legs != null && legs.Name == "Legs Ball" ? "Legs Ball" : "Legs", legs, used);
            PlaceCorpsePiece(kit, torsoRig != null ? "Torso Spinner" : "Torso", TorsoVisual(), used);
            for (int s = 0; s < SocketCount; s++)
            {
                MechPart part = mountedParts[s];
                if (part == null || part.Def == null || !part.Entity.IsAlive) continue;
                PlaceCorpsePiece(kit, "Part " + part.Def.Id, part.Entity.FindChild("Model"), used);
            }
            for (int i = 0; i < kit.Transform.ChildCount; i++)
            {
                Entity child = kit.Transform.GetChild(i);
                if (child != null && !used.Contains(child)) child.SetActive(false);
            }
            Vector3 carried = Velocity * Math.Max(0f, corpseCarry);
            corpseVelocity = new Vector3(carried.X, Math.Max(0f, corpseKick), carried.Z);
            corpsePieces.AddRange(used);
            ragdollFrames = 0;
            Entity.Destroy(kit, Math.Max(5f, corpseSeconds) + 5f);   // the root and whatever is left under it
            Log.Info("MechPlayer: fell apart into " + used.Count + " ragdoll piece(s).");
        }

        // Stands the kit's copy where the real piece is and hides the real one.
        void PlaceCorpsePiece(Entity kit, string name, Entity real, List<Entity> used)
        {
            if (real == null || !real.IsAlive || !real.HasComponent<MeshRenderer>()) return;
            MeshRenderer shown = real.MeshRenderer;
            if (!shown.Visible) return;
            Entity copy = kit.FindChild(name);
            if (copy != null && !used.Contains(copy))
            {
                copy.Transform.WorldPosition = real.Transform.WorldPosition;
                copy.Transform.WorldRotation = real.Transform.WorldRotation;
                used.Add(copy);
            }
            shown.Visible = false;   // with or without a copy: a dead mech does not stay standing in pieces
            hiddenForCorpse.Add(real);
        }

        // Respawned: the real models come back.
        void ShowBodyAfterCorpse()
        {
            foreach (Entity real in hiddenForCorpse)
                if (real != null && real.IsAlive && real.HasComponent<MeshRenderer>()) real.MeshRenderer.Visible = true;
            hiddenForCorpse.Clear();
            ragdollDone = false;
        }
    }
}
