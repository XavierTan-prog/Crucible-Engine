"""animator_clip_names.py - gives every state of the project's animation controllers its clip's NAME.

Since animation plan step 1 (18 Dec 2026) a controller state can name its clip ("clipName"), and the name
wins over the clip's number when the controller meets its model. A re-export that adds or reorders clips
then keeps every state on the right clip. Older controllers have numbers only. This script finds, for each
controller, the models it is used with (every AnimatedModel in Assets' scenes and prefabs, with the
MeshRenderer beside it), reads their clip names from the .glb, and adds each state's clip name.

    python animator_clip_names.py "<repo>/Project/Crucible Engine"            report only, changes nothing
    python animator_clip_names.py "<repo>/Project/Crucible Engine" --apply    add the names
    ... --skip="Animation/Zoo/Zoo Fodder.animcontroller"                     leave one alone (repeatable)

The names written are the ones the numbers play TODAY. A controller whose numbers have already drifted onto
the wrong clips must be put right first (in the Animator panel), or skipped: naming it would keep the wrong
clips for good. The report lists every state with the clip it plays, to look over before --apply.

A name is added only when every model the controller is used with gives that clip number the same name,
and the name is not shared by two clips of one model. Everything else is reported and left alone:
open such a controller in the Animator panel with its model's entity selected and Save (the panel adds
the names itself from then on). The files are changed by inserting one line per state after its "clip"
line, so nothing else in them moves. Plain Python 3, nothing to install.
"""
import glob, json, os, re, struct, sys

NONE = 4294967295


def glb_clips(path):
    try:
        if path.lower().endswith('.gltf'):
            return [a.get('name', '') for a in json.load(open(path, encoding='utf-8')).get('animations', [])]
        with open(path, 'rb') as f:
            data = f.read()
        n = struct.unpack('<I', data[12:16])[0]
        return [a.get('name', '') for a in json.loads(data[20:20 + n]).get('animations', [])]
    except (OSError, ValueError, struct.error):
        return None


def read_meta(path):
    try:
        return dict(l.strip().split('=', 1) for l in open(path, encoding='utf-8', errors='ignore') if '=' in l)
    except OSError:
        return {}


def usages(assets):
    """{controller guid: set of model guids} from every scene and prefab."""
    found = {}

    def walk(o):
        if isinstance(o, dict):
            comps = o.get('components')
            if isinstance(comps, dict):
                anim, mesh = comps.get('AnimatedModel'), comps.get('MeshRenderer')
                if isinstance(anim, dict) and isinstance(mesh, dict) and anim.get('controllerAsset') and mesh.get('modelAsset'):
                    found.setdefault(int(anim['controllerAsset']), set()).add(int(mesh['modelAsset']))
            for v in o.values():
                walk(v)
        elif isinstance(o, list):
            for v in o:
                walk(v)

    for pattern in ('*.scene', '*.cprefab'):
        for path in glob.glob(os.path.join(assets, '**', pattern), recursive=True):
            try:
                walk(json.load(open(path, encoding='utf-8')))
            except (OSError, ValueError):
                print('  (could not read', os.path.relpath(path, assets), ')')
    return found


