using System;

namespace Crucible.Scripts
{
    // Tests the Trail API (Docs/Effects.md, "A trail that follows the blade"), and the one thing
    // that cannot be tried by hand in the Editor: a trail's entity being destroyed while it moves.
    //   1. Attach to an entity that has a Trail component (on itself or on a child).
    //   2. Press Play and click the Game view. The entity flies round in a circle, trailing, then:
    //        T  switches the trail off / on     (off: no new ribbon; what is laid fades out)
    //        C  clears the ribbon               (gone at once, no fading; it starts again as it moves)
    //        X  destroys this entity            (the ribbon must FADE OUT where it was, not vanish)
    //      The Console says what each key did.
    public sealed class TrailTest : EntityScript
    {
        public float radius = 2f;             // metres
        public float turnsPerSecond = 0.75f;

        Vector3 centre;
        float angle;
        bool emitting = true;

        public override void OnCreate()
        {
            centre = Transform.Position;
            int found = Trail.SetEmittingAll(Entity, true);
            if (found == 0)
                Log.Warning("[TrailTest] No Trail on this entity or under it - add a Trail component.");
            else
                Log.Info("[TrailTest] " + found + " trail(s). T = off / on, C = clear, X = destroy this entity.");
        }

        public override void OnUpdate(float deltaTime)
        {
            angle += deltaTime * turnsPerSecond * 2f * (float)Math.PI;
            Transform.Position = centre + new Vector3((float)Math.Cos(angle) * radius, 0f, (float)Math.Sin(angle) * radius);

            if (Input.IsPressed(KeyCode.T))
            {
                emitting = !emitting;
                Trail.SetEmittingAll(Entity, emitting);
                Log.Info("[TrailTest] Emitting " + (emitting ? "on" : "off: the ribbon should fade out where it is"));
            }

            if (Input.IsPressed(KeyCode.C))
            {
                Trail.ClearAll(Entity);
                Log.Info("[TrailTest] Cleared: the ribbon should be gone at once and start again from here");
            }

            if (Input.IsPressed(KeyCode.X))
            {
                Log.Info("[TrailTest] Destroying this entity: the ribbon should fade out where it was, not vanish");
                Destroy(Entity);
            }
        }
    }
}
