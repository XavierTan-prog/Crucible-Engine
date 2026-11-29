/*************************************************************************
* \file:         LiberationLayout.cs
* \author:       Jean David Vidal Cruzado
* \par:          Email: jeandavidvidal.c@digipen.edu
* \date          29 November 2026
* \version       1.0
* \brief         Liberation's level layout in the Inspector: a small walled
*                map that is itself the objective area, with the spawn and
*                the extract inside it (plus the shared map / road / tree
*                numbers from MissionLayout).
*
* \details
*    On the Sub Level Generator entity of a Liberation scene (mission
*    "Liberation"). Defaults are the GDD's M3 Liberation (Unity's M2
*    Elimination had 3-4 camps on a 500 m map instead):
*      map 150 m, closed in by a rock wall (arenaWallWidth 8 m,
*      arenaWallHeight 15 m above the highest ground: ArenaWall), edge
*      margin 14 m (the wall + room) so nothing is placed on it;
*      spawn (placed first) and extract (farthest from the spawn): 24 m
*      boxes, both inside; no objective chunk - the whole map is the
*      objective area (the GDD's "chunk radius 150, as a box");
*      spacing 0 (GDD), one road between the spawn and the extract (so
*      the two are always joined however the terraces fall).
*    The kill counter, its waves and the HUD are the Liberation objective
*    scripts (later steps).
*
* \history
*    -v1.0       new: the GDD's Liberation numbers
*
**************************************************************************/
namespace Crucible.@Scripts
{
    public sealed class LiberationLayout : MissionLayout
    {
        // Chunks.
        public float spawnSize = 24f;           // metres, square pad
        public float extractSize = 24f;         // metres, square pad

        public LiberationLayout()
        {
            mapSize = 150f;                     // GDD
            arenaWallWidth = 8f;                // GDD: walls keep everyone inside
            arenaWallHeight = 15f;
            edgeMargin = 14f;                   // the wall + 6 m, so the pads sit inside the arena
            minSpacing = 0f;                    // GDD: spacing range 0
            maxSpacing = 0f;
            treeStartClearance = 20f;           // a small map: keep only a little clearing round the spawn
        }

        public override string Mission { get { return MissionPresets.Liberation; } }

        protected override void AddChunks(MissionPreset p, int seed)
        {
            p.Chunks.Add(new ChunkRequest { Role = MissionPresets.Spawn, Footprint = new ChunkFootprint(ChunkShape.Box, spawnSize, spawnSize), Start = true });
            p.Chunks.Add(new ChunkRequest { Role = MissionPresets.Extract, Footprint = new ChunkFootprint(ChunkShape.Box, extractSize, extractSize), End = true });
        }
    }
}
