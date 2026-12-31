/*************************************************************************
* \file:         PauseMenu.cs
* \brief         In-game pause menu. Goes on the "PauseMenuParent" entity
*                (the screen-space UICanvas that holds Dim, Options, Abandon
*                and AreYouSure).
*
* \details
*    Esc            (the UI/Pause Input Action) shows the pause canvas
*                   (UICanvas.Enabled on this entity) and, pressed again, hides
*                   it - closing the options menu and the "Are you sure?" box
*                   with it. The mouse is freed while paused and given back on
*                   resume if it was captured before. The Player action map is
*                   off while paused (Hugo, 9 December 2026), so
*                   walking, firing and abilities stop behind the menu.
*
*    Button Action Ids (a UIButton whose On Click is "Custom"):
*        OpenOptions       Options button: shows OptionsCanvas, as MainMenuFlow does.
*        CloseOptions      OptionsCanvas' Done button: saves the settings, hides it.
*        OpenAreYouSure    Abandon button: switches on the AreYouSure entity's UIRect.
*        CloseAreYouSure   No button: switches that UIRect off again.
*    The Yes button is a plain LoadScene button and needs nothing here.
*
*    Everything starts hidden whatever the scene saved.
*
*    The two actions are Inspector fields (pauseInput = UI/Pause,
*    playerMapInput = any Player action, whose whole map goes off), saved
*    by id, so renaming them in the Input Actions window keeps the menu
*    working (Hugo, 12 December 2026).
*
*    While the death screen shows, this menu stays shut, and closes if it was
*    open when the mech was destroyed (Hugo, 24 December 2026).
**************************************************************************/
namespace Crucible.Scripts
{
    public sealed class PauseMenu : EntityScript
    {
        /// <summary>The options menu's own canvas (found by the name "OptionsCanvas" if left empty).</summary>
        public Entity optionsCanvas;

        /// <summary>The confirm box (found as a child named "AreYouSure" if left empty).</summary>
        public Entity areYouSure;

        /// <summary>The action that opens and closes the menu: UI/Pause (Escape, pad Start).</summary>
        public InputActionReference pauseInput;

        /// <summary>Any action of the map to switch off while paused (Player/Move): its whole map goes off.</summary>
        public InputActionReference playerMapInput;

        private UICanvas canvas;            // this entity's canvas: the pause menu itself
        private bool paused;
        private bool restoreMouseLock;      // the mouse was captured when the menu opened

        // Input Actions (Assets/Config/Game.inputactions). UI/Pause is Escape by default and not
        // rebindable. The Player map is switched off while paused, so nothing in the game reacts
        // to keys behind the menu (Unity: moveAction.action.actionMap.Disable()). The map is asked
        // for each time rather than kept: it is found by its name, which a rename changes.
        private InputAction pauseAction;
        private InputActionMap PlayerMap { get { return playerMapInput != null ? playerMapInput.Map : null; } }
        private bool playerMapWasOn;        // it was on when the menu opened: switch it back on

        public override void OnCreate()
        {
            canvas = Entity.GetComponent<UICanvas>();
            if (canvas == null) Log.Warning("PauseMenu: '" + Entity.Name + "' has no UICanvas.");
            // An empty field would throw every frame: warn once, and read an action that is never
            // pressed instead (id 0 finds nothing, quietly).
            pauseAction = pauseInput != null ? pauseInput.Action : InputActions.FindActionById(0);
            if (pauseInput == null) Log.Warning("PauseMenu: assign Pause Input (UI/Pause), or Escape does nothing.");
            if (playerMapInput == null) Log.Warning("PauseMenu: assign Player Map Input (any Player action), or the mech still moves while paused.");

            if (optionsCanvas == null) optionsCanvas = Entity.Find("OptionsCanvas");
            if (optionsCanvas == null) Log.Warning("PauseMenu: optionsCanvas is not set (no \"OptionsCanvas\" found).");
            if (areYouSure == null) areYouSure = Entity.FindChild("AreYouSure");
            if (areYouSure == null) Log.Warning("PauseMenu: areYouSure is not set (no \"AreYouSure\" child found).");

            // Hidden at start, whatever the scene saved. The mouse is left alone: CursorLock owns it.
            if (canvas != null) canvas.Enabled = false;
            SetAreYouSureOpen(false);
            SetOptionsOpen(false);
        }

