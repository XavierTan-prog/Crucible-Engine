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
*    Showing what an attack really hits: SetReach pushes the ribbon's tip out
*    to the edge of the attack's hit area round the attacker, so the streak
*    is as long as the attack's reach and not only as long as the blade:
*
*        Trail.SetReachAll(weapon, attacker, 6f, 2.75f);   // 6 m ahead, 2.75 m to each side
*        Trail.ClearReachAll(weapon);                      // the blade's own tip again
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

        /// <summary>
        /// Makes every Trail on <paramref name="root"/> and under it show an attack's real reach:
        /// see <see cref="SetReach(Entity, Vector3, float, float)"/>. Returns how many trails it found.
        /// </summary>
        public static int SetReachAll(Entity root, Entity pivot, float ahead, float side)
        {
            return SetReachAll(root, pivot, Vector3.Zero, ahead, side);
        }

        /// <summary>The same, along a fixed direction instead of the way the pivot faces.</summary>
        public static int SetReachAll(Entity root, Entity pivot, Vector3 forward, float ahead, float side)
        {
            if (root == null || !root.IsAlive || pivot == null) return 0;
            int found = SetReachInternal((int)root.Index, (int)root.Generation, (int)pivot.Index, (int)pivot.Generation, ref forward, ahead, side) != 0 ? 1 : 0;
            Transform transform = root.Transform;
            for (int i = 0; i < transform.ChildCount; i++) found += SetReachAll(transform.GetChild(i), pivot, forward, ahead, side);
            return found;
        }

        /// <summary>Back to the blade's own tip, for every Trail on the entity and under it.</summary>
        public static int ClearReachAll(Entity root)
        {
            if (root == null || !root.IsAlive) return 0;
            Vector3 none = Vector3.Zero;
            int found = SetReachInternal((int)root.Index, (int)root.Generation, 0, 0, ref none, 0f, 0f) != 0 ? 1 : 0;
            Transform transform = root.Transform;
            for (int i = 0; i < transform.ChildCount; i++) found += ClearReachAll(transform.GetChild(i));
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

        /// <summary>
        /// Pushes the ribbon's tip out to the edge of an attack's hit area, so the trail shows how
        /// far the attack really reaches and not only where the blade is. The area is on the
        /// ground plane, measured from where <paramref name="pivot"/> (the attacker) is each frame:
        /// <paramref name="ahead"/> metres along <paramref name="forward"/> and
        /// <paramref name="side"/> metres to each side (a box that starts at the pivot);
        /// side 0 = a circle of radius ahead. A zero <paramref name="forward"/> = the way the
        /// pivot itself faces, followed every frame as it turns. The tip is never pulled in
        /// closer than the blade's own. Not saved; lasts until ClearReach.
        /// </summary>
        public void SetReach(Entity pivot, Vector3 forward, float ahead, float side)
        {
            if (pivot == null) return;
            SetReachInternal(I, G, (int)pivot.Index, (int)pivot.Generation, ref forward, ahead, side);
        }

        /// <summary>The same, along the way the pivot itself faces (followed as it turns).</summary>
        public void SetReach(Entity pivot, float ahead, float side) { SetReach(pivot, Vector3.Zero, ahead, side); }

        /// <summary>Back to the blade's own tip.</summary>
        public void ClearReach()
        {
            Vector3 none = Vector3.Zero;
            SetReachInternal(I, G, 0, 0, ref none, 0f, 0f);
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
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetReachInternal(int index, int generation, int pivotIndex, int pivotGeneration, ref Vector3 forward, float ahead, float side);
    }
}
