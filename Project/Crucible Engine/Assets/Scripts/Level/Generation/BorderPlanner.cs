/*************************************************************************
* \file:         BorderPlanner.cs
* \author:       Jean David Vidal Cruzado
* \par:          Email: jeandavidvidal.c@digipen.edu
* \date          29 November 2026
* \version       1.0
* \brief         Plans the tree border round a generated map: a band of
*                tall trees along every edge, plus the boxes that close the
*                band off, as plain data (no engine calls).
*
* \details
*    Ported from the Unity prototype (Level/Generation/BorderPlanner.cs):
*      trees  on a grid `spacing` apart, each jittered by up to 35% of the
*             spacing, kept only within `width` metres of an edge and never
*             on a road cell; scaled between minScale and maxScale (taller
*             than the scattered trees); seeded (seed ^ 0x2545f491), so a
*             seed always gives the same border. Everything else on the
*             map (chunks, roads, scattered trees) is placed exactly as
*             without it.
*      theme  Unity listed the border's prefabs with weights. Here each
*             tree takes the theme the scattered trees have at that spot
*             (DecorScatter's TEMPORARY quadrants, same seed), times
*             themeWeights - so the edge matches the woods inside it, and a
*             theme can be left out (weight 0: the leafless Dead and Burnt
*             by default, so the border always reads as a wall of leaves).
*      walls  Unity marked the band as a wall for pathing and spawning and
*             put thin invisible walls at the map's edge. Here the band
*             itself is closed off by four boxes (Walls): each covers its
*             side's band plus 1 m inward and 2 m outward, from 10 m under
*             the lowest ground to 100 m over the highest. The generator
*             spawns them as StaticObstacle colliders, so the player can't
*             walk (or hover) into the trees and the nav grid blocks the
*             whole band - nothing paths or spawns there (spawning asks
*             Navigation.IsWalkable).
*    Keep the layout's edgeMargin above width + 1 + a few metres so no
*    chunk touches the band (the generator warns).
*
* \history
*    -v1.0       new: Unity's border trees; theme by quadrant; band boxes
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.@Scripts
{
    public sealed class BorderSettings
    {
        public float width = 12f;           // metres of trees inward from each map edge; 0 = no border
        public float spacing = 5f;          // metres between trees (smaller = denser)
        public float minScale = 2f, maxScale = 2.8f;
        public float[] themeWeights = { 1f, 1f, 0f, 0f };   // per theme (Broadleaf, Pine, Dead, Burnt): 0 = never in the border
        public bool walls = true;           // close the band off (Walls)
    }

    // One closing box, in the terrain's space: centre and full size.
    public struct BorderWall
    {
        public float X, Y, Z, SizeX, SizeY, SizeZ;
    }

    public static class BorderPlanner
    {
        public const float kWallInside = 1f;    // metres a box reaches past the band, into the map
        public const float kWallOutside = 2f;   // metres it reaches past the map's edge
        private const float kWallBelow = 10f;   // metres under the lowest ground
        private const float kWallAbove = 100f;  // metres over the highest ground

        /// <summary>The border trees. decorSeed / decor: the scattered trees' (their themes are matched).</summary>
        public static List<DecorItem> Plan(TerrainMap map, int seed, BorderSettings s, int decorSeed, DecorSettings decor)
        {
            List<DecorItem> items = new List<DecorItem>();
            if (map == null || s == null || !(s.width > 0f) || !(s.spacing > 0f) || s.themeWeights == null) return items;
            int themes = Math.Max(1, decor.themes);
            float[] weights = new float[themes];
            int turn = DecorScatter.ThemeTurn(decorSeed, themes);
            SeededRandom random = new SeededRandom(seed ^ 0x2545f491);
            float width = map.Cols * map.CellSize, depth = map.Rows * map.CellSize;
            float centreX = map.MinX + width * 0.5f, centreZ = map.MinZ + depth * 0.5f;
            float jitter = s.spacing * 0.35f;
            float maxScale = Math.Max(s.minScale, s.maxScale);

            for (float gz = s.spacing * 0.5f; gz < depth; gz += s.spacing)
                for (float gx = s.spacing * 0.5f; gx < width; gx += s.spacing)
                {
                    // Every number drawn up front, so a spot's outcome depends only on the seed.
                    float lx = gx + (random.NextFloat() * 2f - 1f) * jitter;
                    float lz = gz + (random.NextFloat() * 2f - 1f) * jitter;
                    float yaw = random.NextFloat(), scale = random.NextFloat(), pick = random.NextFloat();
                    if (lx < 0f || lz < 0f || lx >= width || lz >= depth) continue;
                    float edge = Math.Min(Math.Min(lx, width - lx), Math.Min(lz, depth - lz));
                    if (edge > s.width) continue;
                    int col = Math.Min(map.Cols - 1, (int)(lx / map.CellSize)), row = Math.Min(map.Rows - 1, (int)(lz / map.CellSize));
                    if (map.IsRoad(col, row)) continue;

                    float x = map.MinX + lx, z = map.MinZ + lz;
                    DecorScatter.ThemeWeights(x - centreX, z - centreZ, turn, decor, weights);
                    for (int t = 0; t < themes; t++) weights[t] *= t < s.themeWeights.Length ? Math.Max(0f, s.themeWeights[t]) : 0f;
                    int theme = Pick(weights, pick);
                    if (theme < 0) continue;   // every theme weighted 0

                    items.Add(new DecorItem
                    {
                        X = x, Z = z, Height = DecorScatter.HeightAt(map, x, z), Yaw = yaw * 360f,
                        Scale = s.minScale + scale * (maxScale - s.minScale), Theme = theme,
                    });
                }
            return items;
        }

        /// <summary>The four boxes closing off the band (west, east, south, north); none without a border or walls.</summary>
        public static List<BorderWall> Walls(TerrainMap map, BorderSettings s)
        {
            List<BorderWall> walls = new List<BorderWall>();
            if (map == null || s == null || !(s.width > 0f) || !s.walls) return walls;
            float lowest = float.PositiveInfinity, highest = float.NegativeInfinity;
            foreach (float h in map.Heights) { if (h < lowest) lowest = h; if (h > highest) highest = h; }
            float bottom = lowest - kWallBelow, top = highest + kWallAbove;
            float width = map.Cols * map.CellSize, depth = map.Rows * map.CellSize;
            float thick = kWallOutside + s.width + kWallInside;           // one side's box, across the band
            float y = (bottom + top) * 0.5f, height = top - bottom;
            float cx = map.MinX + width * 0.5f, cz = map.MinZ + depth * 0.5f;
            float longX = width + 2f * kWallOutside, longZ = depth + 2f * kWallOutside;
            float offset = thick * 0.5f - kWallOutside;                   // box centre from the edge, inward

            walls.Add(new BorderWall { X = map.MinX + offset, Y = y, Z = cz, SizeX = thick, SizeY = height, SizeZ = longZ });
            walls.Add(new BorderWall { X = map.MinX + width - offset, Y = y, Z = cz, SizeX = thick, SizeY = height, SizeZ = longZ });
            walls.Add(new BorderWall { X = cx, Y = y, Z = map.MinZ + offset, SizeX = longX, SizeY = height, SizeZ = thick });
            walls.Add(new BorderWall { X = cx, Y = y, Z = map.MinZ + depth - offset, SizeX = longX, SizeY = height, SizeZ = thick });
            return walls;
        }

        // Index picked by weight (roll 0..1 over the total); -1 when every weight is 0.
        private static int Pick(float[] weights, float roll)
        {
            float total = 0f;
            foreach (float w in weights) total += w;
            if (!(total > 0f)) return -1;
            float r = roll * total;
            for (int i = 0; i < weights.Length; i++)
            {
                if (weights[i] <= 0f) continue;
                if (r < weights[i]) return i;
                r -= weights[i];
            }
            for (int i = weights.Length - 1; i >= 0; i--) if (weights[i] > 0f) return i;
            return -1;
        }
    }
}
