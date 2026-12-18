/*************************************************************************
* \file:         MissionZoneEffects.cs
* \date          17 December 2026
* \version       1.0
* \brief         The mission's areas drawn on the ground: each capture
*                area, the extract and the pad the players start on as a
*                border of light that lies on the ground as the ground is.
*                Put it on the entity with the MissionController.
*
* \details
*    Takes the place of MissionZoneVisuals (the placeholder outline made of
*    bars): have only one of the two switched on. Like it, this only READS
*    the MissionController.
*
*    One `marker` prefab is spawned under each area's chunk. The prefab is
*    made once in the Editor (Docs/Effects.md, "The mission's areas and the
*    way to go"): a Cube with a Projected material made from
*    ShaderGraphs/ZoneMarker, and a MaterialParams component. The Cube is a
*    volume: the marker is drawn on the ground inside it, so it follows
*    slopes and steps and is never cut by them or left hanging in the air.
*    This script sizes the volume to the area's footprint and tells the
*    material, through MaterialParams:
*      Custom x       how much of the hold is done, 0 to 1: the arc inside
*                     the border fills with it (0 = no arc)
*      Custom y       the shape: 1 a circle, 0 a box
*      Emissive Scale how solid it is (it fades in and out, and pulses
*                     while an area is being lost)
*
*    What an area shows, by its state (a material each):
*      Waiting   waitingMaterial                    (amber)
*      Holding   holdingMaterial, the arc filling   (blue)
*      Warning   waitingMaterial, pulsing; the arc stays
*      Failed    failedMaterial, pulsing            (red)
*      Complete  completeMaterial, fainter          (green)
*    An area's marker and beacon show only while the area is open (the one
*    being played); a captured area's marker stays. The extract shows
*    faintly from the start and fully once it opens. The start pad always
*    shows. The chunks' flat "Footprint" meshes are hidden: the marker is
*    the area's picture now.
*
*    WHO SEES IT. Every machine draws its own from its own
*    MissionController: decoration, never a network object.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class MissionZoneEffects : EntityScript
    {
        public Prefab marker;                       // Prefabs/VFX/ZoneMarker
        public Material waitingMaterial;            // an area nobody holds yet
        public Material holdingMaterial;            // being held
        public Material failedMaterial;             // lost
        public Material completeMaterial;           // captured
        public Material extractMaterial;            // the extract; none = by its state, as an area is
        public Material spawnMaterial;              // the pad the players start on; none = no marker there
        public float inset = 0.5f;                  // metres in from the footprint's edge
        public float thickness = 3f;                // metres: ground this far through the chunk's base (half above, half below) takes the marker
        public float heightOffset = 0f;             // metres the volume's middle sits above the chunk's base
        public float flashRate = 2f;                // pulses per second while an area is Warning or Failed
        public float flashLow = 0.2f;               // how faint a pulse gets, 0 to 1
        public float fadeSeconds = 0.35f;           // appearing and going
        public float capturedOpacity = 0.55f;       // a captured area's marker
        public float extractClosedOpacity = 0.3f;   // the extract before it opens; 0 = hidden until then
        public float spawnOpacity = 0.8f;           // the start pad
        public bool hideFlatFootprints = true;      // the chunks' flat "Footprint" meshes are not shown
        public bool hideSpawnBeacon = true;

        // One area's marker and beacon, and what they show now.
        private sealed class Look
        {
            public MissionController.Zone Zone;     // null: the start pad
            public Entity Marker;
            public MeshRenderer Renderer;
            public MaterialParams Params;
            public Entity Beacon;
            public Material Shown;
            public float Shape;                     // 1 a circle, 0 a box
            public float Opacity;
            public bool Visible = true;
            public int BeaconOn = -1;               // -1 not set yet, 0 off, 1 on
        }

        private MissionController controller;
        private SubLevelGenerator generator;
        private int builtFor = -1;
        private readonly List<Look> looks = new List<Look>();
        private float clock;
        private bool warnedNoController, warnedNoMarker;

        public override void OnUpdate(float deltaTime)
        {
            if (controller == null)
            {
                controller = Entity.GetComponent<MissionController>();
                generator = Entity.GetComponent<SubLevelGenerator>();
                if (controller == null)
                {
                    if (!warnedNoController) Log.Warning("MissionZoneEffects: put it on the entity with the MissionController");
                    warnedNoController = true;
                    return;
                }
            }
            if (controller.BuildCount != builtFor) Build();
            clock += deltaTime;
            float swing = 0.5f + 0.5f * (float)Math.Cos(clock * Math.Max(0.1f, flashRate) * 2.0 * Math.PI);
            float pulse = Clamp01(flashLow) + (1f - Clamp01(flashLow)) * swing;
            float step = fadeSeconds > 0.001f ? deltaTime / fadeSeconds : 1f;
            foreach (Look look in looks) Show(look, pulse, step);
        }

        // A new map: a marker for every area and for the start pad (the old ones went with the old chunks).
        private void Build()
        {
            builtFor = controller.BuildCount;
            looks.Clear();
            if (marker == null && !warnedNoMarker)
            {
                Log.Warning("MissionZoneEffects: no marker prefab - the areas are not drawn");
                warnedNoMarker = true;
            }
            foreach (MissionController.Zone zone in controller.Zones)
            {
                if (zone.Chunk == null || !zone.Chunk.IsAlive) continue;
                Look look = new Look { Zone = zone, Beacon = zone.Chunk.FindChild("Beacon") };
                Place(look, zone.Chunk, zone.Definition.Footprint);
                if (zone.IsExtract) HideFootprint(zone.Chunk);
                looks.Add(look);
            }
            if (generator == null) return;
            foreach (Entity chunk in generator.SpawnedChunks)
            {
                if (chunk == null || !chunk.IsAlive) continue;
                ChunkDefinition definition = chunk.GetComponent<ChunkDefinition>();
                if (definition == null || definition.Role != MissionPresets.Spawn) continue;
                Entity beacon = chunk.FindChild("Beacon");
                if (hideSpawnBeacon && beacon != null) beacon.SetActive(false);
                if (spawnMaterial == null) continue;
                Look pad = new Look();
                Place(pad, chunk, definition.Footprint);
                if (pad.Marker != null) HideFootprint(chunk);
                looks.Add(pad);
            }
        }

        // The marker's volume under the chunk, sized to its footprint. A circle is drawn 0.97 of the way out
        // from the volume's middle (the ZoneMarker graph), so its volume is that much wider.
        private void Place(Look look, Entity chunk, ChunkFootprint size)
        {
            if (marker == null) return;
            Entity made = marker.Instantiate(chunk);
            if (made == null) return;
            float tall = Math.Max(0.2f, thickness);
            made.Transform.Position = new Vector3(0f, heightOffset, 0f);
            made.Transform.Rotation = Quaternion.Identity;
            if (size.Circle)
            {
                float across = 2f * Math.Max(0.5f, size.Radius - inset) / 0.97f;
                made.Transform.Scale = new Vector3(across, tall, across);
                look.Shape = 1f;
            }
            else
            {
                made.Transform.Scale = new Vector3(Math.Max(1f, size.Width - 2f * inset), tall, Math.Max(1f, size.Depth - 2f * inset));
                look.Shape = 0f;
            }
            look.Marker = made;
            look.Renderer = made.GetComponent<MeshRenderer>();
            look.Params = made.MaterialParams;
            look.Params.Custom = new Vector3(0f, look.Shape, 0f);
            look.Params.EmissiveScale = 0f;
            if (look.Renderer != null) look.Renderer.Visible = false;
            look.Visible = false;
        }

        private void HideFootprint(Entity chunk)
        {
            if (!hideFlatFootprints) return;
            Entity flat = chunk.FindChild("Footprint");
            MeshRenderer renderer = flat != null ? flat.GetComponent<MeshRenderer>() : null;
            if (renderer != null) renderer.Visible = false;
        }

        // What one marker shows this frame: its material, how solid it is, how far its arc has got.
        private void Show(Look look, float pulse, float step)
        {
            Material material;
            float target, progress = 0f;
            MissionController.Zone zone = look.Zone;
            if (zone == null)
            {
                material = spawnMaterial;
                target = spawnOpacity;
            }
            else
            {
                bool open = zone.IsOpen;
                int beaconOn = open ? 1 : 0;
                if (look.Beacon != null && look.Beacon.IsAlive && look.BeaconOn != beaconOn)
                {
                    look.Beacon.SetActive(open);
                    look.BeaconOn = beaconOn;
                }
                HoldZoneState state = zone.State;
                target = open ? 1f : 0f;
                switch (state)
                {
                    case HoldZoneState.Holding: material = holdingMaterial; break;
                    case HoldZoneState.Warning: material = waitingMaterial; target *= pulse; break;
                    case HoldZoneState.Failed: material = failedMaterial; target *= pulse; break;
                    case HoldZoneState.Complete: material = completeMaterial; target = capturedOpacity; break;
                    default: material = waitingMaterial; break;
                }
                if (state == HoldZoneState.Holding || state == HoldZoneState.Warning)
                    progress = Math.Max(0.001f, Math.Min(1f, zone.Progress));     // above 0: the arc and its track are drawn
                if (zone.IsExtract)
                {
                    if (extractMaterial != null) material = extractMaterial;
                    if (!open) target = extractClosedOpacity;
                }
            }
            if (look.Marker == null || !look.Marker.IsAlive) return;

            // A pulse is followed as it is; everything else fades.
            float change = target - look.Opacity;
            bool pulsing = zone != null && zone.IsOpen && (zone.State == HoldZoneState.Warning || zone.State == HoldZoneState.Failed);
            look.Opacity = pulsing ? target : look.Opacity + Math.Max(-step, Math.Min(step, change));

            if (material != null && material != look.Shown && look.Renderer != null)
            {
                look.Renderer.Material = material;
                look.Shown = material;
            }
            bool visible = look.Opacity > 0.004f && material != null;
            if (visible != look.Visible && look.Renderer != null)
            {
                look.Renderer.Visible = visible;
                look.Visible = visible;
            }
            if (!visible) return;
            look.Params.EmissiveScale = Clamp01(look.Opacity);
            look.Params.Custom = new Vector3(progress, look.Shape, 0f);
        }

        private static float Clamp01(float v) { return v < 0f ? 0f : (v > 1f ? 1f : v); }
    }
}
