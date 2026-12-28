/*************************************************************************
* \file:         EnemyElite.cs
* \brief         The elite golem's random loadout (part of Enemy).
*
* \details
*    An elite is the Corrupted Helix torso (ENEMY_Elite) wearing the same
*    parts the player does. Its prefab holds EVERY part it could wear, and
*    one of each group is kept when it spawns (the rest are switched off):
*
*      "Legs Options"     children: one pair of legs each (Biped, Ball)
*      "Head Mount"       children: one head each
*      "Arm Mount"        children: one arm weapon each
*      "Shoulder Mount"   children: one shoulder weapon each (each with a
*                         "Weapon Muzzle" child)
*
*    It FIGHTS with one of them - the arm weapon (melee, the torso's
*    Elite_MeleeSlash) or, with eliteFightsWithShoulder, the shoulder weapon
*    (shots, Elite_ShoulderFire). The Enemy's own weapon fields describe the
*    FIRST option of that mount; if the second is picked, the eliteAlt...
*    fields replace them. The other mount's weapon is only worn.
*
*    Drops: the fighting weapon through the usual dropPrefab / chance; and,
*    each with eliteExtraDropChance, the worn weapon (eliteWornDrop1..4, in
*    the mount's child order), the head (eliteHeadDrop1..2) and the legs
*    (eliteLegsDrop1..2).
*
*    The torso ("Body") rides the chosen legs' hip bone: each legs option
*    has a "Hip Mount" child on its hip socket, and the Body is moved under
*    the chosen one when it spawns.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed partial class Enemy
    {
        public bool elite = false;                    // this prefab is an elite: pick its parts when it spawns
        public bool eliteFightsWithShoulder = false;  // false: the arm weapon (melee); true: the shoulder weapon (shots)
        // The fighting mount's SECOND option, where it differs from the Enemy's own weapon fields (the first):
        public string eliteAltWeaponId = "";
        public float eliteAltDamageMultiplier = 0f;   // 0 = the same
        public float eliteAltProjectileSpeed = 0f;    // 0 = the same
        public Prefab eliteAltBolt;
        public Prefab eliteAltFireVfx;
        public Prefab eliteAltDrop;
        public AudioClip eliteAltSound;
        // What the parts it only wears leave behind (empty = nothing), in the mount's child order:
        public Prefab eliteWornDrop1, eliteWornDrop2, eliteWornDrop3, eliteWornDrop4;
        public Prefab eliteHeadDrop1, eliteHeadDrop2;
        public Prefab eliteLegsDrop1, eliteLegsDrop2;
        public float eliteExtraDropChance = 30f;      // percent, for each of the three

        Entity eliteWeapon, eliteMuzzle, eliteLegs, eliteHead, eliteWorn;
        Prefab eliteWornDrop, eliteHeadDrop, eliteLegsDrop;

        // OnCreate, before anything looks the parts up.
        void ChooseEliteLoadout()
        {
            int index;
            eliteLegs = KeepOneChild("Legs Options", out index);
            eliteLegsDrop = index == 0 ? eliteLegsDrop1 : index == 1 ? eliteLegsDrop2 : null;
            // The torso rides the hip of whichever legs it got: each legs option has a "Hip Mount" on its
            // own hip socket, and the Body (authored standing at hip height) moves under the chosen one.
            Entity hip = eliteLegs != null ? eliteLegs.FindChild("Hip Mount") : null;
            Entity torso = Entity.FindChild("Body");
            if (hip != null && torso != null && torso.Transform.SetParent(hip, false)) torso.Transform.Position = Vector3.Zero;
            eliteHead = KeepOneChild("Head Mount", out index);
            eliteHeadDrop = index == 0 ? eliteHeadDrop1 : index == 1 ? eliteHeadDrop2 : null;

            Entity worn = KeepOneChild(eliteFightsWithShoulder ? "Arm Mount" : "Shoulder Mount", out index);
            eliteWorn = worn;
            eliteWornDrop = index == 0 ? eliteWornDrop1 : index == 1 ? eliteWornDrop2 : index == 2 ? eliteWornDrop3 : index == 3 ? eliteWornDrop4 : null;

            eliteWeapon = KeepOneChild(eliteFightsWithShoulder ? "Shoulder Mount" : "Arm Mount", out index);
            if (eliteWeapon == null) { Log.Warning("[Enemy] " + Entity.Name + ": an elite with nothing to fight with (no options under its fighting mount)"); return; }
            eliteMuzzle = eliteWeapon.FindChild("Weapon Muzzle");
            if (index == 1)
            {
                if (!string.IsNullOrEmpty(eliteAltWeaponId)) equippedWeaponId = eliteAltWeaponId;
                if (eliteAltDamageMultiplier > 0f) weaponDamageMultiplier = eliteAltDamageMultiplier;
                if (eliteAltProjectileSpeed > 0f) projectileSpeedMultiplier = eliteAltProjectileSpeed;
                if (eliteAltBolt != null) boltPrefab = eliteAltBolt;
                if (eliteAltFireVfx != null) fireVfx = eliteAltFireVfx;
                if (eliteAltDrop != null) dropPrefab = eliteAltDrop;
                if (eliteAltSound != null) attackSound = eliteAltSound;
            }
            Log.Info("[Enemy] " + Entity.Name + ": " + eliteWeapon.Name + (worn != null ? ", wearing " + worn.Name : "")
                     + (eliteLegs != null ? ", on " + eliteLegs.Name : ""));
        }

        // One random child of the named entity stays; the others are switched off. Null: no such entity, or no children.
        Entity KeepOneChild(string parentName, out int index)
        {
            index = -1;
            Entity parent = Entity.FindChild(parentName);
            int count = parent != null ? parent.Transform.ChildCount : 0;
            if (count == 0) return null;
            index = random.Next(count);
            Entity kept = null;
            for (int i = 0; i < count; i++)
            {
                Entity child = parent.Transform.GetChild(i);
                if (child == null) continue;
                if (i == index) kept = child; else child.SetActive(false);
            }
            return kept;
        }

        // StartRagdoll, once the torso has become a ragdoll: an elite is several models, and each
        // falls apart as a ragdoll of its own (the engine builds one per model). They share the
        // elite as owner, so all of them go when the first has come to rest. A part the engine
        // cannot build one from (no animation on it) is simply hidden.
        void RagdollEliteParts(Vector3 velocity)
        {
            foreach (Entity part in new[] { eliteLegs, eliteHead, eliteWeapon, eliteWorn })
            {
                if (part == null || !part.IsAlive || !part.HasComponent<MeshRenderer>()) continue;
                if (!Ragdoll.Spawn(part, velocity, Entity)) part.MeshRenderer.Visible = false;
            }
        }

        // OnDied: what it wore, apart from the weapon it fought with.
        void DropEliteExtras()
        {
            DropEliteExtra(eliteWornDrop, -1f);
            DropEliteExtra(eliteHeadDrop, 1f);
            DropEliteExtra(eliteLegsDrop, 0f);
        }

        void DropEliteExtra(Prefab part, float side)
        {
            if (part == null || random.NextDouble() * 100.0 >= eliteExtraDropChance * DropChanceScale) return;
            Vector3 right = Transform.WorldRotation * new Vector3(1f, 0f, 0f);
            Vector3 position = Transform.WorldPosition + Vector3.Up * dropSpawnHeight + right * (1.5f * side);
            Entity drop = part.Instantiate(position, Quaternion.Euler(0f, (float)(random.NextDouble() * 360.0), 0f));
            if (drop != null && dropPopVelocity > 0f && drop.HasComponent<RigidBody>()) drop.RigidBody.Velocity = Vector3.Up * dropPopVelocity;
        }
    }
}
