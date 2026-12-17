using System;

namespace Crucible.Scripts
{
    // Tests the Beam API (Docs/Effects.md, "A beam between two points").
    //   1. Attach to an entity that has a Beam component. Give the Beam a material made from
    //      ShaderGraphs/BeamGlow (Additive ticked): R only shows with a material that uses Effect Age.
    //   2. Optional: drag another entity into Target (a cube a few metres away).
    //   3. Press Play and click the Game view. The beam's far end sweeps round its entity in a
    //      circle (a point of the world, given every frame with SetEnd), then:
    //        B  switches the beam off / on        (on again: its Effect Age starts from 0)
    //        G  far end: sweep -> Target entity -> the Inspector's own End -> sweep ...
    //        R  restarts its Effect Age            (BeamGlow: the beam flashes again, as if fired again;
    //                                               the built-in material has no flash, so nothing shows)
    //        X  destroys the Target entity         (the beam must stay where the target last was)
    //      The Console says what each key did.
    public sealed class BeamTest : EntityScript
    {
        public Entity target;                 // optional: something for the beam to follow
        public float radius = 6f;             // metres: how far out the sweeping end is
        public float turnsPerSecond = 0.15f;

        Beam beam;
        float angle;
        int mode;                             // 0 = sweep (SetEnd), 1 = the target (SetTarget), 2 = the Inspector's End

        public override void OnCreate()
        {
            beam = Beam.Of(Entity);
            if (beam == null) { Log.Warning("[BeamTest] No Beam on this entity - add a Beam component."); return; }
            beam.On = true;
            Log.Info("[BeamTest] B = off / on, G = where the far end is, R = restart Effect Age, X = destroy the target.");
        }

        public override void OnUpdate(float deltaTime)
        {
            if (beam == null) return;

            if (mode == 0)
            {
                angle += deltaTime * turnsPerSecond * 2f * (float)Math.PI;
                beam.SetEnd(Transform.WorldPosition + new Vector3((float)Math.Cos(angle) * radius, 0f, (float)Math.Sin(angle) * radius));
            }

            if (Input.IsPressed(KeyCode.B))
            {
                beam.On = !beam.On;
                Log.Info("[BeamTest] Beam " + (beam.On ? "on (Effect Age from 0)" : "off"));
            }

            if (Input.IsPressed(KeyCode.G))
            {
                mode = (mode + 1) % 3;
                if (mode == 1 && (target == null || !target.IsAlive)) mode = 2;   // nothing to follow
                if (mode == 1) { beam.SetTarget(target, Vector3.Up * 0.5f); Log.Info("[BeamTest] Far end: the Target entity, half a metre above its origin. Move it and the beam follows."); }
                else if (mode == 2) { beam.UseLocalEnd(); Log.Info("[BeamTest] Far end: the Inspector's own End (it moves and turns with this entity)."); }
                else Log.Info("[BeamTest] Far end: sweeping round (a point of the world, given every frame).");
            }

            if (Input.IsPressed(KeyCode.R))
            {
                beam.Restart();
                Log.Info("[BeamTest] Effect Age restarted: with a BeamGlow material the beam flashes again (the built-in one has no flash).");
            }

            if (Input.IsPressed(KeyCode.X) && target != null && target.IsAlive)
            {
                Log.Info("[BeamTest] Destroying the target: in target mode the beam should stay where the target last was.");
                Destroy(target);
            }
        }
    }
}
