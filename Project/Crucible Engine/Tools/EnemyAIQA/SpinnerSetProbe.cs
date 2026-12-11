using System;
using System.Collections.Generic;
using System.Reflection;

namespace Crucible.Scripts
{
    // Run in the Zoo: Run.ps1 -Probe SpinnerSetProbe -Label SpinnerSet -TimeoutSeconds 150
    // Picks the full Spinner set the way the main menu does (TorsoSelector statics), then checks:
    // the loadout, Big Ball's x1.7 boost, the Shield head's dome (follows the mech, stops real
    // enemy bolts), both cooldowns starting only when the effect ends with the HUD pods greyed
    // meanwhile, and death ending the effects. The Spinner torso has no ability here (a teammate's).
    public sealed class SpinnerSetProbe : EntityScript
    {
        int failures, step, phase;
        float age, mark;
        bool finished;
        MechPlayer mech;
        float walkBefore, healthMark, endedAt = -1f;
        bool tabChecked, followChecked;
        int absorbedMark;
        readonly List<Entity> pendingSpawn = new List<Entity>();
        static readonly MethodInfo requestAbility = typeof(MechPlayer).GetMethod("RequestAbility", BindingFlags.NonPublic | BindingFlags.Instance);

        void Check(bool ok, string text)
        {
            if (!ok) failures++;
            Log.Info("[SpinQA] " + (ok ? "PASS " : "FAIL ") + text);
        }

