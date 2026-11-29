using System;
using System.Reflection;

namespace Crucible.Scripts
{
    // Any scene with the player, e.g. Run.ps1 -Probe PlayerDomeSmokeProbe -Scene "Game/Missions/Liberation" -Label LiberationDome -TimeoutSeconds 120
    // Smoke check that the scene's player has the Shield Dome Prefab set and that the Shield head's dome
    // goes up (look spawned, projectiles registry) and comes down again.
    public sealed class PlayerDomeSmokeProbe : EntityScript
    {
        int failures, step;
        float age, mark;
        bool finished;
        MechPlayer mech;
        static readonly MethodInfo requestAbility = typeof(MechPlayer).GetMethod("RequestAbility", BindingFlags.NonPublic | BindingFlags.Instance);

        void Check(bool ok, string text)
        {
            if (!ok) failures++;
            Log.Info("[DomeQA] " + (ok ? "PASS " : "FAIL ") + text);
        }

        void Finish()
        {
            finished = true;
            Log.Info("[DomeQA] END failures=" + failures);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), failures.ToString());
        }

        public override void OnCreate()
        {
            // The full Spinner set, as the menu's Teal slot gives it.
            TorsoSelector.HasChoice = true;
            TorsoSelector.ChosenPartId = "spinner_torso";
            TorsoSelector.ChosenHeadPartId = "shield_head";
            TorsoSelector.ChosenLegsPartId = "big_ball_legs";
        }

        public override void OnUpdate(float dt)
        {
            if (finished) return;
            age += dt;
            if (age > 90f) { Check(false, "finished in time (step " + step + ", player " + (mech != null) + ")"); Finish(); return; }
            if (mech == null)
            {
                Entity player = Entity.FindWithTag("Player") ?? Entity.Find("Player");
                mech = player != null ? player.GetComponent<MechPlayer>() : null;
                if (mech != null) mark = age;
                return;
            }
            if (age - mark < 2f || LoadingScreen.IsLoading) return;
            switch (step)
            {
                case 0:
                    Check(mech.shieldDomePrefab != null, "the player has the Shield Dome Prefab");
                    MechPartDef head = mech.EquippedPart(MechSocket.Head);
                    Check(head != null && head.Id == "shield_head", "the menu set's Shield head is on (" + (head != null ? head.Id : "-") + ")");
                    requestAbility.Invoke(mech, new object[] { MechSocket.Head, Time.ElapsedTime });
                    Check(mech.DomeRaised && MechProjectileShields.Count == 1, "Tab raises the dome");
                    mark = age; step++;
                    break;
                case 1:
                    if (age - mark < 0.3f) return;
                    Entity look = Entity.Find("Shield Dome");
                    Check(look != null && Math.Abs(look.Transform.Scale.X - mech.DomeRadius * 2f) < 0.01f, "dome look in the scene, " + (look != null ? look.Transform.Scale.X.ToString("0") : "-") + " m across");
                    mark = age; step++;
                    break;
                case 2:
                    if (age - mark < 10.5f) return;
                    Check(!mech.DomeRaised && MechProjectileShields.Count == 0 && Entity.Find("Shield Dome") == null, "dome down after 10 s");
                    Finish();
                    break;
            }
        }
    }
}
