/*************************************************************************
* \file:         PartData.cs
* \brief         One part type's data: a weapon (arm or shoulder) or a head,
*                torso or legs. A data asset (.asset, Unity's PartData
*                ScriptableObject) edited in the Editor's Data Asset window.
*
* \details
*    Every part is a file in Assets/Data/Parts, e.g. "Crossbow Arm.asset".
*    The player, enemies, pickups, the HUD and the swap card all read the
*    same object, so a number changed there changes it everywhere:
*
*        PartData rifle = PartData.Find("small_crossbow");   // by Id
*        public PartData weapon;                             // or a field, picked in the Inspector
*
*    Treat it as read-only at runtime (one object is shared by everything
*    that uses the part). A loot roll (MechPartStatRoll) makes its own copy
*    with Copy(), which is not an asset.
*
*    What a weapon does beyond the shared stats (shotgun pellets, a hook's
*    pull...) is its Mechanic: a data asset of a WeaponMechanic class
*    (Weapons/Mechanics.cs) with its own numbers, in Assets/Data/Mechanics.
*
*    Range is in golem lengths (MetresPerGolem): a shot does full damage up
*    to Range and disappears there.
*
*    Replaces MechPartDef and MechPartCatalogue (MechLoadout.cs): the same
*    field names, so code reading part.Damage or part.Id reads the asset.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class PartData : ScriptableObject
    {
        // ---- Identity
        public string Id = "";              // what code, saves and prefabs call it, e.g. "small_crossbow"
        public string Name = "";            // shown to the player, e.g. "CROSSBOW ARM"
        public MechPartKind Kind;           // which sockets it fits
        public Texture Icon;                // HUD pod and swap card picture; none = the HUD's default for the kind
        public Prefab Pickup;               // the part lying in the world ("Part X" prefab with a MechPart): drops and loot

        // ---- Body (every part)
        public float Health;                // added to the mech's maximum health; a drop's rarity scales it
        public float Speed;                 // legs: m/s (0 = mech default); other parts: percent (-20 = x0.8)

        // ---- Weapon (Attack None = not a weapon)
        public MechAttackType Attack;
        public float Damage;
        public float SplashDamage;
        public float SplashRadius;          // metres
        public int Ammo;                    // total shots it comes with; 0 with Magazine 0 = no ammo (melee, axe)
        public int Magazine;                // shots between reloads
        public float FireRate = 1f;         // attacks per second
        public float Reload;                // seconds
        public float RangeGolems;           // golem lengths (x MetresPerGolem)
        // How the shot flies - its speed, size, piercing and spin - is its Bullet (below).
        public bool ShotBeam;               // the shot leaves a streak when fired: blue for the player's, red for a golem's (VFX/ShotBeam.cs)
        public float MeleeWidth;            // greybox swing box width in metres; 0 = the mech's own melee box

        // ---- Mechanics: what the weapon does beyond the shared stats (Weapons/WeaponMechanic.cs).
        // Assets in Assets/Data/Mechanics; the second slot adds another (a shotgun that also heals).
        public WeaponMechanic Mechanic;
        public WeaponMechanic ExtraMechanic;

        // ---- Runes: which of the model's materials a rune replaces (Weapons/WeaponLook.cs), counted from 0 in
        // the order of the Mesh Renderer's slots.
        public int[] CrystalSlots;          // the crystal: a blade, a cannon's core
        public int[] CrackSlots;            // glowing cracks, on a weapon without a crystal

        // ---- Bullet (Bullets/Bullet.cs): set, each attack fires this Bullet asset instead of one
        // straight shot - its look, flight, volley, events and firing pattern (Assets/Data/Bullets).
        // The part's Damage is each bullet's (times the bullet's Damage Multiplier); Range still caps
        // how far they fly unless the bullet has its own. Empty = the ordinary shot above.
        public Bullet Bullet;

        // ---- Ability (head, torso, legs; Ability None = no HUD pod, its key does nothing)
        public MechAbilityKind Ability;
        public float AbilityCooldown;       // seconds
        public float AbilityPower;          // meaning depends on Ability (MechAbilityKind)
        public float AbilityDuration;       // seconds; 0 = instant (Jump)
        public bool CooldownAfterEffect;    // the cooldown starts when the effect ends (HUD pod greyed meanwhile)

        // ---- Loot (a rolled copy; never saved in the asset)
        [NonSerialized] public PartData Base;   // the asset this copy was rolled from; null on the asset itself
        [NonSerialized] public int RollSeed;
        [NonSerialized] public RarityTier Rarity;   // the rarity this copy rolled (WeaponRarity.cs); null on the asset and on parts without one
        public bool IsRolled { get { return Base != null; } }

        /// <summary>A separate copy (not the shared asset), for a loot roll to change.</summary>
        public PartData Copy() { return (PartData)MemberwiseClone(); }

        /// <summary>The radius of this weapon's shot: its Bullet's Size (a plain bullet's without one).</summary>
        public float ShotSize
        {
            get { return Bullet != null && Bullet.Main != null ? Bullet.Main.Size : Bullet.Default.Main.Size; }
        }

        public bool IsWeapon { get { return Attack != MechAttackType.None; } }
        public const float MetresPerGolem = 4f;
        /// <summary>Metres. A shot does full damage up to here and disappears at it.</summary>
        public float Range { get { return RangeGolems * MetresPerGolem; } }

        public static bool Fits(MechPartKind kind, MechSocket socket)
        {
            switch (kind)
            {
                case MechPartKind.Arm:      return socket == MechSocket.ArmL || socket == MechSocket.ArmR;
                case MechPartKind.Shoulder: return socket == MechSocket.ShoulderL || socket == MechSocket.ShoulderR;
                case MechPartKind.Head:     return socket == MechSocket.Head;
                case MechPartKind.Torso:    return socket == MechSocket.Torso;
                default:                    return socket == MechSocket.Legs;
            }
        }

        // ---------------------------------------------------------------- lookup by Id

        static Dictionary<string, PartData> byId;
        static int builtAt;

        /// <summary>Every part asset, ordered by file path.</summary>
        public static PartData[] All { get { Build(); return all; } }
        static PartData[] all = new PartData[0];

        /// <summary>The part with this Id (case-insensitive), or null (logs an error).</summary>
        public static PartData Find(string id)
        {
            PartData part = FindQuiet(id);
            if (part == null) Log.Error("PartData: no part called '" + id + "' in Assets/Data/Parts.");
            return part;
        }

        /// <summary>Find without the error, for code that has a fallback.</summary>
        public static PartData FindQuiet(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            Build();
            PartData part;
            return byId.TryGetValue(id, out part) ? part : null;
        }

        // The table is rebuilt when the engine reloads its data assets (each Play).
        static void Build()
        {
            int generation = Generation;
            if (byId != null && builtAt == generation) return;
            builtAt = generation;
            all = LoadAll<PartData>();
            byId = new Dictionary<string, PartData>(StringComparer.OrdinalIgnoreCase);
            foreach (PartData part in all)
            {
                if (string.IsNullOrEmpty(part.Id)) { Log.Warning("PartData: " + part.AssetName + " has no Id"); continue; }
                if (byId.ContainsKey(part.Id)) { Log.Warning("PartData: two parts are called '" + part.Id + "' (" + part.AssetName + ")"); continue; }
                byId.Add(part.Id, part);
            }
        }
    }
}
