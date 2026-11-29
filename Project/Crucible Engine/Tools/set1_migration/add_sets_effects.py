"""Round 7 (29 Nov 2026): whole sets, death ragdoll, see-through telegraphs, trails, heal arrows, buff glow.

  python Tools/set1_migration/add_sets_effects.py <Crucible Engine folder> [--apply]

Writes (new):
  Prefabs/Torsos/Spinner Set Rig.cprefab     Ball legs with the Spinner torso rig ("Torso Rig") on their hip
  Prefabs/Player/Player Corpse.cprefab       one copy of every body model, for the death ragdoll
  Prefabs/VFX/Sword Trail.cprefab, Mace Trail.cprefab
  Textures/VFX/HealArrow.png
Changes:
  Prefabs/Torsos/Torso Plain / Torso Spinner  "Set Head" + "Set Legs" children, TorsoSlot set fields
  Prefabs/Enemy/Golem *.cprefab               "Telegraph Fill" (a world-space canvas with a "Fill" image)
  Prefabs/Parts/Part Sword / Part Mace        MechPart.trailVfx; MaterialParams on every part's Model
  Prefabs/VFX/Heal_VFX.cprefab                an "Arrows" emitter
  Prefabs/Mech Player.cprefab + its copies in Scenes/Game/Missions/*.scene
                                              corpseKit, trailVfx, MaterialParams, gravityScale; shieldVfx removed
Safe to run again: everything is looked up by name and only written when it differs.
"""
import copy, glob, json, os, struct, sys, zlib
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pf
from migrate_weapons import Repo, name_of
from add_spinner import write_asset, vec, field, fnv
from add_effects import scripts_of, set_field

GM = 'Models/Golem model/'
C = 'Animation/Set1/%s.animcontroller'
GRAVITY_SCALE = 1.8
IDENT = lambda: {'positions': vec(0, 0, 0), 'rotation': vec(0, 0, 0, 1), 'scale': vec(1, 1, 1)}
TAG = lambda: {'tag': 'Untagged'}
MP = lambda: {'emissiveScale': pf.F(1), 'custom': vec(0, 0, 0)}
WHOLE = 4294967295

def mesh(model, root=WHOLE):
    return {'visible': True, 'modelAsset': model, 'modelRoot': root, 'materialOverrides': [], 'colour': vec(.5, .5, .5, .5), 'meshAsset': 0, 'materialAsset': 0}
def anim(controller, clip=0):
    return {'controllerAsset': controller, 'clip': clip, 'speed': pf.F(1), 'loop': True, 'previewInEditor': False, 'playOnStart': True}
def first_clip(repo, name):
    try: return json.load(open(os.path.join(repo.assets, *(C % name).split('/'))))['states'][0]['clip']
    except (OSError, ValueError, KeyError, IndexError): return 0
def ent(i, parent, name, **co):
    co.setdefault('Transform', IDENT()); co['EntityName'] = {'name': name}; co['EntityTag'] = TAG()
    return {'id': '5350494E%08X' % i, 'parent': parent, 'components': co}
def find(ents, name): return next((e for e in ents if name_of(e) == name), None)
def new_id(ents, seed):
    used = {e['id'] for e in ents}; i = fnv(seed.encode())
    while '%016X' % i in used: i = (i + 1) & 0xFFFFFFFFFFFFFFFF
    return '%016X' % i
def set_single(script, cls, name, value, kind, log, who):
    f = next((x for x in script['fields'] if x['name'] == name), None)
    if f is None:
        f = field(cls, name, kind)
        if 'componentType' not in (script['fields'][0] if script['fields'] else f): f.pop('componentType')
        script['fields'].append(f)
    if abs(float(pf.num(f.get('single', 0))) - value) < 1e-6: return 0
    f['single'] = pf.F(value); log.append('%s: %s.%s = %g' % (who, cls, name, value)); return 1
def drop_field(script, name, log, who):
    n = len(script['fields']); script['fields'] = [f for f in script['fields'] if f['name'] != name]
    if len(script['fields']) != n: log.append('%s: %s removed' % (who, name)); return 1
    return 0
