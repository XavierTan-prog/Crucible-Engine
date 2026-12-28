using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    // Run in the Capture mission: Run.ps1 -Probe LevelManagerProbe -Scene "Game/Missions/Capture" -Label LevelManager -TimeoutSeconds 200
    // Checks the Level Manager prefab reads the real game time, player, objectives and horde,
    // and that its difficulty clock (DifficultyClock.cs) and multipliers scale the enemies, the
    // waves and the drops.
    public sealed class LevelManagerProbe : EntityScript
    {
        int failures, step;
        float age, mark, clockAtMark;
        bool finished;
        Entity spawned, spawned2;
        EnemyData maceData;
        LevelManager level;
        MissionController mission;
        SubLevelGenerator generator;
        UICanvas pause;

        void Check(bool ok, string text)
        {
            if (!ok) failures++;
            Log.Info("[LevelQA] " + (ok ? "PASS " : "FAIL ") + text);
        }

        void Finish()
        {
            finished = true;
            Log.Info("[LevelQA] " + (level != null ? level.Summary() : "no level manager"));
            Log.Info("[LevelQA] END failures=" + failures);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), failures.ToString());
        }

        static bool Near(float a, float b) { return Math.Abs(a - b) < 0.01f; }

        public override void OnUpdate(float dt)
        {
            if (finished) return;
            age += dt;
            if (age > 180f) { Check(false, "finished in time (step " + step + ")"); Finish(); return; }

            if (mission == null)
            {
                Entity gen = Entity.Find("Sub Level Generator");
                if (gen == null) return;
                mission = gen.GetComponent<MissionController>();
                generator = gen.GetComponent<SubLevelGenerator>();
                return;
            }
            if (mission.Zones.Count == 0 || generator.Players().Count == 0 || SpawnDirector.Instance == null) return;
            Entity player = generator.Players()[0];
            MissionController.Zone area = mission.Zones[0];

            switch (step)
            {
                case 0:
                    level = LevelManager.Active;
                    Check(level != null, "Capture has an active LevelManager (from Prefabs/Level/Level Manager)");
                    if (level == null) { Finish(); return; }
                    Check(level.Entity.Name == "Level Manager", "it is the Level Manager entity");
                    Check(EnemyHordeCoordinator.Active != null && EnemySpecialCoordinator.Active != null, "Capture's Enemy Coordination entity is back");
                    Check(level.AppliesTuning && level.dropRateMultiplier == 1f && level.hordeSizeMultiplier == 1f
                        && level.enemyDamageMultiplier == 1f && level.enemyHealthMultiplier == 1f && level.scaleWithTime && level.difficulty == 2f,
                        "multipliers start at 1, the clock is on at normal (2)");
                    Check(level.Difficulty.Level == 1 && level.Difficulty.TierName == "Easy" && level.Difficulty.Coefficient < 1.1f
                        && Near(SpawnDirector.Instance.HordeScale, level.Difficulty.HordeScale),
                        "the clock starts at level 1, Easy (coefficient " + level.Difficulty.Coefficient.ToString("0.000") + "), the director has its horde scale");
                    CheckClockMath();
                    Check(level.Mission == mission && level.Spawner == SpawnDirector.Instance, "found MissionController and SpawnDirector by itself");
                    Entity menu = Entity.Find("PauseMenuParent");
                    pause = menu != null ? menu.GetComponent<UICanvas>() : null;
                    Check(pause != null && !level.Paused, "pause menu found and the level is not paused");
                    mark = age; clockAtMark = level.ElapsedGameSeconds;
                    step++;
                    break;

                case 1:   // the clock runs with game time
                    if (age - mark < 2f) return;
                    float ran = level.ElapsedGameSeconds - clockAtMark;
                    Check(Math.Abs(ran - (age - mark)) < 0.1f, "game clock advanced " + ran.ToString("0.00") + " s in " + (age - mark).ToString("0.00") + " s");
                    MechPlayer mech = player.GetComponent<MechPlayer>();
                    Check(level.Player == player && level.PlayerState == LevelPlayerState.Alive && level.PlayerCount == 1 && level.PlayersAlive == 1,
                        "player found, alive (" + level.PlayersAlive + "/" + level.PlayerCount + ")");
                    Check(mech != null && Near(level.PlayerHealth, mech.Health.Current) && Near(level.PlayerMaximumHealth, mech.Health.Maximum),
                        "player health " + level.PlayerHealth + "/" + level.PlayerMaximumHealth);
                    float before = mech.Health.Current;
                    mech.Health.ApplyDamage(10f);
                    level.Refresh();
                    Check(Near(level.PlayerHealth, before - 10f) && Near(level.PlayerHealthFraction, mech.Health.Normalized), "player damage shows at once (" + level.PlayerHealth + ")");
                    Check(level.ObjectivesTotal == mission.AreasTotal + 1 && level.ObjectivesCompleted == 0 && level.AreasTotal == mission.AreasTotal
                        && level.CurrentArea == 1, "objectives 0/" + level.ObjectivesTotal + " (" + level.AreasTotal + " areas + extract), current area 1");
                    // pause: the clock stops while the pause menu is open
                    pause.Enabled = true;
                    mark = age; clockAtMark = -1f;
                    step++;
                    break;

                case 2:
                    if (clockAtMark < 0f) { if (age - mark > .2f) { clockAtMark = level.ElapsedGameSeconds; mark = age; } return; }
                    if (age - mark < 1f) return;
                    Check(level.Paused && Near(level.ElapsedGameSeconds, clockAtMark), "pause menu open: paused, clock stays at " + level.ElapsedGameSeconds.ToString("0.00"));
                    Check(Entity.Find("Difficulty Bar") != null && !Entity.Find("Difficulty Bar").GetComponent<DifficultyBar>().IsShown, "the difficulty bar hides with the pause menu open");
                    pause.Enabled = false;
                    step++;
                    break;

                case 3:   // hold the 1st area until it completes (real 40 s hold)
                    player.Transform.WorldPosition = area.Chunk.Transform.WorldPosition + new Vector3(0f, 1f, 0f);
                    if (area.State == HoldZoneState.Holding && level.CurrentAreaProgress > 0.1f && mark >= 0f)
                    {
                        Check(Near(level.CurrentAreaProgress, Math.Min(1f, area.Progress)), "area 1 hold progress " + (level.CurrentAreaProgress * 100f).ToString("0") + "%");
                        mark = -1f;
                    }
                    if (area.State != HoldZoneState.Complete) return;
                    level.Refresh();
                    Check(level.AreasCompleted == 1 && level.ObjectivesCompleted == 1 && level.CurrentArea == 2
                        && Near(level.ObjectiveProgress, 1f / level.ObjectivesTotal), "area 1 captured: objectives " + level.ObjectivesCompleted + "/" + level.ObjectivesTotal + ", current area " + level.CurrentArea);
                    CheckHorde();
                    // Ten minutes in: a golem spawned now is level 7.
                    maceData = ScriptableObject.Load<EnemyData>("Data/Enemies/Golem Mace.asset");
                    level.startMinutes = 10f;
                    level.Refresh();
                    Check(level.Difficulty.Level == 7 && level.Difficulty.TierName == "Impossible" && Near(SpawnDirector.Instance.HordeScale, level.Difficulty.HordeScale)
                        && Near(level.Difficulty.HordeScale, DifficultyClock.Evaluate(level.Settings(), level.ElapsedGameSeconds / 60f, 1).HordeScale)
                        && level.Difficulty.HordeScale > 1.57f,
                        "10 minutes + " + level.ElapsedGameSeconds.ToString("0") + " s in: level " + level.Difficulty.Level + ", " + level.Difficulty.TierName + ", director horde x" + SpawnDirector.Instance.HordeScale.ToString("0.00"));
                    barTierBefore = BarText("Tier");
                    spawned = maceData.Prefab.Instantiate(player.Transform.WorldPosition + new Vector3(30f, 2f, 30f), Quaternion.Identity);
                    for (int i = 0; i < 80; i++)
                        pickups.Add(maceData.Weapon.Pickup.Instantiate(player.Transform.WorldPosition + new Vector3(60f + i % 10, 3f, 60f + i / 10), Quaternion.Identity));
                    mark = age;
                    step++;
                    break;

                case 4:   // the golem spawned at 10 minutes
                    if (age - mark < 0.4f) return;
                    {
                        Enemy e = spawned.GetComponent<Enemy>();
                        Check(e != null && e.Level == 7 && Near(e.MaximumHealth, maceData.MaxHealth * 1.9f) && Near(e.CurrentHealth, e.MaximumHealth)
                            && Near(e.weaponDamageMultiplier, maceData.DamageMultiplier * 1.6f),
                            "a golem spawned at 10 min: level " + (e != null ? e.Level : 0) + ", health " + (e != null ? e.MaximumHealth : 0f) + " (data " + maceData.MaxHealth
                            + " x1.9), damage x" + (e != null ? e.weaponDamageMultiplier : 0f).ToString("0.00") + " (data " + maceData.DamageMultiplier + " x1.6), full health");
                        bool kept = true;
                        foreach (KeyValuePair<Enemy, float> pair in maxBefore)
                            if (pair.Key.Entity.IsAlive && !pair.Key.IsDead && !Near(pair.Key.MaximumHealth, pair.Value)) kept = false;
                        Check(kept, "enemies already out keep the health they spawned with");
                    }
                    {
                        // The HUD's difficulty bar (DifficultyBar.cs) follows the clock.
                        Entity barEntity = Entity.Find("Difficulty Bar");
                        DifficultyBar bar = barEntity != null ? barEntity.GetComponent<DifficultyBar>() : null;
                        int s = (int)level.ElapsedGameSeconds;
                        Check(bar != null && bar.IsShown && barTierBefore == "EASY" && BarText("Tier") == "IMPOSSIBLE" && BarText("Level") == "Enemy Lv. 7"
                            && BarText("Time") == (s / 60).ToString("00") + ":" + (s % 60).ToString("00"),
                            "difficulty bar: " + BarText("Time") + ", " + barTierBefore + " > " + BarText("Tier") + ", " + BarText("Level"));
                        // The marker stands in the tier the clock is in.
                        Entity strip = barEntity != null ? barEntity.FindChild("Strip") : null;
                        string under = "";
                        float marker = strip != null ? strip.FindChild("Marker").GetComponent<UIRect>().Position.X : -1f;
                        for (int i = 1; strip != null && i <= 5; i++)
                        {
                            Entity seg = strip.FindChild("Segment " + i);
                            UIRect r = seg.GetComponent<UIRect>();
                            if (seg.IsActiveSelf && r.Position.X <= marker && r.Position.X + r.Size.X > marker) under += seg.FindChild("Name").GetComponent<UIText>().Text;
                        }
                        Check(under == "IMPOSSIBLE", "the marker is on " + under);
                    }
                    // Weapons that drop now roll their rarity for this level (WeaponRarity.cs): some are epic.
                    foreach (Entity p in pickups)
                    {
                        MechPart part = p.GetComponent<MechPart>();
                        if (part != null && part.Def != null && part.Def.Rarity != null) rarities[part.Def.Rarity.Name] = rarities.ContainsKey(part.Def.Rarity.Name) ? rarities[part.Def.Rarity.Name] + 1 : 1;
                        Entity.Destroy(p);
                    }
                    string found = "";
                    foreach (KeyValuePair<string, int> r in rarities) found += r.Key + " " + r.Value + "  ";
                    Check(WeaponRarity.CurrentLevel == 7 && rarities.Count == 3 && Close(level.Difficulty.DropScale, 1.3f), "80 maces dropped at level 7: " + found + "; drop chances x" + level.Difficulty.DropScale.ToString("0.00"));
                    level.enemyHealthMultiplier = 2f;
                    level.enemyDamageMultiplier = 0.5f;
                    level.Refresh();
                    spawned2 = maceData.Prefab.Instantiate(player.Transform.WorldPosition + new Vector3(-30f, 2f, 30f), Quaternion.Identity);
                    mark = age;
                    step++;
                    break;

                case 5:
                    if (age - mark < 0.4f) return;
                    {
                        Enemy e = spawned2.GetComponent<Enemy>();
                        Check(e != null && Near(e.MaximumHealth, maceData.MaxHealth * 1.9f * 2f) && Near(e.weaponDamageMultiplier, maceData.DamageMultiplier * 1.6f * 0.5f),
                            "health x2 and damage x0.5 multiply the clock: health " + (e != null ? e.MaximumHealth : 0f) + ", damage x" + (e != null ? e.weaponDamageMultiplier : 0f).ToString("0.00"));
                    }
                    // Back to normal: the clock off and the multipliers at 1 = the game as authored.
                    level.startMinutes = 0f;
                    level.enemyHealthMultiplier = level.enemyDamageMultiplier = 1f;
                    level.scaleWithTime = false;
                    level.Refresh();
                    Check(level.Difficulty.Level == 1 && Near(level.Difficulty.HealthScale, 1f) && Near(level.Difficulty.HordeScale, 1f) && Near(SpawnDirector.Instance.HordeScale, 1f),
                        "clock off, multipliers 1: level 1, every scale 1");
                    level.scaleWithTime = true;
                    Entity.Destroy(spawned);
                    Entity.Destroy(spawned2);
                    Finish();
                    break;
            }
        }

        string barTierBefore = "";
        static string BarText(string name)
        {
            Entity bar = Entity.Find("Difficulty Bar"), piece = bar != null ? bar.FindChild(name) : null;
            return piece != null ? piece.GetComponent<UIText>().Text : "(none)";
        }

        readonly List<Entity> pickups = new List<Entity>();
        readonly Dictionary<string, int> rarities = new Dictionary<string, int>();
        readonly Dictionary<Enemy, float> maxBefore = new Dictionary<Enemy, float>();

        static bool Close(float a, float b) { return Math.Abs(a - b) < 0.005f; }

        // The clock's numbers (DifficultyClock.cs's table), the waves' scaling and the drop roll, without the scene.
        void CheckClockMath()
        {
            DifficultySettings s = DifficultySettings.Default;
            float[] minutes = { 0f, 2f, 5f, 8f, 10f, 12f };
            int[] levels = { 1, 2, 4, 5, 7, 8 };
            float[] health = { 1f, 1.15f, 1.45f, 1.6f, 1.9f, 2.05f };
            float[] damage = { 1f, 1.1f, 1.3f, 1.4f, 1.6f, 1.7f };
            float[] drops = { 1f, 1.05f, 1.15f, 1.2f, 1.3f, 1.35f };
            string[] tiers = { "Easy", "Medium", "Hard", "Insane", "Impossible", "Unstoppable" };
            bool table = true;
            string got = "";
            for (int i = 0; i < minutes.Length; i++)
            {
                DifficultyState d = DifficultyClock.Evaluate(s, minutes[i], 1);
                got += minutes[i] + "m: c" + d.Coefficient.ToString("0.00") + " L" + d.Level + " hp" + d.HealthScale.ToString("0.00") + " " + d.TierName + "; ";
                if (d.Level != levels[i] || !Close(d.HealthScale, health[i]) || !Close(d.DamageScale, damage[i]) || !Close(d.DropScale, drops[i]) || d.TierName != tiers[i]) table = false;
            }
            Check(table, "normal, one player, matches the table: " + got);
            DifficultyState ten = DifficultyClock.Evaluate(s, 10f, 1);
            Check(Close(ten.Coefficient, 3f) && Close(ten.HordeScale, 2.2f / 1.4f), "10 min: coefficient 3, horde x" + ten.HordeScale.ToString("0.000"));

            s.Difficulty = 3f;
            DifficultyState hard = DifficultyClock.Evaluate(s, 10f, 1);
            s.Difficulty = 1f;
            DifficultyState easy = DifficultyClock.Evaluate(s, 10f, 1);
            Check(Close(hard.Coefficient, 4f) && Close(easy.Coefficient, 2f) && hard.Level > ten.Level && easy.Level < ten.Level,
                "10 min on hard / easy: coefficient " + hard.Coefficient.ToString("0.00") + " / " + easy.Coefficient.ToString("0.00"));
            s = DifficultySettings.Default;

            DifficultyState two0 = DifficultyClock.Evaluate(s, 0f, 2), two10 = DifficultyClock.Evaluate(s, 10f, 2);
            Check(Close(two0.Coefficient, 1.3f) && two0.Level == 1 && Close(two0.HordeScale, (1f + 0.4f * 1.3f) / 1.4f * 1.5f)
                && two10.Coefficient > ten.Coefficient + 0.3f,
                "two players: start coefficient 1.3 but level 1, horde x" + two0.HordeScale.ToString("0.00") + " from the start, faster clock");

            s.MaxMinutes = 6f;
            Check(Close(DifficultyClock.Evaluate(s, 12f, 1).Coefficient, DifficultyClock.Evaluate(s, 6f, 1).Coefficient), "max minutes stops the climb");
            s.MaxMinutes = 0f; s.StartMinutes = 4f;
            Check(Close(DifficultyClock.Evaluate(s, 6f, 1).Coefficient, ten.Coefficient), "start minutes 4 + 6 played = 10");
            s.StartMinutes = 0f; s.ScaleWithTime = false; s.HealthMultiplier = 2f;
            DifficultyState off = DifficultyClock.Evaluate(s, 12f, 1);
            Check(off.Level == 1 && Close(off.HealthScale, 2f) && Close(off.DamageScale, 1f) && Close(off.DropScale, 1f), "clock off: level 1, only the multipliers");

            // Waves: the owner's scale (Escort) and the horde scale multiply, either order; the cap follows.
            var cycle = new WaveCycle(0.5f, 10f, 80);
            cycle.ScaleTotal(1.5f);
            cycle.SetHordeScale(2f);
            var cycle2 = new WaveCycle(0.5f, 10f, 80);
            cycle2.SetHordeScale(2f);
            cycle2.ScaleTotal(1.5f);
            Check(cycle.ResourceTotal == 240 && cycle2.ResourceTotal == 240 && cycle.Resource == 80, "wave resource 80 x1.5 (escort) x2 (horde) = 240 from the next refill");
            var settings = new WaveSettings { MaxConcurrent = 24 };
            var run = new WaveRun<object>(settings, new ISpawnSource[0], this) { CapScale = 1.57f };
            Check(run.MaxAlive == 38, "most alive 24 x1.57 = " + run.MaxAlive);

            // Drops: the chance scale multiplies every row's chance (not a test's override).
            var random = new Random(7);
            var result = new List<Prefab>();
            Prefab pickup = maceDataPickup();
            var rows = new[] { new DropChance { ChancePercent = 10f } };
            int plain = 0, tripled = 0, none = 0;
            for (int i = 0; i < 3000; i++)
            {
                result.Clear(); DropChance.Roll(rows, null, pickup, -1f, random, result); plain += result.Count;
                result.Clear(); DropChance.Roll(rows, null, pickup, -1f, random, result, 3f); tripled += result.Count;
                result.Clear(); DropChance.Roll(rows, null, pickup, -1f, random, result, 0f); none += result.Count;
            }
            result.Clear(); DropChance.Roll(rows, null, pickup, 100f, random, result, 0f);
            Check(pickup != null && plain > 220 && plain < 380 && tripled > 780 && tripled < 1020 && none == 0 && result.Count == 1,
                "drop rate x3: " + tripled + "/3000 vs " + plain + "/3000 at x1, x0 drops nothing, a test's override is left alone");
        }

        static Prefab maceDataPickup()
        {
            EnemyData d = ScriptableObject.Load<EnemyData>("Data/Enemies/Golem Mace.asset");
            return d != null && d.Weapon != null ? d.Weapon.Pickup : null;
        }

        void CheckHorde()
        {
            int alive = 0;
            foreach (Enemy e in Enemy.All) if (e.Entity.IsAlive && e.Entity.IsActive && !e.IsDead) alive++;
            SpawnDirector director = SpawnDirector.Instance;
            Check(level.ActiveEnemies == alive && alive > 0, "enemies alive " + level.ActiveEnemies + " (Enemy.All says " + alive + ")");
            Check(level.TotalSpawned == director.TotalSpawned && level.TotalSpawned > 0 && level.CurrentWave == director.CurrentWave,
                "spawned " + level.TotalSpawned + ", wave '" + level.CurrentWave + "' with " + level.WaveResourceLeft + " left");

            int armed = 0, right = 0;
            maxBefore.Clear();
            foreach (LevelManager.EnemyInfo info in level.Enemies)
            {
                maxBefore[info.Enemy] = info.Enemy.MaximumHealth;
                if (info.WeaponId.Length == 0) continue;
                armed++;
                PartData def = PartData.Find(info.WeaponId);
                if (def != null && Near(info.AttackDamage, def.Damage * info.Enemy.weaponDamageMultiplier) && Near(info.CurrentHealth, info.Enemy.CurrentHealth)
                    && Near(info.DropChancePercent, info.Enemy.WeaponDropChancePercent)) right++;
            }
            Check(armed > 0 && right == armed, "per-enemy HP, drop chance and weapon damage match the enemies (" + right + "/" + armed + ")");

            // ~45 s in: every golem so far spawned at level 1 or 2, its health its data's x that level's.
            bool scaled = true; int checkedCount = 0;
            foreach (LevelManager.EnemyInfo info in level.Enemies)
            {
                EnemyData d = EnemyData.ForPrefabName(info.Enemy.Entity.Name);
                if (d == null) continue;
                checkedCount++;
                if (info.Enemy.Level < 1 || info.Enemy.Level > 2 || !Near(info.MaximumHealth, d.MaxHealth * info.Enemy.SpawnDifficulty.HealthScale)) scaled = false;
            }
            Check(checkedCount > 0 && scaled, "the horde so far spawned at level 1-2 with its level's health (" + checkedCount + " checked, clock " + level.Difficulty.TierName + ")");
        }
    }
}
