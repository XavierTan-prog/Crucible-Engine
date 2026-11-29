/*************************************************************************
* \file:         MissionLayout.cs
* \author:       Jean David Vidal Cruzado
* \par:          Email: jeandavidvidal.c@digipen.edu
* \date          28 November 2026
* \version       1.4
* \brief         A mission level's layout numbers in the Inspector: the base
*                every mission's layout script derives from (Unity's
*                SubLevelGenSettings asset, one per mission).
*
* \details
*    Put the mission's layout script (CaptureLayout, EscortLayout,
*    LiberationLayout) on the Sub Level Generator entity. The generator asks
*    it for the level's MissionPreset (BuildPreset) when it generates.
*    Fields here are the ones every mission has (spawn and extract chunk
*    prefabs, map, spacing, roads, trees); each mission's script adds its
*    own (its objective chunk prefab, the chunks' sizes, their interiors)
*    in AddChunks and PrefabFor. The generator spawns whatever prefab the
*    layout gives for each chunk's role, so it holds no mission fields. Defaults are Unity M2's / the GDD's.
*    Kept in code (rarely tuned): placement candidates (300) and flatness
*    weight (10); the terrace levels and slope come from the generator.
*    The tree themes by quadrant are TEMPORARY (until level themes).
*    When the Inspector gets list fields, a mission could list its chunk
*    entries here instead of fixed fields in each layout script.
*
* \history
*    -v1.0       new: moved out of MissionPresets.cs into the Inspector
*    -v1.1       BuildPreset and AddChunks take the level's seed (Escort
*                picks its checkpoint count from it)
*    -v1.2       the chunk prefabs live here (spawnChunk, extractChunk; each
*                mission's own chunk on its layout script); PrefabFor(role)
*    -v1.3       arenaWallWidth / arenaWallHeight: an optional rock wall
*                round the map (Liberation; 0 = none)
*    -v1.4       border*: the tree border round the map (BorderPlanner;
*                Unity's border, lighter numbers; 0 width = none); roads
*                keep out of it (RoadSettings.edgeKeepOut)
*
**************************************************************************/
namespace Crucible.@Scripts
{
    public abstract class MissionLayout : EntityScript
    {
        // Chunk prefabs every mission has (ChunkDefinition on the root); the objective chunk is on the mission's script.
        public Prefab spawnChunk;
        public Prefab extractChunk;

        // Map and placement.
        public float mapSize = 500f;            // metres, square
        public float edgeMargin = 20f;          // metres kept clear at the map border
        public float minSpacing = 50f;          // metres of gap between chunks (edge to edge): low end
        public float maxSpacing = 50f;          // high end; each level picks its gap in [min, max] from the seed
        public float blendDistance = 24f;       // metres over which a flattened chunk fades into the hills
        public float arenaWallWidth = 0f;       // metres: a rock wall round the map's edge that nobody can cross (ArenaWall); 0 = none
        public float arenaWallHeight = 15f;     // metres the wall stands above the map's highest point

        // Roads (RoadBuilder).
        public bool roadsAlongRoute = false;    // one route spawn -> 1st -> ... -> extract, instead of a network
        public int extraRoadLinks = 1;          // network only: loops beyond the minimum network
        public float roadWidth = 12f;           // metres
        public float maxRoadSlope = 20f;        // degrees
        public float roadBlend = 8f;            // metres over which a road's edge fades into the terrain
        public float roadSlopeCost = 4f;        // how strongly a route avoids slopes
        public float roadCliffCost = 10f;       // carved roads: how strongly they still avoid cliffs
        public bool carveIfNoWayRound = true;   // no route round the cliffs: carve a ramp instead of skipping
        public int roadSmoothing = 3;           // cells either side averaged when evening out a road

        // Tree border round the map (BorderPlanner): tall trees along every edge, closed off by invisible walls.
        public float borderWidth = 12f;         // metres of trees inward from each edge; 0 = no border. Keep edgeMargin above it + 4
        public float borderSpacing = 5f;        // metres between border trees (smaller = denser, more trees to draw)
        public float borderMinScale = 2f;       // border trees are scaled between these (taller than the scattered ones)
        public float borderMaxScale = 2.8f;
        public float borderBroadleaf = 1f;      // how often each theme's tree is used where the map's theme allows it; 0 = never
        public float borderPine = 1f;
        public float borderDead = 0f;           // leafless trees left out of the border by default
        public float borderBurnt = 0f;
        public bool borderWalls = true;         // invisible walls over the band: nobody walks into the trees, nothing paths or spawns there

