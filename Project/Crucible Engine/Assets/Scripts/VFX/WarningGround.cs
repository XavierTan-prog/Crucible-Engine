/* Start Header ************************************************************************/
/*!
\file       WarningGround.cs
\brief      Where an attack warning's box goes so that it lies on the ground as it is: looks
            straight down at a few places under the attack and works out the flat sheet that
            fits the ground found there (least squares), tilted with the slope and as thick as
            the ground strays from it. The warning itself is a Cube with a Projected material
            (ShaderGraphs/Telegraph) placed in that box.

            Nothing here knows about enemies, weapons or prefabs: give it where the attack is
            and it gives back the box. (Moved out of EnemyWeapon.cs, word for word, so that it
            does not depend on how the combat scripts are written.)

                WarningGround.LaneBox box;
                if (WarningGround.LayLane(from, direction, length, width, lineFrom, lineTo,
                        above, below, 2.5f, 0.4f, mask, self, out box)) { ...place the Cube... }
                // the Cube: position box.Centre, rotation Quaternion.LookRotation(box.Along, box.Up),
                //           scale (width x box.Widen, box.Thickness, box.Run)

                WarningGround.SplashBox circle = WarningGround.LaySplash(pointOnGround, radius, 0.4f, mask, self);
*/
/* End Header **************************************************************************/
using System;

namespace Crucible.Scripts
{
    public static class WarningGround
    {
        public const float GroundSteepest = 1.5f;    // the steepest a box is tilted: metres up for a metre along
        public const int LaneStationsMost = 13;      // places along a lane; a wide lane is looked at three abreast
        const int GroundProbesMost = LaneStationsMost * 3;
        // What the looks down found: where (metres along and across, or east and north) and how high.
        // One set for everyone: scripts run one at a time, and nothing is kept between calls.
        static readonly float[] probeAlong = new float[GroundProbesMost];
        static readonly float[] probeAcross = new float[GroundProbesMost];
        static readonly float[] probeHeight = new float[GroundProbesMost];

        /// <summary>A lane's box: its middle, the way it runs (away from the attacker, along the ground), its up, its length along the ground, its thickness, and how much wider than the lane it is on a side slope.</summary>
        public struct LaneBox { public Vector3 Centre, Along, Up; public float Run, Thickness, Widen; }
        /// <summary>A circle's box: its middle, its up, its thickness.</summary>
        public struct SplashBox { public Vector3 Centre, Up; public float Thickness; }

        /// <summary>
        /// A lane from `from` (its height is not used: the line's heights are lineFrom and lineTo)
        /// along `direction` (on the flat, length 1), `length` long and `width` wide. Ground counts
        /// where it is no more than `above` over the attack's line and `below` under it. False:
        /// no such ground.
        /// </summary>
        public static bool LayLane(Vector3 from, Vector3 direction, float length, float width, float lineFrom, float lineTo, float above, float below,
                                   float probeSpacing, float margin, int mask, Entity ignore, out LaneBox box)
        {
            box = new LaneBox();

            Vector3 side = Vector3.Cross(Vector3.Up, direction);
            Vector3 down = new Vector3(0f, -1f, 0f);
            int stations = Math.Max(2, Math.Min(LaneStationsMost, (int)Math.Ceiling(length / Math.Max(0.5f, probeSpacing)) + 1));
            int abreast = width > 1.5f ? 3 : 1;
            float step = length / (stations - 1);
            int found = 0;
            float nearest = float.MaxValue, farthest = float.MinValue;
            for (int i = 0; i < stations; i++)
            {
                float along = step * i;
                float line = lineFrom + (lineTo - lineFrom) * (i / (float)(stations - 1));
                for (int k = 0; k < abreast; k++)
                {
                    float across = (k == 0 ? 0f : k == 1 ? -0.45f : 0.45f) * width;
                    Vector3 origin = new Vector3(from.X, line + above, from.Z) + direction * along + side * across;
                    RaycastHit ground;
                    if (!Physics.Raycast(origin, down, out ground, above + below, mask, ignore)) continue;
                    probeAlong[found] = along; probeAcross[found] = across; probeHeight[found] = ground.Point.Y;
                    found++;
                    nearest = Math.Min(nearest, along); farthest = Math.Max(farthest, along);
                }
            }
            if (found == 0) return false;

            // The flat sheet that fits the heights best (least squares): how much it rises for a metre
            // along the lane, and - a wide lane, looked at three abreast - for a metre across it.
            float meanAlong = 0f, meanAcross = 0f, meanHeight = 0f;
            for (int i = 0; i < found; i++) { meanAlong += probeAlong[i]; meanAcross += probeAcross[i]; meanHeight += probeHeight[i]; }
            meanAlong /= found; meanAcross /= found; meanHeight /= found;
            float aa = 0f, cc = 0f, ac = 0f, ah = 0f, ch = 0f;
            for (int i = 0; i < found; i++)
            {
                float a = probeAlong[i] - meanAlong, c = probeAcross[i] - meanAcross, h = probeHeight[i] - meanHeight;
                aa += a * a; cc += c * c; ac += a * c; ah += a * h; ch += c * h;
            }
            float rise = 0f, roll = 0f;
            float fit = aa * cc - ac * ac;
            if (fit > 0.01f) { rise = (ah * cc - ch * ac) / fit; roll = (ch * aa - ah * ac) / fit; }
            else if (aa >= cc && aa > 0.01f) rise = ah / aa;
            else if (cc > 0.01f) roll = ch / cc;
            float steep = (float)Math.Sqrt(rise * rise + roll * roll);
            if (steep > GroundSteepest) { rise *= GroundSteepest / steep; roll *= GroundSteepest / steep; }

            // How far the ground strays above and below that sheet.
            float top = float.MinValue, bottom = float.MaxValue;
            for (int i = 0; i < found; i++)
            {
                float off = probeHeight[i] - (meanHeight + rise * (probeAlong[i] - meanAlong) + roll * (probeAcross[i] - meanAcross));
                top = Math.Max(top, off); bottom = Math.Min(bottom, off);
            }
            margin = Math.Max(0.05f, margin);
            top += margin; bottom -= margin;

            // The stretch with ground under it: to the lane's own ends where they have it, else half a
            // step past the last place that had.
            float begin = nearest <= 0.001f ? 0f : Math.Max(0f, nearest - step * 0.5f);
            float finish = farthest >= length - 0.001f ? length : Math.Min(length, farthest + step * 0.5f);
            float middle = (begin + finish) * 0.5f;
            float slope = (float)Math.Sqrt(1f + rise * rise);   // metres along the sheet for a metre on the flat
            float height = meanHeight + rise * (middle - meanAlong) - roll * meanAcross;   // the sheet under the lane's middle
            box.Centre = new Vector3(from.X, height + (top + bottom) * 0.5f, from.Z) + direction * middle;
            box.Along = (direction + Vector3.Up * rise) * (1f / slope);
            box.Up = (Vector3.Up - direction * rise - side * roll).Normalized;
            box.Run = Math.Max(0.05f, (finish - begin) * slope);
            box.Thickness = (top - bottom) * box.Up.Y;   // measured across the box, not straight up
            // On a side slope the box is wider along the ground, so that from above it is the lane's width.
            Vector3 acrossAxis = Vector3.Cross(box.Up, box.Along * -1f).Normalized;
            box.Widen = Math.Max(1f, Math.Abs(Vector3.Dot(side + Vector3.Up * roll, acrossAxis)));
            return true;
        }

