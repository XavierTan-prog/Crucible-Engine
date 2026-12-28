/*************************************************************************
* \file:         DropGlow.cs
* \brief         The coloured glow over a part lying in the world: a shaft of
*                light and a light on the ground, in the part's rarity
*                colour. A spawned copy of Weapon Rarity.asset's Glow prefab
*                (Prefabs/VFX/Drop Glow).
*
* \details
*    MechPart keeps one while the part lies loose, and removes it when the
*    part goes onto the mech. How strong it is is the rarity's own Glow
*    number (0 = none).
*
*    Every Light, Beam and ParticleEmitter on the prefab takes the colour,
*    so the prefab can be changed freely. Their brightness and the beams'
*    width in the prefab are what a Glow of 1 looks like; the shaft's
*    height is the prefab's.
*
*    Not a script on the prefab: a script on an entity spawned this frame
*    may not be there yet, its engine components are.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class DropGlow
    {
        sealed class Lamp { public Light Light; public float Intensity; }
        sealed class Shaft { public Beam Beam; public float Width; }

        readonly List<Lamp> lamps = new List<Lamp>();
        readonly List<Shaft> shafts = new List<Shaft>();
        readonly List<ParticleEmitter> motes = new List<ParticleEmitter>();

        public Entity Entity { get; private set; }
        public Color Colour { get; private set; }
        public float Strength { get; private set; }
        public bool IsAlive { get { return Entity != null && Entity.IsAlive; } }

        DropGlow(Entity entity)
        {
            Entity = entity;
            Collect(entity);
        }

        /// <summary>A copy of the prefab, or null if it could not be spawned.</summary>
        public static DropGlow Spawn(Prefab prefab, Vector3 ground)
        {
            Entity e = prefab != null ? prefab.Instantiate(ground, Quaternion.Identity) : null;
            return e != null ? new DropGlow(e) : null;
        }

        /// <summary>At this point on the ground, this colour, this strong (1 = as the prefab).</summary>
        public void Set(Vector3 ground, Color colour, float strength)
        {
            Entity.Transform.WorldPosition = ground;
            Colour = colour;
            Strength = Math.Max(0f, strength);
            foreach (Lamp l in lamps) { l.Light.Color = colour; l.Light.Intensity = l.Intensity * Strength; }
            // A beam has no brightness of its own: its colour is what it adds to the picture. Squared, so the
            // colour is still seen where the shaft is brightest; past a Glow of 1 it gets wider, not whiter.
            float add = Math.Min(1f, Strength);
            Color beam = new Color(colour.R * colour.R * add, colour.G * colour.G * add, colour.B * colour.B * add);
            foreach (Shaft s in shafts)
            {
                s.Beam.Color = beam;
                s.Beam.Width = s.Width * (0.6f + 0.4f * Math.Min(2f, Strength));
            }
            foreach (ParticleEmitter m in motes) { m.StartColor = colour; m.EndColor = colour; }
        }

        public void Remove()
        {
            if (IsAlive) Entity.Destroy(Entity);
        }

        void Collect(Entity e)
        {
            if (e.HasComponent<Light>()) { Light light = e.GetComponent<Light>(); lamps.Add(new Lamp { Light = light, Intensity = light.Intensity }); }
            Beam beam = Beam.Of(e);
            if (beam != null) shafts.Add(new Shaft { Beam = beam, Width = beam.Width });
            if (e.HasComponent<ParticleEmitter>()) motes.Add(e.ParticleEmitter);
            for (int i = 0; i < e.Transform.ChildCount; i++) Collect(e.Transform.GetChild(i));
        }
    }
}
