/*************************************************************************
* \file:         ButtonContrast.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          14 December 2026
* \version       1.0
* \brief         Keeps a button's text readable while it is hovered or
*                pressed: dark brown then, its own colour otherwise.
*
* \details
*    The options menu's buttons turn light grey while hovered or pressed
*    (their UIButton colours), and their white text is hard to read on that.
*    A page lists its buttons once (Add) and calls Update every frame it is
*    shown. KeyBindOptions (the key buttons, Invert Y, Reset) and
*    GraphicsOptions (Apply, Revert) share it.
*
*    Unity's way is the Button's Highlighted / Pressed colour. Here that is
*    OptionsCanvas.cprefab plus its copies in the 5 player scenes, so a
*    script does it instead and no scene changes.
*
*    A plain class, not a script: an entity holds only one script, and this
*    belongs to the page's own script.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class ButtonContrast
    {
        /// <summary>The menu's dark brown, for text on a hovered or pressed button.</summary>
        public static readonly Color DarkText = new Color(0.23f, 0.10f, 0.03f);

        // A button's text and the colour it has in the scene (its normal colour).
        sealed class Tinted
        {
            public UIButton Button;
            public UIText Label;
            public Color Normal;
        }
        readonly List<Tinted> tinted = new List<Tinted>();

        /// <summary>
        /// Darken label while button is hovered or pressed. The label's colour now is the one it
        /// goes back to, so call this in OnCreate, before anything recolours it. A missing button
        /// or label (a field not assigned in the scene) is skipped.
        /// </summary>
        public void Add(UIButton button, UIText label)
        {
            if (button == null || label == null) return;
            tinted.Add(new Tinted { Button = button, Label = label, Normal = label.Color });
        }

        /// <summary>Every frame the page is shown: sets each label's colour from its button's state.</summary>
        public void Update()
        {
            foreach (Tinted t in tinted)
            {
                UIState state = t.Button.State;
                t.Label.Color = state == UIState.Hovered || state == UIState.Pressed ? DarkText : t.Normal;
            }
        }
    }
}
