/*************************************************************************
* \file:         GolemRuneSlot.cs
* \date          27 December 2026
* \version       1.0
* \brief         The settings of the golem's own rune slot, as one data
*                asset: Assets/Data/Golem Rune Slot.asset.
*
* \details
*    Double-click the asset in the Editor to change it. With the asset gone
*    the slot still works, only its line on the screen is missing.
*
*    The line is a prefab of its own, put into the level display while
*    playing (MechPlayer.RuneSlot.cs), so the display's prefab and the
*    scenes stay as they are.
*
*    Which rune is in the slot is in PlayerProgress.RuneSlot.cs. The colour
*    of its name comes from the rune itself (WeaponEffect.TrailColor).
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

        // ---------------------------------------------------------------- the one asset

        const string Path = "Data/Golem Rune Slot.asset";
        static GolemRuneSlot current;
        static int loadedAt;

        /// <summary>The asset, or one without a line if it is missing. Loaded again at each Play.</summary>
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
