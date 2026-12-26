#!/usr/bin/env python3
# Begin Header *************************************************************************
"""
    \\file append_clips.py
    \\author Hugo Low Ren Hao (low.h@digipen.edu)
    \\brief
            Adds animation clips to a .glb model without exporting it again.

            Blender writes the whole model anew on every export, so a clip that was made elsewhere would cost a new
            mesh, new clip numbers and a new check of all of it. This only adds: the clips go behind the ones that are
            there, and every byte of the meshes, skins and old clips stays where it was. It checks that before it
            writes.

                python append_clips.py <model.glb> --from <other.glb> [clip ...]

            takes the named clips (none named: every clip <model.glb> does not have) from another copy of the model.
            After an artist exports a model again, this carries the clips that only the game's copy had over to it.

                python append_clips.py <model.glb> --json <clips.json>

            takes them from a list of keys by bone name:
                {"<clip>": {"times": [s, ...], "bones": {"<bone>": {"translation": [[x, y, z], ...], "rotation": [[x, y, z, w], ...]}}}}
            Bones that are not listed stay at rest for the length of the clip.

                python append_clips.py <model.glb> --json <clips.json> --replace [clip ...]

            also takes clips the model has already: the new version goes in the old one's place, so every clip keeps its
            number. The old one's keys stay in the file, unused (a few dozen KB a clip; the game's own copy of the model,
            the .cmodel, does not have them). Works with --from too. None named: every clip of the list.

            Run Tools/refresh_animation.bat afterwards: the controllers and the events learn of the new clips there.
            Plain Python 3, nothing to install.
"""
# End Header ***************************************************************************
import json, struct, sys

WIDTH = {'translation': 3, 'rotation': 4, 'scale': 3}
REST = {'translation': [0.0, 0.0, 0.0], 'rotation': [0.0, 0.0, 0.0, 1.0], 'scale': [1.0, 1.0, 1.0]}


def load(path):
    with open(path, 'rb') as f:
        data = f.read()
    if data[:4] != b'glTF':
        raise SystemExit(f'{path} is not a .glb file')
    n = struct.unpack('<I', data[12:16])[0]
    size = struct.unpack('<I', data[20 + n:24 + n])[0]
    return json.loads(data[20:20 + n]), data[28 + n:28 + n + size]


def save(path, doc, binary):
    text = json.dumps(doc, separators=(',', ':'), ensure_ascii=False).encode('utf-8')
    text += b' ' * (-len(text) % 4)          # both chunks must end on 4 bytes: JSON with spaces, BIN with zeros
    binary += b'\0' * (-len(binary) % 4)
    with open(path, 'wb') as f:
        f.write(struct.pack('<4sII', b'glTF', 2, 28 + len(text) + len(binary)))
        f.write(struct.pack('<I4s', len(text), b'JSON') + text)
        f.write(struct.pack('<I4s', len(binary), b'BIN\0') + binary)


def values(doc, binary, index):
    """An accessor's rows of floats."""
    a = doc['accessors'][index]
    view = doc['bufferViews'][a['bufferView']]
    width = {'SCALAR': 1, 'VEC3': 3, 'VEC4': 4}[a['type']]
    if a['componentType'] != 5126 or view.get('byteStride', width * 4) != width * 4:
        raise SystemExit('an animation that is not packed floats: export it with the usual settings')
    start = view.get('byteOffset', 0) + a.get('byteOffset', 0)
    return [list(struct.unpack_from(f'<{width}f', binary, start + i * width * 4)) for i in range(a['count'])]


def clips_of(doc, binary):
    """{clip: [(bone, path, interpolation, times, rows)]}"""
    out = {}
    for clip in doc.get('animations', []):
        rows = []
        for c in clip['channels']:
            s = clip['samplers'][c['sampler']]
            rows.append((doc['nodes'][c['target']['node']]['name'], c['target']['path'], s.get('interpolation', 'LINEAR'),
                         [t[0] for t in values(doc, binary, s['input'])], values(doc, binary, s['output'])))
        out[clip['name']] = rows
    return out


def clips_from_json(path, doc):
    """The same, from the list of keys. The bones the model's own clips move and the list leaves out get their rest pose."""
    nodes = {n['name']: n for n in doc['nodes']}
    moved = []
    for clip in doc.get('animations', []):
        for c in clip['channels']:
            key = (doc['nodes'][c['target']['node']]['name'], c['target']['path'])
            if key not in moved:
                moved.append(key)
    out = {}
    for name, clip in json.load(open(path, encoding='utf-8')).items():
        rows = []
        given = {(bone, p): v for bone, paths in clip['bones'].items() for p, v in paths.items()}
        for bone, p in moved + [k for k in given if k not in moved]:
            if (bone, p) in given:
                rows.append((bone, p, 'LINEAR', clip['times'], given[(bone, p)]))
            else:
                rest = nodes[bone].get(p, REST[p])
                rows.append((bone, p, 'STEP', [clip['times'][0], clip['times'][-1]], [rest, rest]))
        out[name] = rows
    return out


