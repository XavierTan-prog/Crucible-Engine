/*************************************************************************
* \file:         ProceduralAssets.cs
* \author:       Jean David Vidal Cruzado
* \par:          Email: jeandavidvidal.c@digipen.edu
* \date          28 December 2026
* \version       1.0
* \brief         Script control of the engine's generated assets (trees, for
*                now). Part of Crucible.ScriptCore.dll.
*
* \details
*    The engine generates the meshes (the Procedural Model component, from a
*    recipe made in the Asset Generator); a script says how a level varies
*    them. Set it before spawning the prefabs:
*
*        ProceduralAssets.LevelSeed   = seed;   // the same map grows the same trees
*        ProceduralAssets.MaxVariants = 4;      // at most 4 shapes per recipe
*        treePrefab.Instantiate(parent);
*
*    They steer every Procedural Model whose own Seed is 0 (automatic).
*    Changing them while trees stand makes those trees again. Stop puts both
*    back to 0; a new level keeps them until its script sets its own.
*
*    The meshes are made when the frame the prefabs were spawned in is
*    drawn, so read the numbers (Variants, LoadMs, ...) from the next
*    OnUpdate on.
*
*    C++ side: Engine/src/Scripting/Bindings/ProceduralAssetBindings.cpp.
*
*    AI assistance: drafted with Claude (Anthropic) to the author's design;
*    reviewed and tested by the author.
*
* \history
*    -v1.0       first version
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>How the level varies its generated assets, and what they cost.</summary>
    public static class ProceduralAssets
    {
        /// <summary>The map's seed: the same seed gives the same trees. 0 = none.</summary>
        public static int LevelSeed
        {
            get { return GetLevelSeedInternal(); }
            set { SetLevelSeedInternal(value); }
        }

        /// <summary>Most different shapes one recipe may use in the level: fewer = less to load and draw. 0 = no limit.</summary>
        public static int MaxVariants
        {
            get { return GetMaxVariantsInternal(); }
            set { SetMaxVariantsInternal(value); }
        }

        /// <summary>Different generated meshes in use now.</summary>
        public static int Variants { get { return Read().Variants; } }

        /// <summary>Entities drawing them now.</summary>
        public static int Entities { get { return Read().Entities; } }

        /// <summary>Graphics memory of those meshes, in MB.</summary>
        public static float MeshMegabytes { get { return Read().Megabytes; } }

        /// <summary>Milliseconds the latest batch took to make: generating plus uploading.</summary>
        public static float LoadMs { get { Stats s = Read(); return s.GenerateMs + s.UploadMs; } }

        private struct Stats { public int Variants, Entities; public float Megabytes, GenerateMs, UploadMs; }

        private static Stats Read()
        {
            Stats s;
            GetStatsInternal(out s.Variants, out s.Entities, out s.Megabytes, out s.GenerateMs, out s.UploadMs);
            return s;
        }

        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetLevelSeedInternal();
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern void SetLevelSeedInternal(int seed);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetMaxVariantsInternal();
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern void SetMaxVariantsInternal(int count);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern void GetStatsInternal(out int variants, out int entities, out float megabytes, out float generateMs, out float uploadMs);
    }
}
