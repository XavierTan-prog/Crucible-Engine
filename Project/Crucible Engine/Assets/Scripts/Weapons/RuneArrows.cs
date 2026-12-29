/*************************************************************************
* \file:         RuneArrows.cs
* \date          29 December 2026
* \version       1.1
* \brief         The arrows of the golem screen: from a rune slot to what its
*                rune works on. RuneScreen.cs says which ones there are.
*
* \details
*    An arrow that does something now has the rune's colour, and small
*    chevrons move along it. One that does nothing (no rune in the slot, or
*    no weapon at the end) is grey and still. A faint one is still as well,
*    so only the arrows that matter move.
*
*    An arrow is a copy of Rune Link.cprefab. Its root is as long as the way
*    and turned; the pieces inside stretch or stay at the tip by their
*    anchors, so how thick and how large they are is the prefab's:
*
*        Link Back, Link Head Back    the dark edge
*        Link Line, Link Head         in the colour
*        Link Chevron 1, 2, 3         moved from here
*
*    Moving pieces and not a moving texture: UI images do not tile.
*
* \history
*    -v1.0 First version.
*    -v1.1 Faint arrows.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class RuneArrows
    {
        sealed class Arrow
        {
            public Entity Root;
            public UIRect Rect;
            public UIRect[] Parts;        // what is larger on a thick arrow
            public Vector2[] Sizes;       // their size in the prefab
            public UIImage[] Images;
            public Color[] Colours;       // theirs in the prefab: the dark edge keeps it
            public UIRect[] Chevrons;
            public UIImage[] ChevronImages;
            public float Length;
            public int Moving;            // chevrons in use, 0 = it stands still
        }

        const int ChevronCount = 3;
        const float ChevronRoom = 34f;    // pixels of arrow for each chevron: short arrows get fewer
        static readonly Color Still = new Color(0.66f, 0.71f, 0.69f, 0.42f);
        static readonly string[] PartNames = { "Link Back", "Link Line", "Link Head Back", "Link Head" };   // the uneven ones get the rune's colour
        const int Head = 3;               // in PartNames

        readonly Entity parent;
        readonly float speed, thickSize;
        readonly List<Arrow> arrows = new List<Arrow>();
        int used;

        /// <summary>speed: of the chevrons, pixels a second. thickSize: how much larger a thick arrow is.</summary>
        public RuneArrows(Entity parent, float speed, float thickSize)
        {
            this.parent = parent;
            this.speed = speed;
            this.thickSize = thickSize;
        }

        /// <summary>The prefab has what an arrow needs.</summary>
        public bool Works { get { return At(0) != null; } }

        /// <summary>Starts over: Add each arrow after this, then End.</summary>
        public void Begin() { used = 0; }

        /// <summary>alpha: 1, or less for one that steps back behind the others.</summary>
        public void Add(Vector2 from, Vector2 to, Color colour, bool live, bool thick, float alpha)
        {
            Arrow arrow = At(used);
            if (arrow == null) return;
            used++;
            Vector2 way = to - from;
            arrow.Length = way.Length;
            arrow.Rect.Position = from;   // the prefab's pivot is the arrow's start
            arrow.Rect.Size = new Vector2(way.Length, arrow.Rect.Size.Y);
            arrow.Rect.Rotation = (float)(-Math.Atan2(way.Y, way.X) * 180.0 / Math.PI);   // counter-clockwise, and y is down
            for (int i = 0; i < arrow.Parts.Length; i++)
            {
                if (arrow.Parts[i] == null) continue;
                Vector2 size = arrow.Sizes[i];
                float larger = thick ? thickSize : 1f;
                // The first two stretch along the arrow: their width is what they leave free at the tip.
                arrow.Parts[i].Size = new Vector2(i < 2 ? size.X : size.X * larger, size.Y * larger);
            }
            for (int i = 0; i < arrow.Images.Length; i++)
            {
                if (arrow.Images[i] == null) continue;
                Color shown = i % 2 == 0 ? arrow.Colours[i] : live ? colour : Still;
                arrow.Images[i].Color = new Color(shown.R, shown.G, shown.B, shown.A * alpha);
            }
            arrow.Moving = live && alpha >= 1f ? Math.Max(1, Math.Min(ChevronCount, (int)(way.Length / ChevronRoom))) : 0;
            for (int i = 0; i < ChevronCount; i++)
                if (arrow.Chevrons[i] != null) arrow.Chevrons[i].Entity.SetEnabled<UIRect>(i < arrow.Moving);
            arrow.Root.SetEnabled<UIRect>(true);
        }

        public void End()
        {
            for (int i = used; i < arrows.Count; i++) arrows[i].Root.SetEnabled<UIRect>(false);
        }

        /// <summary>Once a frame while the screen is open.</summary>
        public void Move()
        {
            for (int a = 0; a < used; a++)
            {
                Arrow arrow = arrows[a];
                float way = arrow.Length - (arrow.Parts[Head] != null ? arrow.Parts[Head].Size.X : 0f);   // the chevrons stop before the tip
                if (arrow.Moving == 0 || way <= 1f) continue;
                for (int i = 0; i < arrow.Moving; i++)
                {
                    if (arrow.Chevrons[i] == null) continue;
                    float along = (Time.ElapsedTime * speed / way + (float)i / arrow.Moving) % 1f;
                    arrow.Chevrons[i].Position = new Vector2(way * along, 0f);
                    // Faded in and out, or they would pop up at one end and vanish at the other.
                    if (arrow.ChevronImages[i] != null) arrow.ChevronImages[i].Color = new Color(1f, 1f, 1f, MechMath.Clamp01(4f * Math.Min(along, 1f - along)));
                }
            }
        }

        // Made when it is needed and then kept. null if the prefab is missing or broken.
        Arrow At(int index)
        {
            while (arrows.Count <= index)
            {
                Entity root = parent != null && RuneRules.Current.Link != null ? RuneRules.Current.Link.Instantiate(parent) : null;
                UIRect rect = root != null ? root.GetComponent<UIRect>() : null;
                if (rect == null) return null;
                var arrow = new Arrow
                {
                    Root = root, Rect = rect,
                    Parts = new UIRect[PartNames.Length], Sizes = new Vector2[PartNames.Length],
                    Images = new UIImage[PartNames.Length], Colours = new Color[PartNames.Length],
                    Chevrons = new UIRect[ChevronCount], ChevronImages = new UIImage[ChevronCount]
                };
                for (int i = 0; i < PartNames.Length; i++)
                {
                    arrow.Parts[i] = RuneHud.Piece<UIRect>(root, PartNames[i]);
                    if (arrow.Parts[i] != null) arrow.Sizes[i] = arrow.Parts[i].Size;
                    arrow.Images[i] = RuneHud.Piece<UIImage>(root, PartNames[i]);
                    if (arrow.Images[i] != null) arrow.Colours[i] = arrow.Images[i].Color;
                }
                for (int i = 0; i < ChevronCount; i++)
                {
                    arrow.Chevrons[i] = RuneHud.Piece<UIRect>(root, "Link Chevron " + (i + 1));
                    arrow.ChevronImages[i] = RuneHud.Piece<UIImage>(root, "Link Chevron " + (i + 1));
                }
                root.SetEnabled<UIRect>(false);
                arrows.Add(arrow);
            }
            return arrows[index];
        }
    }
}
