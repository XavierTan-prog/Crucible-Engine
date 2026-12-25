"""refresh_animation.py - the one step after a Blender export (22 Dec 2026).

After copying a re-exported .glb into Assets/Models, run this instead of the two tools one by one:

  1. make_controllers.py --apply    the Set 1 controllers, for today's clips (a controller saved in the Animator panel
                                    is kept as it is: see that script)
  2. animation_events.py --apply    the clips' events the tools own: footsteps, the Blender markers, the attack timing
                                    (events made or moved by hand in the Timeline are kept)
  3. a check that every melee state's clip has the events gameplay waits for (Hit, Cancel): MISSING lines if not

    python Tools/refresh_animation.py                 from the "Crucible Engine" folder (or double-click refresh_animation.bat)
    python Tools/refresh_animation.py --check         report only, changes nothing
    python Tools/refresh_animation.py "<repo>/Project/Crucible Engine"

Anything else on the line (--force ...) is passed on to both tools. Returns 1 if either tool failed or skipped a file.
Then, in the Editor: nothing to do for the controllers and events (they reload); a changed .glb is reimported by itself.
"""
import glob, json, os, re, subprocess, sys

# The events gameplay waits for (22 Dec 2026): a melee swing's damage lands on its torso clip's Hit and the next attack
# is free from its Cancel; the Spinner's mace combo hits on Hit; a golem's slash lands on its body clip's Hit. A clip
# without one still plays (the scripts stand something in and say so in the Console, as an error), so it is checked
# here, where it is cheap to see: (controller, model, which states, the events each needs).
NEEDED = (('AC_TORSO_Specialist', 'TORSO_Specialist', r'(Sword|Mace)\w*_Attack(Chain)?_[LR]$', ('Hit', 'Cancel')),
          ('AC_TORSO_Spinner', 'TORSO_Spinner', r'(Sword|Mace)\w*_Attack(Chain)?_[LR]$', ('Hit', 'Cancel')),
          ('AC_TORSO_Spinner', 'TORSO_Spinner', r'MaceSpin_(Start|Hit)_[LR]$', ('Hit',)),
          ('AC_ENEMY_Fodder', 'ENEMY_Fodder', r'(MeleeSlash|SwordSlash_[LR])$', ('Hit',)),
          ('AC_ENEMY_Elite', 'ENEMY_Elite', r'MeleeSlash$', ('Hit',)))

def check_events(root):
    """Every state gameplay times by its clip has the events it needs, in every copy of the model's events file.
    Returns the lines to print for what is missing."""
    out = []
    for controller, model, states, needs in NEEDED:
        path = os.path.join(root, 'Assets', 'Animation', 'Set1', controller + '.animcontroller')
        try:
            doc = json.load(open(path, encoding='utf-8'))
        except (OSError, ValueError):
            out.append(f'{controller}: could not be read'); continue
        files = sorted(glob.glob(os.path.join(root, 'Assets', 'Models', '**', model + '.animevents'), recursive=True))
        if not files:
            out.append(f'{model}: no .animevents file beside the model'); continue
        for events in files:
            try:
                clips = json.load(open(events, encoding='utf-8')).get('clips', {})
            except (OSError, ValueError):
                out.append(f'{os.path.relpath(events, root)}: could not be read'); continue
            try:
                with open(events[:-len('.animevents')] + '.glb', 'rb') as f: head = f.read(20); text = f.read(int.from_bytes(head[12:16], 'little'))
                owns = {a.get('name') for a in json.loads(text).get('animations', [])}
            except (OSError, ValueError):
                owns = None
            for s in doc.get('states', []):
                if not re.search(states, s.get('name', '')): continue
                if owns is not None and s.get('clipName') not in owns: continue   # an older copy of the model without this clip: nothing to time
                have = {e.get('name') for e in clips.get(s.get('clipName', ''), [])}
                lacks = [n for n in needs if n not in have]
                if lacks:
                    out.append(f'{os.path.relpath(events, root).replace(os.sep, "/")}: {s.get("clipName") or s.get("name")} has no {" or ".join(lacks)}'
                               f' (state {s["name"]} of {controller}): put it on in the Animator panel\'s Timeline')
    return out

def main():
    here = os.path.dirname(os.path.abspath(__file__))
    args = sys.argv[1:]
    roots = [a for a in args if not a.startswith('--')]
    root = roots[0] if roots else os.path.dirname(here)
    if not os.path.isdir(os.path.join(root, 'Assets')):
        print('No Assets folder in', root); return 1
    flags = [a for a in args if a.startswith('--') and a not in ('--check', '--apply')]
    if '--check' not in args: flags.append('--apply')
    bad = 0
    for tool in ('make_controllers.py', 'animation_events.py'):
        print('=' * 20, tool, ' '.join(flags)); sys.stdout.flush()
        done = subprocess.run([sys.executable, os.path.join(here, tool), root] + flags, capture_output=True, text=True)
        sys.stdout.write(done.stdout); sys.stderr.write(done.stderr)
        if done.returncode or 'SKIPPED' in done.stdout or 'Traceback' in done.stderr:
            bad += 1
    print('=' * 20, 'events gameplay waits for')
    missing = check_events(root)
    for line in missing: print('MISSING   ', line)
    if not missing: print('every melee state has its Hit (and Cancel)')
    bad += 1 if missing else 0
    print('=' * 20)
    print('Something was skipped or failed: read the lines above.' if bad else
          ('Checked: nothing was written.' if '--check' in args else 'Done: controllers and events are up to date.'))
    return 1 if bad else 0

if __name__ == '__main__':
    sys.exit(main())
