/*************************************************************************
* \file:         RuneCard.cs
* \date          27 December 2026
* \version       1.0
* \brief         How runes are shown on the part swap cards, as one data
*                asset: Assets/Data/Rune Card.asset.
*
* \details
*    Double-click the asset in the Editor to change it. With the asset gone
*    there is no strip, and the cards look as they did without runes.
*
*    The strip is a prefab of its own, and named here rather than on the
*    cards: a new field or child on a card only reaches the game once every
*    scene with a copy of it is opened and saved again.
*
*    What the strip says is in MechPlayer.RuneCards.cs. The colour of a
*    rune's name comes from the rune itself (WeaponEffect.TrailColor).
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public sealed class RuneCard : ScriptableObject
    {
        [Tooltip("The strip on top of a swap card (Prefabs/UI/Rune Strip). Empty = no runes on the cards")] public Prefab Strip;
        [Tooltip("A rune the swap gives")] public Color Gained = new Color(0.45f, 1f, 0.45f);
        [Tooltip("A rune the swap takes away")] public Color Lost = new Color(1f, 0.45f, 0.4f);
        [Tooltip("The words for a weapon without a rune")] public Color None = new Color(0.62f, 0.65f, 0.72f);

        // ---------------------------------------------------------------- the one asset

        const string Path = "Data/Rune Card.asset";
        static RuneCard current;
        static int loadedAt;

        /// <summary>The asset, or one without a strip if it is missing. Loaded again at each Play.</summary>
        public static RuneCard Current
        {
            get
            {
                if (current == null || loadedAt != Generation)
                {
                    loadedAt = Generation;
                    current = Load<RuneCard>(Path) ?? new RuneCard();
                }
                return current;
            }
        }
    }
}
