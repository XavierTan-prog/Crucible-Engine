"""add_spinner.py - adds the Spinner torso to the game:
  Assets/Prefabs/Torsos/Torso Spinner Rig.cprefab   the in-game torso: TORSO_Spinner on the legs' hip socket, with its mounts
  Assets/Prefabs/Torsos/Torso Spinner.cprefab       the main menu's carousel slot (TorsoSlot: spinner_torso + the rig)
  Main Menu Scene V2: TorsoSelector's first empty torso slot = Torso Spinner

    python add_spinner.py "<repo>/Project/Crucible Engine" [--apply]
"""
import copy, json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pf
from migrate_weapons import Repo, name_of, IDENTITY

SPINNER = 'Models/Golem model/TORSO_Spinner.glb'
RIG = 'Prefabs/Torsos/Torso Spinner Rig.cprefab'; SLOT = 'Prefabs/Torsos/Torso Spinner.cprefab'
MENU = 'Scenes/Game/Main Menu Scene V2.scene'
MOUNTS = (('Mount Head', 'Head', 'Socket_Head'), ('Mount ShoulderL', 'ShoulderL', 'Socket_Shoulder'),
          ('Mount ArmL', 'ArmL', 'Socket_Arm.L'), ('Mount ArmR', 'ArmR', 'Socket_Arm.R'))

def fnv(data):
    h = 1469598103934665603
    for b in data.replace(b'\r\n', b'\n'):
        h = ((h ^ b) * 1099511628211) & 0xFFFFFFFFFFFFFFFF
    return h
def text_of(data):
    import re
    out = json.dumps(data, indent=4, ensure_ascii=False)
    return re.sub(r'"\\u0000F:([^"]+)"', r'\1', out).replace('\n', '\r\n')
def write_asset(repo, rel, data, apply):
    path = os.path.join(repo.assets, *rel.split('/')); text = text_of(data)
    guid = repo.ids.get(rel) or fnv(('crucible-set1:' + rel).encode())
    same = os.path.exists(path) and open(path, encoding='utf-8', newline='').read() == text
    print(('same        ' if same else 'WROTE       ' if apply else 'would write ') + rel)
    if apply and not same:
        os.makedirs(os.path.dirname(path), exist_ok=True); open(path, 'w', encoding='utf-8', newline='').write(text)
    if apply and not os.path.exists(path + '.meta'):
        open(path + '.meta', 'w', encoding='utf-8', newline='\n').write('guid=%016X\nhash=%016X\npath=%s\n' % (guid, fnv(text.encode()), rel))
    repo.ids[rel] = guid; return guid
def vec(*v): return dict(zip('xyzw', [pf.F(x) for x in v]))
def field(cls, name, kind, text='', asset=0):
    return {'declaringType': 'Crucible.Scripts.' + cls, 'name': name, 'type': kind, 'boolean': False, 'integer': 0, 'single': pf.F(0), 'real': pf.F(0),
            'text': text, 'stringIsNull': False, 'entityId': 0, 'assetId': asset, 'componentType': ''}

def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args: print(__doc__); return 1
    repo = Repo(args[0]); apply = '--apply' in sys.argv
    spinner = repo.id(SPINNER)
    player = pf.Doc(os.path.join(repo.assets, 'Prefabs', 'Mech Player.cprefab')).data
    torso = next(e for e in player['entities'] if name_of(e) == 'Torso'); hip = copy.deepcopy(torso['components']['SocketAttachment'])
    idle = 0
    try:
        ctl = json.load(open(os.path.join(repo.assets, 'Animation', 'Set1', 'AC_TORSO_Spinner.animcontroller')))
        idle = ctl['states'][0]['clip']
    except (OSError, ValueError, KeyError, IndexError): pass
    tag = {'tag': 'Untagged'}
    root = {'id': '5350494E00000001', 'parent': -1, 'components': {
        'Transform': IDENTITY(),
        'MeshRenderer': {'visible': True, 'modelAsset': spinner, 'modelRoot': repo.node(SPINNER, 'Mount_Hip'), 'materialOverrides': [],
                         'colour': vec(.5, .5, .5, .5), 'meshAsset': 0, 'materialAsset': 0},
        'MaterialParams': {'emissiveScale': pf.F(1), 'custom': vec(0, 0, 0)},
        'AnimatedModel': {'controllerAsset': repo.id('Animation/Set1/AC_TORSO_Spinner.animcontroller'), 'clip': idle, 'speed': pf.F(1), 'loop': True,
                          'previewInEditor': False, 'playOnStart': True},
        'SocketAttachment': hip, 'EntityName': {'name': 'Torso Spinner'}, 'EntityTag': dict(tag)}}
    ents = [root]
    for i, (name, socket, node) in enumerate(MOUNTS):
        ents.append({'id': '5350494E%08X' % (i + 2), 'parent': 0, 'components': {
            'Transform': IDENTITY(), 'EntityName': {'name': name},
            'SocketAttachment': {'enabled': True, 'socketName': socket, 'modelAsset': spinner, 'node': repo.node(SPINNER, node)}, 'EntityTag': dict(tag)}})
    rig = write_asset(repo, RIG, {'version': player.get('version', 3), 'name': 'Torso Spinner Rig', 'entities': ents}, apply)

    slot = {'version': player.get('version', 3), 'name': 'Torso Spinner', 'entities': [{'id': '5350494E00000101', 'parent': -1, 'components': {
        'Transform': IDENTITY(),
        'MeshRenderer': {'visible': True, 'modelAsset': spinner, 'modelRoot': 4294967295, 'materialOverrides': [], 'colour': vec(0, 0, 0, 0), 'meshAsset': 0, 'materialAsset': 0},
        'MaterialParams': {'emissiveScale': pf.F(1), 'custom': vec(0, 0, 0)},
        'ScriptComponent': {'enabled': True, 'assembly': 'Managed/Crucible.Scripts.dll', 'namespace': 'Crucible.Scripts', 'class': 'TorsoSlot',
                            'fields': [field('TorsoSlot', 'partId', 'String', text='spinner_torso'), field('TorsoSlot', 'gameTorso', 'Prefab', asset=rig)]},
        'EntityName': {'name': 'Torso Spinner'}, 'EntityTag': dict(tag)}}]}
    slot_id = write_asset(repo, SLOT, slot, apply)

    doc = pf.Doc(os.path.join(repo.assets, *MENU.split('/'))); done = False
    for e in doc.data['entities']:
        sc = e['components'].get('ScriptComponent') or {}
        for s in sc.get('scripts', [sc] if sc.get('class') else []):
            if s.get('class') != 'TorsoSelector': continue
            fields = s['fields']; have = {f['name']: f for f in fields}
            if any(f.get('assetId') == slot_id for f in fields): print('same         %s (the Spinner is already in the carousel)' % MENU); done = True; break
            free = next(n for n in ('torso1', 'torso2', 'torso3', 'torso4', 'torso5', 'torso6') if not have.get(n, {}).get('assetId'))
            if free in have: have[free]['assetId'] = slot_id
            else:
                last = max(i for i, f in enumerate(fields) if f['name'].startswith('torso'))
                fields.insert(last + 1, field('TorsoSelector', free, 'Prefab', asset=slot_id))
            print(('WROTE        ' if apply else 'would write ') + '%s: TorsoSelector.%s = Torso Spinner' % (MENU, free)); done = True
            if apply: doc.save()
    if not done: print('NOT DONE: no TorsoSelector found in ' + MENU)
    if not apply: print('Nothing was written. Run again with --apply.')
    return 0

if __name__ == '__main__':
    sys.exit(main())
