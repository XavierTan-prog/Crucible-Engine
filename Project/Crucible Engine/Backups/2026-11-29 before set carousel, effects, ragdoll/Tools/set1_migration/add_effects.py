"""add_effects.py - the data side of patch_scripts2.py:
  * Prefabs/VFX/Spin Ring.cprefab (the Spinner's circle of damage: a flat violet disc)
  * muzzle flashes: Part Small Crossbow (blaster) / Part Cannon / Part Large Crossbow (sniper), and the enemies that carry them
  * MechPlayer's effect slots in Mech Player.cprefab and its copy in the mission scenes
  * enemy telegraph outline: four "Telegraph Edge" bars on every Prefabs/Enemy/Golem *.cprefab
  * Golem Sword: attackTypes "1,2" (sword slash left / right in turn)

    python add_effects.py "<repo>/Project/Crucible Engine" [--apply]
"""
import copy, glob, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pf
from migrate_weapons import Repo, name_of, IDENTITY
from add_spinner import write_asset, field, vec

V = 'Prefabs/VFX/'
PART_FLASH = {'Part Small Crossbow': 'Blaster_FireVFX', 'Part Cannon': 'Cannon_FireVFX', 'Part Large Crossbow': 'LCrossbow_FireVFX'}
ENEMY_FLASH = {'Golem Crossbow': 'Blaster_FireVFX', 'Golem Cannon': 'Cannon_FireVFX', 'Golem Heavy Crossbow': 'LCrossbow_FireVFX'}
PLAYER_FX = {'healVfx': 'Heal_VFX', 'damageAmpVfx': 'DmgAmp_VFX', 'spinVfx': 'DmgAmp_VFX', 'jumpVfx': 'Jump_VFX', 'hurtVfx': 'Hurt_VFX', 'spinRing': 'Spin Ring'}

def scripts_of(e, cls):
    sc = e['components'].get('ScriptComponent') or {}
    return [s for s in sc.get('scripts', [sc] if sc.get('class') else []) if s.get('class') == cls]
def set_field(script, cls, name, kind, log, who, text='', asset=0):
    f = next((x for x in script['fields'] if x['name'] == name), None)
    if f is None:
        f = field(cls, name, kind)
        if 'componentType' not in (script['fields'][0] if script['fields'] else f): f.pop('componentType')
        script['fields'].append(f)
    if f.get('text', '') == text and f.get('assetId', 0) == asset: return 0
    f['text'] = text; f['assetId'] = asset; log.append('%s: %s.%s set' % (who, cls, name)); return 1

def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args: print(__doc__); return 1
    repo = Repo(args[0]); apply = '--apply' in sys.argv; A = repo.assets
    cannon = pf.Doc(os.path.join(A, 'Prefabs', 'Enemy', 'Golem Cannon.cprefab')).data
    disc = copy.deepcopy(next(e for e in cannon['entities'] if name_of(e) == 'Telegraph Splash'))
    disc['id'] = '5350494E00000201'; disc['parent'] = -1; disc['components']['EntityName'] = {'name': 'Spin Ring'}
    disc['components']['Transform'] = IDENTITY()
    mr = disc['components']['MeshRenderer']; mr['visible'] = True; mr['materialAsset'] = repo.id('Materials/glow_violet.mat'); mr['colour'] = vec(.6, .3, 1, .5)
    # A real ring (Models/VFX/VFX_Ring.glb: flat, 1 m across, a thin band) instead of the solid disc, when the model is there.
    ring = 'Models/VFX/VFX_Ring.glb'; ring_file = os.path.join(A, *ring.split('/'))
    if os.path.exists(ring_file):
        from add_spinner import fnv
        # The engine only accepts ODD asset ids for models ("Invalid model asset GUID" otherwise).
        guid = (repo.ids.get(ring) or fnv(('crucible-set1:' + ring).encode())) | 1
        if apply and repo.ids.get(ring) != guid:
            open(ring_file + '.meta', 'w', encoding='utf-8', newline='\n').write('guid=%016X\nhash=%016X\npath=%s\n' % (guid, fnv(open(ring_file, 'rb').read()), ring))
        repo.ids[ring] = guid
        mr['modelAsset'] = repo.ids[ring]; mr['meshAsset'] = 0
    write_asset(repo, V + 'Spin Ring.cprefab', {'version': cannon.get('version', 3), 'name': 'Spin Ring', 'entities': [disc]}, apply)
    fx = lambda n: repo.id(V + n + '.cprefab')

    jobs = sorted(glob.glob(os.path.join(A, 'Prefabs', 'Parts', 'Part *.cprefab'))) + [os.path.join(A, 'Prefabs', 'Mech Player.cprefab')] \
         + sorted(glob.glob(os.path.join(A, 'Scenes', 'Game', 'Missions', '*.scene'))) + sorted(glob.glob(os.path.join(A, 'Prefabs', 'Enemy', 'Golem *.cprefab')))
    for path in jobs:
        doc = pf.Doc(path); ents = doc.data['entities']; log = []; n = 0
        for e in list(ents):
            who = name_of(e)
            for s in scripts_of(e, 'MechPart'):
                if who in PART_FLASH: n += set_field(s, 'MechPart', 'fireVfx', 'Prefab', log, who, asset=fx(PART_FLASH[who]))
            for s in scripts_of(e, 'MechPlayer'):
                for name, prefab in PLAYER_FX.items(): n += set_field(s, 'MechPlayer', name, 'Prefab', log, who, asset=fx(prefab))
            for s in scripts_of(e, 'Enemy'):
                if who in ENEMY_FLASH: n += set_field(s, 'Enemy', 'fireVfx', 'Prefab', log, who, asset=fx(ENEMY_FLASH[who]))
                if who == 'Golem Sword': n += set_field(s, 'Enemy', 'attackTypes', 'String', log, who, text='1,2')
                lane = next((c for c in ents if name_of(c) == 'Telegraph' and c.get('parent') == ents.index(e)), None)
                if lane is not None and not any(name_of(c) == 'Telegraph Edge 1' for c in ents):
                    for i in range(4):
                        edge = copy.deepcopy(lane); edge['id'] = '%s%02X' % (lane['id'][:14], (int(lane['id'][14:], 16) + 0x41 + i) & 0xFF)
                        edge['components']['EntityName'] = {'name': 'Telegraph Edge %d' % (i + 1)}; edge['components']['MeshRenderer']['visible'] = False
                        ents.append(edge)
                    assert len({x['id'] for x in ents}) == len(ents), 'id clash in ' + path
                    log.append(who + ': 4 Telegraph Edge bars added'); n += 1
        rel = os.path.relpath(path, A).replace(os.sep, '/')
        if not n: print(rel + ': nothing to change'); continue
        print(rel + ':'); [print('    ' + l) for l in log]
        if apply: doc.ok = True; doc.save()
    print('WRITTEN' if apply else 'Nothing was written. Run again with --apply.')
    return 0

if __name__ == '__main__':
    sys.exit(main())
