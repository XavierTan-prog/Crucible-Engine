/*************************************************************************
* \file:         GolemRuneSlot.cs
* \date          27 December 2026
* \version       1.0
* \brief         The settings of the golem's own rune slot, as one data
*                asset: Assets/Data/Golem Rune Slot.asset.
*
* \details
*    Double-click the asset in the Editor to change it. With the asset gone
*    the slot still works, but it has no line on the screen and no rune
*    stone drops.
*
*    The line is a prefab of its own, put into the level display while
*    playing (MechPlayer.RuneSlot.cs), so the display's prefab and the
*    scenes stay as they are.
*
*    Which rune is in the slot is in PlayerProgress.RuneSlot.cs. The colour
*    of its name comes from the rune itself (WeaponEffect.TrailColor).
*
*    The rune stones are in MechPlayer.RuneStones.cs. How long the key is
*    held for one is the scrap time in Level Rules (ScrapHoldSeconds).
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public sealed class GolemRuneSlot : ScriptableObject
    {
        [Header("Display")]
        [Tooltip("The line over the passives (Prefabs/UI/Rune Slot). Empty = none")] public Prefab Hud;
        [Tooltip("The line while the slot is empty")] public Color Empty = new Color(0.62f, 0.65f, 0.72f);

        [Header("Rune stones")]
        [Tooltip("What a golem leaves (Prefabs/VFX/Rune Stone). Empty = none drop")] public Prefab Stone;
        [Min(0f)] [Tooltip("How many of the elites leave one, %")] public float ElitePercent = 50f;
        [Min(0f)] [Tooltip("How many of the other golems leave one, %. Which rune: the weights in Rune Drops")] public float OtherPercent = 1f;
        [Min(1)] [Tooltip("With this many on the ground, a new one takes the oldest away")] public int MostStones = 6;
        [Min(0.1f)] [Tooltip("How near the mech has to be to take one, metres on the ground")] public float TakeRange = 2.5f;
        [Min(0f)] [Tooltip("How far a stone floats over the ground, metres")] public float StoneHeight = 1.1f;
        [Tooltip("Played when a stone's rune goes into the slot. Empty = silent")] public AudioClip TakeSound;

        // ---------------------------------------------------------------- the one asset

        const string Path = "Data/Golem Rune Slot.asset";
        static GolemRuneSlot current;
        static int loadedAt;

        /// <summary>The asset, or one without a line and stones if it is missing. Loaded again at each Play.</summary>
        public static GolemRuneSlot Current
        {
            get
            {
                if (current == null || loadedAt != Generation)
                {
                    loadedAt = Generation;
                    current = Load<GolemRuneSlot>(Path) ?? new GolemRuneSlot();
                }
                return current;
            }
        }
    }
}
