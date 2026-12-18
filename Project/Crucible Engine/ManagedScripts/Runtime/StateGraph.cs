/*************************************************************************
* \file:         StateGraph.cs
* \brief         A reference to a .stategraph asset (an enemy's brain), for
*                script and data asset fields. Part of Crucible.ScriptCore.dll.
*
* \details
*    Declare a public field and pick the file in the Inspector (or the Data
*    Asset window): a dropdown of every .stategraph, a drop target for one
*    dragged from the Asset Browser, and Open, which shows it in the State
*    Graph window.
*
*        public StateGraph Behaviour;
*        ...
*        GetComponent<StateGraphAgent>().Graph = Behaviour;   // this enemy now runs it
*
*    An unassigned field, or a file that was deleted, is null. Saved as the
*    file's asset guid, so renaming or moving the file keeps the link.
*
*    Created by the engine only: native code writes `assetId` into a new
*    object without running a constructor - keep that field name.
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>A .stategraph file (an enemy's brain). Assign it in the Inspector.</summary>
    public sealed class StateGraph
    {
        // Written by native code (ScriptRuntime.cpp, WriteFields). Do not rename.
#pragma warning disable 0649 // assigned from C++, which the compiler cannot see
        private ulong assetId;
#pragma warning restore 0649

        private StateGraph() {}

        /// <summary>The file's asset id (its .meta guid); never 0.</summary>
        public ulong Id { get { return assetId; } }

        // The guid crosses to C++ as two ints (no `long` in internal calls).
        internal int IdLow { get { return unchecked((int)(uint)assetId); } }
        internal int IdHigh { get { return unchecked((int)(uint)(assetId >> 32)); } }

        internal static StateGraph FromId(int low, int high)
        {
            ulong id = ((ulong)(uint)high << 32) | (uint)low;
            if (id == 0)
                return null;
            var graph = new StateGraph();
            graph.assetId = id;
            return graph;
        }

        /// <summary>The graph with this asset id, or null for 0 (the engine checks the file when it is used).</summary>
        public static StateGraph FromAssetId(ulong id)
        {
            return FromId(unchecked((int)(uint)id), unchecked((int)(uint)(id >> 32)));
        }

        /// <summary>The file name, e.g. "Mace Golem.stategraph".</summary>
        public string Name { get { return GetNameInternal(IdLow, IdHigh) ?? string.Empty; } }

        public override bool Equals(object other)
        {
            var graph = other as StateGraph;
            return !ReferenceEquals(graph, null) && graph.assetId == assetId;
        }
        public override int GetHashCode() { return assetId.GetHashCode(); }
        public static bool operator ==(StateGraph a, StateGraph b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (ReferenceEquals(a, null) || ReferenceEquals(b, null)) return false;
            return a.assetId == b.assetId;
        }
        public static bool operator !=(StateGraph a, StateGraph b) { return !(a == b); }
        public override string ToString() { return "StateGraph " + Name; }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern string GetNameInternal(int idLow, int idHigh);
    }
}
