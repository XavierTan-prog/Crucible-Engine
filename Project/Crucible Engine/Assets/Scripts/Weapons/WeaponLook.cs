/*************************************************************************
* \file:         WeaponLook.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.1
* \brief         What a rune looks like on the weapon that has it: another
*                crystal, another trail, and small flames that stay on it.
*
* \details
*    One for each place a weapon can be on the mech; MechPlayer.Progress.cs
*    calls Show every frame. The rune's fields say what (WeaponEffect.cs,
*    "Look on the weapon"), the part's say where (PartData, Crystal Slots
*    and Crack Slots). When the part leaves the mech, the trail gets its own
*    colours back and the flames go: they need Show every frame, and nobody
*    calls it for a part on the ground. The crystal stays. It belongs to the
*    part, which knows its own materials (MechPart.PaintRune).
*
*    The flames lie, by the children the part has:
*
*        BladeBase, BladeTip   along the blade
*        Impact                in a ball round the mace's head
*        Muzzle                a small one at a gun's mouth
*
*    They leave more behind the faster the weapon swings, or a swing would
*    tear them apart. The mech's own speed does not count.
*
*    The particle trail of a mace (Trail 1 to 3) is only made at its first
*    swing (MechBodyAnimation.StartTrail), so its colours are put on when it
*    is there.
*
* \history
*    -v1.0 First version.
*    -v1.1 The part keeps the crystal of its rune when it leaves the mech.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class WeaponLook
    {
        // The flames along a blade: this share of it, from the hilt.
        const float BladeFrom = 0.22f, BladeTo = 0.98f, BladeThick = 0.12f;
        const float MaceBall = 0.5f, MuzzleBall = 0.16f;              // half the size of the box they start in, metres
        const float MaceFlame = 1.35f, MuzzleFlame = 0.7f;            // the flames' size, 1 = the prefab's
        const float BladeSwing = 7f, MaceSwing = 4.6f, MuzzleRate = 0.5f;   // how many flames, in a full swing and at a muzzle
        const float SlowTip = 5f, FastTip = 14f;                      // m/s: from here on more, from here on the most

        MechPart part;
        WeaponEffect rune;
        MeshRenderer model;
        Trail ribbon;
        Color ribbonBefore;
        readonly ParticleEmitter[] sparks = new ParticleEmitter[3];
        readonly Color[] sparkBefore = new Color[6];
        Entity bladeBase, bladeTip, ball, flames;
        ParticleEmitter burning, embers;
        float burningRate, embersRate;
        Vector3 last;
        bool placed;

        /// <summary>Every frame: this part with this rune. No part or no rune takes the look off again. alight: not while the mech lies destroyed.</summary>
        public void Show(MechPart shown, WeaponEffect with, bool alight, Vector3 mechVelocity, float deltaTime)
        {
            if (with == null) shown = null;
            if (!ReferenceEquals(shown, part) || !ReferenceEquals(with, rune))
            {
                TakeOff();
                if (shown == null) return;
                PutOn(shown, with);
            }
            if (part == null) return;
            ColourSparks();
            Burn(alight, mechVelocity, deltaTime);
        }

        /// <summary>The trail gets its own colours back and the flames go. The crystal is left as the part's own runes want it.</summary>
        public void TakeOff()
        {
            if (part != null && part.Entity.IsAlive)
            {
                part.ShowOwnRune();
                if (ribbon != null && ribbon.Entity.IsAlive) ribbon.Color = ribbonBefore;
                for (int i = 0; i < sparks.Length; i++)
                {
                    if (sparks[i] == null || !sparks[i].Entity.IsAlive) continue;
                    sparks[i].StartColor = sparkBefore[i * 2];
                    sparks[i].EndColor = sparkBefore[i * 2 + 1];
                }
            }
            if (flames != null && flames.IsAlive) Entity.Destroy(flames);
            part = null;
            rune = null;
            model = null;
            ribbon = null;
            Array.Clear(sparks, 0, sparks.Length);
            bladeBase = bladeTip = ball = flames = null;
            burning = embers = null;
        }

        /// <summary>The rune's materials on any model of this part (the axe that flies is another entity). Returns where they went.</summary>
        public static MeshRenderer Paint(Entity root, PartData def, WeaponEffect rune, List<KeyValuePair<int, Material>> before = null)
        {
            if (root == null || def == null || rune == null) return null;
            Entity child = root.FindChild("Model");
            Entity holder = child != null && child.HasComponent<MeshRenderer>() ? child : root;
            if (!holder.HasComponent<MeshRenderer>()) return null;
            MeshRenderer model = holder.MeshRenderer;
            Paint(model, def.CrystalSlots, rune.Crystal, before);
            Paint(model, def.CrackSlots, rune.Cracks, before);
            return model;
        }

        static void Paint(MeshRenderer model, int[] slots, Material material, List<KeyValuePair<int, Material>> before)
        {
            if (slots == null || material == null) return;
            foreach (int slot in slots)
            {
                if (slot < 0 || slot >= model.MaterialCount) continue;
                if (before != null) before.Add(new KeyValuePair<int, Material>(slot, model.GetMaterial(slot)));
                model.SetMaterial(slot, material);
            }
        }

        void PutOn(MechPart shown, WeaponEffect with)
        {
            part = shown;
            rune = with;
            model = part.PaintRune(rune);
            ribbon = Trail.Of(part.Entity.FindChild("RibbonTrail"));
            if (ribbon != null)
            {
                ribbonBefore = ribbon.Color;
                if (rune.TrailColor.A > 0f) ribbon.Color = rune.TrailColor;
            }
            bladeBase = part.Entity.FindChild("BladeBase");
            bladeTip = part.Entity.FindChild("BladeTip");
            ball = part.Entity.FindChild("Impact") ?? part.Entity.FindChild("Muzzle");
            placed = false;
            if (rune.WeaponFlames == null) return;
            Vector3 at, along;
            float half;
            Lie(out at, out along, out half);
            flames = rune.WeaponFlames.Instantiate(at, Quaternion.Identity);
            burning = Emitter("Flames");
            embers = Emitter("Embers");
            if (burning == null) return;
            burningRate = burning.Rate;
            embersRate = embers != null ? embers.Rate : 0f;
            float size = OnBlade ? 1f : IsMace ? MaceFlame : MuzzleFlame;
            burning.SizeMin *= size;
            burning.SizeMax *= size;
        }

        bool OnBlade { get { return bladeBase != null && bladeTip != null; } }
        bool IsMace { get { return ball != null && ball.Name == "Impact"; } }

        ParticleEmitter Emitter(string name)
        {
            Entity child = flames != null ? flames.FindChild(name) : null;
            return child != null && child.HasComponent<ParticleEmitter>() ? child.ParticleEmitter : null;
        }

        void ColourSparks()
        {
            if (!(rune.TrailSparkColor.A > 0f)) return;
            for (int i = 0; i < sparks.Length; i++)
            {
                if (sparks[i] != null) continue;
                Entity trail = part.Entity.FindChild("Trail " + (i + 1));
                if (trail == null) return;   // not made yet, or a weapon without one
                if (!trail.HasComponent<ParticleEmitter>()) continue;
                ParticleEmitter emitter = trail.ParticleEmitter;
                sparks[i] = emitter;
                sparkBefore[i * 2] = emitter.StartColor;
                sparkBefore[i * 2 + 1] = emitter.EndColor;
                emitter.StartColor = rune.TrailSparkColor;
                emitter.EndColor = rune.TrailSparkEndColor;
            }
        }

        // Where the flames lie now: their middle, the way of the blade (zero = a ball) and half their length.
        void Lie(out Vector3 at, out Vector3 along, out float half)
        {
            along = Vector3.Zero;
            half = IsMace ? MaceBall : MuzzleBall;
            at = ball != null ? ball.Transform.WorldPosition : part.Entity.Transform.WorldPosition;
            if (!OnBlade) return;
            Vector3 from = bladeBase.Transform.WorldPosition, blade = bladeTip.Transform.WorldPosition - from;
            at = from + blade * ((BladeFrom + BladeTo) * 0.5f);
            half = blade.Length * (BladeTo - BladeFrom) * 0.5f;
            if (blade.Length > 1e-3f) along = blade;
        }

        void Burn(bool alight, Vector3 mechVelocity, float deltaTime)
        {
            if (burning == null || !flames.IsAlive) return;
            Vector3 at, along;
            float half;
            Lie(out at, out along, out half);
            Vector3 tip = OnBlade ? bladeTip.Transform.WorldPosition : at;
            float speed = placed && deltaTime > 0f ? ((tip - last) * (1f / deltaTime) - mechVelocity).Length : 0f;
            last = tip;
            placed = true;

            Transform box = flames.Transform;
            box.Position = at;
            box.Rotation = along.Length > 0f ? Quaternion.LookRotation(along) : Quaternion.Identity;
            box.Scale = along.Length > 0f ? new Vector3(BladeThick, BladeThick, half) : new Vector3(half, half, half);

            // The arm of a thrown axe is empty for a while.
            if (model != null && !model.Visible) alight = false;
            float most = OnBlade ? BladeSwing : IsMace ? MaceSwing : 1f;
            float swing = 1f + (most - 1f) * MechMath.Clamp01((speed - SlowTip) / (FastTip - SlowTip));
            burning.Rate = !alight ? 0f : burningRate * swing * (OnBlade || IsMace ? 1f : MuzzleRate);
            if (embers != null) embers.Rate = alight ? embersRate : 0f;
        }
    }
}
