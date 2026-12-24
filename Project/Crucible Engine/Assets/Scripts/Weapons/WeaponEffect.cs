/*************************************************************************
* \file:         WeaponEffect.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         Base class of runes: something extra that happens when a
*                weapon's hit lands (FireRune, LightningRune).
*
* \details
*    Each rune is a small class AND a data asset of it (Assets/Data/Runes),
*    so its numbers are edited in the Editor. Unity: a ScriptableObject with
*    an OnHit method. To add one: derive a class, make its asset. Nothing
*    else has to know about it; the level-up choices find it by itself.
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
*    if that is more, with the mech's bonuses and the rune's own rank on
*    top (a rune never has to know about ranks). It takes a share of it.
*    Without that, a burn from a Minigun bullet (9 damage) would be nothing
*    and one from a Mace (150) a lot.
*
*    Rune assets are shared: keep no state in them. What runs on a golem is
*    in EnemyEffects, cooldowns are in MechPlayer.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public abstract class WeaponEffect : ScriptableObject
    {
        [Tooltip("Shown to the player, e.g. Fire")] public string Name = "";
        [Tooltip("One line for the player: what it does")] public string Description = "";
        [Min(0f)] [Tooltip("On Hit happens at most this often for each weapon, in seconds. A bit under 1, so a weapon that attacks once a second never misses its turn")]
        public float CooldownSeconds = 0.9f;

        /// <summary>A hit landed and the cooldown is over: the rune's main effect. point is the middle of the victim, which may have just died.</summary>
        public abstract void OnHit(MechPlayer user, MechWeapon weapon, Entity victim, Vector3 point, float strike);

        /// <summary>Every hit, before OnHit and whatever the cooldown says. Most runes need nothing here.</summary>
        public virtual void OnEveryHit(MechPlayer user, MechWeapon weapon, Entity victim, float strike) {}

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
