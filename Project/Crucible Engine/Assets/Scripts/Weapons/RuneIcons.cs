/*************************************************************************
* \file:         RuneIcons.cs
* \date          29 December 2026
* \version       1.0
* \brief         A row of small rune icons that fills one rect of a prefab.
*                Used on the weapon boxes, in the row at the lower left and
*                on the weapons of the golem screen.
*
* \details
*    The rect in the prefab decides everything: its height is the size of an
*    icon, and the icons start at its left edge. When there are more than
*    fit in its width they move closer together. The icons themselves are
*    copies of Rune Icon.cprefab:
*
*        Icon Back      a dark disc
*        Icon Picture   the rune's picture in its colour (Rune Rules)
*        Icon Empty     dashes, for a slot without a rune
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class RuneIcons
    {
        sealed class Icon
        {
            public Entity Root, Picture, Empty;
            public UIRect Rect;
            public UIImage Image;
        }

        readonly Entity area;
        readonly UIRect rect;
        readonly float gap;
        readonly List<Icon> icons = new List<Icon>();

        /// <summary>area: the rect to fill. gap: pixels between two icons.</summary>
        public RuneIcons(Entity area, float gap)
        {
            this.area = area;
            this.gap = gap;
            rect = area != null ? area.GetComponent<UIRect>() : null;
        }

        /// <summary>One icon for each entry, null is an empty slot. Call it when they change, not every frame.</summary>
        public void Show(IList<WeaponEffect> runes)
        {
            if (rect == null || RuneRules.Current.Icon == null) return;
            float size = rect.Size.Y, step = size + gap;
            if (runes.Count > 1) step = Math.Min(step, (rect.Size.X - size) / (runes.Count - 1));
            for (int i = 0; i < runes.Count; i++)
            {
                Icon icon = At(i);
                if (icon == null) return;
                icon.Rect.Position = new Vector2(size * 0.5f + step * i, size * 0.5f);
                icon.Rect.Size = new Vector2(size, size);
                WeaponEffect rune = runes[i];
                if (icon.Picture != null) icon.Picture.SetEnabled<UIRect>(rune != null);
                if (icon.Empty != null) icon.Empty.SetEnabled<UIRect>(rune == null);
                if (rune != null) Paint(icon.Image, rune);
                icon.Root.SetEnabled<UIRect>(true);
            }
            for (int i = runes.Count; i < icons.Count; i++) icons[i].Root.SetEnabled<UIRect>(false);
        }

        /// <summary>The rune's picture in its colour. A rune without a picture is a square in that colour.</summary>
        public static void Paint(UIImage image, WeaponEffect rune, float alpha = 1f)
        {
            if (image == null) return;
            RuneLook look = RuneRules.Current.LookOf(rune);
            image.Texture = look.Icon;
            image.Color = new Color(look.Colour.R, look.Colour.G, look.Colour.B, alpha);
        }

        // Made when it is needed and then kept. null if the prefab is broken.
        Icon At(int index)
        {
            while (icons.Count <= index)
            {
                Entity root = RuneRules.Current.Icon.Instantiate(area);
                UIRect place = root != null ? root.GetComponent<UIRect>() : null;
                if (place == null) return null;
                Entity picture = root.FindChild("Icon Picture");
                icons.Add(new Icon { Root = root, Rect = place, Picture = picture, Empty = root.FindChild("Icon Empty"), Image = picture != null ? picture.GetComponent<UIImage>() : null });
            }
            return icons[index];
        }
    }
}
