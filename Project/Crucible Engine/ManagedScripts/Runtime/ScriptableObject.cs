/*************************************************************************
* \file:         ScriptableObject.cs
* \brief         Data assets: Unity's ScriptableObject. A class deriving
*                from ScriptableObject is data you make files of (.asset)
*                and edit in the Editor, instead of numbers written in code.
*                Part of Crucible.ScriptCore.dll.
*
* \details
*        public class PartData : ScriptableObject      // in Assets/Scripts
*        {
*            public string partId = "";
*            public float damage = 10f;
*            public Prefab projectilePrefab;            // any Inspector field type works,
*            public PartData upgradesTo;                // including other data assets
*        }
*
*        // Asset Browser > right-click > Create Data Asset > PartData makes
*        // "New PartData.asset"; double-click it to edit its fields.
*
*        public class Enemy : EntityScript
*        {
*            public PartData weapon;                    // drag a PartData .asset onto it
*        }
*
*        PartData rifle = ScriptableObject.Load<PartData>("Data/Parts/Rifle.asset");
*        PartData[] every = ScriptableObject.LoadAll<PartData>();
*
*    Every field and script that names the same .asset gets the SAME
*    object, so treat a data asset as read-only at runtime: a change is
*    seen by everyone using it until Play stops (the engine reloads data
*    assets when Play starts and stops, and the file is never written by
*    the game). Keep per-object state (current ammo, cooldowns) on the
*    script that uses the asset.
*
*    The class needs a public no-argument constructor (the default one is
*    fine) and must not be abstract to have files of its own. Its public
*    fields follow the same rules as an EntityScript's Inspector fields.
*
*    `assetId` is written by native code (ScriptRuntime.cpp) - keep that
*    field name.
*
**************************************************************************/
using System;
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>Base class of data assets (.asset files). See the file header.</summary>
    public abstract class ScriptableObject
    {
        // Written by native code (ScriptRuntime.cpp, LoadDataAsset). Do not rename.
#pragma warning disable 0649 // assigned from C++, which the compiler cannot see
        private ulong assetId;
#pragma warning restore 0649

        // The guid crosses to C++ as two ints (no `long` in internal calls).
        internal int IdLow { get { return unchecked((int)(uint)assetId); } }
        internal int IdHigh { get { return unchecked((int)(uint)(assetId >> 32)); } }

        /// <summary>
        /// The file name without ".asset", e.g. "Rifle". Empty for an object made in code. (Not
        /// "Name", so a data class can have a Name field of its own, e.g. a part's display name.)
        /// </summary>
        public string AssetName { get { return assetId == 0 ? string.Empty : GetNameInternal(IdLow, IdHigh) ?? string.Empty; } }

        /// <summary>true for an object loaded from a file (false for one made with `new` in code).</summary>
        public bool IsAsset { get { return assetId != 0; } }

        /// <summary>
        /// The data asset at a path in Assets, e.g. "Data/Parts/Rifle.asset", or null (with a
        /// warning) if there is none or it is not a T.
        /// </summary>
        public static T Load<T>(string path) where T : ScriptableObject
        {
            if (string.IsNullOrEmpty(path))
                return null;
            return LoadPathInternal(path, typeof(T)) as T;
        }

        /// <summary>Every data asset that is a T (or derives from it), ordered by path. Never null.</summary>
        public static T[] LoadAll<T>() where T : ScriptableObject
        {
            object[] found = LoadAllInternal(typeof(T));
            if (found == null)
                return new T[0];
            var result = new T[found.Length];
            int count = 0;
            for (int i = 0; i < found.Length; ++i)
            {
                var asset = found[i] as T;
                if (asset != null)
                    result[count++] = asset;
            }
            if (count != result.Length)
                Array.Resize(ref result, count);
            return result;
        }

        /// <summary>
        /// Changes whenever the engine drops its loaded data assets (Play starting or stopping,
        /// scripts reloading). A script that keeps its own table of assets (e.g. part id ->
        /// PartData) rebuilds it when this differs from the value it was built at.
        /// </summary>
        public static int Generation { get { return GetGenerationInternal(); } }

        public override string ToString() { return GetType().Name + " " + AssetName; }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern string GetNameInternal(int idLow, int idHigh);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int GetGenerationInternal();

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern object LoadPathInternal(string path, Type type);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern object[] LoadAllInternal(Type type);
    }
}
