/*************************************************************************
* \file:         Beam.cs
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          15 December 2026
* \version       1.0
* \brief         A Beam component from a script: a strip of light from one
*                point to another that always faces the camera - a laser, a
*                tether, a lightning arc. Part of Crucible.ScriptCore.dll.
*
* \details
*    A beam runs from the entity it is on (its Start point, usually the
*    entity's own position: put the entity on the muzzle) to a far end.
*    The usual use, where a shot is fired:
*
*        Beam beam = Beam.Of(muzzle);            // null if it has no Beam
*        beam.SetEnd(hitPoint);                  // the far end: a point of the world
*        beam.On = true;                         // show it (its Effect Age starts from 0)
*        ...
*        beam.On = false;                        // gone
*
*    A beam that stays on something that moves (a tether, a lock-on):
*
*        beam.SetTarget(enemy, Vector3.Up);      // 1 m above the enemy's own position
*
*    UseLocalEnd() goes back to the End point set in the Inspector, which
*    moves and turns with the entity (5 m forward by default).
*
*    A SHOT'S STREAK needs none of that - no entity, no component, no
*    material: one call where the shot leaves,
*
*        Beam.Shoot(muzzle, hitPoint, new Color(0.25f, 0.6f, 1f));
*
*    draws a soft-edged line between the two points, bright and wide at
*    once, thinning and gone a quarter of a second later (width, time and
*    brightness can be given). For a shot with its own material, make a
*    prefab instead: an entity with a Beam and the EffectLife script; spawn
*    it at the muzzle, call SetEnd, and it removes itself.
*
*    WHO SEES IT. A beam is drawn on each machine from what that machine
*    already has; nothing of it is sent. Switch it where every machine runs
*    the same code (a script that runs Everywhere, following the shot's own
*    synced state or event), or it shows only on the machine that switched it.
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>
    /// An entity's Beam component (the Inspector's Beam): a strip of light from the entity to a far end.
    /// Get one with <see cref="Of"/>.
    /// </summary>
    public sealed class Beam
    {
        private readonly uint index;
        private readonly uint generation;

        private Beam(uint ownerIndex, uint ownerGeneration)
        {
            index = ownerIndex;
            generation = ownerGeneration;
        }

        private int I { get { return (int)index; } }
        private int G { get { return (int)generation; } }

        // Beam::kEndLocal / kEndWorld / kEndTarget (Components.h).
        private const int EndLocal = 0, EndWorld = 1, EndTarget = 2;

        // --- finding beams ------------------------------------------------------- //

        /// <summary>The Beam on this entity, or null if it has none (or the entity is gone).</summary>
        public static Beam Of(Entity entity)
        {
            if (entity == null || !entity.IsAlive) return null;
            return HasInternal((int)entity.Index, (int)entity.Generation) != 0 ? new Beam(entity.Index, entity.Generation) : null;
        }

        /// <summary>
        /// Switches every Beam on <paramref name="root"/> and under it on or off - a weapon whose
        /// beam sits on its muzzle. Returns how many beams it found.
        /// </summary>
        public static int SetOnAll(Entity root, bool on)
        {
            if (root == null || !root.IsAlive) return 0;
            int found = SetOnInternal((int)root.Index, (int)root.Generation, on ? 1 : 0) != 0 ? 1 : 0;
            Transform transform = root.Transform;
            for (int i = 0; i < transform.ChildCount; i++) found += SetOnAll(transform.GetChild(i), on);
            return found;
        }

        /// <summary>
        /// One shot's streak: a soft-edged line from <paramref name="from"/> to <paramref name="to"/>
        /// (points of the world), drawn at once, thinning and fading away over <paramref name="seconds"/>.
        /// No entity and no component: nothing to switch off or destroy. <paramref name="width"/> is
        /// metres across at the moment of the shot; <paramref name="brightness"/> is how many times
        /// brighter than <paramref name="color"/> it starts (above 1 it blooms);
        /// <paramref name="endWidth"/> is the far end's width as a share of the width.
        /// Drawn on this machine only, like every effect.
        /// </summary>
        public static void Shoot(Vector3 from, Vector3 to, Color color, float width = 0.4f, float seconds = 0.25f,
                                 float brightness = 4f, float endWidth = 1f)
        {
            ShootInternal(ref from, ref to, ref color, width, endWidth, seconds, brightness);
        }

        // --- one beam ------------------------------------------------------------ //

        /// <summary>The entity this beam is on.</summary>
        public Entity Entity { get { return new Entity(index, generation); } }

        /// <summary>
        /// Draw the beam. Switching it on starts its Effect Age from 0 again, so a material that
        /// flashes or fades by Effect Age plays from the start.
        /// </summary>
        public bool On
        {
            get { int v; return GetOnInternal(I, G, out v) != 0 && v != 0; }
            set { SetOnInternal(I, G, value ? 1 : 0); }
        }

        /// <summary>Starts the beam's Effect Age from 0 again without switching it off (another shot down the same beam).</summary>
        public void Restart() { RestartInternal(I, G); }

        /// <summary>
        /// The far end is this point of the world, until another SetEnd, SetTarget or UseLocalEnd.
        /// The beam still starts at its entity, wherever that moves to.
        /// </summary>
        public void SetEnd(Vector3 worldPoint)
        {
            SetEndInternal(I, G, EndWorld, ref worldPoint, 0, 0);
        }

        /// <summary>
        /// The far end follows <paramref name="target"/>: its position, or with
        /// <paramref name="offset"/> a point in the target's own space (Vector3.Up = 1 m above its
        /// origin, at its scale). If the target is destroyed the beam stays where it last was;
        /// switch the beam off, or give it another end, when that should not be seen.
        /// </summary>
        public void SetTarget(Entity target, Vector3 offset)
        {
            if (target == null) { UseLocalEnd(); return; }
            SetEndInternal(I, G, EndTarget, ref offset, (int)target.Index, (int)target.Generation);
        }

        /// <summary>The far end follows the target's own position.</summary>
        public void SetTarget(Entity target) { SetTarget(target, Vector3.Zero); }

        /// <summary>The far end is the component's own End point again (the Inspector's; it moves and turns with the entity).</summary>
        public void UseLocalEnd()
        {
            Vector3 none = Vector3.Zero;
            SetEndInternal(I, G, EndLocal, ref none, 0, 0);
        }

        /// <summary>Where the beam starts, as a point in the entity's own space (the Inspector's Start).</summary>
        public Vector3 Start
        {
            get { Vector3 v; return GetPointInternal(I, G, 0, out v) != 0 ? v : Vector3.Zero; }
            set { SetPointInternal(I, G, 0, ref value); }
        }

        /// <summary>The component's own far end, as a point in the entity's own space (the Inspector's End). Used unless SetEnd or SetTarget says otherwise.</summary>
        public Vector3 LocalEnd
        {
            get { Vector3 v; return GetPointInternal(I, G, 1, out v) != 0 ? v : Vector3.Zero; }
            set { SetPointInternal(I, G, 1, ref value); }
        }

        /// <summary>Metres across, at the start.</summary>
        public float Width
        {
            get { float v; return GetWidthInternal(I, G, out v) != 0 ? v : 0f; }
            set { SetWidthInternal(I, G, ref value); }
        }

        /// <summary>The beam's colour (its vertex colour; alpha is not used).</summary>
        public Color Color
        {
            get { Color v; return GetColorInternal(I, G, out v) != 0 ? v : Color.White; }
            set { SetColorInternal(I, G, ref value); }
        }

        public override string ToString() { return "Beam on " + Entity; }

        // --- internal calls (Engine/src/Scripting/Bindings/BeamBindings.cpp) ----- //

        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int HasInternal(int index, int generation);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetOnInternal(int index, int generation, out int value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetOnInternal(int index, int generation, int value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int RestartInternal(int index, int generation);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetWidthInternal(int index, int generation, out float value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetWidthInternal(int index, int generation, ref float value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetColorInternal(int index, int generation, out Color value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetColorInternal(int index, int generation, ref Color value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetPointInternal(int index, int generation, int which, out Vector3 value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetPointInternal(int index, int generation, int which, ref Vector3 value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetEndInternal(int index, int generation, int mode, ref Vector3 point, int targetIndex, int targetGeneration);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int ShootInternal(ref Vector3 from, ref Vector3 to, ref Color color, float width, float endWidth, float seconds, float brightness);
    }
}
