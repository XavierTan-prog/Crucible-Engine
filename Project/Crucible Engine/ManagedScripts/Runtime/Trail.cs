/*************************************************************************
* \file:         Trail.cs
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          15 December 2026
* \version       1.0
* \brief         A Trail component from a script: the ribbon a moving blade
*                or projectile leaves behind it. Part of
*                Crucible.ScriptCore.dll.
*
* \details
*    The usual use is two lines, where an attack starts and where it ends:
*
*        Trail.SetEmittingAll(weapon, true);     // the swing begins
*        Trail.SetEmittingAll(weapon, false);    // it ends: what is laid fades out
*
*    `weapon` can be the weapon's top entity: the call finds every Trail on
*    it and under it (a trail usually sits on a child of the weapon).
*
*    One trail by itself:
*
*        Trail trail = Trail.Of(bladeEntity);    // null if it has no Trail
*        if (trail != null) { trail.Color = Color.Red; trail.Emitting = true; }
*
*    Clear() forgets the ribbon at once, without fading: after a teleport, or
*    when a weapon is put away in the middle of a swing.
*
*    WHO SEES IT. A trail is built on each machine from the transforms that
*    machine already has; nothing of it is sent. Switch Emitting where every
*    machine runs the same code (a script that runs Everywhere, following
*    the attack's own synced state or event), or the trail shows only on the
*    machine that switched it.
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>
    /// An entity's Trail component (the Inspector's Trail): the ribbon it leaves as it moves.
    /// Get one with <see cref="Of"/>, or switch a whole weapon with <see cref="SetEmittingAll"/>.
    /// </summary>
    public sealed class Trail
    {
        private readonly uint index;
        private readonly uint generation;

        private Trail(uint ownerIndex, uint ownerGeneration)
        {
            index = ownerIndex;
            generation = ownerGeneration;
        }

        private int I { get { return (int)index; } }
        private int G { get { return (int)generation; } }

        // --- finding trails ------------------------------------------------------ //

        /// <summary>The Trail on this entity, or null if it has none (or the entity is gone).</summary>
        public static Trail Of(Entity entity)
        {
            if (entity == null || !entity.IsAlive) return null;
            return HasInternal((int)entity.Index, (int)entity.Generation) != 0 ? new Trail(entity.Index, entity.Generation) : null;
        }

        /// <summary>
        /// Switches Emitting on every Trail on <paramref name="root"/> and under it - a weapon
        /// whose trail sits on one of its children. Returns how many trails it found.
        /// </summary>
        public static int SetEmittingAll(Entity root, bool emitting)
        {
            if (root == null || !root.IsAlive) return 0;
            int found = SetEmittingInternal((int)root.Index, (int)root.Generation, emitting ? 1 : 0) != 0 ? 1 : 0;
            Transform transform = root.Transform;
            for (int i = 0; i < transform.ChildCount; i++) found += SetEmittingAll(transform.GetChild(i), emitting);
            return found;
        }

        /// <summary>
        /// Forgets the ribbon of every Trail on <paramref name="root"/> and under it, at once
        /// (no fading). Returns how many trails it found.
        /// </summary>
        public static int ClearAll(Entity root)
        {
            if (root == null || !root.IsAlive) return 0;
            int found = ClearInternal((int)root.Index, (int)root.Generation) != 0 ? 1 : 0;
            Transform transform = root.Transform;
            for (int i = 0; i < transform.ChildCount; i++) found += ClearAll(transform.GetChild(i));
            return found;
        }

        // --- one trail ----------------------------------------------------------- //

        /// <summary>The entity this trail is on.</summary>
        public Entity Entity { get { return new Entity(index, generation); } }

        /// <summary>
        /// Lay new ribbon while the entity moves. Off: nothing new is laid, and what is already
        /// there finishes fading where it is.
        /// </summary>
        public bool Emitting
        {
            get { int v; return GetEmittingInternal(I, G, out v) != 0 && v != 0; }
            set { SetEmittingInternal(I, G, value ? 1 : 0); }
        }

        /// <summary>Forgets the ribbon at once, without fading. Emitting is left as it is.</summary>
        public void Clear() { ClearInternal(I, G); }

        /// <summary>Seconds a part of the ribbon lasts: longer = a longer trail.</summary>
        public float Lifetime
        {
            get { float v; return GetLifetimeInternal(I, G, out v) != 0 ? v : 0f; }
            set { SetLifetimeInternal(I, G, ref value); }
        }

        /// <summary>
        /// The ribbon's width at its oldest end, as a share of its width at the blade:
        /// 1 = the same, 0 = it closes up onto the tip's path.
        /// </summary>
        public float TailWidth
        {
            get { float v; return GetTailWidthInternal(I, G, out v) != 0 ? v : 0f; }
            set { SetTailWidthInternal(I, G, ref value); }
        }

        /// <summary>The ribbon's colour (A is not used: the ribbon's opacity is its age).</summary>
        public Color Color
        {
            get { Color c; return GetColorInternal(I, G, out c) != 0 ? c : Color.White; }
            set { SetColorInternal(I, G, ref value); }
        }

        public override string ToString() { return "Trail on " + Entity; }

        // --- internal calls (Engine/src/Scripting/Bindings/TrailBindings.cpp) ---- //

        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int HasInternal(int index, int generation);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetEmittingInternal(int index, int generation, out int value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetEmittingInternal(int index, int generation, int value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int ClearInternal(int index, int generation);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetLifetimeInternal(int index, int generation, out float value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetLifetimeInternal(int index, int generation, ref float value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetTailWidthInternal(int index, int generation, out float value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetTailWidthInternal(int index, int generation, ref float value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetColorInternal(int index, int generation, out Color value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetColorInternal(int index, int generation, ref Color value);
    }
}
