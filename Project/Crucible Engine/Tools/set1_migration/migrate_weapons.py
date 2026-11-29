"""migrate_weapons.py - swaps the old golem2_v3 weapon models for the Set 1 weapons (made in Blender) in:
  * the pickup prefabs            Assets/Prefabs/Parts/Part *.cprefab        (same files, so every drop / spawn reference keeps working)
  * the player's starting sword   Assets/Prefabs/Mech Player.cprefab and its copy inside the mission scenes
  * the enemies' held weapons     Assets/Prefabs/Enemy/Golem *.cprefab

    python migrate_weapons.py "<repo>/Project/Crucible Engine"            report only
    python migrate_weapons.py "<repo>/Project/Crucible Engine" --apply    write (back the files up first)

Every Set 1 weapon is authored in its mount's frame, so its "Model" sits at zero offset under the socket with
Model Root = its Mount_* node, exactly like the cannon already did. Needs Tools/set1_migration/pf.py beside it.
"""
import glob, json, os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pf

W = 'Models/Golem1 Weapons/'
# old part id -> (model, Mount node, controller or None, muzzle marker or None, new part id)
PLAYER = {
    'sword':          (W + 'ARM_CrystalSword.glb', 'Mount_Arm',      'AC_ARM_CrystalSword', None,            'sword'),
    'mace':           (W + 'ARM_CrystalMace.glb',  'Mount_Arm',      'AC_ARM_CrystalMace',  None,            'mace'),
    'throwing_axe':   (W + 'ARM_ThrowingAxe.glb',  'Mount_Arm',      'AC_ARM_ThrowingAxe',  'Marker_Throw',  'throwing_axe'),
    'small_crossbow': (W + 'ARM_Blaster.glb',      'Mount_Arm',      'AC_ARM_Blaster',      'Marker_Muzzle', 'blaster'),
    'large_crossbow': (W + 'SHOULDER_Sniper.glb',  'Mount_Shoulder', 'AC_SHOULDER_Sniper',  'Marker_Muzzle', 'large_crossbow'),
    'cannon':         (W + 'SHOULDER_Cannon.glb',  'Mount_Shoulder', 'AC_SHOULDER_Cannon',  'Marker_Muzzle', 'cannon'),
}
# enemy prefab -> (old part id whose model it takes, fodder socket, keep a controller?)
#   Melee weapons ride Socket_Melee and stay still (the body's slash swings them); the blaster rides Socket_Arm.
ENEMY = {
    'Golem Sword':          ('sword',          'Socket_Melee',    False),
    'Golem Mace':           ('mace',           'Socket_Melee',    False),
    'Golem Throwing Axe':   ('throwing_axe',   'Socket_Melee',    False),
    'Golem Crossbow':       ('small_crossbow', 'Socket_Arm',      True),
    'Golem Heavy Crossbow': ('large_crossbow', 'Socket_Shoulder', True),
    'Golem Cannon':         ('cannon',         'Socket_Shoulder', True),
}
FODDER = 'ENEMY_Fodder.glb'
NONE = 4294967295

def metas(assets):
    out = {}
    for m in glob.glob(os.path.join(assets, '**', '*.meta'), recursive=True):
        d = dict(l.strip().split('=', 1) for l in open(m, encoding='utf-8', errors='ignore') if '=' in l)
        if 'guid' in d:
            out[d.get('path', '')] = int(d['guid'], 16)
    return out

def glb_nodes(path):
    data = open(path, 'rb').read(); n = struct.unpack('<I', data[12:16])[0]
    return [x.get('name') for x in json.loads(data[20:20 + n])['nodes']]

class Repo:
    def __init__(self, root):
        self.assets = os.path.join(root, 'Assets'); self.ids = metas(self.assets); self.names = {v: k for k, v in self.ids.items()}
        self._nodes = {}
    def id(self, path):
        if path not in self.ids: raise KeyError('not in the project (no .meta): ' + path)
        return self.ids[path]
    def node(self, model, name):
        if model not in self._nodes: self._nodes[model] = glb_nodes(os.path.join(self.assets, *model.split('/')))
        return self._nodes[model].index(name)

def name_of(e): return (e['components'].get('EntityName') or {}).get('name')
def children(ents, e):
    i = ents.index(e)
    return [c for c in ents if c.get('parent') == i or (isinstance(c.get('parent'), str) and c.get('parent') == e['id'])]
def scripts(e, cls): return [s for s in (e['components'].get('ScriptComponent') or {}).get('scripts', []) if s.get('class') == cls]
def field(script, name): return next((f for f in script.get('fields', []) if f['name'] == name), None)
IDENTITY = lambda: {'positions': {'x': pf.F(0), 'y': pf.F(0), 'z': pf.F(0)}, 'rotation': {'x': pf.F(0), 'y': pf.F(0), 'z': pf.F(0), 'w': pf.F(1)},
                    'scale': {'x': pf.F(1), 'y': pf.F(1), 'z': pf.F(1)}}