        public override void OnUpdate(float deltaTime)
        {
            if (LoadingScreen.IsLoading) return;
            if (DeathScreen.IsShown) { SetPaused(false); return; }   // does nothing if it is shut already
            if (pauseAction.WasPressedThisFrame()) SetPaused(!paused);
            else if (paused && MenuPad.BackPressed) StepBack();
        }

        // B on the pad: shuts what is on top, the options, the question or the menu itself.
        private void StepBack()
        {
            UICanvas options = optionsCanvas != null ? optionsCanvas.GetComponent<UICanvas>() : null;
            if (options != null && options.Enabled) CloseOptionsAndSave();
            else if (areYouSure != null && areYouSure.IsEnabled<UIRect>()) SetAreYouSureOpen(false);
            else SetPaused(false);
        }

        // Leaving the scene paused (Abandon -> Yes, or Stop in the editor): the map states outlive
        // the scene, so the Player map must not stay off for the next one.
        public override void OnDestroy()
        {
            if (paused && playerMapWasOn && PlayerMap != null) PlayerMap.Enable();
        }

        // Every UIButton click reaches every script: pick out ours by Action Id.
        public override void OnUIAction(string actionId)
        {
            if (!paused) return;

            if (actionId == "OpenOptions") SetOptionsOpen(true);
            else if (actionId == "CloseOptions") CloseOptionsAndSave();
            else if (actionId == "OpenAreYouSure") SetAreYouSureOpen(true);
            else if (actionId == "CloseAreYouSure") SetAreYouSureOpen(false);
        }

        /*********************************************************************
         \brief  Shows (true) or hides (false) the whole pause menu.
         *********************************************************************/
        private void SetPaused(bool pause)
        {
            if (pause == paused) return;
            paused = pause;
            if (canvas != null) canvas.Enabled = pause;

            if (pause)
            {
                // Free the mouse so the buttons can be clicked; gameplay input only runs while it is captured.
                restoreMouseLock = Input.IsMouseLocked;
                Input.SetMouseLocked(false);
                InputActionMap map = PlayerMap;
                playerMapWasOn = map != null && map.Enabled;
                if (map != null) map.Disable();
                return;
            }

            // Closing the menu closes whatever is open inside it.
            SetAreYouSureOpen(false);
            CloseOptionsAndSave();
            if (restoreMouseLock) Input.SetMouseLocked(true);
            restoreMouseLock = false;
            // A key still held from the menu (the click on Resume) must be let go before it
            // counts again: InputActions does that for Buttons when a map comes back on.
            if (playerMapWasOn && PlayerMap != null) PlayerMap.Enable();
            playerMapWasOn = false;
        }

        /*********************************************************************
         \brief  Shows (true) or hides (false) the options menu: OptionsCanvas'
                 UICanvas on or off, like MainMenuFlow.SetOptionsOpen.
         *********************************************************************/
        private void SetOptionsOpen(bool open)
        {
            UICanvas options = optionsCanvas != null ? optionsCanvas.GetComponent<UICanvas>() : null;
            if (options == null)
            {
                if (optionsCanvas != null) Log.Warning("PauseMenu: '" + optionsCanvas.Name + "' has no UICanvas.");
                return;
            }

            // Both canvases are saved at sort order 0: make sure the options draw over the pause menu.
            if (open && canvas != null && options.SortOrder <= canvas.SortOrder)
                options.SortOrder = canvas.SortOrder + 1;
            options.Enabled = open;
        }

        // The Done button (and closing the pause menu): keep any changed settings, then hide the options.
        private void CloseOptionsAndSave()
        {
            UICanvas options = optionsCanvas != null ? optionsCanvas.GetComponent<UICanvas>() : null;
            if (options == null || !options.Enabled) return;

            if (!InputSettings.Save()) Log.Warning("PauseMenu: could not save settings.");
            options.Enabled = false;
        }

        // The AreYouSure entity's UIRect on or off: its children (Yes, No, text) go with it.
        private void SetAreYouSureOpen(bool open)
        {
            if (areYouSure == null) return;
            if (!areYouSure.SetEnabled<UIRect>(open))
                Log.Warning("PauseMenu: '" + areYouSure.Name + "' has no UIRect.");
        }
    }
}