        /// <summary>
        /// A circle of `radius` round `centre`, a point on the ground: tilted to the slope there and
        /// as thick as the ground strays from that slope, and no thicker than the circle is wide.
        /// </summary>
        public static SplashBox LaySplash(Vector3 centre, float radius, float margin, int mask, Entity ignore)
        {
            SplashBox box = new SplashBox();
            // The impact point itself, and twelve looks down round it: eight near the rim, four half way in.
            Vector3 down = new Vector3(0f, -1f, 0f);
            int found = 0;
            probeAlong[found] = 0f; probeAcross[found] = 0f; probeHeight[found] = centre.Y; found++;
            for (int i = 0; i < 12; i++)
            {
                double turn = i < 8 ? i * Math.PI / 4.0 : (i - 8) * Math.PI / 2.0 + Math.PI / 8.0;
                float ring = radius * (i < 8 ? 0.85f : 0.45f);
                float x = (float)Math.Cos(turn) * ring, z = (float)Math.Sin(turn) * ring;
                RaycastHit ground;
                if (!Physics.Raycast(centre + new Vector3(x, radius, z), down, out ground, radius * 2f, mask, ignore)) continue;
                probeAlong[found] = x; probeAcross[found] = z; probeHeight[found] = ground.Point.Y;
                found++;
            }

            // The plane that fits them best (least squares): its rise for a metre east and for a metre north.
            float meanX = 0f, meanZ = 0f, meanHeight = 0f;
            for (int i = 0; i < found; i++) { meanX += probeAlong[i]; meanZ += probeAcross[i]; meanHeight += probeHeight[i]; }
            meanX /= found; meanZ /= found; meanHeight /= found;
            float xx = 0f, zz = 0f, xz = 0f, xh = 0f, zh = 0f;
            for (int i = 0; i < found; i++)
            {
                float x = probeAlong[i] - meanX, z = probeAcross[i] - meanZ, h = probeHeight[i] - meanHeight;
                xx += x * x; zz += z * z; xz += x * z; xh += x * h; zh += z * h;
            }
            float riseX = 0f, riseZ = 0f;
            float fit = xx * zz - xz * xz;
            if (found >= 3 && fit > 0.01f) { riseX = (xh * zz - zh * xz) / fit; riseZ = (zh * xx - xh * xz) / fit; }
            float steep = (float)Math.Sqrt(riseX * riseX + riseZ * riseZ);
            if (steep > GroundSteepest) { riseX *= GroundSteepest / steep; riseZ *= GroundSteepest / steep; }
            float middle = meanHeight - riseX * meanX - riseZ * meanZ;   // the plane's height at the impact point

            float stray = 0f;
            for (int i = 0; i < found; i++)
                stray = Math.Max(stray, Math.Abs(probeHeight[i] - (middle + riseX * probeAlong[i] + riseZ * probeAcross[i])));
            float half = Math.Min(stray + Math.Max(0.05f, margin), Math.Max(0.5f, radius));

            box.Up = new Vector3(-riseX, 1f, -riseZ).Normalized;
            box.Centre = new Vector3(centre.X, middle, centre.Z);
            box.Thickness = 2f * half * box.Up.Y;   // measured across the box, not straight up
            return box;
        }
    }
}
