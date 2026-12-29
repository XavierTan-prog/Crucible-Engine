using System;
using System.Collections.Generic;
using System.Reflection;

namespace Crucible.Scripts
{
    // Run: Run.ps1 -Probe WeaponRarityProbe -Label WeaponRarity -TimeoutSeconds 200
    // Weapon rarity (Assets/Scripts/Parts/WeaponRarity.cs, Data/Weapon Rarity.asset): the odds at each
    // enemy level, each rarity's damage and health range, the glow on the ground, which parts have one, and one epic weapon from pickup to
    // equipped, on the swap card and in a real hit. The odds in a real mission: LevelManagerProbe.
    public sealed class WeaponRarityProbe : EntityScript
    {
        IEnumerator<float> steps;
        float wait;
        int pass, fail;

        public override void OnCreate() { steps = Run(); }

        public override void OnUpdate(float dt)
        {
            if (steps == null || (wait -= dt) > 0f) return;
            try { if (steps.MoveNext()) { wait = steps.Current; return; } }
            catch (Exception ex) { Check(false, ex.ToString()); }
            steps = null;
            Log.Info("[RarityQA] " + pass + " passed; END failures=" + fail);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), fail.ToString());
        }

        void Check(bool ok, string msg)
        {
            if (ok) pass++; else fail++;
            Log.Info("[RarityQA] " + (ok ? "PASS " : "FAIL ") + msg);
        }

        static bool Near(float a, float b, float by = 0.01f) { return Math.Abs(a - b) <= by; }

        IEnumerator<float> Run()
        {
            yield return 1f;
            WeaponRarity asset = ScriptableObject.Load<WeaponRarity>("Data/Weapon Rarity.asset");
            Check(asset != null && asset.Tiers != null && asset.Tiers.Length == 3 && asset.LateLevel == 8, "Weapon Rarity.asset loads with 3 rarities");
            if (asset == null || asset.Tiers == null || asset.Tiers.Length != 3) yield break;
            RarityTier normal = asset.Tiers[0], rare = asset.Tiers[1], epic = asset.Tiers[2];
            Check(normal.Name == "Normal" && rare.Name == "Rare" && epic.Name == "Epic" && Near(epic.Colour.R, 0.8f) && Near(epic.DamageTo, 2.2f), "their names, colours and ranges are the file's");

            // The odds: the documented table, and what 6000 drops really give.
            int[] levels = { 1, 4, 7, 8, 20 };
            float[,] table = { { .90f, .10f, 0f }, { .63f, .32f, .05f }, { .26f, .50f, .24f }, { .15f, .55f, .30f }, { .15f, .55f, .30f } };
            PartData bow = PartData.Find("small_crossbow");
            for (int i = 0; i < levels.Length; i++)
            {
                int[] got = new int[3];
                for (int n = 0; n < 6000; n++) got[Array.IndexOf(asset.Tiers, MechPartStatRoll.CreateDrop(bow, MechPartStatRoll.NewSeed(), levels[i]).Rarity)]++;
                bool ok = true;
                string text = "";
                for (int t = 0; t < 3; t++)
                {
                    float chance = asset.ChanceAt(asset.Tiers[t], levels[i]), share = got[t] / 6000f;
                    ok &= Near(chance, table[i, t], 0.006f) && Near(share, chance, 0.03f) && (chance > 0f || got[t] == 0);
                    text += " " + asset.Tiers[t].Name + " " + (share * 100f).ToString("0") + "% (" + (chance * 100f).ToString("0") + "%)";
                }
                Check(ok, "level " + levels[i] + " drops:" + text);
            }

            // Every damaging weapon (and every part with health) rolls inside its rarity's range; the rest of its stats stay within 10%.
            bool inRange = true, others = true, none = true;
            int weapons = 0, bodies = 0;
            foreach (PartData part in PartData.All)
                for (int seed = 1; seed <= 60; seed++)
                {
                    PartData r = MechPartStatRoll.CreateDrop(part, seed, 8);
                    if (!WeaponRarity.AppliesTo(part)) { none &= r.Rarity == null && r.Damage == part.Damage && WeaponRarity.Of(part) == null; continue; }
                    if (seed == 1) { if (part.IsWeapon) weapons++; else bodies++; }
                    inRange &= part.Health == 0f ? r.Health == 0f : r.Health >= part.Health * r.Rarity.HealthFrom - .01f && r.Health <= part.Health * r.Rarity.HealthTo + .01f;
                    foreach (float[] d in new[] { new[] { part.Damage, r.Damage }, new[] { part.SplashDamage, r.SplashDamage } })
                        inRange &= d[0] == 0f ? d[1] == 0f : d[1] >= d[0] * r.Rarity.DamageFrom - .01f && d[1] <= d[0] * r.Rarity.DamageTo + .01f;
                    others &= (part.FireRate == 0f || Near(r.FireRate / part.FireRate, 1f, .1001f)) && (part.Speed == 0f || Near(r.Speed / part.Speed, 1f, .1001f)) && (part.RangeGolems == 0f || Near(r.RangeGolems / part.RangeGolems, 1f, .1001f))
                           && r.Ammo <= part.Ammo * 1.1f + .01f && r.Id == part.Id && r.Bullet == part.Bullet;
                }
            Check(inRange && weapons > 15 && bodies == 8, weapons + " weapons and " + bodies + " heads, torsos and legs: damage, splash and health stay in their rarity's range");
            Check(others, "their other stats keep the +-10% roll, identity and bullet untouched");
            Check(none && !WeaponRarity.AppliesTo(PartData.Find("shield")), "a part with no damage and no health (the Shield) has no rarity");
            PartData once = MechPartStatRoll.CreateDrop(bow, 77, 8), again = MechPartStatRoll.CreateDrop(once, 77, 8);
            Check(once.Rarity == again.Rarity && once.Damage == again.Damage && again.Base == bow, "same seed and level, same rarity and stats; a re-roll starts from the catalogue");
            Check(bow.Rarity == null && Near(bow.Damage, 70f) && WeaponRarity.Of(bow) == normal, "the shared Crossbow Arm asset is untouched and counts as Normal");
            Check(WeaponRarity.CurrentLevel == 1, "no level manager here: drops are level 1");

            // One epic, from the ground to the mech to a golem. (The Crossbow Arm has no pickup prefab; the Blaster has.)
            PartData blaster = PartData.Find("blaster");
            MechPlayer player = Entity.Find("Player").GetComponent<MechPlayer>();
            Check(player != null && player.Health != null && blaster.Pickup != null, "player " + (player != null) + ", health " + (player != null && player.Health != null) + ", pickup " + (blaster.Pickup != null));
            player.Health.SetMaximum(100000, true);
            Vector3 at = player.Transform.WorldPosition;
            Entity pickup = blaster.Pickup.Instantiate(at + new Vector3(40f, 1f, 0f), Quaternion.Identity);
            Entity golem = ScriptableObject.Load<EnemyData>("Data/Enemies/Golem Mace.asset").Prefab.Instantiate(at + new Vector3(0f, 1f, 45f), Quaternion.Identity);
            yield return .4f;
            MechPart epicBow = pickup.GetComponent<MechPart>();
            Check(epicBow != null && epicBow.Def != null, "the pickup has its MechPart");
            Check(epicBow.Def.IsRolled && epicBow.Def.Rarity != null && epicBow.Def.Rarity != epic, "a loose pickup rolls a rarity by itself (" + (epicBow.Def.Rarity != null ? epicBow.Def.Rarity.Name : "none") + ")");
            for (int seed = 1; seed < 500 && epicBow.Def.Rarity != epic; seed++) epicBow.RollLootStats(seed, 8);
            float damage = epicBow.Def.Damage;
            Check(epicBow.Def.Rarity == epic && damage >= 52.49f && damage <= 77.01f, "an epic Blaster: " + damage.ToString("0.0") + " damage (35 authored)");
            Log.Info("[RarityQA] " + MechPartStatRoll.Describe(epicBow.Def).Replace("\n", " "));

            // Its glow: the rarity's colour, on the ground under it.
            DropGlow glow = epicBow.Glow;
            Check(asset.Glow != null && glow != null && glow.Colour == epic.Colour && glow.Strength == epic.Glow, "it glows in the epic colour");
            if (glow == null) yield break;
            float under = pickup.Transform.WorldPosition.Y - epicBow.groundLift;
            Check(Near(glow.Entity.Transform.WorldPosition.Y, under, .02f) && Near(glow.Entity.Transform.WorldPosition.X, pickup.Transform.WorldPosition.X, .02f), "on the ground under the part");
            Beam shaft = Beam.Of(glow.Entity.FindChild("Shaft"));
            Light lamp = glow.Entity.FindChild("Light").Light;
            Check(shaft != null && shaft.On && Near(shaft.Color.B, 1f) && Near(shaft.Color.G, .2025f) && Near(lamp.Color.R, .8f) && lamp.Intensity > 0f, "its shaft and light have the colour");
            for (int seed = 1; seed < 500 && epicBow.Def.Rarity != rare; seed++) epicBow.RollLootStats(seed, 8);
            Check(epicBow.Glow != null && epicBow.Glow.Colour == rare.Colour, "a re-roll to rare turns it blue");
            for (int seed = 1; seed < 500 && epicBow.Def.Rarity != epic; seed++) epicBow.RollLootStats(seed, 8);

            // The swap card.
            PartSwapWindow card = null;
            Entity hud = Entity.Find(player.partSwapHudName);
            Entity anchor = hud != null ? hud.FindChild("LAnchor") : null;
            Entity window = anchor != null ? anchor.FindChild("PartSwapWindow") : null;
            if (window != null) card = window.GetComponent<PartSwapWindow>();
            Check(card != null, "found a swap card");
            if (card != null)
            {
                card.ShowPart(epicBow.Def);
                string name = card.Entity.FindChild("PartName").GetComponent<UIText>().Text, stat = card.Entity.FindChild("PartStat").GetComponent<UIText>().Text;
                string statNames = card.Entity.FindChild("PartStatName").GetComponent<UIText>().Text;
                Check(name.Contains("#CC73FF") && name.Contains("BLASTER") && statNames.StartsWith("Rarity\nDamage") && stat.StartsWith("<color=#CC73FF>Epic</color>\n"),
                    "the card: " + name + " | " + statNames.Replace("\n", ",") + " | " + stat.Replace("\n", ","));
                card.ShowPart(PartData.Find("shield"));
                Check(!card.Entity.FindChild("PartName").GetComponent<UIText>().Text.Contains("<color"), "a part without a rarity has no colour or Rarity line left over");
                card.ShowEmpty();
            }

            Check(player.Equip(epicBow, MechSocket.ArmL) && player.EquippedPart(MechSocket.ArmL).Rarity == epic && epicBow.Weapon.Def.Damage == damage, "equipped, it keeps its rarity and damage");
            Entity glowEntity = glow.Entity;
            yield return .2f;
            Check(epicBow.Glow == null && !glowEntity.IsAlive, "and its glow is gone");

            

            // An epic head from the ground to the mech: its health is the mech's.
            Entity headPickup = PartData.Find("golem_head").Pickup.Instantiate(at + new Vector3(44f, 1f, 0f), Quaternion.Identity);
            yield return .3f;
            MechPart head = headPickup.GetComponent<MechPart>();
            for (int seed = 1; seed < 500 && head.Def.Rarity != epic; seed++) head.RollLootStats(seed, 8);
            Check(head.Def.Rarity == epic && head.Def.Health >= 74.99f && head.Def.Health <= 110.01f && head.Glow != null, "an epic Golem Head: " + head.Def.Health.ToString("0.0") + " health (50 authored)");
            if (card != null)
            {
                card.ShowPart(head.Def);
                string headNames = card.Entity.FindChild("PartStatName").GetComponent<UIText>().Text, headStats = card.Entity.FindChild("PartStat").GetComponent<UIText>().Text;
                Check(headNames.StartsWith("Rarity\nHealth") && headStats.StartsWith("<color=#CC73FF>Epic</color>\n+"), "its card: " + headNames.Replace("\n", ",") + " | " + headStats.Replace("\n", ","));
                card.ShowEmpty();
            }
            PartData oldHead = player.EquippedPart(MechSocket.Head);
            Check(player.Equip(head, MechSocket.Head), "equipped the epic head");
            float parts = 0f;
            for (int s = 0; s < 7; s++) { PartData p = player.EquippedPart((MechSocket)s); if (p != null) parts += p.Health; }
            Check(Near(player.Health.Maximum, parts * GameBalance.Current.PlayerHealthMultiplier, .5f) && head.Def.Health > oldHead.Health, "the mech's maximum health counts it: " + player.Health.Maximum.ToString("0") + " (head " + oldHead.Health + " > " + head.Def.Health.ToString("0.0") + ")");
            Enemy target = golem.GetComponent<Enemy>();
            target.dropChancePercent = 0f;
            target.SetMaximum(5000f, true);
            Vector3 aim = target.Transform.WorldPosition, start = aim + new Vector3(0f, 0f, -6f);
            WeaponShots.Fire(player, epicBow.Weapon, epicBow.projectile, start, new Vector3(0f, 0f, 1f), aim, 1, 1f, new Random(1));
            for (int i = 0; i < 20 && target.CurrentHealth > 4999.9f; i++) yield return .05f;
            Check(Near(5000f - target.CurrentHealth, damage, .1f), "its shot takes " + (5000f - target.CurrentHealth).ToString("0.0") + " off a golem");
            Entity.Destroy(golem);

            // The Zoo pad drops for level 8, so epics turn up without a mission.
            Entity padEntity = Entity.Find("Weapon Drop Pad");
            ZooWeaponDropPad pad = padEntity != null ? padEntity.GetComponent<ZooWeaponDropPad>() : null;
            Check(pad != null && pad.rarityLevel == 8, "the Zoo's drop pad rolls rarities for level 8");
            if (pad == null) yield break;
            var seen = new List<string>();
            MethodInfo drop = typeof(ZooWeaponDropPad).GetMethod("Drop", BindingFlags.Instance | BindingFlags.NonPublic);
            var loose = (List<Entity>)typeof(ZooWeaponDropPad).GetField("loose", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pad);
            for (int i = 0; i < 40 && seen.Count < 3; i++)
            {
                drop.Invoke(pad, null);
                yield return .1f;
                MechPart part = loose[loose.Count - 1].GetComponent<MechPart>();
                if (part != null && part.Def.Rarity != null && !seen.Contains(part.Def.Rarity.Name)) seen.Add(part.Def.Rarity.Name);
            }
            Check(seen.Count == 3, "the pad drops every rarity (" + string.Join(", ", seen) + ")");
        }
    }
}