def add_names(text, names):
    """Inserts "clipName" after each state's "clip" line. names[i] is None to leave state i alone."""
    newline = '\r\n' if '\r\n' in text else '\n'
    lines = text.split(newline)
    clip_lines = [i for i, l in enumerate(lines) if re.match(r'\s*"clip"\s*:\s*\d+\s*,?\s*$', l)]
    if len(clip_lines) != len(names):
        return None
    for i, name in reversed(list(zip(clip_lines, names))):
        if name is None:
            continue
        line = lines[i]
        indent = line[:len(line) - len(line.lstrip())]
        if line.rstrip().endswith(','):
            lines.insert(i + 1, f'{indent}"clipName": {json.dumps(name)},')
        else:
            lines[i] = line.rstrip() + ','
            lines.insert(i + 1, f'{indent}"clipName": {json.dumps(name)}')
    return newline.join(lines)


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args:
        print(__doc__); return 1
    assets = os.path.join(args[0], 'Assets'); apply = '--apply' in sys.argv
    skip = {a.split('=', 1)[1].replace('\\', '/') for a in sys.argv[1:] if a.startswith('--skip=')}
    if not os.path.isdir(assets):
        print('No Assets folder in', args[0]); return 1
    by_guid = {}
    for meta in glob.glob(os.path.join(assets, '**', '*.meta'), recursive=True):
        guid = read_meta(meta).get('guid')
        if guid:
            by_guid[int(guid, 16)] = meta[:-len('.meta')]
    used = usages(assets)
    clips_of = {}
    totals = {'named': 0, 'files': 0, 'skipped': 0}
    for path in sorted(glob.glob(os.path.join(assets, '**', '*.animcontroller'), recursive=True)):
        rel = os.path.relpath(path, assets).replace(os.sep, '/')
        if rel in skip:
            print(f'skipped   {rel} (--skip)'); totals['skipped'] += 1; continue
        guid = read_meta(path + '.meta').get('guid')
        text = open(path, encoding='utf-8', newline='').read()
        data = json.loads(text)
        states = data.get('states', [])
        models = sorted(used.get(int(guid, 16), set())) if guid else []
        model_paths = [by_guid.get(m) for m in models]
        names, notes = [], []
        for m, mp in zip(models, model_paths):
            if mp is None:
                notes.append(f'its model {m:016X} is not in Assets')
            elif mp not in clips_of:
                clips_of[mp] = glb_clips(mp)
        lists = [clips_of[mp] for mp in model_paths if mp and clips_of.get(mp) is not None]
        for s in states:
            clip, has = s.get('clip', NONE), s.get('clipName')
            if has:
                for mp, lst in zip(model_paths, lists):
                    if has not in lst:
                        notes.append(f'state "{s["name"]}" names "{has}", which {os.path.basename(mp)} does not have')
                names.append(None); continue
            if clip == NONE:
                names.append(None); continue
            if not lists:
                names.append(None); continue
            candidates = {lst[clip] if clip < len(lst) else None for lst in lists}
            if len(candidates) != 1 or None in candidates or '' in candidates:
                notes.append(f'state "{s["name"]}" (clip {clip}): its models disagree or the clip is missing or unnamed: '
                             + ', '.join(repr(c) for c in sorted(candidates, key=str)))
                names.append(None); continue
            name = candidates.pop()
            if any(lst.count(name) != 1 for lst in lists):
                notes.append(f'state "{s["name"]}" (clip {clip}): "{name}" is the name of more than one clip')
                names.append(None); continue
            names.append(name)
        todo = sum(n is not None for n in names)
        if not models:
            print(f'not used  {rel}: no scene or prefab uses it; open it in the Animator with its model and Save')
            totals['skipped'] += 1; continue
        where = ', '.join(os.path.relpath(mp, assets).replace(os.sep, '/') if mp else f'{m:016X}' for m, mp in zip(models, model_paths))
        if todo:
            new = add_names(text, names)
            if new is None:
                print(f'SKIPPED   {rel}: its "clip" lines are not one per line; open it in the Animator and Save'); totals['skipped'] += 1; continue
            check = json.loads(new)
            for s, n in zip(check['states'], names):
                if n is not None:
                    assert s.pop('clipName') == n
            assert check == data, rel
            print(f'{"NAMED    " if apply else "would name"} {rel}: {todo} of {len(states)} states   (models: {where})')
            print('            ' + '; '.join(f'{s["name"]} = {n}' for s, n in zip(states, names) if n is not None))
            if apply:
                open(path, 'w', encoding='utf-8', newline='').write(new)
            totals['named'] += todo; totals['files'] += 1
        else:
            print(f'same      {rel}   (models: {where})')
        for n in notes:
            print('            note:', n)
    print(f'{totals["named"]} states in {totals["files"]} controllers {"named" if apply else "would be named"}; '
          f'{totals["skipped"]} controllers left alone (see above).')
    if not apply:
        print('Nothing was written. Run again with --apply.')
    return 0


if __name__ == '__main__':
    sys.exit(main())
