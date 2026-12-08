"""Round 12-13 (8 Dec 2026): effect meshes on the additive ("glow") and transparent material options.

  python Tools/set1_migration/add_additive_vfx.py <Crucible Engine folder> [--apply]

  Materials/VFX/Telegraph_Orange|Red|Violet.mat   additive, colour in the emissive (EnemyWeapon fades it)
  Materials/VFX/Ring_Violet.mat                   additive, for the Spinner's ring
  Materials/ShieldDome.mat                        "additive": true (the lattice texture's alpha is its brightness)
  Prefabs/Enemy/*.cprefab, Prefabs/Zoo/*.cprefab  Telegraph and Telegraph Splash (not the outline bars): the additive material of
                                                  their colour; MaterialParams on Telegraph and Telegraph Splash
  Prefabs/VFX/Spin Ring.cprefab                   Ring_Violet
Safe to run again.
"""
import glob, json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pf
from migrate_weapons import Repo, name_of
from add_spinner import fnv, vec
from add_sets_effects import save
from add_icons_enemy_weapons import write_text

def glow(colour, double_sided=False, see_through=None):
    # see_through = None: additive (light added to what is behind). A number: TRANSPARENT (alpha blended), that opaque at most.
    tint = [0.0, 0.0, 0.0, 1.0] if see_through is None else [colour[0], colour[1], colour[2], see_through]
    glowing = colour if see_through is None else [c * 0.6 for c in colour]   # its own light, so it reads the same in shade
    return json.dumps({'version': 1, 'albedoTint': tint, 'emissiveFactor': glowing, 'metallic': 0.0, 'roughness': 1.0, 'shading': 'Scene',
                       'alphaCutoff': 0.0, 'doubleSided': double_sided, 'additive': see_through is None, 'transparent': see_through is not None,
                       'toon': {'ownEdge': False, 'threshold': 0.1, 'softness': 0.03, 'ownShadeColour': False, 'shadeColour': [0.85, 0.87, 0.95],
                                'litColour': [1.0, 1.0, 1.0], 'outline': 0.0},
                       'textures': {'albedo': '', 'normal': '', 'metallicRoughness': '', 'emissive': '', 'occlusion': ''}}, indent=2)
def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args: print(__doc__); return 1
    repo = Repo(args[0]); apply = '--apply' in sys.argv; A = repo.assets
    os.makedirs(os.path.join(A, 'Materials', 'VFX'), exist_ok=True)
    tele = {'glow_orange': write_text(repo, 'Materials/VFX/Telegraph_Orange.mat', glow([1.0, 0.47, 0.0], False, 1.0), apply),
            'glow_red': write_text(repo, 'Materials/VFX/Telegraph_Red.mat', glow([1.0, 0.05, 0.02], False, 1.0), apply),
            'glow_violet': write_text(repo, 'Materials/VFX/Telegraph_Violet.mat', glow([0.8, 0.1, 1.0], False, 1.0), apply)}
    ring = write_text(repo, 'Materials/VFX/Ring_Violet.mat', glow([0.8, 0.15, 1.0], True, 0.22), apply)
    ours = set(tele.values())

    # the dome: the team's own material, switched to additive
    path = os.path.join(A, 'Materials', 'ShieldDome.mat')
    if os.path.exists(path):
        text = open(path, encoding='utf-8', newline='').read(); d = json.loads(text)
        if d.get('additive') is not True:
            d['additive'] = True; d['doubleSided'] = True; d['alphaCutoff'] = 0.0
            d['emissiveFactor'] = [0.05, 0.16, 0.26]; d['albedoTint'] = [0.0, 0.0, 0.0, 1.0]; d['textures']['albedo'] = ''   # only the faint glow of the whole dome, no lattice
            print(('WROTE       ' if apply else 'would write ') + 'Materials/ShieldDome.mat (additive)')
            if apply: open(path, 'w', encoding='utf-8', newline='').write(json.dumps(d, indent=2))
        else: print('same        Materials/ShieldDome.mat')

    for f in sorted(glob.glob(os.path.join(A, 'Prefabs', 'Enemy', '*.cprefab')) + glob.glob(os.path.join(A, 'Prefabs', 'Zoo', '*.cprefab'))):
        doc = pf.Doc(f); log = []
        for e in doc.data['entities']:
            n = name_of(e); co = e['components']; mr = co.get('MeshRenderer')
            if not mr or n not in ('Telegraph', 'Telegraph Splash'): continue   # the outline bars stay solid: a crisp edge reads better
            current = mr.get('materialAsset')
            key = os.path.splitext(os.path.basename(repo.names.get(current, '')))[0]
            if current not in ours and key in tele: mr['materialAsset'] = tele[key]; log.append('%s -> see-through %s' % (n, key[5:]))
            if n in ('Telegraph', 'Telegraph Splash') and 'MaterialParams' not in co and (mr['materialAsset'] in ours):
                co['MaterialParams'] = {'emissiveScale': pf.F(1), 'custom': vec(0, 0, 0)}; log.append(n + ': MaterialParams')
        save(repo, doc, log, apply)
    # The Spinner's ring: the solid violet ring as it was, with a faint see-through disc inside it
    # (child "Fill": the golems' splash disc mesh, 1 m across like the ring, so it scales with it).
    f = os.path.join(A, 'Prefabs', 'VFX', 'Spin Ring.cprefab')
    disc = None
    for g in sorted(glob.glob(os.path.join(A, 'Prefabs', 'Enemy', '*.cprefab'))):
        for e in pf.Doc(g).data['entities']:
            if name_of(e) == 'Telegraph Splash' and 'MeshRenderer' in e['components']: disc = e['components']['MeshRenderer']
    if os.path.exists(f):
        doc = pf.Doc(f); log = []; es = doc.data['entities']
        solid = repo.ids.get('Materials/glow_violet.mat')
        root = es[0]['components'].get('MeshRenderer')
        if root and solid and root.get('materialAsset') != solid: root['materialAsset'] = solid; log.append('ring -> solid violet again')
        if disc is not None and not any(name_of(e) == 'Fill' for e in es):
            mr = json.loads(json.dumps(disc)); mr['materialAsset'] = ring; mr['visible'] = True
            es.append({'id': '%016X' % fnv(b'spin ring fill'), 'parent': 0, 'components': {
                'Transform': {'positions': vec(0, -0.03, 0), 'rotation': vec(0, 0, 0, 1), 'scale': vec(1, 1, 1)},
                'MeshRenderer': mr, 'EntityName': {'name': 'Fill'}, 'EntityTag': {'tag': 'Untagged'}}})
            log.append('Fill disc added')
        save(repo, doc, log, apply)
    print('WRITTEN' if apply else 'Nothing was written. Run again with --apply.')
if __name__ == '__main__': sys.exit(main())
