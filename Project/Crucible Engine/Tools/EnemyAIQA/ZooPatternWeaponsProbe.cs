using System;
using System.Collections.Generic;
using System.Reflection;
using Crucible;

namespace Crucible.Scripts
{
    // Run: Run.ps1 -Probe ZooPatternWeaponsProbe -Label ZooPatterns -TimeoutSeconds 240
    // The Zoo's two pattern test weapons (Assets/Data/Zoo, pickups "Zoo Pickup - Pattern Axe / Cannon")
    // against the real Throwing Axe and Cannon pickups next to them: same stats, picked up and fired by
    // the player, damage compared on the same targets.
    public sealed class ZooPatternWeaponsProbe : EntityScript
    {
        readonly Vector3 arena = new Vector3(-55f, 1.5f, -46f);
        MechPlayer player;
        Entity front, side;
        float frontDamage, sideDamage;
        int frontHits, sideHits;
        float wait;
        int failures, checks;
        IEnumerator<float> steps;
        bool completed;
        readonly PropertyInfo currentTarget = typeof(MechTargetLock).GetProperty("CurrentTarget");

        public override void OnCreate() { steps = CheckAll(); }
        public override void OnUpdate(float deltaTime)
        {
            if (completed) return;
            wait -= deltaTime;
            if (wait > 0f) return;
            try { if (steps.MoveNext()) { wait = steps.Current; return; } }
            catch (Exception error) { Check(false, "exception " + error); }
            completed = true;
            if (checks < 20) { failures++; Log.Error("[ZooPatternQA] Only " + checks + " checks ran"); }
            Log.Info("[ZooPatternQA] " + checks + " checks; END failures=" + failures);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), failures.ToString());
        }

        void Check(bool passed, string text)
        {
            checks++;
            if (!passed) failures++;
            Log.Info("[ZooPatternQA] " + (passed ? "PASS " : "FAIL ") + text);
        }

        void Note(string text) { Log.Info("[ZooPatternQA] NOTE " + text); }

        MechPart Part(string name)
        {
            Entity e = Entity.Find(name);
            return e != null ? e.GetComponent<MechPart>() : null;
        }

        // The stats that differ ("" = none). Id, Name, Pickup and Bullet are meant to differ.
        static string Differences(PartData a, PartData b)
        {
            var wrong = new List<string>();
            foreach (FieldInfo f in typeof(PartData).GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                if (f.Name == "Id" || f.Name == "Name" || f.Name == "Pickup" || f.Name == "Bullet" || f.IsNotSerialized) continue;
                object x = f.GetValue(a), y = f.GetValue(b);
                bool same = x == null ? y == null : x.Equals(y);
                if (!same && x != null && y != null && x.GetType() == y.GetType())   // asset references: the same asset?
                {
                    FieldInfo id = x.GetType().GetField("assetId", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (id != null) same = id.GetValue(x).Equals(id.GetValue(y));
                }
                if (!same) wrong.Add(f.Name + " " + x + " / " + y);
            }
            return string.Join(", ", wrong);
        }

        static bool Near(float a, float b, float share) { return Math.Abs(a - b) <= share * Math.Max(Math.Abs(a), Math.Abs(b)); }

        // Equips the pickup, stands the player in the arena with a target `distance` ahead (and one
        // `sideOffset` beside it), locks on and fires once; then waits `seconds` and reports the damage.
        IEnumerator<float> Fire(MechPart part, float distance, float sideOffset, float seconds, float[] result)
        {
            PartData def = part.Def;
            MechSocket socket = def.Kind == MechPartKind.Arm ? MechSocket.ArmL : MechSocket.ShoulderL;
            if (!part.IsMounted)
                Check(player.Equip(part, socket) && player.EquippedPart(socket) == def && part.IsMounted, def.Id + " is picked up (" + socket + ")");
            player.Transform.WorldPosition = arena;
            player.Transform.WorldRotation = Quaternion.Identity;
            front.Transform.WorldPosition = arena + new Vector3(0f, .3f, -distance);
            side.Transform.WorldPosition = arena + new Vector3(sideOffset, .3f, -distance);
            yield return .15f;
            currentTarget.GetSetMethod(true).Invoke(player.Targeting, new object[] { MechCombatTargets.Owning(front) });
            frontDamage = sideDamage = 0f;
            frontHits = sideHits = 0;
            bool fired = player.TryUseWeapon(part.Weapon, Time.ElapsedTime);
            Check(fired, def.Id + " fires");
            yield return seconds;
            result[0] = frontDamage; result[1] = frontHits; result[2] = sideDamage; result[3] = sideHits;
            Note(def.Id + ": target " + distance + " m ahead took " + frontDamage + " in " + frontHits + " hits; the one beside it " + sideDamage + " in " + sideHits);
        }

        IEnumerator<float> CheckAll()
        {
            yield return .8f;
            player = Entity.Find("Player")?.GetComponent<MechPlayer>();
            front = Entity.Find("QA target A");
            side = Entity.Find("QA target B");
            Check(player != null && front != null && side != null, "Zoo player and two targets");
            if (player == null || front == null || side == null) yield break;
            player.hitStop = false;
            var frontHealth = front.GetComponent<CombatHealth>();
            var sideHealth = side.GetComponent<CombatHealth>();
            frontHealth.SetMaximum(100000f, true);
            sideHealth.SetMaximum(100000f, true);
            MechCombatTargets.Register(front, (d, from) => { frontHealth.ApplyDamage(d); frontDamage += d; frontHits++; }, .25f);
            MechCombatTargets.Register(side, (d, from) => { sideHealth.ApplyDamage(d); sideDamage += d; sideHits++; }, .25f);

            MechPart realAxe = Part("arm_throwingaxe"), testAxe = Part("Zoo Pickup - Pattern Axe");
            MechPart realCannon = Part("shoulder_cannon_specialist"), testCannon = Part("Zoo Pickup - Pattern Cannon");
            Check(testAxe != null && testAxe.Def != null && testAxe.Def.Id == "zoo_pattern_axe", "the Pattern Axe pickup is in the Zoo");
            Check(testCannon != null && testCannon.Def != null && testCannon.Def.Id == "zoo_pattern_cannon", "the Pattern Cannon pickup is in the Zoo");
            Check(realAxe != null && realCannon != null, "the real axe and cannon pickups are there too");
            if (testAxe == null || testCannon == null || realAxe == null || realCannon == null || testAxe.Def == null || testCannon.Def == null) yield break;

            // A pickup holds a rolled copy of its part (stats +/- a little, PartData.Base): compare the assets.
            string axeDiff = Differences(realAxe.Def.Base ?? realAxe.Def, testAxe.Def.Base ?? testAxe.Def);
            string cannonDiff = Differences(realCannon.Def.Base ?? realCannon.Def, testCannon.Def.Base ?? testCannon.Def);
            Check(axeDiff == "", "Pattern Axe has the Throwing Axe's stats " + axeDiff);
            Check(cannonDiff == "", "Pattern Cannon has the Cannon's stats " + cannonDiff);
            Check(testAxe.Def.Bullet != null && testAxe.Def.Bullet != realAxe.Def.Bullet, "the test axe fires its own Bullet asset (" + (testAxe.Def.Bullet != null ? testAxe.Def.Bullet.AssetName : "none") + ")");
            Check(testCannon.Def.Bullet != null && testCannon.Def.Bullet != realCannon.Def.Bullet, "the test cannon fires its own Bullet asset");
            Check(testAxe.Def.Pickup != null && testCannon.Def.Pickup != null && testAxe.Def.Pickup != realAxe.Def.Pickup
                  && testCannon.Def.Pickup != realCannon.Def.Pickup, "each test weapon drops as its own pickup");

            // ---- Cannon: one shell, a direct hit plus splash, the target beside it caught by the splash only
            var real = new float[4];
            var test = new float[4];
            var run = Fire(realCannon, 14f, 2.5f, 1f, real);
            while (run.MoveNext()) yield return run.Current;
            run = Fire(testCannon, 14f, 2.5f, 1f, test);
            while (run.MoveNext()) yield return run.Current;
            // The player's damage multiplier moves a little from moment to moment, and splash falls off
            // with distance from where the shell lands: compare within a margin.
            // Each pickup's stats are rolled, so damage is compared as a share of its own Damage + SplashDamage.
            PartData rc = realCannon.Def, tc = testCannon.Def;
            float realShare = real[0] / (rc.Damage + rc.SplashDamage), testShare = test[0] / (tc.Damage + tc.SplashDamage);
            Check(real[1] == test[1] && Near(testShare, realShare, .05f), "Pattern Cannon: the target hit takes a direct hit plus splash, as the Cannon's does ("
                  + test[0] + " of " + (tc.Damage + tc.SplashDamage) + " vs " + real[0] + " of " + (rc.Damage + rc.SplashDamage) + ")");
            Check(real[3] == test[3] && Near(test[2] / tc.SplashDamage, real[2] / rc.SplashDamage, .2f), "Pattern Cannon: the one beside it takes the splash only ("
                  + test[2] + " of " + tc.SplashDamage + " vs " + real[2] + " of " + rc.SplashDamage + ")");
            Check(testCannon.Weapon.MagazineRounds == realCannon.Weapon.MagazineRounds
                  && tc.Ammo - testCannon.Weapon.RemainingAmmo == rc.Ammo - realCannon.Weapon.RemainingAmmo, "Pattern Cannon: one shell used and reloading, as the Cannon");

            // ---- Axe: thrown at a locked target 12 m away; out, hang, back. The real one hangs on the target
            // hitting it every 0.5 s; the pattern hits as it passes (out and back) and wobbles at full reach.
            real = new float[4];
            test = new float[4];
            run = Fire(realAxe, 12f, 30f, 4.5f, real);
            while (run.MoveNext()) yield return run.Current;
            run = Fire(testAxe, 12f, 30f, 4.5f, test);
            while (run.MoveNext()) yield return run.Current;
            Check(test[1] >= 2f, "Pattern Axe: hits the target on the way out and on the way back (" + test[1] + " hits)");
            Check(test[1] > 0f && real[1] > 0f && Near(test[0] / test[1] / testAxe.Def.Damage, real[0] / real[1] / realAxe.Def.Damage, .05f),
                  "Pattern Axe: each hit deals the weapon's Damage, as the axe's does (" + (test[1] > 0 ? test[0] / test[1] : 0f) + " of " + testAxe.Def.Damage
                  + " vs " + (real[1] > 0 ? real[0] / real[1] : 0f) + " of " + realAxe.Def.Damage + ")");

            // ...and a target at the axe's full reach is caught by the hang, as the real one's is.
            run = Fire(testAxe, 24.8f, 30f, 4.5f, test);
            while (run.MoveNext()) yield return run.Current;
            Check(test[1] >= 3f, "Pattern Axe: a target where it hangs is hit again every 0.5 s (" + test[1] + " hits)");
        }
    }
}
