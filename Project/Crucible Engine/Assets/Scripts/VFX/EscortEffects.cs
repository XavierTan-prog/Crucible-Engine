/*************************************************************************
* \file:         EscortEffects.cs
* \date          17 December 2026
* \version       1.0
* \brief         The escort's ground effects: the ring round the payload
*                that shows how close a player has to be, chevrons along
*                the way to the next checkpoint, and a circle on that
*                checkpoint. All drawn on the ground as the ground is.
*                Put it on the entity with the EscortObjective.
*
* \details
*    Takes the place of EscortVisuals (the placeholder ring and dashes made
*    of bars): have only one of the two switched on. Like it, this only
*    READS the EscortObjective.
*
*    Two prefabs, each a Cube with a Projected material and a
*    MaterialParams component (Docs/Effects.md, "The mission's areas and
*    the way to go"); the Cube is a volume and the picture is drawn on the
*    ground inside it:
*      marker   ShaderGraphs/ZoneMarker - the ring and the checkpoint
*      chevron  ShaderGraphs/GuideChevron - one pair of chevrons
*
*    THE RING is one marker on the ground under the payload, laid along
*    the way's slope there, `radius` of the EscortObjective across. Its
*    material says what the payload is doing: idle, advancing, contested
*    (enemies near, still moving), retreating. Hidden while the payload is
*    destroyed and once it has arrived.
*
*    THE WAY is a chevron every guideSpacing metres of the route, from the
*    ring's edge to the next checkpoint, each pointing the way to go. They
*    stay where they are as the payload comes up to them; a wave of light
*    runs along them towards the checkpoint (the material does that: each
*    chevron is told where it sits in the wave through Custom x).
*
*    THE CHECKPOINT it is heading to shows a circle and its beacon; the
*    others show nothing (the 1st before the first push; none once it has
*    arrived). The checkpoint chunks' flat "Footprint" discs are hidden.
*
*    WHO SEES IT. Every machine draws its own from its own
*    EscortObjective: decoration, never a network object.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class EscortEffects : EntityScript
    {
        public Prefab marker;                   // Prefabs/VFX/ZoneMarker
        public Prefab chevron;                  // Prefabs/VFX/GuideChevron
        public Material idleMaterial;           // nobody near
        public Material advancingMaterial;      // a player near, no enemies: moving and healing
        public Material contestedMaterial;      // a player and enemies near: still moving
        public Material retreatingMaterial;     // only enemies near: rolling back
        public Material checkpointMaterial;     // the checkpoint it is heading to; none = the marker prefab's own
        public float ringThickness = 4f;        // metres of ground through the way's height that take the ring
        public float ringSlopeSpan = 6f;        // metres ahead and behind over which the way's slope under the ring is measured
        public float checkpointInset = 0.5f;    // metres in from the checkpoint's edge
        public float checkpointThickness = 3f;
        public float guideSpacing = 4f;         // metres between chevrons
        public float chevronWidth = 3f;         // metres across the way
        public float chevronLength = 3.2f;      // metres along it (the volume; the chevrons sit in its middle)
        public float chevronThickness = 2.5f;   // metres of ground through the way's height that take a chevron
        public int guideMarkers = 100;          // at most this many
        public float guideWavelength = 24f;     // metres from one wave of light to the next
        public float guideFade = 6f;            // metres past the ring's edge over which the chevrons fade in
        public float guideEndGap = 3f;          // metres short of the checkpoint where they stop
        public float groundOffset = 0f;         // metres the volumes' middles sit above the route
        public float fadeSeconds = 0.35f;       // the ring and the checkpoint appearing and going
        public bool hideFlatFootprints = true;  // the checkpoint chunks' flat "Footprint" discs are not shown

        private EscortObjective objective;
        private SubLevelGenerator generator;
        private bool warnedNoObjective, warnedNoMarker, warnedNoChevron;

        // the ring
        private Entity ring;
        private MeshRenderer ringRenderer;
        private MaterialParams ringParams;
        private Material ringShown;
        private float ringOpacity;
        private bool ringVisible;

        // the chevrons, reused from map to map
        private readonly List<Entity> guide = new List<Entity>();
        private readonly List<MeshRenderer> guideRenderers = new List<MeshRenderer>();
        private readonly List<MaterialParams> guideParams = new List<MaterialParams>();
        private float guideFrom = -1000f, guideTo = -1000f;
        private int guideShown;

        // The checkpoint chunks' pieces, by their order (1st, 2nd, ...).
        private sealed class Checkpoint
        {
            public int Order;
            public Entity Beacon;
            public Entity Circle;
            public MeshRenderer Renderer;
            public MaterialParams Params;
            public float Opacity;
            public bool Visible;
            public int BeaconOn = -1;
        }
        private readonly List<Checkpoint> checkpoints = new List<Checkpoint>();
        private int checkpointsFor = -1;

        public override void OnUpdate(float deltaTime)
        {
            if (objective == null)
            {
                objective = Entity.GetComponent<EscortObjective>();
                generator = Entity.GetComponent<SubLevelGenerator>();
                if (objective == null)
                {
                    if (!warnedNoObjective) Log.Warning("EscortEffects: put it on the entity with the EscortObjective");
                    warnedNoObjective = true;
                    return;
                }
            }
            float step = fadeSeconds > 0.001f ? deltaTime / fadeSeconds : 1f;
            UpdateCheckpoints(step);
            bool running = objective.Payload != null && objective.Rules != null && objective.Route != null;
            UpdateRing(running && !objective.IsComplete && !objective.IsDestroyed, step);
            if (running && !objective.IsComplete && !objective.IsDestroyed) UpdateGuide();
            else if (guideShown != 0) { HideGuideFrom(0); guideShown = 0; guideFrom = -1000f; }
        }

        // The ring and the chevrons lie in the route's space: the Terrain's.
        private Entity Ground() { return generator != null && generator.terrain != null ? generator.terrain : Entity; }

        // ---- the ring ----------------------------------------------------------------------------
        private void UpdateRing(bool wanted, float step)
        {
            if (marker == null)
            {
                if (!warnedNoMarker) Log.Warning("EscortEffects: no marker prefab - no ring and no checkpoint circle");
                warnedNoMarker = true;
                return;
            }
            if (ring == null || !ring.IsAlive)
            {
                if (!wanted) return;
                ring = marker.Instantiate(Ground());
                if (ring == null) return;
                ringRenderer = ring.GetComponent<MeshRenderer>();
                ringParams = ring.MaterialParams;
                ringParams.EmissiveScale = 0f;
                ringParams.Custom = new Vector3(0f, 1f, 0f);
                if (ringRenderer != null) ringRenderer.Visible = false;
                ringShown = null; ringOpacity = 0f; ringVisible = false;
            }
            float change = (wanted ? 1f : 0f) - ringOpacity;
            ringOpacity += Math.Max(-step, Math.Min(step, change));
            bool visible = ringOpacity > 0.004f;
            if (visible != ringVisible && ringRenderer != null) { ringRenderer.Visible = visible; ringVisible = visible; }
            if (!visible) return;
            ringParams.EmissiveScale = ringOpacity;
            if (!wanted) return;                                    // going: it fades where it was

            Material material = MaterialFor(objective.State);
            if (material != null && material != ringShown && ringRenderer != null) { ringRenderer.Material = material; ringShown = material; }

            EscortRoute route = objective.Route;
            float at = objective.Rules.Distance;
            float x, y, z, dx, dz;
            route.Sample(at, out x, out y, out z, out dx, out dz);
            float across = 2f * Math.Max(0.5f, objective.radius) / 0.97f;       // a circle is drawn 0.97 of the way out (the ZoneMarker graph)
            ring.Transform.Position = new Vector3(x, y + groundOffset, z);
            ring.Transform.Rotation = Along(route, at, Math.Max(0.5f, ringSlopeSpan), dx, dz);
            ring.Transform.Scale = new Vector3(across, Math.Max(0.2f, ringThickness), across);
        }

        private Material MaterialFor(EscortState state)
        {
            switch (state)
            {
                case EscortState.Advancing: return advancingMaterial;
                case EscortState.Contested: return contestedMaterial;
                case EscortState.Retreating: return retreatingMaterial;
                default: return idleMaterial;
            }
        }

        // The turn that lays a volume along the way at a distance: its own +Z the way to go, tipped as the
        // way rises or falls between `span` metres behind and ahead.
        private static Quaternion Along(EscortRoute route, float distance, float span, float dirX, float dirZ)
        {
            float ax, ay, az, bx, by, bz, ux, uz;
            route.Sample(distance - span, out ax, out ay, out az, out ux, out uz);
            route.Sample(distance + span, out bx, out by, out bz, out ux, out uz);
            float run = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            float rise = run > 0.01f ? (by - ay) / run : 0f;
            rise = Math.Max(-1f, Math.Min(1f, rise));               // never steeper than 45 degrees
            Vector3 forward = new Vector3(dirX, rise, dirZ);
            if (forward.Length < 0.0001f) forward = new Vector3(0f, 0f, 1f);
            return Quaternion.LookRotation(forward.Normalized, new Vector3(0f, 1f, 0f));
        }

        // ---- the way -----------------------------------------------------------------------------
        // Chevrons at fixed places of the route (every guideSpacing metres), from the ring's edge to the
        // next checkpoint. Laid again only when the payload has moved a quarter of a metre.
        private void UpdateGuide()
        {
            if (chevron == null)
            {
                if (!warnedNoChevron) Log.Warning("EscortEffects: no chevron prefab - the way is not drawn");
                warnedNoChevron = true;
                return;
            }
            EscortRules rules = objective.Rules;
            EscortRoute route = objective.Route;
            float spacing = Math.Max(0.5f, guideSpacing);
            float start = rules.Distance + Math.Max(0f, objective.radius);
            float end = rules.NextCheckpoint - Math.Max(0f, guideEndGap);
            if (Math.Abs(rules.Distance - guideFrom) < 0.25f && Math.Abs(end - guideTo) < 0.01f) return;
            guideFrom = rules.Distance; guideTo = end;

            Entity parent = Ground();
            Vector3 size = new Vector3(Math.Max(0.2f, chevronWidth), Math.Max(0.2f, chevronThickness), Math.Max(0.2f, chevronLength));
            float wave = Math.Max(0.5f, guideWavelength), fade = Math.Max(0.01f, guideFade);
            int count = 0, most = Math.Max(0, guideMarkers);
            for (float d = ((float)Math.Floor(start / spacing) + 1f) * spacing; d < end && count < most; d += spacing, count++)
            {
                while (guide.Count <= count)
                {
                    Entity made = chevron.Instantiate(parent);
                    if (made == null) { HideGuideFrom(count); guideShown = count; return; }
                    guide.Add(made);
                    guideRenderers.Add(made.GetComponent<MeshRenderer>());
                    guideParams.Add(made.MaterialParams);
                }
                Entity piece = guide[count];
                if (!piece.IsAlive) continue;
                float x, y, z, dx, dz;
                route.Sample(d, out x, out y, out z, out dx, out dz);
                piece.Transform.Position = new Vector3(x, y + groundOffset, z);
                piece.Transform.Rotation = Along(route, d, 1f, dx, dz);
                piece.Transform.Scale = size;
                float solid = Clamp01((d - start) / fade) * Clamp01((end - d) / spacing + 0.5f);
                guideParams[count].Custom = new Vector3(d / wave, 0f, 0f);
                guideParams[count].EmissiveScale = solid;
                if (guideRenderers[count] != null) guideRenderers[count].Visible = solid > 0.004f;
            }
            HideGuideFrom(count);
            guideShown = count;
        }

        private void HideGuideFrom(int first)
        {
            for (int i = first; i < guideRenderers.Count; i++)
                if (guideRenderers[i] != null && guide[i].IsAlive) guideRenderers[i].Visible = false;
        }

        // ---- the checkpoints -----------------------------------------------------------------------
        private void UpdateCheckpoints(float step)
        {
            if (generator == null || !generator.ChunksReady) return;
            if (generator.Generation != checkpointsFor) FindCheckpoints();
            if (checkpoints.Count == 0) return;
            int target;
            if (objective.IsComplete) target = 0;
            else if (!objective.HasStarted) target = 1;
            else target = Math.Min(objective.CheckpointsPassed + 2, checkpoints.Count);
            foreach (Checkpoint c in checkpoints)
            {
                bool on = c.Order == target;
                int beaconOn = on ? 1 : 0;
                if (c.Beacon != null && c.Beacon.IsAlive && c.BeaconOn != beaconOn) { c.Beacon.SetActive(on); c.BeaconOn = beaconOn; }
                if (c.Circle == null || !c.Circle.IsAlive) continue;
                float change = (on ? 1f : 0f) - c.Opacity;
                c.Opacity += Math.Max(-step, Math.Min(step, change));
                bool visible = c.Opacity > 0.004f;
                if (visible != c.Visible && c.Renderer != null) { c.Renderer.Visible = visible; c.Visible = visible; }
                if (visible) c.Params.EmissiveScale = c.Opacity;
            }
        }

        // A new map: every checkpoint chunk's beacon, and a circle for it (the old ones went with the old chunks).
        private void FindCheckpoints()
        {
            checkpointsFor = generator.Generation;
            checkpoints.Clear();
            foreach (Entity chunk in generator.SpawnedChunks)
            {
                if (chunk == null || !chunk.IsAlive) continue;
                ChunkDefinition definition = chunk.GetComponent<ChunkDefinition>();
                if (definition == null || definition.Role != MissionPresets.Checkpoint) continue;
                Checkpoint c = new Checkpoint { Order = definition.Order, Beacon = chunk.FindChild("Beacon") };
                Entity flat = chunk.FindChild("Footprint");
                MeshRenderer disc = flat != null ? flat.GetComponent<MeshRenderer>() : null;
                if (marker != null)
                {
                    Entity made = marker.Instantiate(chunk);
                    if (made != null)
                    {
                        float across = 2f * Math.Max(0.5f, definition.Footprint.Radius - checkpointInset) / 0.97f;
                        made.Transform.Position = new Vector3(0f, groundOffset, 0f);
                        made.Transform.Rotation = Quaternion.Identity;
                        made.Transform.Scale = new Vector3(across, Math.Max(0.2f, checkpointThickness), across);
                        c.Circle = made;
                        c.Renderer = made.GetComponent<MeshRenderer>();
                        c.Params = made.MaterialParams;
                        c.Params.Custom = new Vector3(0f, definition.Footprint.Circle ? 1f : 0f, 0f);
                        c.Params.EmissiveScale = 0f;
                        if (c.Renderer != null)
                        {
                            if (checkpointMaterial != null) c.Renderer.Material = checkpointMaterial;
                            c.Renderer.Visible = false;
                        }
                        if (disc != null && hideFlatFootprints) disc.Visible = false;
                    }
                }
                checkpoints.Add(c);
            }
        }

        private static float Clamp01(float v) { return v < 0f ? 0f : (v > 1f ? 1f : v); }
    }
}
