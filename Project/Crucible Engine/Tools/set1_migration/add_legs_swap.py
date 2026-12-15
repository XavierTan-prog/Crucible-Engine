"""Round 15 (8 Dec 2026): leg pickups change the mech's leg model.

  python Tools/set1_migration/add_legs_swap.py <Crucible Engine folder> [--apply]

  Prefabs/Player/Legs Rig Biped.cprefab, Legs Rig Ball.cprefab   the legs with a "Hip Mount" on their hip socket
  Prefabs/Mech Player.cprefab + its copies in Scenes/Game/Missions: MechPlayer.legsRigBiped / legsRigBall
Needs Transform.DetachSocket (engine + ScriptCore rebuild). Safe to run again.
"""
import copy, glob, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pf
from migrate_weapons import Repo, name_of
from add_spinner import write_asset
from add_effects import scripts_of, set_field
from add_sets_effects import save, IDENT, TAG, MP

def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args: print(__doc__); return 1
    repo = Repo(args[0]); apply = '--apply' in sys.argv; A = repo.assets
    P = lambda *p: os.path.join(A, *p)
    player_path = P('Prefabs', 'Mech Player.cprefab'); player = pf.Doc(player_path).data
    set_rig = pf.Doc(P('Prefabs', 'Torsos', 'Spinner Set Rig.cprefab')).data['entities']
    find = lambda es, n: next(e for e in es if name_of(e) == n)
    def rig(file, root_name, legs, hip):
        co = {k: copy.deepcopy(v) for k, v in legs['components'].items() if k in ('MeshRenderer', 'AnimatedModel')}
        co['MeshRenderer']['visible'] = True; co['MaterialParams'] = MP()
        co.update({'Transform': IDENT(), 'EntityName': {'name': root_name}, 'EntityTag': TAG()})
        ents = [{'id': '4C45475300000001', 'parent': -1, 'components': co},
                {'id': '4C45475300000002', 'parent': 0, 'components': {'Transform': IDENT(), 'SocketAttachment': copy.deepcopy(hip), 'EntityName': {'name': 'Hip Mount'}, 'EntityTag': TAG()}}]
        return write_asset(repo, 'Prefabs/Player/%s.cprefab' % file, {'version': player.get('version', 3), 'name': file, 'entities': ents}, apply)
    biped = rig('Legs Rig Biped', 'Legs Biped', find(player['entities'], 'Legs'), find(player['entities'], 'Torso')['components']['SocketAttachment'])
    ball = rig('Legs Rig Ball', 'Legs Ball', find(set_rig, 'Legs Ball'), find(set_rig, 'Torso Rig')['components']['SocketAttachment'])
    for path in [player_path] + sorted(glob.glob(P('Scenes', 'Game', 'Missions', '*.scene'))):
        doc = pf.Doc(path); log = []
        for e in doc.data['entities']:
            for s in scripts_of(e, 'MechPlayer'):
                set_field(s, 'MechPlayer', 'legsRigBiped', 'Prefab', log, name_of(e), asset=biped)
                set_field(s, 'MechPlayer', 'legsRigBall', 'Prefab', log, name_of(e), asset=ball)
        save(repo, doc, log, apply)
    print('WRITTEN' if apply else 'Nothing was written. Run again with --apply.')
if __name__ == '__main__': sys.exit(main())
