using System;

namespace Crucible.Scripts
{
    // Run in the Escort mission: Run.ps1 -Probe LevelManagerEscortProbe -Scene "Game/Missions/Escort" -Label LevelManagerEscort -TimeoutSeconds 380
    // Checks the Level Manager counts the payload as an objective (with its checkpoints as
    // steps) and reports the payload, and that Escort has its Enemy Coordination.
    public sealed class LevelManagerEscortProbe : EntityScript
    {
        int failures, step;
        float age, mark;
        bool finished;
        LevelManager level;
        MissionController mission;
        SubLevelGenerator generator;
        EscortObjective escort;

        void Check(bool ok, string text)
        {
            if (!ok) failures++;
            Log.Info("[EscortLevelQA] " + (ok ? "PASS " : "FAIL ") + text);
        }

        void Finish()
        {
            finished = true;
            Log.Info("[EscortLevelQA] " + (level != null ? level.Summary() : "no level manager"));
            Log.Info("[EscortLevelQA] END failures=" + failures);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), failures.ToString());
        }

        static bool Near(float a, float b) { return Math.Abs(a - b) < 0.01f; }

        public override void OnUpdate(float dt)
        {
            if (finished) return;
            age += dt;
            if (age > 330f) { Check(false, "finished in time (step " + step + ", checkpoints " + (escort != null ? escort.CheckpointsPassed : -1) + ")"); Finish(); return; }

            if (mission == null)
            {
                Entity gen = Entity.Find("Sub Level Generator");
                if (gen == null) return;
                mission = gen.GetComponent<MissionController>();
                generator = gen.GetComponent<SubLevelGenerator>();
                escort = gen.GetComponent<EscortObjective>();
                return;
            }
            if (escort == null || escort.Payload == null || generator.Players().Count == 0 || !mission.HasMission) return;
            Entity player = generator.Players()[0];

            switch (step)
            {
                case 0:
                    level = LevelManager.Active;
                    Check(level != null, "Escort has an active LevelManager");
                    if (level == null) { Finish(); return; }
                    level.Refresh();
                    Check(EnemyHordeCoordinator.Active != null && EnemySpecialCoordinator.Active != null, "Escort has its Enemy Coordination entity");
                    Check(level.HasPayload && level.Escort == escort, "finds the payload objective");
                    Check(level.AreasTotal == 0 && level.ObjectivesTotal == 2 && level.ObjectivesCompleted == 0,
                        "objectives 0/" + level.ObjectivesTotal + " (the payload + the extract, no capture areas)");
                    Check(level.StepsTotal == escort.CheckpointTotal + 1 && level.StepsCompleted == 0,
                        "steps 0/" + level.StepsTotal + " (" + escort.CheckpointTotal + " checkpoints + the extract)");
                    Check(level.CurrentObjective == mission.Title && level.CurrentObjective.StartsWith("Escort the payload"), "current objective '" + level.CurrentObjective + "'");
                    Check(Near(level.PayloadHealth, escort.Health) && Near(level.PayloadMaximumHealth, escort.MaximumHealth) && level.PayloadHealth > 0f,
                        "payload health " + level.PayloadHealth + "/" + level.PayloadMaximumHealth);
                    Check(level.Player == player && level.PlayerState == LevelPlayerState.Alive, "the player is the player, not the payload");
                    escort.Payload.GetComponent<PayloadHealth>().ApplyDamage(100f);
                    level.Refresh();
                    Check(Near(level.PayloadHealth, escort.Health) && Near(level.PayloadHealthFraction, escort.Health / escort.MaximumHealth), "payload damage shows (" + level.PayloadHealth + ")");
                    step++;
                    break;

                case 1:   // walk with the payload to its first checkpoint
                    Vector3 p = escort.Payload.Transform.WorldPosition;
                    player.Transform.WorldPosition = new Vector3(p.X, p.Y + 1f, p.Z);
                    if (escort.State == EscortState.Advancing || escort.State == EscortState.Contested)
                    {
                        if (mark == 0f)
                        {
                            mark = age;
                            Check(level.PayloadState == escort.State, "payload state " + level.PayloadState);
                        }
                    }
                    if (escort.CheckpointsPassed < 1) return;
                    level.Refresh();
                    Check(level.CheckpointsPassed == escort.CheckpointsPassed && level.StepsCompleted == escort.CheckpointsPassed
                        && Near(level.ObjectiveProgress, (float)level.StepsCompleted / level.StepsTotal),
                        "checkpoint reached: steps " + level.StepsCompleted + "/" + level.StepsTotal + " (" + (level.ObjectiveProgress * 100f).ToString("0") + "%)");
                    Check(Near(level.CurrentObjectiveProgress, mission.ShowBar ? Math.Min(1f, mission.BarProgress) : 0f), "HUD bar progress matches (" + level.CurrentObjectiveProgress.ToString("0.00") + ")");
                    Check(level.ObjectivesCompleted == (escort.IsComplete ? 1 : 0), "the payload is one objective, not done until it arrives");
                    Finish();
                    break;
            }
        }
    }
}