def set_model(repo, e, model, mount, controller, log, keep_animator=True):
    co = e['components']; mr = co['MeshRenderer']; before = repo.names.get(mr.get('modelAsset'), '?')
    mr['modelAsset'] = repo.id(model); mr['modelRoot'] = repo.node(model, mount); mr['materialOverrides'] = []; mr['materialAsset'] = 0; mr['meshAsset'] = 0
    co['Transform'] = IDENTITY()
    if keep_animator and controller:
        am = co.setdefault('AnimatedModel', {'controllerAsset': 0, 'clip': 0, 'speed': pf.F(1), 'loop': True, 'previewInEditor': False, 'playOnStart': True})
        am['controllerAsset'] = repo.id('Animation/Set1/%s.animcontroller' % controller); am['clip'] = 0
    else:
        co.pop('AnimatedModel', None)          # no controller: without this it would loop clip 0 forever
    log.append('%s: %s -> %s (root %s%s)' % (name_of(e), os.path.basename(before), os.path.basename(model), mount,
                                             ', ' + controller if keep_animator and controller else ', no animation'))

def set_muzzle(repo, ents, model_entity, model, marker, log, names=('Muzzle', 'Weapon Muzzle')):
    for m in [c for c in children(ents, model_entity) if name_of(c) in names]:
        if marker is None:
            log.append('%s left under %s (this weapon has no muzzle marker)' % (name_of(m), name_of(model_entity))); continue
        m['components']['Transform'] = IDENTITY()
        m['components']['SocketAttachment'] = {'enabled': True, 'socketName': 'Muzzle', 'modelAsset': repo.id(model), 'node': repo.node(model, marker)}
        log.append('%s: socket -> %s' % (name_of(m), marker))

def migrate_parts(repo, doc, log):
    """Every MechPart in the file whose partId is an old weapon: its Model (and Muzzle) become the Set 1 weapon."""
    ents = doc.data['entities']; n = 0
    for e in ents:
        for s in scripts(e, 'MechPart'):
            f = field(s, 'partId'); old = f['text'] if f else 'sword'       # the script's default is "sword"
            if old not in PLAYER: continue
            model, mount, controller, marker, new_id = PLAYER[old]
            kids = [c for c in children(ents, e) if name_of(c) == 'Model' and 'MeshRenderer' in c['components']]
            if len(kids) != 1 or repo.names.get(kids[0]['components']['MeshRenderer'].get('modelAsset')) == model: continue
            set_model(repo, kids[0], model, mount, controller, log); set_muzzle(repo, ents, kids[0], model, marker, log); n += 1
            if f and new_id != old:
                f['text'] = new_id; log.append('%s: partId %s -> %s' % (name_of(e), old, new_id))
            poses = field(s, 'socketPoses')
            if poses and poses['text']:
                poses['text'] = ''; log.append('%s: socketPoses cleared (they corrected the old model)' % name_of(e))
    return n

def migrate_enemy(repo, doc, log):
    ents = doc.data['entities']; root = next(e for e in ents if e.get('parent') in (None, -1)); key = name_of(root)
    if key not in ENEMY: return 0
    part, socket, animated = ENEMY[key]; model, mount, controller, marker, _ = PLAYER[part]
    fodder = next(p for p in repo.ids if os.path.basename(p) == FODDER and repo.ids[p] in
                  {e['components'].get('MeshRenderer', {}).get('modelAsset') for e in ents})
    n = 0
    for e in ents:
        if name_of(e) != 'Weapon Model' or 'MeshRenderer' not in e['components']: continue
        if repo.names.get(e['components']['MeshRenderer'].get('modelAsset')) == model: continue
        set_model(repo, e, model, mount, controller, log, keep_animator=animated)
        sa = e['components'].get('SocketAttachment')
        if sa:
            sa['node'] = repo.node(fodder, socket); sa['socketName'] = socket.replace('Socket_', ''); log.append('Weapon Model: now on the fodder\'s ' + socket)
        set_muzzle(repo, ents, e, model, marker, log); n += 1
    return n

def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args: print(__doc__); return 1
    repo = Repo(args[0]); apply = '--apply' in sys.argv; A = repo.assets
    jobs = [(p, migrate_parts) for p in sorted(glob.glob(os.path.join(A, 'Prefabs', 'Parts', 'Part *.cprefab')))]
    jobs += [(os.path.join(A, 'Prefabs', 'Mech Player.cprefab'), migrate_parts)]
    jobs += [(p, migrate_parts) for p in sorted(glob.glob(os.path.join(A, 'Scenes', 'Game', 'Missions', '*.scene')))]
    jobs += [(p, migrate_enemy) for p in sorted(glob.glob(os.path.join(A, 'Prefabs', 'Enemy', 'Golem *.cprefab')))]
    for path, job in jobs:
        doc = pf.Doc(path); log = []
        n = job(repo, doc, log)
        rel = os.path.relpath(path, A).replace(os.sep, '/')
        if not n: print(rel + ': nothing to change'); continue
        print(rel + (': (file re-formatted) ' if not doc.ok else ':'))
        for l in log: print('    ' + l)
        if apply:
            doc.ok = True; doc.save()
    print('WRITTEN' if apply else 'Nothing was written. Run again with --apply.')
    return 0

if __name__ == '__main__':
    sys.exit(main())