def save(repo, doc, log, apply):
    rel = os.path.relpath(doc.path, repo.assets).replace(os.sep, '/')
    print(rel + (': ' + '; '.join(log) if log else ': nothing to change'))
    if apply and log: doc.ok = True; doc.save()

def png(w, h, px):
    raw = b''.join(b'\x00' + bytes(px[y * w * 4:(y + 1) * w * 4]) for y in range(h))
    def chunk(t, d): return struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d) & 0xFFFFFFFF)
    return b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(raw, 9)) + chunk(b'IEND', b'')
def arrow_png(n=64):
    px = bytearray(n * n * 4)
    for y in range(n):
        for x in range(n):
            a = 0.0
            for sy in (.25, .75):
                for sx in (.25, .75):
                    u = (x + sx) / n - .5; v = (y + sy) / n          # v: 0 top .. 1 bottom
                    head = .06 <= v <= .50 and abs(u) <= (v - .06) * .95          # the arrow head, tip up
                    shaft = .50 < v <= .94 and abs(u) <= .13
                    a += .25 if head or shaft else 0
            i = (y * n + x) * 4; px[i:i + 4] = bytes((255, 255, 255, int(a * 255)))
    return png(n, n, px)
def write_binary(repo, rel, data, apply):
    path = os.path.join(repo.assets, *rel.split('/')); guid = repo.ids.get(rel) or (fnv(('crucible-set1:' + rel).encode()) | 1)
    same = os.path.exists(path) and open(path, 'rb').read() == data
    print(('same        ' if same else 'WROTE       ' if apply else 'would write ') + rel)
    if apply and not same:
        os.makedirs(os.path.dirname(path), exist_ok=True); open(path, 'wb').write(data)
    if apply and not os.path.exists(path + '.meta'):
        open(path + '.meta', 'w', encoding='utf-8', newline='\n').write('guid=%016X\nhash=%016X\npath=%s\n' % (guid, fnv(data), rel))
    repo.ids[rel] = guid; return guid

