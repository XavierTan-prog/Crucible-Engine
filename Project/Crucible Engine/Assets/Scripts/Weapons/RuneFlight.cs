/*************************************************************************
* \file:         RuneFlight.cs
* \date          29 December 2026
* \version       1.0
* \brief         The icons that fly from a rune on the ground to the weapon
*                boxes when it is taken. RuneHud.cs owns it.
*
* \details
*    A taken rune flies as one icon to each weapon that gets it, or to its
*    place in the row at the lower left if it is on no weapon. The boxes
*    show the rune only when it has arrived (Flying), and then light up. The
*    curve is the one of the orb of a level up (LevelReady.cs).
*
*    The icons go in Flight, an empty piece of Rune HUD.cprefab. All places
*    are pixels of the 1920 x 1080 canvas from its top left corner. On a
*    wider or higher screen the canvas grows to that side.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class RuneFlight
    {
        sealed class Flight
        {
            public Entity Root;
            public UIRect Rect;
            public Vector2 To, Size;
            public Action Landed;
        }

        const float GrowSeconds = 0.2f, GrownSize = 1.5f;                // it shows itself over the rune first
        const float BendAlong = 0.575f, BendUp = -136f, SlowStart = 2.1f;   // LevelReady's curve

        readonly Entity flightRoot;
        readonly float seconds;
        readonly List<Flight> flights = new List<Flight>();

        Vector2 from;
        float time;

        /// <summary>seconds: of a flight.</summary>
        public RuneFlight(Entity hud, float seconds)
        {
            flightRoot = hud.FindChild("Flight");
            this.seconds = Math.Max(0.05f, seconds);
        }

        /// <summary>Screen pixels for one pixel of the canvas (UI::CanvasScale).</summary>
        public static float Scale { get { Vector2 screen = Camera.ScreenSize; return Math.Max(0.01f, Math.Min(screen.X / 1920f, screen.Y / 1080f)); } }

        /// <summary>Icons are on their way.</summary>
        public bool Flying { get { return flights.Count > 0; } }

        /// <summary>The next flight starts at this place in the world.</summary>
        public void Start(Vector3 position)
        {
            Stop();
            time = 0f;
            Vector2 screen = Vector2.Zero;
            Camera camera = Camera.Main;
            if (camera == null || !camera.WorldToScreenPoint(position, out screen)) screen = Camera.ScreenSize * 0.5f;
            from = screen * (1f / Scale);
        }

        /// <summary>One icon that flies to the middle of this piece. landed is called when it is there, at once if it can't fly.</summary>
        public void Send(WeaponEffect rune, UIRect target, Action landed)
        {
            Vector2 min, max;
            Entity root = null;
            if (flightRoot != null && RuneRules.Current.Icon != null && target != null && target.GetScreenRect(out min, out max))
            {
                root = RuneRules.Current.Icon.Instantiate(flightRoot);
                UIRect rect = root != null ? root.GetComponent<UIRect>() : null;
                if (rect != null)
                {
                    RuneIcons.Paint(RuneHud.Piece<UIImage>(root, "Icon Picture"), rune);
                    Entity empty = root.FindChild("Icon Empty");
                    if (empty != null) empty.SetEnabled<UIRect>(false);
                    var flight = new Flight { Root = root, Rect = rect, To = (min + max) * (0.5f / Scale), Size = rect.Size, Landed = landed };
                    rect.Position = from;
                    rect.Size = Vector2.Zero;
                    flights.Add(flight);
                    return;
                }
            }
            if (landed != null) landed();
        }

        /// <summary>Once a frame.</summary>
        public void Fly(float deltaTime)
        {
            if (flights.Count == 0) return;
            time += deltaTime;
            float grown = MechMath.SmoothStep01(time / GrowSeconds), part = MechMath.Clamp01((time - GrowSeconds) / seconds);
            float t = (float)Math.Pow(part, SlowStart);
            foreach (Flight flight in flights)
            {
                var bend = new Vector2(from.X + (flight.To.X - from.X) * BendAlong, Math.Min(from.Y, flight.To.Y) + BendUp);
                flight.Rect.Position = from * ((1f - t) * (1f - t)) + bend * (2f * t * (1f - t)) + flight.To * (t * t);
                flight.Rect.Size = flight.Size * (grown * MechMath.Lerp(GrownSize, 1f, t));
            }
            if (part >= 1f) Stop();   // all fly equally long
        }

        /// <summary>Whatever still flies is there at once: a menu, or the golem screen.</summary>
        public void Stop()
        {
            if (flights.Count == 0) return;
            var over = new List<Flight>(flights);
            flights.Clear();   // first: what is called next may ask for Flying
            foreach (Flight flight in over)
            {
                if (flight.Root.IsAlive) Entity.Destroy(flight.Root);
                if (flight.Landed != null) flight.Landed();
            }
        }
    }
}
