"""add_dome.py - the data side of patch_scripts3.py:
  Models/VFX/VFX_Shield.glb.meta            (the lattice sphere; the .glb itself must already be there)
  Prefabs/VFX/Dome Shield.cprefab           the shield effect (a 1 m sphere; MechPlayer scales it)
  Prefabs/Parts/Part Dome Head.cprefab      the pickup: HEAD_Dome, partId dome_head
  MechPlayer.shieldVfx                      in Mech Player.cprefab and the mission scenes
  Enemy.rareDropPrefab / rareDropChancePercent on every Prefabs/Enemy/Golem *.cprefab

    python add_dome.py "<repo>/Project/Crucible Engine" [--apply]
"""
import copy, glob, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pf
from migrate_weapons import Repo, name_of, IDENTITY, children
from add_spinner import write_asset, field, vec, fnv
from add_effects import scripts_of, set_field

SHIELD = 'Models/VFX/VFX_Shield.glb'; DOME = 'Models/Golem model/HEAD_Dome.glb'
RARE_CHANCE = 4.0

def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args: print(__doc__); return 1
    repo = Repo(args[0]); apply = '--apply' in sys.argv; A = repo.assets
    f = os.path.join(A, *SHIELD.split('/'))
    if not os.path.exists(f): print('MISSING ' + SHIELD); return 1
    guid = (repo.ids.get(SHIELD) or fnv(('crucible-set1:' + SHIELD).encode())) | 1      # model ids must be odd
    if apply and repo.ids.get(SHIELD) != guid:
        open(f + '.meta', 'w', encoding='utf-8', newline='\n').write('guid=%016X\nhash=%016X\npath=%s\n' % (guid, fnv(open(f, 'rb').read()), SHIELD))
    repo.ids[SHIELD] = guid

    ring = pf.Doc(os.path.join(A, 'Prefabs', 'VFX', 'Spin Ring.cprefab')).data
    e = copy.deepcopy(ring['entities'][0]); e['id'] = '5350494E00000301'; e['components']['EntityName'] = {'name': 'Dome Shield'}
    mr = e['components']['MeshRenderer']; mr['modelAsset'] = guid; mr['meshAsset'] = 0; mr['materialAsset'] = 0; mr['colour'] = vec(.6, .9, 1, .5)
    shield = write_asset(repo, 'Prefabs/VFX/Dome Shield.cprefab', {'version': ring.get('version', 3), 'name': 'Dome Shield', 'entities': [e]}, apply)

    player = pf.Doc(os.path.join(A, 'Prefabs', 'Mech Player.cprefab')).data; pe = player['entities']
    sword = pf.Doc(os.path.join(A, 'Prefabs', 'Parts', 'Part Sword.cprefab')).data['entities'][0]
    head = next(x for x in pe if name_of(x) == 'Part Head'); kids = children(pe, head)
    root = copy.deepcopy(head); root['id'] = '5350494E00000401'; root['parent'] = -1
    root['components']['EntityName'] = {'name': 'Part Dome Head'}
    root['components']['Transform'] = copy.deepcopy(sword['components']['Transform'])            # the pickup pose every part prefab uses
    if 'Collider' in sword['components']: root['components']['Collider'] = copy.deepcopy(sword['components']['Collider'])
    log = []
    for s in scripts_of(root, 'MechPart'):
        set_field(s, 'MechPart', 'partId', 'String', log, 'Part Dome Head', text='dome_head')
        fl = next((x for x in s['fields'] if x['name'] == 'settleOnSpawn'), None)
        if fl is None: fl = field('MechPart', 'settleOnSpawn', 'Bool'); s['fields'].append(fl)
        fl['boolean'] = True
    ents = [root]
    for i, k in enumerate(kids):
        c = copy.deepcopy(k); c['id'] = '5350494E%08X' % (0x402 + i); c['parent'] = 0
        if name_of(c) == 'Model':
            m = c['components']['MeshRenderer']; m['modelAsset'] = repo.id(DOME); m['modelRoot'] = repo.node(DOME, 'Mount_Head'); m['materialOverrides'] = []; m['materialAsset'] = 0
            c['components'].pop('AnimatedModel', None)          # the Dome head has no clips
            c['components']['Transform'] = IDENTITY()
        ents.append(c)
    part = write_asset(repo, 'Prefabs/Parts/Part Dome Head.cprefab', {'version': player.get('version', 3), 'name': 'Part Dome Head', 'entities': ents}, apply)

    jobs = [os.path.join(A, 'Prefabs', 'Mech Player.cprefab')] + sorted(glob.glob(os.path.join(A, 'Scenes', 'Game', 'Missions', '*.scene'))) \
         + sorted(glob.glob(os.path.join(A, 'Prefabs', 'Enemy', 'Golem *.cprefab')))
    for path in jobs:
        doc = pf.Doc(path); log = []; n = 0
        for x in doc.data['entities']:
            who = name_of(x)
            for s in scripts_of(x, 'MechPlayer'): n += set_field(s, 'MechPlayer', 'shieldVfx', 'Prefab', log, who, asset=shield)
            for s in scripts_of(x, 'Enemy'):
                n += set_field(s, 'Enemy', 'rareDropPrefab', 'Prefab', log, who, asset=part)
                fl = next((y for y in s['fields'] if y['name'] == 'rareDropChancePercent'), None)
                if fl is None:
                    fl = field('Enemy', 'rareDropChancePercent', 'Float')
                    if s['fields'] and 'componentType' not in s['fields'][0]: fl.pop('componentType')
                    fl['single'] = pf.F(RARE_CHANCE); s['fields'].append(fl); log.append('%s: rare drop chance %g%%' % (who, RARE_CHANCE)); n += 1
        rel = os.path.relpath(path, A).replace(os.sep, '/')
        if not n: print(rel + ': nothing to change'); continue
        print(rel + ': ' + '; '.join(log))
        if apply: doc.ok = True; doc.save()
    print('WRITTEN' if apply else 'Nothing was written. Run again with --apply.')
    return 0

if __name__ == '__main__':
    sys.exit(main())
