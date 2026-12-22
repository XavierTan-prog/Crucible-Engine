"""Round 16 (18 Dec 2026): the mace's ground impact is played at the mace head, not at a fixed distance ahead.

  python Tools/set1_migration/add_mace_impact_marker.py <Crucible Engine folder> [--apply]

  Prefabs/Parts/Part Mace.cprefab   gets a child "Impact" under its Model, socketed to the model's Float_MaceHead node.
MechGroundImpact.cs reads that child's position when the hit lands (MechPlayer.groundImpactMarker = "Impact").
A mace without the marker (old copies baked into test scenes) keeps the old fixed distance. Safe to run again.
"""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pf
from migrate_weapons import Repo, name_of, children, IDENTITY

MODEL = 'Models/Golem1 Weapons/ARM_CrystalMace.glb'; NODE = 'Float_MaceHead'; NAME = 'Impact'

def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args: print(__doc__); return 1
    repo = Repo(args[0]); apply = '--apply' in sys.argv
    path = os.path.join(repo.assets, 'Prefabs', 'Parts', 'Part Mace.cprefab'); doc = pf.Doc(path); ents = doc.data['entities']
    model = next(e for e in ents if name_of(e) == 'Model')
    mid = repo.id(MODEL); node = repo.node(MODEL, NODE)
    if model['components']['MeshRenderer']['modelAsset'] != mid:
        print('Part Mace: its Model is not %s; nothing done' % MODEL); return 1
    socket = {'enabled': True, 'socketName': NAME, 'modelAsset': mid, 'node': node}
    old = next((c for c in children(ents, model) if name_of(c) == NAME), None)
    if old is not None:
        if old['components'].get('SocketAttachment') == socket: print('Part Mace: "Impact" is already there (node %d)' % node); return 0
        old['components']['SocketAttachment'] = socket; print('Part Mace: "Impact" re-pointed to node %d (%s)' % (node, NODE))
    else:
        ents.append({'id': '494D504143540001', 'parent': ents.index(model),
                     'components': {'Transform': IDENTITY(), 'EntityName': {'name': NAME}, 'SocketAttachment': socket, 'EntityTag': {'tag': 'Untagged'}}})
        print('Part Mace: added "Impact" under Model, on node %d (%s)' % (node, NODE))
    if apply: doc.save(); print('saved', path)
    else: print('(dry run: add --apply to write)')
    return 0

if __name__ == '__main__': sys.exit(main())
