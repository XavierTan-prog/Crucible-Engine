/*************************************************************************
* \file:         ShieldHit.cs
* \date          16 December 2026
* \version       1.0
* \brief         The ripple a shield shows where something hits it.
*
* \details
*    Play() puts one ripple on a round shield (a sphere whose origin is its
*    centre, such as the Shield head's dome): a flash at the point that was
*    hit and a ring that spreads from it over the shield's surface. Any
*    number can run at once, one for each hit.
*
*    THE PREFAB is made once in the Editor (Docs/Effects.md, "A hit on a
*    shield"): a Sphere with
*      - a material made from ShaderGraphs/ShieldHit, Additive and Double
*        Sided ticked;
*      - a MaterialParams component (it carries where the hit was);
*      - EffectLife, with Seconds the same as the material's `seconds`.
*    Play() spawns it as a child of the shield, so it has the shield's size,
*    moves with it and goes when the shield goes; and it tells the ripple's
*    material which way the hit lies from the shield's centre
*    (MaterialParams.Custom, which the graph reads as Object Custom).
*
*    WHO SEES IT. The machine that runs the script that calls Play(). It is
*    decoration and never a network object: in a networked game each
*    machine plays its own, from the event that says a shot was stopped.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public static class ShieldHit
    {
        /// <summary>A ripple whose prefab has no EffectLife is removed after this many seconds.</summary>
        public static float FallbackSeconds = 1f;

        static bool warnedNoNumbers;

        /// <summary>
        /// Plays the ripple <paramref name="prefab"/> on <paramref name="shield"/> where
        /// <paramref name="point"/> (a point of the world, on or near its surface) was hit.
        /// Returns the ripple's entity, or null when there is no prefab or no shield.
        /// </summary>
        public static Entity Play(Prefab prefab, Entity shield, Vector3 point)
        {
            if (prefab == null || shield == null || !shield.IsAlive) return null;
            Entity ripple = prefab.Instantiate(shield);
            if (ripple == null) return null;

            MaterialParams numbers = ripple.GetComponent<MaterialParams>();
            if (numbers != null) numbers.Custom = Direction(shield.Transform.WorldPosition, point);
            else if (!warnedNoNumbers)
            {
                warnedNoNumbers = true;
                Log.Warning("ShieldHit: the hit prefab has no MaterialParams component, so every ripple starts at the top of the shield. Add one in the Inspector.");
            }

            // The prefab's EffectLife removes it. Without one it must not stay for ever.
            if (ripple.GetComponent<EffectLife>() == null) Entity.Destroy(ripple, FallbackSeconds);
            return ripple;
        }

        /// <summary>
        /// The way a point lies from a shield's centre (length 1): what the ripple's material is
        /// told. Straight up for a point on the centre itself.
        /// </summary>
        public static Vector3 Direction(Vector3 centre, Vector3 point)
        {
            Vector3 offset = point - centre;
            float length = offset.Length;
            return length > 1e-4f ? offset * (1f / length) : Vector3.Up;
        }
    }
}
