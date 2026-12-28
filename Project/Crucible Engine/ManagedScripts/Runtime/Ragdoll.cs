/*************************************************************************
* \file:         Ragdoll.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          23 November 2026
* \version       1.5
* \brief         C# access to the engine's ragdolls (ECSRagdollSystem).
*                Part of Crucible.ScriptCore.dll.
*
* \details
*    Ragdoll.Spawn(model, velocity, owner) goes to C++ (ManagedRagdollSpawn
*    in Bindings/RagdollBindings.cpp). The engine then builds the ragdoll
*    from the model's bones: one physics piece per rigid mesh, jointed, and
*    the model's mesh follows the pieces from then on. Port of Unity's
*    CombatRagdoll.Spawn.
*
*    The engine also removes it, with its owner: once every piece has been
*    at rest for 5 s, after 30 s at most, or when a newer ragdoll needs room
*    (at most 20; the oldest goes, one at rest first). Not a wreck (Spawn's
*    wreck): that one stays until its model is destroyed.
*
*    v1.1  owner, Count
*    v1.2  Spawn checks the model at once (false = it cannot be built)
*    v1.3  Spawn's limbLaunch: softens the first-step flail
*    v1.4  Spawn's wreck: ragdolls that bump into each other; TryGetPosition
*    v1.5  a wreck's spin and bounce
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>Ragdolls built by the engine from an animated model's bones.</summary>
    public static class Ragdoll
    {
        /// <summary>
        /// Turns this entity's model into a ragdoll at the end of this frame (it needs a MeshRenderer
        /// with a model, and an AnimatedModel), thrown at velocity (m/s, world space): the core takes
        /// the launch and the limbs trail after it, so it flops in the air.
        /// owner (say the enemy's root) is destroyed together with the ragdoll when the engine removes
        /// it; null means the model entity itself. False if there is no ragdoll system, the entity is
        /// gone, the velocity is not a real number, this model was already asked for, or it cannot
        /// be built (no model, no AnimatedModel, or no rigid pieces; the log says which). Checked
        /// now, so on false the caller can still do something else (Enemy topples).
        /// limbLaunch (0..1) is the share of velocity each limb starts with; the core takes the
        /// rest, so the ragdoll still leaves at velocity. 0 (default): the full goofy flail, the
        /// joints stretch and the legs fold for about 0.3 s. 0.5: half that jolt. 1: every piece
        /// alike, flying stiff until it lands.
        /// wreck: ragdolls spawned with the same number (NewWreck) are parts of one wreck and bump into
        /// each other; parts that overlap at the start do so once they have come apart. The engine never
        /// removes a wreck: destroy the model when it is no longer needed. 0 (default): the ragdoll
        /// touches the level only.
        /// spin (radians per second, world axes): it starts turning around its own middle. bounce
        /// (0..1): how much it springs back off what it hits. Both only count for a wreck.
        /// </summary>
        public static bool Spawn(Entity model, Vector3 velocity, Entity owner = null, float limbLaunch = 0f, uint wreck = 0,
                                 Vector3 spin = default(Vector3), float bounce = 0f)
        {
            if (ReferenceEquals(model, null)) return false;
            int ownerIndex = ReferenceEquals(owner, null) ? -1 : unchecked((int)owner.Index);
            int ownerGeneration = ReferenceEquals(owner, null) ? 0 : unchecked((int)owner.Generation);
            return SpawnInternal(unchecked((int)model.Index), unchecked((int)model.Generation), ref velocity,
                                 ownerIndex, ownerGeneration, limbLaunch, wreck, ref spin, bounce) != 0;
        }

        /// <summary>A number no other wreck has, for Spawn's wreck.</summary>
        public static uint NewWreck() { return ++lastWreck; }
        private static uint lastWreck;

        /// <summary>
        /// Where a model's ragdoll is now: the middle of its core piece (the model's own entity stays
        /// where it was). False while it has none: from the Spawn to the end of that frame, and after
        /// the engine has removed it.
        /// </summary>
        public static bool TryGetPosition(Entity model, out Vector3 position)
        {
            position = Vector3.Zero;
            return !ReferenceEquals(model, null)
                && PositionInternal(unchecked((int)model.Index), unchecked((int)model.Generation), out position) != 0;
        }

        /// <summary>How many ragdolls are alive now.</summary>
        public static int Count { get { return CountInternal(); } }

        // Implemented in C++: Engine/src/Scripting/Bindings/RagdollBindings.cpp.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int SpawnInternal(int index, int generation, ref Vector3 velocity, int ownerIndex, int ownerGeneration, float limbLaunch, uint wreck, ref Vector3 spin, float bounce);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int PositionInternal(int index, int generation, out Vector3 position);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int CountInternal();
    }
}
