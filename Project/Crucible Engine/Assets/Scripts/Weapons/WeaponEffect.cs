/*************************************************************************
* \file:         WeaponEffect.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.1
* \brief         Base class of runes: something extra that happens when a
*                weapon's hit lands (FireRune, LightningRune).
*
* \details
*    Each rune is a small class AND a data asset of it (Assets/Data/Runes),
*    so its numbers are edited in the Editor. Unity: a ScriptableObject with
*    an OnHit method. To add one: derive a class, make its asset and give it
*    a look in Data/Rune Rules.asset, or it lies on the ground like EXP.
*
*    How a hit gets here: MechPlayer.ConfirmHit sees every hit of the mech's
*    weapons and notes the ones whose weapon has a rune. They are carried
*    out at the start of the next frame (MechPlayer.Progress.cs), not in the
*    middle of the swing: a rune that kills a golem the swing has not
*    reached yet would take away the swing's own kill, and its launch.
*
*    THE RULE: a rune's damage never goes through ConfirmHit, or its own
*    damage would set it off again, forever. Use target.OnDamage (a normal
*    hit, with flinch and flash) or EnemyEffects.Burn (quiet).
*
*    strike: what the weapon does in one attack, or in one second of firing
*    if that is more, with the mech's bonuses on top. It takes a share of it.
*    Without that, a burn from a Minigun bullet (9 damage) would be nothing
*    and one from a Mace (150) a lot.
*
*    The look: a weapon with a rune gets the rune's crystal, trail and small
*    flames (the fields under "Look on the weapon", put on by WeaponLook.cs),
*    and a rune can show a splash shot's explosion its own way (ShowBlast).
*
*    Rune assets are shared: keep no state in them. What runs on a golem is
*    in EnemyEffects, cooldowns are in FittedRune.
*
* \history
*    -v1.0 First version.
*    -v1.1 OnHit gets everything one attack hit at once, and where it hit; the
*          look on the weapon.
*    -v1.2 Explain, for the golem screen.
*
**************************************************************************/
using System.Collections.Generic;
using System.Globalization;

namespace Crucible.Scripts
{
    public abstract class WeaponEffect : ScriptableObject
    {
        [Tooltip("Shown to the player, e.g. Fire")] public string Name = "";
        [Tooltip("One line for the player: what it does")] public string Description = "";
        [Min(0f)] [Tooltip("On Hit happens at most this often for each weapon, in seconds. A bit under 1, so a weapon that attacks once a second never misses its turn")]
        public float CooldownSeconds = 0.9f;

        [Header("Look on the weapon")]
        [Tooltip("In place of the weapon's crystal (Crystal Slots of its part). Empty = its own")] public Material Crystal;
        [Tooltip("In place of the glowing cracks of a weapon without a crystal (Crack Slots of its part). Empty = its own")] public Material Cracks;
        [Tooltip("The ribbon behind the blade. Alpha 0 = its own colour")] public Color TrailColor = new Color(0f, 0f, 0f, 0f);
        [Tooltip("The sparks behind a mace, at their start. Alpha 0 = their own colour")] public Color TrailSparkColor = new Color(0f, 0f, 0f, 0f);
        [Tooltip("The same sparks at their end")] public Color TrailSparkEndColor = new Color(0f, 0f, 0f, 0f);
        [Tooltip("Small flames that stay on the weapon (Prefabs/VFX/Weapon Flames). Empty = none")] public Prefab WeaponFlames;

        /// <summary>An attack landed and the cooldown is over: the rune's main effect. hits: every target it hit, the first one first; never empty.</summary>
        public abstract void OnHit(MechPlayer user, MechWeapon weapon, IList<RuneHit> hits, float strike);

        /// <summary>One of the weapon's splash shots burst at point. True: the rune showed it, so the usual explosion is left out.</summary>
        public virtual bool ShowBlast(MechPlayer user, Vector3 point, float radius, float groundSnap) { return false; }

        /// <summary>Every hit, after OnHit and whatever the cooldown says. Most runes need nothing here.</summary>
        public virtual void OnEveryHit(MechPlayer user, MechWeapon weapon, Entity victim, float strike) {}

        /// <summary>
        /// What it does, for the golem screen, with this asset's numbers. power: what a battery makes of its damage, 1 = nothing.
        /// weapons: those it would be on, may be empty.
        /// </summary>
        public virtual string Explain(float power, IList<MechWeapon> weapons) { return Description + "."; }

        /// <summary>A number in a text: 40 or 37.5.</summary>
        protected static string Number(float value) { return value.ToString("0.#", CultureInfo.InvariantCulture); }

        /// <summary>The victim as a target, or null when the hit killed it. Checked first: runes run a frame after the hit, and the entity may be gone by then.</summary>
        protected static MechCombatTargets.Target TargetOf(Entity victim)
        {
            return victim != null && victim.IsAlive ? MechCombatTargets.Owning(victim) : null;
        }

        // ---------------------------------------------------------------- every rune there is

        static WeaponEffect[] all;
        static int loadedAt;

        /// <summary>Every rune asset, by file name. With none at all, the two built-in ones with their default numbers.</summary>
        public static IList<WeaponEffect> All
        {
            get
            {
                if (all == null || loadedAt != Generation)
                {
                    loadedAt = Generation;
                    all = LoadAll<WeaponEffect>();
                    if (all.Length == 0) all = new WeaponEffect[] { new FireRune(), new LightningRune() };
                }
                return all;
            }
        }
    }
}
