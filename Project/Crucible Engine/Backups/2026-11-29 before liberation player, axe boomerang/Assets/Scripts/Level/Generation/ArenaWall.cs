/*************************************************************************
* \file:         ArenaWall.cs
* \author:       Jean David Vidal Cruzado
* \par:          Email: jeandavidvidal.c@digipen.edu
* \date          29 November 2026
* \version       1.0
* \brief         Closes a level in with a rock wall round the map's edge:
*                the terrain is raised in a band along the border and those
*                cells become cliffs (walls for the player and enemies).
*
* \details
*    Plain data (TerrainMap in, changed in place). SubLevelGenerator calls
*    it after the terrain (and caves) and before the chunks, when the
*    mission's layout asks for it (MissionLayout.arenaWallWidth > 0; the
*    GDD's Liberation: "walls ... prevent players from going out of the
*    objective area"; a boss arena can use it too).
*      band   every terrain corner within `width` metres of the map's edge
*             is set to the map's highest point + `height`, so the inner
*             face is one cell from the ground to the top: far steeper
*             than any walkable slope;
*      cells  every cell touching the band is marked not walkable (a
*             Cliff: drawn in the cliff colour, a wall on the nav grid,
*             never a spawn spot), the top of the wall included.
*    The player's CharacterController can't climb it (slope limit). A
*    jump or hover strong enough to clear `height` would still get over:
*    raise the height, or add invisible colliders later if that happens.
*
* \history
*    -v1.0       new: the band and its cliff cells
*
**************************************************************************/
using System;

namespace Crucible.@Scripts
{
    public static class ArenaWall
    {
        /// <summary>Raises the border band and marks its cells as walls. Returns the wall cells (0 = width 0, nothing done).</summary>
        public static int Raise(TerrainMap map, float width, float height)
        {
            if (map == null || !(width > 0f)) return 0;
            float highest = float.NegativeInfinity;
            foreach (float h in map.Heights) if (h > highest) highest = h;
            float top = highest + Math.Max(0f, height);
            int cols = map.Cols, rows = map.Rows;
            float cell = map.CellSize;

            for (int z = 0; z <= rows; z++)
                for (int x = 0; x <= cols; x++)
                    if (EdgeDistance(x, z, cols, rows) * cell < width) map.Heights[z * (cols + 1) + x] = top;

            int walls = 0;
            for (int row = 0; row < rows; row++)
                for (int col = 0; col < cols; col++)
                {
                    bool touches = false;
                    for (int dz = 0; dz <= 1 && !touches; dz++)
                        for (int dx = 0; dx <= 1 && !touches; dx++)
                            touches = EdgeDistance(col + dx, row + dz, cols, rows) * cell < width;
                    if (!touches) continue;
                    map.Walkable[row * cols + col] = false;
                    walls++;
                }
            return walls;
        }

        // Corners from the nearest edge of the grid.
        private static int EdgeDistance(int x, int z, int cols, int rows)
        {
            return Math.Min(Math.Min(x, cols - x), Math.Min(z, rows - z));
        }
    }
}