def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args: print(__doc__); return 1
    repo = Repo(args[0]); apply = '--apply' in sys.argv; A = repo.assets
    P = lambda *p: os.path.join(A, *p)
    player_path = P('Prefabs', 'Mech Player.cprefab'); player = pf.Doc(player_path).data; pe = player['entities']
    version = player.get('version', 3)
    legs_ball = repo.id(GM + 'LEGS_Ball.glb'); legs_biped = repo.id(GM + 'LEGS_Biped.glb')
    head_dome = repo.id(GM + 'HEAD_Dome.glb'); head_spec = repo.id(GM + 'HEAD_Specialist.glb')
    float_kind = next((f['type'] for e in pe for s in scripts_of(e, 'MechPart') for f in s['fields'] if f['name'] == 'groundScale'), 'Single')

    # ---- 1. Spinner Set Rig: ball legs + the torso rig on their hip -------------------------------------
    rig = pf.Doc(P('Prefabs', 'Torsos', 'Torso Spinner Rig.cprefab')).data['entities']
    torso = copy.deepcopy(rig[0]); torso['id'] = '5350494E00000702'; torso['parent'] = 0
    torso['components']['EntityName'] = {'name': 'Torso Rig'}
    hip = torso['components']['SocketAttachment']; hip['modelAsset'] = legs_ball; hip['node'] = repo.node(GM + 'LEGS_Ball.glb', 'Socket_Hip')
    ents = [ent(0x701, -1, 'Legs Ball', MeshRenderer=mesh(legs_ball), MaterialParams=MP(),
                AnimatedModel=anim(repo.id(C % 'AC_LEGS_Ball'), first_clip(repo, 'AC_LEGS_Ball'))), torso]
    for i, m in enumerate(rig[1:]):
        m = copy.deepcopy(m); m['id'] = '5350494E%08X' % (0x703 + i); m['parent'] = 1; ents.append(m)
    set_rig = write_asset(repo, 'Prefabs/Torsos/Spinner Set Rig.cprefab', {'version': version, 'name': 'Spinner Set Rig', 'entities': ents}, apply)

    # ---- 2. Player Corpse: one plain copy of every body model -------------------------------------------
    def plain(e):   # the model, its root and its controller, nothing else
        co = e['components']; out = {'MeshRenderer': copy.deepcopy(co['MeshRenderer'])}
        out['MeshRenderer']['visible'] = True
        am = copy.deepcopy(co.get('AnimatedModel')) or anim(0)
        am['playOnStart'] = True; out['AnimatedModel'] = am
        return out
    root_t = IDENT(); root_t['scale'] = vec(.55, .55, .55)   # Mech Visual's scale
    kit = [ent(0x801, -1, 'Player Corpse', Transform=root_t)]
    def add(name, source):
        if source is not None: kit.append(ent(0x801 + len(kit), 0, name, **plain(source)))
    add('Legs', find(pe, 'Legs')); add('Torso', find(pe, 'Torso'))
    add('Legs Ball', ents[0]); add('Torso Spinner', ents[1])
    seen = set()
    part_files = sorted(glob.glob(P('Prefabs', 'Parts', 'Part *.cprefab')))
    for source in [player_path] + part_files:
        es = pf.Doc(source).data['entities']
        for e in es:
            for s in scripts_of(e, 'MechPart'):
                pid = next((f['text'] for f in s['fields'] if f['name'] == 'partId'), '')
                kids = [k for k in es if k.get('parent') == es.index(e) and name_of(k) == 'Model' and 'MeshRenderer' in k['components']]
                if pid and pid not in seen and kids: seen.add(pid); add('Part ' + pid, kids[0])
    corpse = write_asset(repo, 'Prefabs/Player/Player Corpse.cprefab', {'version': version, 'name': 'Player Corpse', 'entities': kit}, apply)

    # ---- 3. Trails and the heal arrow --------------------------------------------------------------------
    heal = pf.Doc(P('Prefabs', 'VFX', 'Heal_VFX.cprefab')); he = heal.data['entities']
    base = copy.deepcopy(find(he, 'Pluses')['components']['ParticleEmitter'])
    def emitter(**kw):
        p = copy.deepcopy(base)
        for k, v in kw.items(): p[k] = pf.F(v) if isinstance(v, float) else v
        return p
    def trail(name, points, size, colour_a, colour_b):
        es = [ent(0x901, -1, name)]
        for i, (x, y, z) in enumerate(points):
            t = IDENT(); t['positions'] = vec(x, y, z)
            es.append(ent(0x902 + i, 0, 'Trail %d' % (i + 1), Transform=t, ParticleEmitter=emitter(
                playing=False, loop=True, duration=1.0, rate=130.0, burstCount=0, maxParticles=160, shape='Point', shapeRadius=0.0, spreadDeg=0.0,
                worldSpace=True, lifetimeMin=0.16, lifetimeMax=0.24, speedMin=0.0, speedMax=0.15, sizeMin=size * .8, sizeMax=size, endSizeScale=0.1,
                gravityScale=0.0, drag=0.0, spinDeg=0.0, stretch=0.0, colourStart=vec(*colour_a), colourEnd=vec(*colour_b),
                alphaStart=0.7, alphaEnd=0.0, brightness=2.5, blend='Additive', textureAsset=0, emitLight=False)))
        return write_asset(repo, 'Prefabs/VFX/%s.cprefab' % name, {'version': version, 'name': name, 'entities': es}, apply)
    # points along the blade / on the mace head, in the part's mount frame (from the models' bounds)
    sword_trail = trail('Sword Trail', [(0, -1.45, -3.2), (0, -1.1, -2.4), (0, -.78, -1.6)], .34, (.55, .9, 1.0), (.2, .45, 1.0))
    mace_trail = trail('Mace Trail', [(0, 0, -1.5)], .75, (.8, .6, 1.0), (.45, .2, 1.0))
    arrow = write_binary(repo, 'Textures/VFX/HealArrow.png', arrow_png(), apply)
    log = []
    arrows = find(he, 'Arrows')
    want = emitter(rate=5.0, sizeMin=0.45, sizeMax=0.7, endSizeScale=0.8, speedMin=2.2, speedMax=3.4, lifetimeMin=1.0, lifetimeMax=1.5,
                   stretch=0.0, spinDeg=0.0, textureAsset=arrow, brightness=1.6)
    if arrows is None:
        he.append({'id': new_id(he, 'heal arrows'), 'parent': 0, 'components': {'Transform': IDENT(), 'ParticleEmitter': want, 'EntityName': {'name': 'Arrows'}, 'EntityTag': TAG()}})
        log.append('Arrows emitter added')
    elif arrows['components']['ParticleEmitter'].get('textureAsset') != arrow:
        arrows['components']['ParticleEmitter'] = want; log.append('Arrows emitter updated')
    save(repo, heal, log, apply)

    # ---- 4. Menu slots: whole sets -----------------------------------------------------------------------
    def set_slot(file, head_model, head_pos, head_rot, legs_model, drop, game_set=0, game_head=0):
        doc = pf.Doc(P('Prefabs', 'Torsos', file)); es = doc.data['entities']; log = []
        for name, model, pos, rot in (('Set Head', head_model, head_pos, head_rot), ('Set Legs', legs_model, (0, -drop, 0), (0, 0, 0, 1))):
            t = IDENT(); t['positions'] = vec(*pos); t['rotation'] = vec(*rot)
            e = find(es, name)
            if e is None:
                es.append({'id': new_id(es, file + name), 'parent': 0, 'components': {'Transform': t, 'MeshRenderer': mesh(model), 'EntityName': {'name': name}, 'EntityTag': TAG()}})
                log.append(name + ' added')
            elif e['components']['MeshRenderer'].get('modelAsset') != model:
                e['components']['MeshRenderer']['modelAsset'] = model; log.append(name + ' model set')
        for s in scripts_of(es[0], 'TorsoSlot'):
            set_single(s, 'TorsoSlot', 'legsDrop', drop, float_kind, log, 'slot')
            if game_set: set_field(s, 'TorsoSlot', 'gameSet', 'Prefab', log, 'slot', asset=game_set)
            if game_head: set_field(s, 'TorsoSlot', 'gameHead', 'Prefab', log, 'slot', asset=game_head)
        save(repo, doc, log, apply)
    dome_part = repo.id('Prefabs/Parts/Part Dome Head.cprefab')
    # The Specialist's head sits as on the menu golem (hand placed there); hips are 3.774 m up on both legs.
    set_slot('Torso Plain.cprefab', head_spec, (0, 1.73, 0), (0.0695, 0, 0, 0.9976), legs_biped, 3.75)
    set_slot('Torso Spinner.cprefab', head_dome, (0, 2.189, -0.1), (0, 0, 0, 1), legs_ball, 3.774, set_rig, dome_part)

    # ---- 5. Enemies: the see-through telegraph fill -----------------------------------------------------
    mats = {}
    for f in sorted(glob.glob(P('Prefabs', 'Enemy', 'Golem *.cprefab'))):
        doc = pf.Doc(f); es = doc.data['entities']; log = []
        tele = find(es, 'Telegraph')
        if tele is None or find(es, 'Telegraph Fill') is not None: save(repo, doc, log, apply); continue
        mat = repo.names.get(tele['components']['MeshRenderer'].get('materialAsset'), '')
        colour = (1.0, .47, 0.0)
        try:
            m = json.load(open(os.path.join(A, *mat.split('/')))); e3 = m.get('emissiveFactor') or [0, 0, 0]
            colour = tuple(e3) if any(e3) else tuple(m.get('albedoTint', [1, .47, 0])[:3])
        except (OSError, ValueError): pass
        canvas = {'enabled': False, 'renderMode': 'WorldSpace', 'referenceResolution': vec(100, 100), 'toggleWithEscape': False, 'showsCursor': False,
                  'scaleWithScreenSize': True, 'sortOrder': 0, 'pixelsPerUnit': pf.F(100), 'pivot': vec(.5, .5), 'billboard': 'Off', 'alwaysOnTop': False,
                  'doubleSided': True, 'intensity': pf.F(1.6), 'fade': False, 'fadeStart': pf.F(20), 'fadeEnd': pf.F(30)}
        root = {'id': new_id(es, f + 'fill'), 'parent': es.index(tele) if False else tele['parent'], 'components': {'Transform': IDENT(), 'UICanvas': canvas, 'EntityName': {'name': 'Telegraph Fill'}, 'EntityTag': TAG()}}
        es.append(root)
        es.append({'id': new_id(es, f + 'fill image'), 'parent': len(es) - 1, 'components': {
            'Transform': IDENT(), 'EntityName': {'name': 'Fill'},
            'UIRect': {'anchorMin': vec(0, 0), 'anchorMax': vec(1, 1), 'pivot': vec(.5, .5), 'position': vec(0, 0), 'size': vec(0, 0), 'rotation': pf.F(0), 'raycastTarget': False},
            'UIImage': {'colour': vec(colour[0], colour[1], colour[2], .12), 'textureAsset': 0}, 'EntityTag': TAG()}})
        log.append('Telegraph Fill added (%.2f, %.2f, %.2f)' % colour)
        save(repo, doc, log, apply)

    # ---- 6. Parts, the player and its copies in the mission scenes ---------------------------------------
    trails = {'sword': sword_trail, 'mace': mace_trail}
    player_id = repo.id('Prefabs/Mech Player.cprefab')
    scenes = sorted(glob.glob(P('Scenes', 'Game', 'Missions', '*.scene')))
    for path in part_files + [P('Prefabs', 'Torsos', 'Torso Spinner Rig.cprefab'), player_path] + scenes:
        doc = pf.Doc(path); log = []; es = doc.data['entities']; scene = path.endswith('.scene')
        byid = {e['id']: e for e in es}
        def parent_of(e):
            p = e.get('parent')
            return es[p] if isinstance(p, int) and 0 <= p < len(es) else byid.get(p)
        for x in es:
            co = x['components']; who = name_of(x)
            for s in scripts_of(x, 'MechPart'):
                pid = next((f['text'] for f in s['fields'] if f['name'] == 'partId'), '')
                if pid in trails: set_field(s, 'MechPart', 'trailVfx', 'Prefab', log, 'Part ' + pid, asset=trails[pid])
            for s in scripts_of(x, 'MechPlayer'):
                set_field(s, 'MechPlayer', 'corpseKit', 'Prefab', log, who, asset=corpse)
                drop_field(s, 'shieldVfx', log, who); drop_field(s, 'shieldVfxDiameter', log, who)
                cc = co.get('CharacterController')
                if cc is not None and abs(float(pf.num(cc.get('gravityScale', 1))) - GRAVITY_SCALE) > 1e-6:
                    cc['gravityScale'] = pf.F(GRAVITY_SCALE); log.append('%s: gravityScale %g' % (who, GRAVITY_SCALE))
            if scene and (co.get('PrefabInstance') or {}).get('prefabAsset') != player_id: continue
            mr = co.get('MeshRenderer')
            body = who in ('Legs', 'Torso', 'Torso Spinner') or (who == 'Model' and parent_of(x) is not None and scripts_of(parent_of(x), 'MechPart'))
            if mr and mr.get('modelAsset') and body and 'MaterialParams' not in co:
                co['MaterialParams'] = MP(); log.append('%s%s: MaterialParams' % (who, ' of ' + name_of(parent_of(x)) if who == 'Model' else ''))
        save(repo, doc, log, apply)
    print('WRITTEN' if apply else 'Nothing was written. Run again with --apply.')
if __name__ == '__main__': sys.exit(main())
