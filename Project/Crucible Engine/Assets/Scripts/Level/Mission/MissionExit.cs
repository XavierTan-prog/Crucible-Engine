/*************************************************************************
* \file:         MissionExit.cs
* \author:       Jean David Vidal Cruzado
* \par:          Email: jeandavidvidal.c@digipen.edu
* \date          27 November 2026
* \version       1.3
* \brief         Ends a mission level: back to the menu once the mission is
*                complete, or failed because every player is down.
*
* \details
*    On the Sub Level Generator entity, next to MissionController.
*      Complete   MissionController.MissionCompleted: the HUD keeps
*                 "Mission complete", returnDelay seconds later menuScene
*                 loads.
*      Failed     every player (the generator's players: the "Player" tag)
*                 has a MechPlayer whose Health is dead: MissionController
*                 .Fail() (areas stop), then the death screen takes over
*                 (deathScreen, DeathScreen.cs): it waits for the player to
*                 choose Retry or Quest Board, and nothing loads by itself.
*                 A player entity without a MechPlayer counts as alive, so
*                 test scenes with a stand-in never fail.
*    Without the death screen the HUD shows the outcome and "Returning to
*    the main menu" (MissionController.ReturnNote). Every load goes through
*    Scene.Load, so the loading screen shows as usual. After a completed
*    mission the menu opens on its quest board (QuestBoard.MissionCompleted).
*    Multiplayer: the mission fails only once all players are down, and
*    there is no death screen yet, as nobody has decided who gets to choose.
*    There, and if the death screen can't be made, menuScene loads
*    deathReturnDelay seconds after the death and opens on its title.
*
* \history
*    -v1.3       the death screen: retry or quest board (Hugo)
*    -v1.2       a wait of its own after a death, to see the wreck (Hugo)
*    -v1.1       complete: the menu opens on the quest board (Hugo)
*    -v1.0       new: complete / all players dead -> main menu
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.@Scripts
{
    public sealed class MissionExit : EntityScript
    {
        public string menuScene = "Scenes/Game/Main Menu Scene V2.scene";   // inside Assets
        public float returnDelay = 4f;                                       // seconds the outcome shows first
        public float deathReturnDelay = 3f;                                  // the same after the last player died, where no death screen shows
        public Prefab deathScreen;                                           // Prefabs/UI/Death Screen
        public bool returnOnComplete = true;
        public bool returnOnDeath = true;

        private const string kReturnNote = "Returning to the main menu";

        private MissionController controller;
        private SubLevelGenerator generator;
        private float returnIn = -1f;          // < 0: not leaving yet
        private bool loadRequested;
        private Entity screenEntity;           // the death screen's copy, made at the start, hidden; null = none
        private DeathScreen screen;            // its script, which the engine adds a frame later
        private bool handedOver;               // the death screen decides what loads

        public override void OnUpdate(float deltaTime)
        {
            if (controller == null)
            {
                controller = Entity.GetComponent<MissionController>();
                generator = Entity.GetComponent<SubLevelGenerator>();
                if (controller == null) return;
                controller.MissionCompleted += OnCompleted;
                MakeDeathScreen();
            }
            if (handedOver) return;
            if (screen == null && screenEntity != null && screenEntity.IsAlive) screen = screenEntity.GetComponent<DeathScreen>();

            if (returnIn < 0f)
            {
                if (returnOnDeath && AllPlayersDown())
                {
                    controller.Fail();
                    if (SpawnDirector.Instance != null) SpawnDirector.Instance.Halted = true;   // no horde building up behind the screen
                    if (screenEntity != null && screen == null) Log.Warning("MissionExit: the death screen's prefab has no DeathScreen script");
                    handedOver = screen != null && !Network.IsOnline && screen.Show(generator, menuScene);
                    if (!handedOver) BeginReturn("every player is down", deathReturnDelay);
                }
                return;
            }

            if (loadRequested) return;
            returnIn -= deltaTime;
            if (returnIn > 0f) return;
            loadRequested = true;
            if (!Scene.Load(menuScene)) Log.Warning("MissionExit: could not load '" + menuScene + "' - check the path (inside Assets)");
            // Told only now, with the menu really on its way: set any earlier, quitting from the pause
            // menu during returnDelay would open the board too. State can't be Complete after a Fail().
            else if (controller.State == MissionState.Complete) QuestBoard.MissionCompleted();
        }

        // At the start of the mission, so that its pictures and font don't load in the middle of the death.
        private void MakeDeathScreen()
        {
            if (!returnOnDeath) return;
            screenEntity = deathScreen != null ? deathScreen.Instantiate() : null;
            if (screenEntity == null) Log.Warning("MissionExit: no death screen (Death Screen field) - a death goes back to the menu by itself");
        }

        public override void OnDestroy()
        {
            if (controller != null) controller.MissionCompleted -= OnCompleted;
        }

        private void OnCompleted()
        {
            if (returnOnComplete) BeginReturn("mission complete", returnDelay);
        }

        private void BeginReturn(string why, float delay)
        {
            if (returnIn >= 0f) return;
            returnIn = delay > 0f ? delay : 0.0001f;
            controller.ReturnNote = kReturnNote;
            Log.Info("MissionExit: " + why + " - back to " + menuScene + " in " + delay + " s");
        }

        // True when there is at least one player and every one with a MechPlayer is dead.
        private bool AllPlayersDown()
        {
            if (generator == null || controller.State == MissionState.Complete || controller.Failed) return false;
            List<Entity> players = generator.Players();
            if (players.Count == 0) return false;
            foreach (Entity p in players)
            {
                MechPlayer mech = p != null && p.IsAlive ? p.GetComponent<MechPlayer>() : null;
                if (mech == null || mech.Health == null || !mech.Health.IsDead) return false;
            }
            return true;
        }
    }
}
