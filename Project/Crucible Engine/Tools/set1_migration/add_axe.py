"""add_axe.py - the data side of patch_scripts5.py, and brings every mission scene's player up to date.
  Prefabs/Player/Projectile Axe Boomerang.cprefab   the flying axe: ARM_ThrowingAxe playing its spin loop
  MechPlayer.axeBoomerang                            in Mech Player.cprefab and every Scenes/Game/Missions/*.scene
  Mission scenes whose copy of the player is still the old one (legs / torso / head controllers, shoulder sockets)

    python add_axe.py "<repo>/Project/Crucible Engine" [--apply]
Run migrate_weapons.py, add_effects.py and add_dome.py afterwards: they cover the rest of a stale player copy."""
import glob, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pf
from migrate_weapons import Repo, name_of, IDENTITY
from add_spinner import write_asset, vec
from add_effects import scripts_of, set_field
AXE = 'Models/Golem1 Weapons/ARM_ThrowingAxe.glb'; C = 'Animation/Set1/%s.animcontroller'
def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args: print(__doc__); return 1
    repo = Repo(args[0]); apply = '--apply' in sys.argv; A = repo.assets
    t = IDENTITY(); t['scale'] = vec(.55, .55, .55)          # the size it has on the mech (Mech Visual is 0.55)
    e = {'id': '5350494E00000501', 'parent': -1, 'components': {
        'Transform': t,
        'MeshRenderer': {'visible': True, 'modelAsset': repo.id(AXE), 'modelRoot': 4294967295, 'materialOverrides': [], 'colour': vec(.5, .5, .5, .5), 'meshAsset': 0, 'materialAsset': 0},
        'AnimatedModel': {'controllerAsset': repo.id(C % 'AC_ARM_ThrowingAxe_Flying'), 'clip': 0, 'speed': pf.F(1), 'loop': True, 'previewInEditor': False, 'playOnStart': True},
        'EntityName': {'name': 'Projectile Axe Boomerang'}, 'EntityTag': {'tag': 'Untagged'}}}
    flyer = write_asset(repo, 'Prefabs/Player/Projectile Axe Boomerang.cprefab', {'version': 3, 'name': 'Projectile Axe Boomerang', 'entities': [e]}, apply)
    legs_old = repo.ids.get('Animation/Player/Mech Legs.animcontroller'); player_id = repo.id('Prefabs/Mech Player.cprefab')
    torso_ids = {v for k, v in repo.ids.items() if os.path.basename(k) == 'TORSO_Specialist.glb'}
    head_ids = {v for k, v in repo.ids.items() if os.path.basename(k) == 'HEAD_Specialist.glb'}
    for path in [os.path.join(A, 'Prefabs', 'Mech Player.cprefab')] + sorted(glob.glob(os.path.join(A, 'Scenes', 'Game', 'Missions', '*.scene'))):
        doc = pf.Doc(path); log = []; n = 0
        for x in doc.data['entities']:
            co = x['components']; who = name_of(x)
            for s in scripts_of(x, 'MechPlayer'): n += set_field(s, 'MechPlayer', 'axeBoomerang', 'Prefab', log, who, asset=flyer)
            pi = co.get('PrefabInstance')
            if path.endswith('.scene') and (not pi or pi.get('prefabAsset') != player_id): continue
            am = co.get('AnimatedModel'); mr = co.get('MeshRenderer') or {}; sa = co.get('SocketAttachment')
            if am and who == 'Legs' and am.get('controllerAsset') == legs_old: am['controllerAsset'] = repo.id(C % 'AC_LEGS_Biped'); log.append('Legs -> AC_LEGS_Biped'); n += 1
            if am and who == 'Torso' and mr.get('modelAsset') in torso_ids and not am.get('controllerAsset'): am['controllerAsset'] = repo.id(C % 'AC_TORSO_Specialist'); log.append('Torso -> AC_TORSO_Specialist'); n += 1
            if am and who == 'Model' and mr.get('modelAsset') in head_ids and not am.get('controllerAsset'): am['controllerAsset'] = repo.id(C % 'AC_HEAD_Specialist'); log.append('Head -> AC_HEAD_Specialist'); n += 1
            if sa and sa.get('modelAsset') in torso_ids:
                for nm, old, new in (('Mount ShoulderL', 16, 14), ('Mount ShoulderR', 27, 25)):
                    if who == nm and sa.get('node') == old: sa['node'] = new; log.append('%s socket %d -> %d' % (nm, old, new)); n += 1
        rel = os.path.relpath(path, A).replace(os.sep, '/')
        print(rel + (': ' + '; '.join(log) if n else ': nothing to change'))
        if apply and n: doc.ok = True; doc.save()
    print('WRITTEN' if apply else 'Nothing was written. Run again with --apply.')
if __name__ == '__main__': sys.exit(main())
