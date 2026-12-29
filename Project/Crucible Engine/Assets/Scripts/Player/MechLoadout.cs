/*************************************************************************
* \file:         MechLoadout.cs
* \author:       Tok Duan Jie Nelson
* \par:          Email: t.duanjienelson@digipen.edu
* \author:       Hugo Low Ren Hao (M3: sync with Unity main)
* \par:          Email: low.h@digipen.edu
* \date          8 November 2026
* \version       1.2
* \brief         Sockets and part enums, loot rolls, the weapon rules (Unity's
*                Part.cs Consume / TryReload) and ability cooldowns
*                (PartAbilityCooldown). Part stats are PartData assets
*                (Parts/PartData.cs, Assets/Data/Parts).
*
* \details
*    PartData is the shared, read-only data of a part type (a data asset,
*    as in Unity). MechWeapon is the live state of ONE physical part -
*    ammo and cooldowns stay with the part when it is dropped or swapped, as
*    in Unity. MechAbility is simpler: it belongs to the part TYPE in a
*    socket, so swapping in another part of the same type keeps its cooldown
*    and running effect (Unity would end them); a different type starts fresh.
*
*    Range is in golem lengths in Unity (MechRulesConfig: 4 m per golem).
*    A shot does full damage up to Range and disappears there; there is no
*    falloff (Unity main removed it).
*
*    Times use Time.ElapsedTime (Play time, pause excluded) as Unity used
*    Time.time.
*
*    v1.1  stats come from PartData; damage / range / splash / melee added
*          for hits; parts can be swapped (MechPart, MechPlayer.Equip).
*    v1.2  Unity main: one Range with no falloff; abilities (Heal, Damage Amp,
*          Jump) with power, duration and an effect window on MechAbility.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public enum MechSocket { ShoulderL, ShoulderR, ArmL, ArmR, Head, Torso, Legs }

    /// <summary>Which sockets a part fits. Unity: PartCategory / PartSlots.</summary>
    public enum MechPartKind { Arm, Shoulder, Head, Torso, Legs }

    public enum MechAttackType { None, Melee, Projectile, Splash, Special }

    /// <summary>
    /// What a head, torso or legs part does on its key (Unity: PartAbility, same order).
    /// Heal: AbilityPower % of maximum health per second for AbilityDuration.
    /// DamageAmp: weapon damage x (1 + AbilityPower %) for AbilityDuration.
    /// Jump: an instant leap of AbilityPower golem lengths, only from the ground.
    /// SpeedBoost (Big Ball legs): walking / running speed x (1 + AbilityPower %) for AbilityDuration.
    /// Dome (Shield head): a dome of AbilityPower metres radius stands where the mech was for
    /// AbilityDuration and stops enemy projectiles crossing it (MechProjectileShields).
    /// </summary>
    /// Spin (Spinner torso): everything inside a circle round the mech takes a share of the weapons' damage per second (MechBodyAnimation.cs).
    public enum MechAbilityKind { None, DamageAmp, Heal, Jump, SpeedBoost, Dome, Spin }

    /// <summary>
    /// Loot stat variation. Unity: PartStatRoll. Every numeric stat Unity rolls is scaled by a
    /// random factor in [1 - Variation, 1 + Variation]; identity (id, name, kind, attack type,
    /// mechanic, ability) is untouched. Ammo and magazine stay whole numbers inside the rolled
    /// bounds, so a one-round magazine stays one round. MeleeWidth is this port's greybox
    /// setting, not a Unity stat, so it is not rolled.
    /// A part's rarity (WeaponRarity.cs) gives its Damage, Splash Damage and Health a range of their own.
    /// </summary>
    public static class MechPartStatRoll
    {
        public const double Variation = .10d;
        static readonly Random seeds = new Random();

        public static int NewSeed() { lock (seeds) return seeds.Next(1, int.MaxValue); }

        /// <summary>
        /// A drop at this enemy level: a part with damage or health also gets a rarity, likelier to be a high one the
        /// higher the level. The same seed and level always give the same part.
        /// </summary>
        public static PartData CreateDrop(PartData definition, int seed, int level)
        {
            RarityTier rarity = WeaponRarity.AppliesTo(definition != null ? definition.Base ?? definition : null)
                ? WeaponRarity.Current.Pick(level, new Random(seed ^ 0x2F6E2B1).NextDouble()) : null;   // its own draw: the stats' draws stay as they were
            return Create(definition, seed, rarity);
        }

        public static PartData Create(PartData definition, int seed, RarityTier rarity = null)
        {
            if (definition == null) return null;
            PartData source = definition.Base ?? definition;   // never roll a roll
            PartData result = source.Copy();
            result.Base = source;
            result.RollSeed = seed;
            result.Rarity = rarity;
            var random = new Random(seed);
            // Unity rolls its stats list in authored order; the order here is fixed, so a seed
            // always gives the same part.
            result.Health          = RollHealth(source.Health, random, rarity);
            result.Speed           = Roll(source.Speed, random);
            result.Damage          = RollDamage(source.Damage, random, rarity);
            result.Magazine        = RollCount(source.Magazine, random);
            result.Ammo            = RollCount(source.Ammo, random);
            result.Reload          = Roll(source.Reload, random);
            result.RangeGolems     = Roll(source.RangeGolems, random);
            Factor(random);   // projectile speed and size were rolled here; they are the Bullet's now. The
            Factor(random);   // two draws stay so a seed still rolls exactly the same part as before.
            result.SplashRadius    = Roll(source.SplashRadius, random);
            result.FireRate        = Roll(source.FireRate, random);
            result.SplashDamage    = RollDamage(source.SplashDamage, random, rarity);
            result.AbilityCooldown = Roll(source.AbilityCooldown, random);
            result.AbilityDuration = Roll(source.AbilityDuration, random);
            result.AbilityPower    = Roll(source.AbilityPower, random);
            return result;
        }

        static double Factor(Random random) { return 1d - Variation + random.NextDouble() * Variation * 2d; }

        static float Roll(float value, Random random)
        {
            double factor = Factor(random);   // drawn for zeros too, so every stat's draw is stable
            if (value == 0f || float.IsNaN(value) || float.IsInfinity(value)) return value;
            return (float)(value * factor);
        }

        // In the rarity's range, or the ordinary one without a rarity. One draw either way.
        static float RollDamage(float value, Random random, RarityTier rarity)
        {
            return rarity == null ? Roll(value, random) : RollBetween(value, random, rarity.DamageFrom, rarity.DamageTo);
        }

        static float RollHealth(float value, Random random, RarityTier rarity)
        {
            return rarity == null ? Roll(value, random) : RollBetween(value, random, rarity.HealthFrom, rarity.HealthTo);
        }

        static float RollBetween(float value, Random random, float a, float b)
        {
            double from = Math.Max(0f, Math.Min(a, b)), to = Math.Max(0f, Math.Max(a, b));
            double factor = from + random.NextDouble() * (to - from);
            if (value == 0f || float.IsNaN(value) || float.IsInfinity(value)) return value;
            return (float)(value * factor);
        }

        static int RollCount(int value, Random random)
        {
            double factor = Factor(random);
            if (value == 0) return value;
            double first = value * (1d - Variation), second = value * (1d + Variation);
            double minimum = Math.Ceiling(Math.Min(first, second)), maximum = Math.Floor(Math.Max(first, second));
            if (minimum > maximum) return value;
            return (int)Math.Max(minimum, Math.Min(maximum, Math.Round(value * factor)));
        }

        /// <summary>"DMG 50 > 53.1 (+6%), RATE ..." - every stat this roll changed, for the log.</summary>
        public static string Describe(PartData rolled)
        {
            PartData b = rolled != null ? rolled.Base : null;
            if (b == null) return rolled != null ? rolled.Name + " (authored stats)" : "";
            var text = new System.Text.StringBuilder(rolled.Name);
            if (rolled.Rarity != null) text.Insert(0, rolled.Rarity.Name.ToUpperInvariant() + " ");
            text.Append(" [seed ").Append(rolled.RollSeed).Append("]");
            Add(text, "HP", b.Health, rolled.Health);
            Add(text, "SPD%", b.Speed, rolled.Speed);
            Add(text, "DMG", b.Damage, rolled.Damage);
            Add(text, "MAG", b.Magazine, rolled.Magazine);
            Add(text, "AMMO", b.Ammo, rolled.Ammo);
            Add(text, "RELOAD", b.Reload, rolled.Reload);
            Add(text, "RANGE", b.RangeGolems, rolled.RangeGolems);
            Add(text, "SPLASH R", b.SplashRadius, rolled.SplashRadius);
            Add(text, "RATE", b.FireRate, rolled.FireRate);
            Add(text, "SPLASH DMG", b.SplashDamage, rolled.SplashDamage);
            Add(text, "ABIL CD", b.AbilityCooldown, rolled.AbilityCooldown);
            Add(text, "ABIL DUR", b.AbilityDuration, rolled.AbilityDuration);
            Add(text, "ABIL PWR", b.AbilityPower, rolled.AbilityPower);
            return text.ToString();
        }

        static void Add(System.Text.StringBuilder text, string label, float from, float to)
        {
            if (from == 0f) return;
            var c = System.Globalization.CultureInfo.InvariantCulture;
            float percent = (to / from - 1f) * 100f;
            text.Append("\n  ").Append(label).Append(' ').Append(from.ToString("0.###", c)).Append(" > ")
                .Append(to.ToString("0.###", c)).Append(" (").Append(percent >= 0f ? "+" : "")
                .Append(percent.ToString("0.0", c)).Append("%)");
        }
    }

    /// <summary>One physical weapon part's live state. Unity: Part (ammo, ReadyAt, reload).</summary>
    public sealed class MechWeapon
    {
        public readonly PartData Def;
        public MechSocket Socket;               // set when equipped
        public string Name { get { return Def.Name; } }
        public string KeyLabel { get { return KeyLabelFor(Socket); } }
        public bool UsesAmmo { get { return Def.Ammo > 0 || Def.Magazine > 0; } }
        public float ShotInterval { get { return Def.FireRate > 0f ? 1f / Def.FireRate : 1f; } }
        public bool RepeatWhileHeld { get { return Socket == MechSocket.ArmL || Socket == MechSocket.ArmR || WeaponMechanic.AnyFiresWhileHeld(Def); } }
        public bool IsMelee { get { return Def.Attack == MechAttackType.Melee; } }

        public int RemainingAmmo { get; private set; }   // total shots left, loaded rounds included
        public int MagazineRounds { get; private set; }  // shots left before the next reload
        float readyAt, readyStartedAt, reloadEndsAt;

        public MechWeapon(PartData def)
        {
            Def = def;
            RemainingAmmo = UsesAmmo ? Math.Max(0, def.Ammo) : 0;
            MagazineRounds = def.Magazine > 0 ? Math.Min(def.Magazine, RemainingAmmo) : RemainingAmmo;
        }

        public static string KeyLabelFor(MechSocket socket)
        {
            switch (socket)
            {
                case MechSocket.ShoulderL: return "Q";
                case MechSocket.ShoulderR: return "E";
                case MechSocket.ArmL:      return "LMB";
                case MechSocket.ArmR:      return "RMB";
                default:                   return string.Empty;
            }
        }

        public float CooldownRemaining(float now) { return Math.Max(0f, readyAt - now); }
        public float CooldownProgress(float now)
        {
            float duration = Math.Max(0f, readyAt - readyStartedAt);
            float remaining = CooldownRemaining(now);
            return remaining <= 0f || duration <= 0f ? 1f : MechMath.Clamp01(1f - remaining / duration);
        }
        public bool IsCoolingDown(float now) { return CooldownRemaining(now) > 0f; }
        public bool IsReloading(float now) { return reloadEndsAt > now; }
        public bool IsEmpty { get { return UsesAmmo && RemainingAmmo <= 0; } }

        /// <summary>
        /// One shot or swing, if ready. A shot uses a round; emptying the magazine with ammo left
        /// starts the reload by itself, and the next shot waits for the interval and the reload.
        /// </summary>
        public bool TryAttack(float now)
        {
            return TryAttack(now, 1);
        }

        public bool TryAttack(float now, int ammunitionCost)
        {
            if (IsCoolingDown(now) || (UsesAmmo && (ammunitionCost < 1 || ammunitionCost > MagazineRounds))) return false;
            readyStartedAt = now;
            readyAt = now + ShotInterval;
            if (!UsesAmmo) return true;
            RemainingAmmo -= ammunitionCost;
            MagazineRounds -= ammunitionCost;
            if (RemainingAmmo <= 0) { reloadEndsAt = 0f; return true; }
            if (MagazineRounds > 0) return true;
            MagazineRounds = Def.Magazine > 0 ? Math.Min(Def.Magazine, RemainingAmmo) : RemainingAmmo;
            if (Def.Magazine <= 0) return true;
            reloadEndsAt = now + Def.Reload;
            readyAt = Math.Max(readyAt, reloadEndsAt);
            return true;
        }

        /// <summary>Replaces the wait after the attack just made (melee: the clip's cancel time instead of 1 / FireRate).</summary>
        public void SetReadyIn(float now, float seconds) { readyStartedAt = now; readyAt = now + Math.Max(0f, seconds); }

        /// <summary>R: refill a partly empty magazine from the reserve (moves rounds, never creates them).</summary>
        public bool TryReload(float now)
        {
            if (!UsesAmmo || IsReloading(now)) return false;
            int loaded = Math.Min(Def.Magazine, RemainingAmmo);
            if (Def.Magazine <= 0 || MagazineRounds >= loaded) return false;
            MagazineRounds = loaded;
            readyStartedAt = now;
            reloadEndsAt = now + Def.Reload;
            readyAt = Math.Max(readyAt, reloadEndsAt);
            return true;
        }

        /// <summary>
        /// Zoo respawn: ready to fire again with a full magazine and reserve - no cooldown or
        /// reload left running. The part keeps its identity and socket.
        /// </summary>
        public void Rearm()
        {
            readyAt = readyStartedAt = reloadEndsAt = 0f;
            RemainingAmmo = UsesAmmo ? Math.Max(0, Def.Ammo) : 0;
            MagazineRounds = Def.Magazine > 0 ? Math.Min(Def.Magazine, RemainingAmmo) : RemainingAmmo;
        }

        /// <summary>
        /// Enemies, whose ammo never runs out: a full reserve again after its last round, and the reload
        /// starts now. TryAttack starts none for the last round, because a player's weapon is empty then.
        /// </summary>
        public void RefillAndReload(float now)
        {
            float ready = Math.Max(readyAt, now + Def.Reload);   // the shot just fired still has its interval
            Rearm();                                             // clears all three times
            readyStartedAt = now;
            reloadEndsAt = now + Def.Reload;
            readyAt = ready;
        }

        /// <summary>"[in the magazine / left in total]", or N/A without ammo. Unity: WeaponsHudPod.AmmoText.</summary>
        public string AmmoText { get { return UsesAmmo ? MagazineRounds + " / " + RemainingAmmo : "N/A"; } }
    }

    /// <summary>A head / torso / legs part's ability cooldown. Unity: PartAbilityCooldown.</summary>
    public sealed class MechAbility
    {
        public readonly PartData Def;
        public MechSocket Socket;
        public string Name { get { return Def.Name; } }
        public string KeyLabel { get { return KeyLabelFor(Socket); } }
        public float Cooldown { get { return Math.Max(0f, Def.AbilityCooldown); } }
        public MechAbilityKind Kind { get { return Def.Ability; } }
        public float Power { get { return Math.Max(0f, Def.AbilityPower); } }
        float readyAt, duration, activeUntil;

        public MechAbility(PartData def, MechSocket socket) { Def = def; Socket = socket; }

        public static string KeyLabelFor(MechSocket socket)
        {
            return socket == MechSocket.Head ? "Tab" : socket == MechSocket.Torso ? "Ctrl" : socket == MechSocket.Legs ? "Spc" : string.Empty;
        }

        /// <summary>Seconds until it can be used again (for a CooldownAfterEffect part, the effect's rest included).</summary>
        public float Remaining(float now) { return Math.Max(0f, readyAt - now); }
        public bool IsCoolingDown(float now) { return Remaining(now) > 0f; }
        public float Progress(float now) { return duration > 0f ? MechMath.Clamp01(1f - Remaining(now) / duration) : 1f; }

        /// <summary>Its effect is running (Heal, Damage Amp, Dome ...). Always false for an instant ability.</summary>
        public bool IsActive(float now) { return now < activeUntil; }

        /// <summary>Seconds left of the running effect, 0 when none runs.</summary>
        public float ActiveRemaining(float now) { return Math.Max(0f, activeUntil - now); }

        /// <summary>The cooldown starts when the effect ends (PartData.CooldownAfterEffect).</summary>
        public bool CooldownAfterEffect { get { return Def.CooldownAfterEffect; } }

        /// <summary>The effect runs and its cooldown has not started yet: the HUD greys the pod out, no countdown.</summary>
        public bool IsWaitingForEffect(float now) { return CooldownAfterEffect && IsActive(now); }

        /// <summary>
        /// Starts the effect window. Unity's parts start the cooldown with it (it runs while the
        /// effect lasts); a CooldownAfterEffect part starts it when the effect ends. Refused while
        /// either is still running.
        /// </summary>
        public bool ConfirmActivation(float now)
        {
            if (IsCoolingDown(now) || IsActive(now)) return false;
            activeUntil = now + Math.Max(0f, Def.AbilityDuration);
            duration = Cooldown;
            readyAt = (CooldownAfterEffect ? activeUntil : now) + Cooldown;
            return true;
        }

        /// <summary>
        /// Stops a running effect now (the mech died). A CooldownAfterEffect part's cooldown starts
        /// from here instead of from the planned end.
        /// </summary>
        public void EndEffect(float now)
        {
            if (!IsActive(now)) return;
            if (CooldownAfterEffect) readyAt = now + Cooldown;
            activeUntil = now;
        }

        /// <summary>Zoo respawn: ends a running effect (Heal, Damage Amp) and clears the cooldown.</summary>
        public void Reset()
        {
            readyAt = duration = activeUntil = 0f;
        }
    }

    /// <summary>Socket groups, in HUD order. The starting parts are MechPlayer's start* fields.</summary>
    public static class MechLoadout
    {
        public static readonly MechSocket[] WeaponSockets = { MechSocket.ShoulderL, MechSocket.ShoulderR, MechSocket.ArmL, MechSocket.ArmR };
        public static readonly MechSocket[] AbilitySockets = { MechSocket.Head, MechSocket.Torso, MechSocket.Legs };
    }
}