        void Finish()
        {
            finished = true;
            Log.Info("[SpinQA] END failures=" + failures);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), failures.ToString());
        }

        static bool Near(float a, float b, float tolerance = 0.01f) { return Math.Abs(a - b) <= tolerance; }

        public override void OnCreate()
        {
            // What TorsoSelector.Confirm stores for the full set (Prefabs/Torsos/Torso Teal).
            TorsoSelector.HasChoice = true;
            TorsoSelector.ChosenPartId = "spinner_torso";
            TorsoSelector.ChosenHeadPartId = "shield_head";
            TorsoSelector.ChosenLegsPartId = "big_ball_legs";
            TorsoSelector.ChosenTint = Color.White;
        }

        void Use(MechSocket socket) { requestAbility.Invoke(mech, new object[] { socket, Time.ElapsedTime }); }
        MechAbility Ability(MechSocket socket) { foreach (var a in mech.Abilities) if (a != null && a.Socket == socket) return a; return null; }

        static string PodCountdown(string pod)
        {
            Entity root = Entity.Find(pod);
            Entity text = root != null ? root.FindChild("Cooldown") : null;
            UIText ui = text != null ? text.GetComponent<UIText>() : null;
            return ui != null ? ui.Text : "(no pod)";
        }

        static Color PodIcon(string pod)
        {
            Entity root = Entity.Find(pod);
            Entity icon = root != null ? root.FindChild("Icon") : null;
            UIImage ui = icon != null ? icon.GetComponent<UIImage>() : null;
            return ui != null ? ui.Color : new Color(-1f, -1f, -1f, -1f);
        }

        static bool IsGrey(Color c) { return c.R >= 0f && Near(c.R, c.G) && Near(c.G, c.B) && c.R < 0.6f; }

        void Spawn(string pad, float radius, int count)
        {
            Entity padEntity = Entity.Find("Combat Test - " + pad);
            ZooCombatSpawnPad spawner = padEntity != null ? padEntity.GetComponent<ZooCombatSpawnPad>() : null;
            if (spawner == null || spawner.enemyPrefab == null) { Check(false, pad + " pad found"); return; }
            Vector3 centre = mech.Transform.WorldPosition;
            for (int i = 0; i < count; i++)
            {
                double a = i * 2 * Math.PI / count;
                var at = new Vector3(centre.X + (float)Math.Cos(a) * radius, centre.Y, centre.Z + (float)Math.Sin(a) * radius);
                Entity e = spawner.enemyPrefab.Instantiate(at, Quaternion.Identity);
                if (e != null) pendingSpawn.Add(e);
            }
        }

        void ClearEnemies()
        {
            foreach (Enemy e in new List<Enemy>(Enemy.All)) if (e.Entity.IsAlive && !e.IsDead) Destroy(e.Entity);
            pendingSpawn.Clear();
        }

        void Next() { step++; phase = 0; mark = age; }

        public override void OnUpdate(float dt)
        {
            if (finished) return;
            age += dt;
            if (age > 130f) { Check(false, "finished in time (step " + step + "." + phase + ")"); Finish(); return; }
            float now = Time.ElapsedTime;

            if (mech == null)
            {
                Entity player = Entity.Find("Player");
                mech = player != null ? player.GetComponent<MechPlayer>() : null;
                return;
            }
            if (age < 1.5f || mech.Abilities == null) return;

            switch (step)
            {
                case 0:   // the loadout the menu set gives
                {
                    PartData t = mech.EquippedPart(MechSocket.Torso), h = mech.EquippedPart(MechSocket.Head), l = mech.EquippedPart(MechSocket.Legs);
                    Check(t != null && t.Id == "spinner_torso" && h != null && h.Id == "shield_head" && l != null && l.Id == "big_ball_legs",
                        "menu set equipped: " + (t != null ? t.Id : "-") + ", " + (h != null ? h.Id : "-") + ", " + (l != null ? l.Id : "-"));
                    MechAbility torso = Ability(MechSocket.Torso), dome = Ability(MechSocket.Head), ball = Ability(MechSocket.Legs);
                    Check(torso != null && torso.Kind == MechAbilityKind.Spin && dome != null && dome.Kind == MechAbilityKind.Dome && ball != null && ball.Kind == MechAbilityKind.SpeedBoost,
                        "abilities: Spin (Ctrl), Dome (Tab), SpeedBoost (Space)");
                    Check(Near(mech.Health.Maximum, (150f + 30f + 50f) * GameBalance.Current.PlayerHealthMultiplier), "health = (torso 150 + head 30 + legs 50, sword 0) x the balance multiplier: " + mech.Health.Maximum);
                    mech.Transform.WorldPosition = new Vector3(-30f, 2f, -46f);
                    Next();
                    break;
                }

                case 1:   // Big Ball: x1.7 for 5 s, then the 4 s cooldown
                {
                    MechAbility ball = Ability(MechSocket.Legs);
                    if (phase == 0)
                    {
                        if (age - mark < 0.5f) return;
                        walkBefore = mech.WalkSpeed;
                        Use(MechSocket.Legs);
                        Check(ball.IsActive(now) && Near(mech.WalkSpeed, walkBefore * 1.7f, 0.02f),
                            "Big Ball boost: walk " + walkBefore.ToString("0.00") + " -> " + mech.WalkSpeed.ToString("0.00") + " m/s (x1.7)");
                        phase = 1; mark = age;
                    }
                    else if (phase == 1)
                    {
                        if (age - mark < 1f) return;
                        float left = ball.ActiveRemaining(now);
                        Use(MechSocket.Legs);   // pressed again while running: refused, not restarted
                        Check(Near(ball.ActiveRemaining(now), left, 0.001f) && ball.IsWaitingForEffect(now), "pressed again while boosting: refused, " + left.ToString("0.0") + " s left");
                        Check(PodCountdown("Ability Spc") == "" && IsGrey(PodIcon("Ability Spc")), "HUD Spc pod grey, no countdown while boosting");
                        phase = 2;
                    }
                    else if (phase == 2)
                    {
                        if (ball.IsActive(now)) return;
                        Check(Near(mech.WalkSpeed, walkBefore, 0.01f), "boost over: walk back to " + mech.WalkSpeed.ToString("0.00"));
                        Check(Near(ball.Remaining(now), 4f, 0.1f), "cooldown starts now: " + ball.Remaining(now).ToString("0.00") + " s of 4");
                        phase = 3; mark = age;
                    }
                    else if (phase == 3)
                    {
                        if (age - mark < 0.2f) return;
                        string text = PodCountdown("Ability Spc");
                        Check(text == "4" && !IsGrey(PodIcon("Ability Spc")), "HUD Spc pod counts down after the boost: '" + text + "'");
                        phase = 4;
                    }
                    else if (!ball.IsCoolingDown(now)) { Check(age - mark > 3.6f, "legs ready again after the 4 s cooldown (" + (age - mark + 0.2f).ToString("0.0") + " s)"); Next(); }
                    break;
                }

                case 2:   // Shield head: a dome that follows the mech and stops enemy bolts
                {
                    MechAbility dome = Ability(MechSocket.Head);
                    if (phase == 0)
                    {
                        ClearEnemies();
                        Spawn("Small Crossbow Fodder", 30f, 3);
                        mech.Health.Refill();
                        phase = 1; mark = age;
                    }
                    else if (phase == 1)
                    {
                        // Let them start shooting, then raise the dome.
                        if (age - mark < 4f) return;
                        mech.Health.Refill();
                        Use(MechSocket.Head);
                        Vector3 me = mech.Transform.WorldPosition;
                        Entity look = Entity.Find("Shield Dome");
                        Check(mech.DomeRaised && MechProjectileShields.Count == 1 && MechProjectileShields.Inside(me), "Tab: the dome is up around the mech (r " + mech.DomeRadius + " m)");
                        float radius = PartData.Find("shield_head").AbilityPower;   // Data/Parts/Shield Head.asset
                        Check(Near(mech.DomeRadius, radius), "dome radius " + radius + " m (the Shield Head's power)");
                        Check(look != null && Near(look.Transform.Scale.X, mech.DomeRadius * 2f, 0.01f), "dome look spawned, " + (look != null ? look.Transform.Scale.X.ToString("0.0") : "-") + " m across");
                        Vector3 c = mech.DomeCentre; Vector3 p;
                        Check(MechProjectileShields.Blocks(c + new Vector3(30f, 1f, 0f), c + new Vector3(0f, 1f, 0f), out p) && Near((p - c).Length, mech.DomeRadius, 0.01f),
                            "a shot from outside stops on the surface");
                        Check(!MechProjectileShields.Blocks(c + new Vector3(1f, 1f, 0f), c + new Vector3(-2f, 1f, 1f), out p), "a shot inside the dome passes");
                        healthMark = mech.Health.Current;
                        absorbedMark = MechProjectileShields.Absorbed;
                        phase = 2; mark = age;
                    }
                    else if (phase == 2)
                    {
                        if (dome.IsActive(now))
                        {
                            if (!tabChecked && age - mark > 1f) { tabChecked = true; Check(PodCountdown("Ability Tab") == "" && IsGrey(PodIcon("Ability Tab")), "HUD Tab pod grey while the dome is up"); }
                            if (!followChecked && age - mark > 2f)
                            {
                                // Move the mech 4 m: the dome (and its look) comes along on the next update.
                                if (age - mark < 2.1f) { mech.Transform.WorldPosition = mech.Transform.WorldPosition + new Vector3(4f, 0f, 0f); return; }
                                followChecked = true;
                                Vector3 me = mech.Transform.WorldPosition;
                                Entity look = Entity.Find("Shield Dome");
                                float off = MechMath.Flat(mech.DomeCentre - me).Length;
                                Check(off < 0.5f && look != null && MechMath.Flat(look.Transform.WorldPosition - me).Length < 0.5f,
                                    "the dome follows the mech (" + off.ToString("0.00") + " m off after a 4 m move)");
                            }
                            return;
                        }
                        if (endedAt < 0f) { endedAt = age; Check(Near(dome.Remaining(now), 10f, 0.15f), "dome cooldown starts now: " + dome.Remaining(now).ToString("0.00") + " s"); }
                        if (age - endedAt < 0.2f) return;   // the player lowers it on its next update
                        endedAt = -1f;
                        int absorbed = MechProjectileShields.Absorbed - absorbedMark;
                        int inside = 0;
                        foreach (Enemy e in Enemy.All) if (!e.IsDead && (e.Transform.WorldPosition - mech.Transform.WorldPosition).Length < mech.DomeRadius) inside++;
                        Check(absorbed > 0, "the dome stopped " + absorbed + " enemy shots in 10 s");
                        Check(Near(mech.Health.Current, healthMark, 0.01f) || inside > 0, "no damage got through (" + healthMark + " -> " + mech.Health.Current + ", shooters inside: " + inside + ")");
                        Check(!mech.DomeRaised && MechProjectileShields.Count == 0 && Entity.Find("Shield Dome") == null, "dome down after 10 s, look removed");
                        healthMark = mech.Health.Current;
                        phase = 3; mark = age;
                    }
                    else if (phase == 3)
                    {
                        if (mech.Health.Current < healthMark - 0.01f) { Check(true, "without the dome the bolts hit (" + (age - mark).ToString("0.0") + " s)"); Next(); }
                        else if (age - mark > 10f) { Log.Info("[SpinQA] note: no bolt hit in 10 s after the dome (shooters may have lost sight)"); Next(); }
                    }
                    break;
                }

                case 3:   // death ends the running effects
                {
                    if (phase == 0)
                    {
                        ClearEnemies();
                        if (Ability(MechSocket.Head).IsCoolingDown(now) || Ability(MechSocket.Legs).IsCoolingDown(now)) return;
                        Use(MechSocket.Head); Use(MechSocket.Legs);
                        Check(mech.DomeRaised && mech.AbilitySpeedMultiplier > 1.5f, "dome and boost running");
                        mech.Health.ApplyDamage(100000f);
                        phase = 1; mark = age;
                    }
                    else if (age - mark > 0.2f)
                    {
                        Check(!mech.DomeRaised && MechProjectileShields.Count == 0 && Near(mech.AbilitySpeedMultiplier, 1f), "destroyed: dome and boost end");
                        Check(Near(Ability(MechSocket.Head).Remaining(now), 10f, 0.4f), "dome cooldown runs from the death");
                        Finish();
                    }
                    break;
                }
            }
        }
    }
}
