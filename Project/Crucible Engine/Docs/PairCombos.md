# Pair combos: two melee weapons at once

With a sword or a mace on **both** arms the mech has combos that one weapon alone does not have. They work with the Golem
Torso and the Spinner Torso, as test versions on the branch `Hugo-Test-Combo`. With a gun, an axe or nothing on one arm, the weapon
plays its own swings as before. The timing, damage and push numbers are starting values and can be changed.

- [What each combo does](#what-each-combo-does)
- [Where the numbers are](#where-the-numbers-are)
- [Which file does what](#which-file-does-what)
- [Change how a move looks](#change-how-a-move-looks)
- [Replace a clip by an animator's](#replace-a-clip-by-an-animators)
- [Careful: exporting a model again](#careful-exporting-a-model-again)
- [Things that go wrong](#things-that-go-wrong)
- [Known issues](#known-issues)

## What each combo does

Seconds are from the click to the hit. 100 % is the weapon's own damage (sword 100, mace 150).

| On the arms | What to press | Golem Torso | Spinner Torso |
|---|---|---|---|
| Two swords | Either button, four clicks (or hold). The first click's arm leads. | One-two (0.34 and 0.62 s), heavy slash (0.70), spinning backhand (0.58), double spin (0.47 and 0.57). 3.75 s | One-two (0.68 and 0.86 s), heavy slash (0.56), backhand (0.36 and 0.60), four turns (0.40, 0.56, 0.70, 0.92). 4.34 s |
| Two maces | Either button, for as long as you like. The arms take turns. | A bonk every 0.78 s, getting faster (up to 1.2 times) | The same, every 0.76 s |
| Sword and mace, **sword first** | Two swings with the sword, then one click of the mace's button | Big bonk: one haymaker (0.86 s, 415 %). The mace stays in the floor for a moment | Big bonk: one smooth turn (0.94 s, 415 %) |
| Sword and mace, **mace first** | Two swings with the mace, then one click of the sword's button | Crush and skewer: mace (0.52 s), then a stab (0.98 s) | Crush and sweep: one full spin, mace (0.60 s), then sword (0.84 s) |

- A button that is only held never starts a finisher (Big bonk, Crush and skewer). It takes a click.
- Only the **last hit** of a combo knocks a golem away. Every hit before it nudges it 15 cm. One sword alone follows the same rule: its
  third swing knocks back. A mace's own combo has no last hit, so every slam of one or two maces pushes 30 cm.
- A dash ends any recovery at once.
- On the Spinner the backhand, the four turns and the crush and sweep hit everything around the mech.
- After the Spinner's mace turns, the finisher waits until the turn it is in is over.

## Where the numbers are

Select the player, then **MechPlayer > Dual Melee**. The defaults are in `Assets/Scripts/Player/MechPlayer.DualMelee.cs`.
The Golem Torso's moves are in the list itself, the Spinner's are in its **Spinner** part.

| Number | What it does |
|---|---|
| Use Dual Combos | Off: no pair combos at all |
| Finisher After | Swings with one arm before the other arm's click is the finisher |
| Hits > At | Seconds from the click to the hit. Keep it where the clip has its hit, see below |
| Hits > Damage | Percent of the weapon's damage |
| Hits > Freeze, Shake, Hit Width, All Round | Hit stop, camera shake, size of the hit area, hits all around |
| Recovery | Seconds after the last hit until the next attack. A dash ends it |
| Walk Speed | Percent of the walking speed during the move |
| Last Push | Metres of knockback of a combo's last hit. One for each finisher, and one for the last click of two swords |
| Twin Mace Speeds | How the two-mace chain speeds up |
| Brace From, Brace Seconds | After this many slams of two maces in a row a golem is no longer pushed. 0 = off |

The small pushes are in **MechPlayer > Motion Values** (`MechPlayer.Swings.cs`), because one weapon alone uses them too:

| Number | What it does |
|---|---|
| Early Push | Metres, for every hit that has more of its combo to come |
| Mace Push | The same for the slams of one or two maces |
| Small Push Seconds | How long such a push takes. A golem cannot walk meanwhile, so keep it short |
| Small Pushes | Off: one weapon alone uses the Push of each swing in the list again |

Tick **Motion Values > Log Swings** to see every hit with its time, damage and push in the Console.

On one golem the Golem Torso does about 240 % a second with two swords. The Spinner does about 210 %, because it hits all around.

**If you move At**, the clip plays faster or slower to fit. A little is fine. For more, move the hit in the clip instead.

## Which file does what

Paths are from `Project/Crucible Engine`.

| File | What is in it |
|---|---|
| `Assets/Scripts/Player/MechMeleeCombo.cs` | The rules: what a click does next |
| `Assets/Scripts/Player/MechPlayer.DualMelee.cs` | The numbers, and playing a move |
| `Assets/Scripts/Player/MechPlayer.Swings.cs` | One weapon's swings (Motion Values), and the small pushes |
| `Assets/Scripts/Player/MechPlayer.StuckMace.cs` | The mace that stays in the floor |
| `Assets/Scripts/Player/MechPlayer.FinisherEffects.cs` | The finishers' effects |
| `Assets/Scripts/Animation/MechAnimation.cs` | The Combo numbers 4 to 10 that name a move's animator state |
| `Tools/make_controllers.py` | Writes the animator controllers in `Assets/Animation/Set1`. Do not edit those by hand |
| `Tools/animation_events.py` | The Hit, Cancel and Trail moments of every clip (`TIMINGS`, in frames, 30 a second) |
| `Tools/append_clips.py` | Puts clips into a `.glb` and leaves the rest of the file as it is |
| `Tools/ComboPreview/` | The moves as poses, and the preview clips |

The clips. `_L` or `_R` is the arm that **leads** for two swords, and the arm that **hits** for everything else.

| Model | Clips |
|---|---|
| `Golem model/TORSO_Specialist.glb` | `TorsoSpecialist_` + `SwordJabs`, `SwordHeavy`, `SwordWhirl`, `SwordTwinSpin`, `MaceBonk`, `MaceCrush`, `SwordSkewer` + `_Attack_L/_R` |
| `Golem model/HEAD_Specialist.glb` | the same with `HeadSpecialist_` |
| `Golem model/TORSO_Spinner.glb` | `TorsoSpinner_` + `SwordJabs`, `SwordHeavy`, `SwordWhirl`, `SwordTwinSpin`, `MaceBonk`, `MaceCrush` (sword's sweep included), `MaceTwin` + `_Attack_L/_R` |
| `Golem1 Weapons/ARM_CrystalMace.glb` | `Mace_SlamBonk`, `Mace_SlamCrush` (Golem Torso), `Mace_SpinBonk`, `Mace_SpinCrush`, `Mace_SpinTwin` (Spinner) + `_Attack_L/_R` |

## Change how a move looks

You need Blender 5.1 (the previews were made with 5.1.2; a portable copy is fine) and Python 3 with `numpy`. Nothing else has to be installed.
Blender's own Python has numpy, so it works for every command here.

The rule: a combo's moves are made out of **that torso's own swings**, and the swings before a finisher stay
exactly as they are in the game.

1. **Change the pose.** Golem Torso: `moves.py`. Spinner: `spinrig.py`. Both are lists of (time, value).
2. **Look at single moments**, which takes seconds instead of minutes:

   ```powershell
   cd "Project/Crucible Engine/Tools/ComboPreview"
   $env:BLENDER = "<path to>\blender.exe"
   python make_clip.py HighGame look --stills 0.5,0.9,1.4
   ```

3. **Render the clip**, then the old one next to the new one:

   ```powershell
   python make_clip.py HighGame new.mp4 --old old_pictures --labels Before Now
   ```

   A render keeps its pictures in `<name>_pictures`. That folder is the `--old` of the next version, so render the old
   move once before you change it. A render that was stopped goes on where it was.

4. **Turn it into engine clips.** In `Project/Crucible Engine`:

   ```powershell
   python Tools/ComboPreview/bake_golem.py Assets/Models golem
   python Tools/append_clips.py "Assets/Models/Golem model/TORSO_Specialist.glb" --json golem_torso.json --replace
   python Tools/append_clips.py "Assets/Models/Golem model/HEAD_Specialist.glb" --json golem_head.json --replace
   python Tools/append_clips.py "Assets/Models/Golem1 Weapons/ARM_CrystalMace.glb" --json golem_mace.json --replace
   ```

   For the Spinner: `bake_spinner.py`, which writes `spinner_torso.json` (for `TORSO_Spinner.glb`) and `spinner_mace.json`
   (for `ARM_CrystalMace.glb`). Name clips after `--replace` to change only those. Delete the `.json` files afterwards.

5. **If the hit moved or the clip got longer or shorter**, change its row in `TIMINGS` (`Tools/animation_events.py`) and the hit's At
   (`MechPlayer.DualMelee.cs`). They have to say the same moment: At in seconds = frame / 30.
6. Run `python Tools/refresh_animation.py .` and read what it prints. See "Things that go wrong" for the legs.
7. **Build the engine** (or open the editor), so that the models are compiled. Commit the changed `.glb`, its `.meta`, its
   `.animevents`, the controllers and the compiled models (`Resources/Models/**/*.cmodel` and their `.meta`).

The shows that match the game, all from the game's camera:

| Move | Golem Torso | Spinner Torso |
|---|---|---|
| Two swords | `HighGame` (`HighWalk` while walking) | `OwnTwin` |
| Big bonk | `BonkAGame` | `OwnBonk` |
| Crush and skewer | `ThrustGame` | `OwnSkew` |

All shows are in `shows.py`. The game's camera there is `GAME`: it stands at (-1.4, 4.258, -8.678), looks along (0, -2.079, 9.781) and has a
17.54 mm lens (+x is the mech's left, +y up, +z ahead, in metres). The clips run at 50 pictures a second, 960 wide.
The preview's effects are stand-ins made in Blender, not the game's.

## Replace a clip by an animator's

Export it under the **same clip name** from the same rig. Then either keep the model file and put only that clip in:

```powershell
python Tools/append_clips.py "Assets/Models/Golem model/TORSO_Specialist.glb" --from new_export.glb --replace TorsoSpecialist_MaceBonk_Attack_L TorsoSpecialist_MaceBonk_Attack_R
```

or export the whole model, see the next part. Then go on from step 5 above. The head and the mace have clips of their own for the same
move, so they need new ones too if the timing changes.

## Careful: exporting a model again

`TORSO_Specialist`, `HEAD_Specialist`, `TORSO_Spinner` and `ARM_CrystalMace` have clips that are **not in the .blend files**. A new export
of any of them loses these clips, and the combos then play the weapons' plain swings. So after an export, take them over from the
model as it was:

```powershell
git show "HEAD:./Assets/Models/Golem model/TORSO_Specialist.glb" > old.glb     # in cmd or Git Bash. Windows PowerShell breaks the file
python Tools/append_clips.py "Assets/Models/Golem model/TORSO_Specialist.glb" --from old.glb
```

It adds every clip the new file does not have, and says which. That also brings back a clip you removed on purpose, so name
the clips if there are any. The bones must still have the same names and the same rest pose.

## Things that go wrong

- **The arms freeze after a swing.** A transition out of a clip that does not loop has an Exit Time above 1. The engine never gets
  there. To hold a pose, put the held pose into the clip and leave at 1.
- **The swing plays too fast or too slow.** At and the clip's Hit are not the same moment.
- **The hit never lands, or late.** The clip's Hit is missing. `animation_events.py` skips a clip whose length does not
  match its row in `TIMINGS` (half a frame is allowed), and says so.
- **`refresh_animation.py` skips `AC_LEGS_Biped` and `AC_LEGS_Ball`.** Known, and not about the combos. It then also drops their two
  parts from `Assets/Animation/Set1/README.md`: put those back before you commit.
- **The change does not show in the game.** The `.cmodel` is old: build the engine, and commit the new one.
- **A move works in the preview and not in the game.** The preview reads the poses, the game reads the clips. Do steps 4 to 7.
- **A torso without the clips** plays the weapon's own swings instead (Stand In), so a missing clip gives no error.
- The Combo numbers 4 to 10 are in `MechAnimation.cs` and in `make_controllers.py`. Change both.

## Known issues

- Pressing the Spin ability during a swing starts it about 2 seconds late, so it spins for less time. One sword alone does this too.
- Dashing out of the Spinner's last click of two swords makes the disc jump for one frame.
