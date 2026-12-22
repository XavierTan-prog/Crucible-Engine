/* Start Header ************************************************************************/
/*!
\file       SpawnView.cs
\brief      Can the player see this spot? For spawners, so that what they make does not pop
            into view (23 Dec 2026).

            SpawnView.Sees(spot, height) is true when something `height` metres tall standing
            at `spot` would be on this machine's screen and not hidden:
              1. it is in front of the game camera and inside the screen's edges (with a
                 little to spare, Margin), and
              2. nothing stands between: neither the generated terrain (the ground's height is
                 sampled along the line of sight; no physics needed) nor the level's static
                 geometry (one ray).
            One projection and at most one ray a spot, so a spawner can ask for every spot it
            tries. With no camera (or no game screen) nothing is seen.

            This machine's camera only: in a network game the host cannot ask what a client
            sees. Used by CritterSpawner (critters are local to each machine). The enemy
            spawners do not use it yet (AreaSource.IsOpen is where it would go).
*/
/* End Header **************************************************************************/
using System;

namespace Crucible.Scripts
{
    public static class SpawnView
    {
        /// <summary>How far outside the screen's edges still counts as seen, as a share of the screen (things have width).</summary>
        public const float Margin = 0.08f;
        const int GroundSamples = 10;
        static int mask = -1;

        /// <summary>
        /// True when something `height` metres tall standing on `spot` would be seen on this machine's screen: in view
        /// and not behind a hill or the level's static geometry.
        /// </summary>
        public static bool Sees(Vector3 spot, float height = 1f)
        {
            Camera camera = Camera.Main;
            if (camera == null) return false;
            Vector2 screen = Camera.ScreenSize;
            if (screen.X <= 0f || screen.Y <= 0f) return false;
            Entity holder = camera.Entity;
            if (holder == null || !holder.IsAlive) return false;

            Vector3 top = new Vector3(spot.X, spot.Y + Math.Max(0f, height), spot.Z);
            Vector3 middle = new Vector3(spot.X, spot.Y + Math.Max(0f, height) * 0.5f, spot.Z);
            Vector2 at;
            if (!camera.WorldToScreenPoint(middle, out at)) return false;                 // behind the camera
            float mx = screen.X * Margin, my = screen.Y * Margin;
            if (at.X < -mx || at.X > screen.X + mx || at.Y < -my || at.Y > screen.Y + my) return false;

            // On screen. Hidden?
            Vector3 eye = holder.Transform.WorldPosition;
            Vector3 line = top - eye;
            float distance = line.Length;
            if (distance < 0.5f) return true;
            // By the generated terrain: a hill between the two rises above the line of sight.
            for (int i = 1; i < GroundSamples; i++)
            {
                float t = i / (float)GroundSamples;
                Vector3 p = eye + line * t;
                float ground = SpawnGround.HeightAt(p.X, p.Z);
                if (!float.IsNaN(ground) && ground > p.Y + 0.1f) return false;
            }
            // By the level's static geometry.
            if (mask < 0) mask = LayerMask.GetMask(PhysicsLayer.NonMoving);
            RaycastHit hit;
            if (Physics.Raycast(eye, line * (1f / distance), out hit, distance - 0.5f, mask)) return false;
            return true;
        }
    }
}
