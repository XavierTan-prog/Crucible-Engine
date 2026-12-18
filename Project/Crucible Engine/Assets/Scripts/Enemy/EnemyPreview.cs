/*************************************************************************
* \file:         EnemyPreview.cs
* \brief         The live preview of an EnemyData asset in the Editor's Data
*                Asset window (drawn with Crucible.Preview).
*
* \details
*    Double-click an enemy asset: the enemy stands on a grid and the player
*    walks in and out in front of it, swaying side to side, so every move
*    gets its turn. The enemy turns to face the player and uses its moves by
*    the game's own rules: range, facing, cooldown and weight.
*      - Each move has its own colour: rings on the ground at its Min and
*        Max Range, and a ball above the enemy while it plays.
*      - The wind-up shows the warning (a hit box, a line to the aim, a
*        circle). The release shows what the attack does: a swing flashes
*        its box, a shot fires the real Bullet, a charge or leap sends a
*        ghost of the enemy along its path, a slam flashes its circle, a
*        teleport flashes where it would appear, a summon marks where its
*        enemies appear, a shield shows a bubble. A combo plays its steps in
*        turn. A hit flashes on the player.
*      - The bar above the enemy is its health (the Preview tab sets it, or
*        lets it run down), coloured by phase, with a mark at each phase's
*        threshold. Entering a phase flashes, plays its pause and then its
*        Opening.
*    The enemy itself stays where it is (a charge, leap or teleport moves a
*    ghost). Edits show at once, before saving. The models are the Bullet
*    preview's (Data/Bullets/Preview Stage.asset).
*
*    A new attack type draws itself by overriding EnemyAttack.PreviewWindup
*    and PreviewRelease with the AttackPreview calls below.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>
    /// What an attack can show in the enemy preview (EnemyAttack.PreviewWindup / PreviewRelease). The
    /// enemy stands at Origin facing Facing; the player is at Player.
    /// </summary>
    public sealed class AttackPreview
    {
        readonly EnemyPreview owner;
        internal AttackPreview(EnemyPreview owner) { this.owner = owner; }

        /// <summary>The enemy's weapon (EnemyData.Weapon), or null.</summary>
        public PartData Weapon { get; internal set; }
        public Vector3 Origin { get { return Vector3.Zero; } }
        /// <summary>Which way the attack faces (fixed as its wind-up began).</summary>
        public Vector3 Facing { get; internal set; }
        /// <summary>The player's feet, now.</summary>
        public Vector3 Player { get; internal set; }
        /// <summary>Where a shot aims (the player's chest as the wind-up began).</summary>
        public Vector3 Aim { get; internal set; }
        /// <summary>The player's feet as the wind-up began (a circle at the target sits there).</summary>
        public Vector3 PlayerAtStart { get; internal set; }
        /// <summary>0 to 1 through the wind-up.</summary>
        public float Windup { get; internal set; }
        /// <summary>The move's colour.</summary>
        public Color Colour { get; internal set; }

        Color WarnColour { get { return new Color(1f, .45f + .3f * (1f - Windup), .1f, 1f); } }

        // ---- the wind-up

        /// <summary>The usual warning of a shape: its box, a line to the aim, or its circle.</summary>
        public void Warn(AttackShape shape)
        {
            if (shape.Warning == AttackWarning.None) return;
            if (shape.Warning == AttackWarning.Circle) { WarnCircle(shape.CircleAtTarget, shape.CircleRadius); return; }
            if (shape.Melee) EnemyPreview.Box(Origin, Facing, shape.Reach * Windup, shape.Width, WarnColour);
            else Preview.Line(Vector3.Up * EnemyPreview.MuzzleHeight + Facing * 0.8f, Aim, WarnColour);
        }

        /// <summary>A circle on the ground: at the player's feet (as the wind-up began) or round the enemy.</summary>
        public void WarnCircle(bool atTarget, float radius)
        {
            Vector3 centre = atTarget ? PlayerAtStart : Origin;
            EnemyPreview.Ring(centre, radius, WarnColour, 0.06f);
            EnemyPreview.Ring(centre, radius * Windup, WarnColour, 0.07f);
        }

        // ---- the release

        /// <summary>A pulse in front of the enemy (an attack with nothing better to show).</summary>
        public void Pulse() { owner.AddMark(Facing * 2f + Vector3.Up, 0.5f, 4f, 0.4f, Colour); }

        /// <summary>A swing: its box flashes; the player inside it is hit.</summary>
        public void HitBox(float reach, float width)
        {
            owner.AddBox(Facing, reach, width, Colour);
            Vector3 offset = new Vector3(Player.X, 0f, Player.Z);
            float ahead = Vector3.Dot(offset, Facing), across = Vector3.Dot(offset, Volley.Right(Facing));
            if (ahead >= 0f && ahead <= reach && Math.Abs(across) <= width * 0.5f) owner.HitPlayer();
        }

        /// <summary>A shot of this Bullet (its whole pattern) from the muzzle at the aim.</summary>
        public void Fire(Bullet bullet) { owner.FireBullet(bullet); }

        // ---- the weapon's pace, as in the game (Enemy.WeaponReadyIn / StartFiring): its Fire Rate,
        // Magazine and Reload through a MechWeapon on the preview's own clock.

        MechWeapon gun;
        PartData gunPart;
        Bullet streamBullet;
        bool streaming;

        MechWeapon Gun
        {
            get
            {
                if (gun == null || !ReferenceEquals(gunPart, Weapon))
                {
                    gunPart = Weapon;
                    gun = new MechWeapon(Weapon != null && Weapon.Attack != MechAttackType.Melee ? Weapon
                                         : Weapon != null ? MeleeGun(Weapon) : new PartData { Attack = MechAttackType.Projectile });
                }
                return gun;
            }
        }

        // A melee weapon firing a Bullet: its fire rate, no magazine (as the game's copy of it).
        static PartData MeleeGun(PartData weapon)
        {
            PartData part = weapon.Copy();
            part.Attack = MechAttackType.Projectile;
            part.Magazine = 0;
            part.Ammo = 0;
            return part;
        }

        /// <summary>Seconds until the weapon is ready (ranged: its Fire Rate and reload; melee: its Fire Rate).</summary>
        public float WeaponReadyIn(bool ranged)
        {
            if (!ranged && (Weapon == null || Weapon.Attack != MechAttackType.Melee)) return 0f;
            return Gun.CooldownRemaining(owner.Now);
        }

        /// <summary>Reloading: how far through (0 to 1); -1 when it isn't.</summary>
        public float ReloadProgress { get { return gun != null && gun.IsReloading(owner.Now) ? gun.CooldownProgress(owner.Now) : -1f; } }

        /// <summary>Pulls the trigger of the weapon with this Bullet: a magazine weapon keeps firing (aimed at the player each shot) until it is empty, then reloads.</summary>
        public void FireWeapon(Bullet bullet)
        {
            streamBullet = bullet;
            streaming = Round();
        }

        /// <summary>A melee swing was made: the next waits for the weapon's Fire Rate.</summary>
        public void PaceSwing() { if (Weapon != null && Weapon.Attack == MechAttackType.Melee) Gun.TryAttack(owner.Now); }

        /// <summary>The weapon is still firing its magazine.</summary>
        public bool Streaming { get { return streaming; } }

        bool Round()
        {
            MechWeapon g = Gun;
            float now = owner.Now;
            if (g.IsEmpty) { g.Rearm(); g.SetReadyIn(now, g.Def.Reload); }
            if (!g.TryAttack(now, WeaponMechanic.AmmoFor(g, WeaponMechanic.ShotsFor(g)))) return false;
            owner.FireBullet(streamBullet);
            return true;
        }

        internal void TickStream(float dt)
        {
            if (!streaming) return;
            MechWeapon g = Gun;
            float now = owner.Now;
            if (!g.UsesAmmo || g.Def.Magazine <= 1 || g.IsReloading(now)) { streaming = false; return; }
            if (!g.IsCoolingDown(now))
            {
                Aim = Player + Vector3.Up * EnemyPreview.AimHeight;
                Round();
            }
            streaming = !g.IsReloading(now);
        }

        internal void StopStream() { streaming = false; streamBullet = null; }

        /// <summary>A circle of damage lands: at the player's feet (as the wind-up began) or round the enemy.</summary>
        public void Circle(bool atTarget, float radius) { owner.LandCircle(atTarget ? PlayerAtStart : Origin, radius, Colour); }

        /// <summary>A ghost of the enemy dashes `length` metres along Facing in `seconds`; it hits the player it runs into.</summary>
        public void Dash(float length, float seconds, float hitRadius, float height, float landingRadius)
        {
            owner.AddGhost(Origin, Origin + Facing * length, seconds, height, hitRadius, landingRadius, Colour);
        }

        /// <summary>A ghost of the enemy jumps to `stopShort` metres before the player and lands with a slam.</summary>
        public void Leap(float stopShort, float seconds, float height, float landingRadius)
        {
            Vector3 to = new Vector3(PlayerAtStart.X, 0f, PlayerAtStart.Z);
            float distance = Math.Max(0f, to.Length - stopShort);
            Vector3 heading = to.Length > 0.01f ? to.Normalized : Facing;
            owner.AddGhost(Origin, heading * distance, seconds, height, 0f, landingRadius, Colour);
        }

        /// <summary>Where a teleport would put the enemy: a flash there and where it left.</summary>
        public void Teleport(TeleportPlace place, float distance)
        {
            Vector3 player = new Vector3(Player.X, 0f, Player.Z);
            Vector3 toEnemy = player.Length > 0.01f ? (Vector3.Zero - player).Normalized : Vector3.Zero - Facing;
            Vector3 facing = toEnemy;   // the stand-in player faces the enemy
            Vector3 at;
            switch (place)
            {
                case TeleportPlace.BehindTarget: at = player - facing * distance; break;
                case TeleportPlace.InFrontOfTarget: at = player + facing * distance; break;
                case TeleportPlace.BesideTarget: at = player + Volley.Right(facing) * distance; break;
                default: at = toEnemy * distance; break;
            }
            owner.AddMark(Vector3.Up, 0.6f, 3f, 0.5f, Colour);
            owner.AddMark(at + Vector3.Up, 0.9f, 0f, 1.2f, Colour);
            owner.Teleports++;
        }

        /// <summary>Markers where summoned enemies would appear, round the enemy.</summary>
        public void Spawn(int count, float radius)
        {
            for (int i = 0; i < count; i++)
            {
                double angle = i * Math.PI * 2.0 / Math.Max(1, count);
                owner.AddMark(new Vector3((float)Math.Cos(angle) * radius, 0.6f, (float)Math.Sin(angle) * radius), 0.5f, 0f, 2f, Colour);
            }
            owner.Summoned += count;
        }

        /// <summary>A bubble round the enemy for `seconds` (a shield).</summary>
        public void Bubble(float seconds) { owner.AddMark(Vector3.Up * 1.5f, 2.2f, 0f, seconds, new Color(.4f, .7f, 1f, 1f)); }
    }

    /// <summary>One running preview of an EnemyData asset.</summary>
    public sealed class EnemyPreview
    {
        sealed class Shot { public BulletFlight Flight; public bool HitOnce; }
        sealed class Mark { public Vector3 At; public float Age, Life, Radius, Grow; public Color Colour; }
        sealed class BoxFlash { public Vector3 Facing; public float Reach, Width, Age; public Color Colour; }
        sealed class Ghost { public Vector3 From, To; public float Seconds, Age, Height, HitRadius, LandingRadius; public bool Hit; public Color Colour; }
        // One step being played: a move's attack and timing, or a combo's step.
        struct Step { public EnemyAttack Attack; public float Duration, ReleaseAt; }

        static readonly Color[] MoveColours =
        {
            new Color(1f, .55f, .15f, 1f), new Color(.25f, .75f, 1f, 1f), new Color(.6f, 1f, .3f, 1f),
            new Color(1f, .35f, .8f, 1f), new Color(1f, .95f, .3f, 1f), new Color(.6f, .45f, 1f, 1f),
        };
        static readonly Color[] PhaseColours =
        {
            new Color(.3f, .95f, .35f, 1f), new Color(1f, .9f, .25f, 1f), new Color(1f, .55f, .15f, 1f), new Color(1f, .2f, .15f, 1f),
        };
        internal const float MuzzleHeight = 1.6f, AimHeight = 1.2f;
        const float HitRadius = 0.9f, Near = 1.5f;

        readonly EnemyData data;
        readonly AttackPreview view;
        readonly Random random = new Random(7);
        readonly List<int> usable = new List<int>();
        readonly List<FiringRun> runs = new List<FiringRun>();
        readonly List<BulletSpawn> spawns = new List<BulletSpawn>();
        readonly List<Shot> shots = new List<Shot>();
        readonly List<Mark> marks = new List<Mark>();
        readonly List<BoxFlash> flashes = new List<BoxFlash>();
        readonly List<Ghost> ghosts = new List<Ghost>();
        readonly List<Step> steps = new List<Step>();

        float time, runDown, pauseLeft, age;
        readonly PreviewMotion motion = new PreviewMotion("Player", PreviewMotionKind.Wander, 2.5f);
        int phase = -1, playing = -1, stepIndex, seed;
        bool released, opening;
        EnemyMove[] moves;
        float[] cooldowns;
        Vector3 facing = new Vector3(0f, 0f, 1f), player, target;

        public EnemyPreview(EnemyData data) { this.data = data; view = new AttackPreview(this); }

        // What it has done so far (for tests).
        public int Phase { get { return phase; } }
        public int Released { get; private set; }
        public int Hits { get; private set; }
        public int Transitions { get; private set; }
        public int StepsPlayed { get; private set; }
        public int Summoned { get; internal set; }
        public int Teleports { get; internal set; }
        public int ShotsFired { get; private set; }
        /// <summary>How many times it has started the move with this name (for tests).</summary>
        public int Played(string name) { int n; return name != null && played.TryGetValue(name, out n) ? n : 0; }
        readonly Dictionary<string, int> played = new Dictionary<string, int>();
        /// <summary>The preview's clock (seconds it has run).</summary>
        internal float Now { get { return time; } }
        /// <summary>How the player moves (for tests).</summary>
        public PreviewMotion Motion { get { return motion; } }

        public void Tick(float dt)
        {
            time += dt;
            float health = Health(dt);
            UpdatePhase(health);

            // The player moves as the settings column says (Player Motion; Wander: in and out, swaying).
            float far = Farthest();
            player = motion.Update(dt, new Vector3(0f, 0f, (Near + far) * 0.5f), Vector3.Zero, Near, far, (far - Near) * 0.5f);
            target = player + Vector3.Up * AimHeight;
            view.Player = player;
            view.Weapon = data.Weapon;
            ReadMoveTester();

            Turn(dt);
            Play(dt);
            Fly(dt);
            Draw(dt, health, far);
        }

        // ---- health and phases ------------------------------------------------------------------

        float Health(float dt)
        {
            if (!data.PreviewHealthRunsDown) return Math.Max(0f, Math.Min(100f, data.PreviewHealthPercent));
            float seconds = Math.Max(1f, data.PreviewRunDownSeconds);
            runDown = (runDown + dt) % seconds;
            return 100f * (1f - runDown / seconds);
        }

        int PhaseAt(float health)
        {
            int found = 0;
            if (data.Phases != null)
                for (int i = 0; i < data.Phases.Length; i++)
                    if (data.Phases[i] != null && health <= data.Phases[i].StartsAtHealthPercent) found = i + 1;
            return found;
        }

        // Its moves (the same in every phase: which ones a phase uses is up to its Behaviour graph).
        EnemyMove[] MovesOf(int index) { return data.Moves; }

        // ---- the move tester (the settings column) ----------------------------------------------
        //
        // The preview has no graph: it uses any move it can, all equally likely (Use Any Move), or
        // only the one picked in Test Move. Use Now plays the picked move (or a random one) straight
        // away, whatever its range and cooldown.

        int testMove = -1;          // -1 = any
        bool useNow;
        string[] testOptions = new string[0];

        /// <summary>For tests: only this move (index into its Moves; -1 = any), and play it now.</summary>
        public void TestMove(int index, bool now = false) { testMove = index; testOverride = true; useNow |= now; }
        bool testOverride;

        void ReadMoveTester()
        {
            EnemyMove[] list = data.Moves ?? new EnemyMove[0];
            if (testOptions.Length != list.Length + 1) testOptions = new string[list.Length + 1];
            testOptions[0] = "Any move";
            for (int i = 0; i < list.Length; i++)
                testOptions[i + 1] = list[i] != null && !string.IsNullOrEmpty(list[i].Name) ? (i + 1) + ". " + list[i].Name : (i + 1) + ". (no name)";
            int picked = Preview.Choice("Test Move", 0, testOptions,
                "Any move: uses whichever it can, all equally likely (the graph's Use Any Move). A move: only that one");
            bool now = Preview.Button("Use Now", "Plays the Test Move (or a random one) straight away, whatever its range and cooldown");
            if (testOverride) { if (now) useNow = true; return; }
            testMove = picked - 1;
            if (now) useNow = true;
        }

        void UpdatePhase(float health)
        {
            int now = PhaseAt(health);
            if (now != phase)
            {
                bool deeper = phase >= 0 && now > phase;
                phase = now;
                playing = -1;
                steps.Clear();
                view.StopStream();
                if (deeper && data.Phases[now - 1] != null)
                {
                    EnemyPhase next = data.Phases[now - 1];
                    Transitions++;
                    pauseLeft = next.PauseSeconds;
                    AddMark(Vector3.Up * 1.2f, 0.8f, 6f, 0.8f, PhaseColour(now));
                    if (next.Opening != null && next.Opening.Length > 0) opening = true;
                }
            }
            EnemyMove[] current = MovesOf(phase);
            if (!ReferenceEquals(current, moves) || cooldowns == null || moves == null || cooldowns.Length != moves.Length)
            {
                moves = current;
                cooldowns = new float[moves != null ? moves.Length : 0];
                playing = -1;
                steps.Clear();
                view.StopStream();
            }
        }

        // ---- the enemy --------------------------------------------------------------------------

        void Turn(float dt)
        {
            if ((steps.Count > 0 && !view.Streaming) || pauseLeft > 0f) return;   // a move keeps the facing it started with (a stream tracks the player)
            Vector3 want = Flat(player);
            double have = Math.Atan2(facing.X, facing.Z), goal = Math.Atan2(want.X, want.Z);
            double delta = Math.IEEERemainder(goal - have, 2.0 * Math.PI);
            double step = Math.Max(0f, data.TurnSpeed) * Math.PI / 180.0 * dt;
            have += Math.Max(-step, Math.Min(step, delta));
            facing = new Vector3((float)Math.Sin(have), 0f, (float)Math.Cos(have));
            if (view.Streaming) view.Facing = facing;
        }

        void Play(float dt)
        {
            for (int i = 0; i < cooldowns.Length; i++) cooldowns[i] = Math.Max(0f, cooldowns[i] - dt);
            if (pauseLeft > 0f) { pauseLeft -= dt; return; }

            if (steps.Count > 0)
            {
                Step step = steps[stepIndex];
                age += dt;
                float duration = Math.Max(0.05f, step.Duration);
                float windup = duration * Math.Max(0f, Math.Min(1f, step.ReleaseAt));
                view.Windup = Math.Min(1f, age / Math.Max(0.05f, windup));
                if (!released && age >= windup)
                {
                    released = true;
                    Released++;
                    if (step.Attack != null) step.Attack.PreviewRelease(view);
                }
                if (released) view.TickStream(dt);
                if (age < duration || view.Streaming) return;
                if (ghosts.Count > 0 && age < duration + 3f) return;   // a dash or a leap lands first
                if (++stepIndex < steps.Count) { StartStep(); return; }
                steps.Clear();
                view.StopStream();
                playing = -1;
                return;
            }
            if (moves == null) return;

            // A phase's opening: its steps, whatever the range.
            if (opening)
            {
                opening = false;
                EnemyPhase now = phase > 0 && data.Phases != null && phase <= data.Phases.Length ? data.Phases[phase - 1] : null;
                if (now != null && now.Opening != null)
                {
                    foreach (ComboStep s in now.Opening)
                        if (s != null && s.Attack != null && !(s.Attack is ComboAttack)) steps.Add(new Step { Attack = s.Attack, Duration = s.Duration, ReleaseAt = s.ReleaseAt });
                    if (steps.Count > 0) { playing = -1; stepIndex = 0; StartStep(); return; }
                }
            }

            usable.Clear();
            bool forced = useNow;
            useNow = false;
            for (int i = 0; i < moves.Length; i++)
            {
                if (testMove >= 0 && i != testMove) continue;
                if (moves[i] == null || moves[i].Attack == null || !moves[i].Attack.PreviewUsable()) continue;
                if (forced || (cooldowns[i] <= 0f && Reaches(moves[i]) && moves[i].Attack.PreviewReadyIn(view) <= 0f)) usable.Add(i);
            }
            int pick = EnemyMovePicker.Pick(usable, null, random);
            if (pick < 0) return;
            if (forced) facing = Flat(player);   // Use Now: turned to the player at once
            string pickedName = moves[pick].Name ?? "";
            int times;
            played[pickedName] = played.TryGetValue(pickedName, out times) ? times + 1 : 1;
            playing = pick;
            cooldowns[pick] = Math.Max(0f, moves[pick].Cooldown);
            EnemyMove move = moves[pick];
            var combo = move.Attack as ComboAttack;
            if (combo != null)
            {
                if (combo.Steps != null)
                    foreach (ComboStep s in combo.Steps)
                        if (s != null && s.Attack != null && !(s.Attack is ComboAttack)) steps.Add(new Step { Attack = s.Attack, Duration = s.Duration, ReleaseAt = s.ReleaseAt });
            }
            else steps.Add(new Step { Attack = move.Attack, Duration = move.Duration, ReleaseAt = move.ReleaseAt });
            if (steps.Count == 0) { playing = -1; return; }
            stepIndex = 0;
            StartStep();
        }

        // A step's wind-up starts: aimed at the player as they are now.
        void StartStep()
        {
            age = 0f;
            released = false;
            StepsPlayed++;
            if (stepIndex > 0) facing = Flat(player);   // a combo's next step turns to the player again
            view.Facing = facing;
            view.Aim = target;
            view.PlayerAtStart = player;
            view.Windup = 0f;
            view.Colour = playing >= 0 ? MoveColours[playing % MoveColours.Length] : PhaseColour(Math.Max(0, phase));
        }

        // The game's rules for a move from here: between its ranges, facing, and within its shape's reach.
        bool Reaches(EnemyMove move)
        {
            Vector3 offset = Flat(player);
            float distance = new Vector3(player.X, 0f, player.Z).Length;
            float max = move.MaxRange > 0f ? move.MaxRange : data.AttackRange;
            if (distance < move.MinRange || distance > max) return false;
            double angle = Math.Acos(Math.Max(-1.0, Math.Min(1.0, Vector3.Dot(offset, facing)))) * 180.0 / Math.PI;
            if (angle > move.FacingAngle) return false;
            if (!move.Attack.PreviewUsable()) return false;
            AttackShape shape = move.Attack.PreviewShape(data.Weapon);
            if (shape.Melee) return distance <= shape.Reach + 0.5f;
            return shape.Reach <= 0f || distance <= shape.Reach;
        }

        // ---- what the attacks show (AttackPreview) ----------------------------------------------

        internal void HitPlayer() { Hits++; AddMark(target, 0.6f, 2f, 0.3f, new Color(1f, .15f, .1f, 1f)); }

        internal void AddMark(Vector3 at, float radius, float grow, float life, Color colour)
        {
            marks.Add(new Mark { At = at, Radius = radius, Grow = grow, Life = life, Colour = colour });
        }

        internal void AddBox(Vector3 boxFacing, float reach, float width, Color colour)
        {
            flashes.Add(new BoxFlash { Facing = boxFacing, Reach = reach, Width = width, Colour = colour });
        }

        internal void FireBullet(Bullet bullet)
        {
            if (bullet != null && bullet.Main != null) ShotsFired++;
            if (bullet != null && bullet.Main != null) runs.Add(new FiringRun(bullet, bullet.Main, ++seed));
        }

        internal void LandCircle(Vector3 centre, float radius, Color colour)
        {
            if (radius <= 0f) return;
            AddMark(centre + Vector3.Up * 0.1f, radius, 0f, 0.25f, colour);
            Vector3 offset = new Vector3(player.X - centre.X, 0f, player.Z - centre.Z);
            if (offset.Length <= radius + 0.5f) HitPlayer();
        }

        internal void AddGhost(Vector3 from, Vector3 to, float seconds, float height, float hitRadius, float landingRadius, Color colour)
        {
            ghosts.Add(new Ghost { From = from, To = to, Seconds = Math.Max(0.05f, seconds), Height = height, HitRadius = hitRadius,
                                   LandingRadius = landingRadius, Colour = colour });
        }

        void Fly(float dt)
        {
            Vector3 muzzle = Vector3.Up * MuzzleHeight + view.Facing * 0.8f;
            for (int i = runs.Count - 1; i >= 0; i--)
            {
                spawns.Clear();
                runs[i].Update(dt, muzzle, view.Facing, view.Aim, spawns);
                foreach (BulletSpawn s in spawns)
                    if (s.Spec != null && shots.Count < 600)
                        shots.Add(new Shot { Flight = new BulletFlight(s.Asset, s.Spec, s.Position, s.Direction, s.Speed, 0f, target) });
                if (runs[i].Finished) runs.RemoveAt(i);
            }
            for (int i = shots.Count - 1; i >= 0; i--)
            {
                Shot shot = shots[i];
                BulletFlight f = shot.Flight;
                bool alive = f.Step(dt, target, muzzle) && f.Age < 8f;
                if (alive && !shot.HitOnce && (f.Position - target).Length <= HitRadius + f.CurrentSize)
                {
                    shot.HitOnce = true;
                    HitPlayer();
                    if (!f.Spec.Piercing) alive = false;
                }
                if (!alive) shots.RemoveAt(i);
            }
            for (int i = ghosts.Count - 1; i >= 0; i--)
            {
                Ghost g = ghosts[i];
                g.Age += dt;
                float t = Math.Min(1f, g.Age / g.Seconds);
                Vector3 at = g.From + (g.To - g.From) * t;
                if (!g.Hit && g.HitRadius > 0f && (new Vector3(player.X - at.X, 0f, player.Z - at.Z)).Length <= g.HitRadius + 0.5f)
                {
                    g.Hit = true;
                    HitPlayer();
                }
                if (t < 1f) continue;
                if (g.LandingRadius > 0f) LandCircle(g.To, g.LandingRadius, g.Colour);
                ghosts.RemoveAt(i);
            }
        }

        // ---- drawing ----------------------------------------------------------------------------

        float Farthest()
        {
            if (data.PreviewFarthest > 0f) return Math.Max(Near + 1f, data.PreviewFarthest);
            float longest = data.AttackRange;
            EnemyMove[] all = MovesOf(Math.Max(0, phase));
            if (all != null)
                foreach (EnemyMove move in all)
                    if (move != null) longest = Math.Max(longest, move.MaxRange > 0f ? move.MaxRange : data.AttackRange);
            return Math.Min(60f, longest + 3f);
        }

        void Draw(float dt, float health, float far)
        {
            Preview.Focus(new Vector3(0f, 2f, far * 0.45f), Math.Max(6f, far * 0.6f + 3f));
            BulletPreview.DrawGrid(new Vector3(0f, 0f, far * 0.45f), far);
            BulletPreviewStage stage = BulletPreviewStage.Current;
            BulletPreview.DrawFigure(stage.Target, Vector3.Zero, facing, new Color(1f, .3f, .3f, 1f));
            BulletPreview.DrawFigure(stage.Shooter, player, Flat(Vector3.Zero - player), new Color(.3f, .55f, 1f, 1f));

            if (moves != null)
                for (int i = 0; i < moves.Length; i++)
                {
                    EnemyMove move = moves[i];
                    if (move == null) continue;
                    Color colour = MoveColours[i % MoveColours.Length];
                    if (i != playing) colour = new Color(colour.R * .45f, colour.G * .45f, colour.B * .45f, 1f);
                    float max = move.MaxRange > 0f ? move.MaxRange : data.AttackRange;
                    Ring(Vector3.Zero, max, colour, 0.02f + i * 0.01f);
                    if (move.MinRange > 0f) Ring(Vector3.Zero, move.MinRange, colour, 0.02f + i * 0.01f);
                }

            // What is playing: its ball above the enemy, and its warning during the wind-up.
            if (steps.Count > 0)
            {
                Preview.Sphere(Vector3.Up * 4.6f, 0.3f, view.Colour);
                Step step = steps[stepIndex];
                if (!released && step.Attack != null) step.Attack.PreviewWindup(view);
            }
            for (int i = flashes.Count - 1; i >= 0; i--)
            {
                BoxFlash flash = flashes[i];
                flash.Age += dt;
                if (flash.Age > 0.25f) { flashes.RemoveAt(i); continue; }
                Box(Vector3.Zero, flash.Facing, flash.Reach, flash.Width, flash.Colour);
            }
            foreach (Ghost g in ghosts)
            {
                float t = Math.Min(1f, g.Age / g.Seconds);
                Vector3 at = g.From + (g.To - g.From) * t + Vector3.Up * (1f + 4f * g.Height * t * (1f - t));
                Preview.Sphere(at, 0.7f, g.Colour);
                Preview.Line(g.From + Vector3.Up * 0.05f, g.To + Vector3.Up * 0.05f, g.Colour);
            }
            foreach (Shot shot in shots) Preview.Sphere(shot.Flight.Position, Math.Max(0.04f, shot.Flight.CurrentSize), shot.Flight.Spec.Tint);
            for (int i = marks.Count - 1; i >= 0; i--)
            {
                Mark m = marks[i];
                m.Age += dt;
                if (m.Age > m.Life) { marks.RemoveAt(i); continue; }
                Preview.Sphere(m.At, m.Radius + m.Age * m.Grow, m.Colour);
            }
            HealthBar(health);
            ReloadBar();
        }

        // Under the health bar while the weapon reloads: how far through.
        void ReloadBar()
        {
            float progress = view.ReloadProgress;
            if (progress < 0f) return;
            const float half = 1.6f, y = 3.8f;
            Vector3 left = new Vector3(-half, y, 0f);
            Preview.Line(left, new Vector3(half, y, 0f), new Color(.25f, .25f, .28f, 1f));
            Vector3 filled = new Vector3(-half + 2f * half * progress, y, 0f);
            for (float lift = -0.03f; lift <= 0.031f; lift += 0.03f)
                Preview.Line(left + Vector3.Up * lift, filled + Vector3.Up * lift, new Color(.55f, .8f, 1f, 1f));
        }

        // Above the enemy: its health in its phase's colour, a mark at each phase's threshold.
        void HealthBar(float health)
        {
            const float half = 1.6f, y = 4.1f;
            Vector3 left = new Vector3(-half, y, 0f), right = new Vector3(half, y, 0f);
            Preview.Line(left, right, new Color(.25f, .25f, .28f, 1f));
            Vector3 filled = new Vector3(-half + 2f * half * health / 100f, y, 0f);
            Color colour = PhaseColour(Math.Max(0, phase));
            for (float lift = -0.06f; lift <= 0.061f; lift += 0.03f)
                Preview.Line(left + Vector3.Up * lift, filled + Vector3.Up * lift, colour);
            if (data.Phases == null) return;
            for (int i = 0; i < data.Phases.Length; i++)
            {
                if (data.Phases[i] == null) continue;
                float x = -half + 2f * half * Math.Max(0f, Math.Min(100f, data.Phases[i].StartsAtHealthPercent)) / 100f;
                Preview.Line(new Vector3(x, y - 0.2f, 0f), new Vector3(x, y + 0.2f, 0f), PhaseColour(i + 1));
            }
        }

        static Color PhaseColour(int index) { return PhaseColours[Math.Min(index, PhaseColours.Length - 1)]; }

        internal static void Ring(Vector3 centre, float radius, Color colour, float height)
        {
            if (radius <= 0f) return;
            const int segments = 64;
            Vector3 last = centre + new Vector3(radius, height, 0f);
            for (int i = 1; i <= segments; i++)
            {
                double a = i * 2.0 * Math.PI / segments;
                Vector3 next = centre + new Vector3((float)Math.Cos(a) * radius, height, (float)Math.Sin(a) * radius);
                Preview.Line(last, next, colour);
                last = next;
            }
        }

        // A melee hit box on the ground: from origin, reach ahead along facing, width across.
        internal static void Box(Vector3 origin, Vector3 boxFacing, float reach, float width, Color colour)
        {
            Vector3 side = Volley.Right(boxFacing) * (width * 0.5f), up = Vector3.Up * 0.05f;
            Vector3 a = origin + up - side, b = origin + up + side, c = b + boxFacing * reach, d = a + boxFacing * reach;
            Preview.Line(a, b, colour); Preview.Line(b, c, colour); Preview.Line(c, d, colour); Preview.Line(d, a, colour);
        }

        static Vector3 Flat(Vector3 v)
        {
            var flat = new Vector3(v.X, 0f, v.Z);
            return flat.Length > 1e-4f ? flat.Normalized : new Vector3(0f, 0f, 1f);
        }
    }
}
