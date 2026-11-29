"""Round 9 (29 Nov 2026): new HUD icons, enemy-themed weapons on the golems.

  python Tools/set1_migration/add_icons_enemy_weapons.py <Crucible Engine folder> [--apply]

  Textures/Sprites/HUD/Set1Icons/*.png   copied from Tools/set1_migration/icons (weapon + head/torso/legs ability icons)
  Prefabs/UI/Player HUD, PlayerUIParent and their copies in Scenes/Game/Missions: MechHud's icon fields point at them
  Textures/PARTS_Set1Enemy_Texture.png   gets a .meta if it has none
  Materials/Enemy/Enemy_Weapon.mat, Enemy_WeaponCrystal.mat
  Prefabs/Enemy/Golem *.cprefab          "Weapon Model": material overrides per slot (the textured slot -> Enemy_Weapon,
                                         crystal slots -> Enemy_WeaponCrystal; stone / dark slots as they are).
                                         The parts the golems DROP are other prefabs and keep the blue crystal look.
Safe to run again.
"""
import glob, json, os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pf
from migrate_weapons import Repo, name_of
from add_spinner import fnv
from add_effects import scripts_of, set_field
from add_sets_effects import write_binary, save

ICONS = {'iconSword': 'SwordIcon', 'iconMace': 'MaceIcon', 'iconThrowingAxe': 'ThrowingAxeIcon', 'iconCrossbowArm': 'BlasterIcon',
         'iconLargeCrossbow': 'SniperIcon', 'iconCannon': 'CannonIcon', 'abilityIconHead': 'HeadAbilityIcon',
         'abilityIconTorso': 'TorsoAbilityIcon', 'abilityIconLegs': 'LegsAbilityIcon',
         # one per ability (MechHud.AbilityIconFor); the three above are the fallback per slot
         'abilityIconHeal': 'AbilityHeal', 'abilityIconDome': 'AbilityDome', 'abilityIconDamageAmp': 'AbilityDamageAmp',
         'abilityIconSpin': 'AbilitySpin', 'abilityIconJump': 'AbilityJump', 'abilityIconSpeedBoost': 'AbilitySpeedBoost'}
ENEMY_TEXTURE = 'Textures/PARTS_Set1Enemy_Texture.png'

def write_text(repo, rel, text, apply):
    path = os.path.join(repo.assets, *rel.split('/')); guid = repo.ids.get(rel) or fnv(('crucible-set1:' + rel).encode())
    same = os.path.exists(path) and open(path, encoding='utf-8', newline='').read() == text
    print(('same        ' if same else 'WROTE       ' if apply else 'would write ') + rel)
    if apply and not same: open(path, 'w', encoding='utf-8', newline='').write(text)
    if apply and not os.path.exists(path + '.meta'):
        open(path + '.meta', 'w', encoding='utf-8', newline='\n').write('guid=%016X\nhash=%016X\npath=%s\n' % (guid, fnv(text.encode()), rel))
    repo.ids[rel] = guid; return guid
def material(tint, emissive, roughness, albedo=''):
    return json.dumps({'version': 1, 'albedoTint': tint, 'emissiveFactor': emissive, 'metallic': 0.0, 'roughness': roughness, 'shading': 'Scene',
                       'alphaCutoff': 0.0, 'doubleSided': True,
                       'toon': {'ownEdge': False, 'threshold': 0.1, 'softness': 0.03, 'ownShadeColour': False, 'shadeColour': [0.85, 0.87, 0.95],
                                'litColour': [1.0, 1.0, 1.0], 'outline': 1.0},
                       'textures': {'albedo': albedo, 'normal': '', 'metallicRoughness': '', 'emissive': '', 'occlusion': ''}}, indent=2)
def glb_materials(path):
    b = open(path, 'rb').read(); n = struct.unpack('<I', b[12:16])[0]
    return [m.get('name', '') for m in json.loads(b[20:20 + n]).get('materials', [])]

def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args: print(__doc__); return 1
    repo = Repo(args[0]); apply = '--apply' in sys.argv; A = repo.assets
    here = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'icons')

    # ---- icons ----
    ids = {}
    for field_name, icon in ICONS.items():
        ids[field_name] = write_binary(repo, 'Textures/Sprites/HUD/Set1Icons/%s.png' % icon, open(os.path.join(here, icon + '.png'), 'rb').read(), apply)
    for path in [os.path.join(A, 'Prefabs', 'UI', 'Player HUD.cprefab'), os.path.join(A, 'Prefabs', 'UI', 'PlayerUIParent.cprefab')] \
              + sorted(glob.glob(os.path.join(A, 'Scenes', 'Game', 'Missions', '*.scene'))):
        doc = pf.Doc(path); log = []
        for e in doc.data['entities']:
            for s in scripts_of(e, 'MechHud'):
                for field_name, asset in ids.items(): set_field(s, 'MechHud', field_name, 'Texture', log, name_of(e), asset=asset)
        save(repo, doc, ['%d icon field(s) set' % len(log)] if log else [], apply)

    # ---- enemy weapons ----
    tex_path = os.path.join(A, *ENEMY_TEXTURE.split('/'))
    if ENEMY_TEXTURE not in repo.ids:
        guid = fnv(('crucible-set1:' + ENEMY_TEXTURE).encode()) | 1
        print(('WROTE       ' if apply else 'would write ') + ENEMY_TEXTURE + '.meta')
        if apply: open(tex_path + '.meta', 'w', encoding='utf-8', newline='\n').write('guid=%016X\nhash=%016X\npath=%s\n' % (guid, fnv(open(tex_path, 'rb').read()), ENEMY_TEXTURE))
        repo.ids[ENEMY_TEXTURE] = guid
    body = write_text(repo, 'Materials/Enemy/Enemy_Weapon.mat', material([1.0, 1.0, 1.0, 1.0], [0.0, 0.0, 0.0], 0.5, '%016X' % repo.ids[ENEMY_TEXTURE]), apply)
    crystal = write_text(repo, 'Materials/Enemy/Enemy_WeaponCrystal.mat', material([0.75, 0.05, 0.3, 1.0], [0.62, 0.0, 0.2], 0.3), apply)
    for f in sorted(glob.glob(os.path.join(A, 'Prefabs', 'Enemy', 'Golem *.cprefab'))):
        doc = pf.Doc(f); log = []
        for e in doc.data['entities']:
            mr = e['components'].get('MeshRenderer')
            if name_of(e) != 'Weapon Model' or not mr or not mr.get('modelAsset'): continue
            model = repo.names.get(mr['modelAsset'])
            if not model: continue
            names = glb_materials(os.path.join(A, *model.split('/')))
            want = [body if n == 'PARTS_GolemSet1_Mat' else crystal if 'Crystal' in n else 0 for n in names]
            if mr.get('materialOverrides') != want:
                mr['materialOverrides'] = want; log.append('%s: %s' % (os.path.basename(model), ', '.join('%s -> %s' % (n, 'enemy' if w == body else 'enemy crystal' if w else 'as is') for n, w in zip(names, want))))
        save(repo, doc, log, apply)
    print('WRITTEN' if apply else 'Nothing was written. Run again with --apply.')
if __name__ == '__main__': sys.exit(main())
