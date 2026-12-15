using System;

namespace Crucible.Scripts
{
    // Tests the shield's hit ripple (Docs/Effects.md, "A hit on a shield") without a fight.
    //   1. Attach to a Sphere: the shield. Any size; give it a see-through material so the
    //      ripple can be told from it (one made from ShaderGraphs/ShieldGlow, say).
    //   2. Drag the hit prefab into Hit Prefab.
    //   3. Press Play and click the Game view:
    //        H  one hit, at a random point of the shield's upper half
    //        J  a volley: five hits, a tenth of a second apart
    //      Each hit flashes where it lands and sends a ring out over the shield. Move the sphere
    //      while ripples are running: they move with it. The Console says where each hit was.
    public sealed class ShieldHitTest : EntityScript
    {
        public Prefab hitPrefab;              // Prefabs: a Sphere with a ShieldHit material, MaterialParams and EffectLife

        readonly Random rng = new Random();
        int volleyLeft;
        float volleyWait;

        public override void OnCreate()
        {
            if (hitPrefab == null) Log.Warning("[ShieldHitTest] No Hit Prefab set - drag the shield hit prefab in.");
            else Log.Info("[ShieldHitTest] H = one hit, J = a volley of five.");
        }

        public override void OnUpdate(float deltaTime)
        {
            if (Input.IsPressed(KeyCode.H)) Hit();
            if (Input.IsPressed(KeyCode.J)) { volleyLeft = 5; volleyWait = 0f; }

            if (volleyLeft > 0)
            {
                volleyWait -= deltaTime;
                if (volleyWait <= 0f)
                {
                    Hit();
                    volleyLeft--;
                    volleyWait = 0.1f;
                }
            }
        }

        void Hit()
        {
            // Anywhere on the upper half, not too near the ground.
            Vector3 direction = new Vector3(Signed(), 0.15f + 0.85f * (float)rng.NextDouble(), Signed()).Normalized;
            Vector3 point = Transform.WorldPosition + direction;
            Entity ripple = ShieldHit.Play(hitPrefab, Entity, point);
            if (ripple != null)
                Log.Info("[ShieldHitTest] Hit towards (" + direction.X.ToString("0.00") + ", " + direction.Y.ToString("0.00") + ", " + direction.Z.ToString("0.00") + ").");
        }

        float Signed() { return (float)rng.NextDouble() * 2f - 1f; }
    }
}