        // Trees (DecorScatter).
        public float treeSpacing = 6f;          // metres: no two trees closer than this
        public float treeDensity = 0.15f;       // 0..1 chance a free spot gets a tree, before clustering
        public float treeClustering = 0.85f;    // 0 = even spread, 1 = only in woods
        public float woodSize = 120f;           // metres across a wood or clearing
        public float treeRoadClearance = 4f;    // metres kept clear beside roads
        public float treeChunkClearance = 6f;   // metres kept clear around chunks
        public float treeStartClearance = 30f;  // metres kept clear around the spawn
        public float treeMaxSlope = 30f;        // degrees
        public float treeMinScale = 0.8f;
        public float treeMaxScale = 1.3f;
        public float themeFavour = 0.7f;        // TEMPORARY quadrants: share of a quadrant's trees in its own theme
        public float themeBlend = 40f;          // TEMPORARY quadrants: metres where neighbouring themes mix

        /// <summary>The mission name this layout is for (the generator's `mission`), e.g. "Capture".</summary>
        public abstract string Mission { get; }

        /// <summary>The level's preset from these Inspector values (seed: the level's, for numbers picked per level).</summary>
        public MissionPreset BuildPreset(int seed)
        {
            MissionPreset p = new MissionPreset();
            p.Name = Mission;
            p.MapSize = mapSize;
            p.Placement.edgeMargin = edgeMargin;
            p.Placement.minSpacing = minSpacing;
            p.Placement.minSpacingHigh = maxSpacing;
            p.Placement.blendDistance = blendDistance;
            p.ArenaWallWidth = arenaWallWidth;
            p.ArenaWallHeight = arenaWallHeight;

            p.Roads.chain = roadsAlongRoute;
            p.Roads.extraLinks = extraRoadLinks;
            p.Roads.roadWidth = roadWidth;
            p.Roads.maxRoadSlope = maxRoadSlope;
            p.Roads.roadBlend = roadBlend;
            p.Roads.slopeCost = roadSlopeCost;
            p.Roads.cliffCost = roadCliffCost;
            p.Roads.carveIfNoWayRound = carveIfNoWayRound;
            p.Roads.smoothing = roadSmoothing;

            p.Decor.spacing = treeSpacing;
            p.Decor.density = treeDensity;
            p.Decor.clusterStrength = treeClustering;
            p.Decor.clusterSize = woodSize;
            p.Decor.roadClearance = treeRoadClearance;
            p.Decor.chunkClearance = treeChunkClearance;
            p.Decor.startClearance = treeStartClearance;
            p.Decor.maxSlope = treeMaxSlope;
            p.Decor.minScale = treeMinScale;
            p.Decor.maxScale = treeMaxScale;
            p.Decor.themeFavour = themeFavour;
            p.Decor.themeBlend = themeBlend;

            p.Border.width = borderWidth;
            p.Border.spacing = borderSpacing;
            p.Border.minScale = borderMinScale;
            p.Border.maxScale = borderMaxScale;
            p.Border.themeWeights = new float[] { borderBroadleaf, borderPine, borderDead, borderBurnt };
            p.Border.walls = borderWalls;
            // Roads keep out of the band and its walls (a road surface reaches half its width past its centre line).
            p.Roads.edgeKeepOut = borderWidth > 0f && borderWalls ? borderWidth + BorderPlanner.kWallInside + roadWidth * 0.5f : 0f;

            AddChunks(p, seed);
            return p;
        }

        /// <summary>The prefab spawned for a chunk role (MissionPresets.Spawn, Extract, ...); null = none set.</summary>
        public virtual Prefab PrefabFor(string role)
        {
            if (role == MissionPresets.Spawn) return spawnChunk;
            if (role == MissionPresets.Extract) return extractChunk;
            return null;
        }

        /// <summary>The mission's chunks, in placement order, into p.Chunks (seed: the level's).</summary>
        protected abstract void AddChunks(MissionPreset p, int seed);
    }
}
