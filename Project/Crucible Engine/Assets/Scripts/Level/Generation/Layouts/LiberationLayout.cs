/*************************************************************************
* \file:         LiberationLayout.cs
* \author:       Jean David Vidal Cruzado
* \par:          Email: jeandavidvidal.c@digipen.edu
* \date          29 November 2026
* \version       1.1
* \brief         Liberation's level layout in the Inspector: a small walled
*                map that is itself the objective area, with the spawn and
*                the extract inside it (plus the shared map / road / tree
*                numbers from MissionLayout).
*
* \details
*    On the Sub Level Generator entity of a Liberation scene (mission
*    "Liberation"). Defaults are the GDD's M3 Liberation (Unity's M2
*    Elimination had 3-4 camps on a 500 m map instead):
*      map 150 m, closed in by the tree border (borderWidth 12 m, as on
*      every mission; the rock wall, ArenaWall, is off: arenaWallWidth
*      0), edge margin 20 m (the border + room) so nothing is placed on it;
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
*    -v1.1       tree border instead of the rock wall (arenaWallWidth 0,
*                edgeMargin 14 -> 20)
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
            arenaWallWidth = 0f;                // GDD: walls keep everyone inside - the tree border does it (rock wall: set a width)
            edgeMargin = 20f;                   // the tree border (12 m + 1 m wall) + room, so the pads sit inside it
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