def append(doc, binary, name, rows):
    """Puts one clip behind the others, or in the place of the one with its name. Returns the longer binary."""
    nodes = {}
    for i, n in enumerate(doc['nodes']):
        nodes.setdefault(n['name'], i)
    known = {}          # the same times or the same still pose are written once

    def accessor(data, kind):
        nonlocal binary
        packed = b''.join(struct.pack(f'<{len(row)}f', *row) for row in data)
        if (packed, kind) in known:
            return known[(packed, kind)]
        binary += b'\0' * (-len(binary) % 4)
        doc['bufferViews'].append({'buffer': 0, 'byteLength': len(packed), 'byteOffset': len(binary)})
        a = {'bufferView': len(doc['bufferViews']) - 1, 'componentType': 5126, 'count': len(data), 'type': kind}
        if kind == 'SCALAR':            # glTF wants the range of the times written down
            a['max'], a['min'] = [data[-1][0]], [data[0][0]]
        doc['accessors'].append(a)
        binary += packed
        known[(packed, kind)] = len(doc['accessors']) - 1
        return known[(packed, kind)]

    channels, samplers = [], []
    for bone, path, interpolation, times, data in rows:
        if bone not in nodes:
            raise SystemExit(f'{name}: the model has no bone named {bone}')
        if len(times) != len(data) or any(len(v) != WIDTH[path] for v in data) or any(b <= a for a, b in zip(times, times[1:])):
            raise SystemExit(f'{name}: {bone} {path} needs one row of {WIDTH[path]} numbers per time, times going up')
        samplers.append({'input': accessor([[t] for t in times], 'SCALAR'), 'interpolation': interpolation,
                         'output': accessor(data, 'VEC4' if path == 'rotation' else 'VEC3')})
        channels.append({'sampler': len(samplers) - 1, 'target': {'node': nodes[bone], 'path': path}})
    clip, clips = {'channels': channels, 'name': name, 'samplers': samplers}, doc.setdefault('animations', [])
    at = [i for i, a in enumerate(clips) if a['name'] == name]
    if at:
        clips[at[0]] = clip     # --replace: main has asked
    else:
        clips.append(clip)
    doc['buffers'][0]['byteLength'] = len(binary)
    return binary


def untouched(old, old_binary, new, new_binary, replaced=()):
    """Everything the model had is still there, in the same place (but for the clips that were to be replaced)."""
    same = new_binary[:len(old_binary)] == old_binary
    for key, value in old.items():
        if key == 'animations':
            same = same and len(new[key]) >= len(value) and all(a == b or a['name'] in replaced for a, b in zip(value, new[key]))
        elif key in ('accessors', 'bufferViews'):
            same = same and new[key][:len(value)] == value
        elif key != 'buffers':
            same = same and new[key] == value
    return same


def main():
    replace = '--replace' in sys.argv
    args = [a for a in sys.argv[1:] if a != '--replace']
    if len(args) < 3 or args[1] not in ('--from', '--json'):
        print(__doc__)
        return 1
    model, how, source, wanted = args[0], args[1], args[2], args[3:]
    doc, binary = load(model)
    old, old_binary = json.loads(json.dumps(doc)), binary
    have = {a['name'] for a in doc.get('animations', [])}
    clips = clips_from_json(source, doc) if how == '--json' else clips_of(*load(source))
    names = wanted or [n for n in clips if replace or n not in have]
    replaced = [n for n in names if n in have]
    for n in names:
        if n not in clips:
            raise SystemExit(f'{source} has no clip named {n}')
        if n in have and not replace:
            raise SystemExit(f'{model} already has {n}: --replace puts the new one in its place')
    if not names:
        print('nothing to add')
        return 0
    for n in names:
        binary = append(doc, binary, n, clips[n])
    if not untouched(old, old_binary, doc, binary, replaced):
        raise SystemExit('the old data would change: nothing was written')
    save(model, doc, binary)
    again, again_binary = load(model)       # what is on the disk now, not what we meant to write
    if not untouched(old, old_binary, again, again_binary, replaced):
        raise SystemExit(f'{model} did not come out right: put it back as it was')
    added = [n for n in names if n not in have]
    print(f'{model}: {len(old.get("animations", [])) - len(replaced)} clips untouched' + (', added ' + ', '.join(added) if added else '')
          + (', replaced ' + ', '.join(replaced) if replaced else ''))
    return 0


if __name__ == '__main__':
    sys.exit(main())
