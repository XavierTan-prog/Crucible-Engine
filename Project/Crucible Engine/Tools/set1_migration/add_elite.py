"""Round 14 (8 Dec 2026): red hit boxes for every enemy, and the elite golems.

  python Tools/set1_migration/add_elite.py <Crucible Engine folder> [--apply]

1. Every enemy's hit box is red: "Telegraph" / "Telegraph Splash" -> Materials/VFX/Telegraph_Red (see-through),
   "Telegraph Edge 1..4" -> Materials/glow_red (solid).
2. Prefabs/Enemy/Golem Elite Melee.cprefab and Golem Elite Ranged.cprefab, built from Golem Sword / Golem Cannon
   (root, AI, bars and hit box copied; see Scripts/Enemy/EnemyElite.cs for the layout and the random loadout).
3. Scenes/Game/Missions/*.scene: every Wave gets them in slots 8 and 9 (only if those slots are empty; Wave.cs has 9 slots now).
Safe to run again: the two prefabs are rebuilt from the golems each time.
"""
import copy, glob, json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pf
from migrate_weapons import Repo, name_of
from add_spinner import write_asset, vec, field, fnv
from add_effects import scripts_of
from add_sets_effects import save, IDENT, TAG, MP, mesh, anim, first_clip

ELITE = 'Models/ENEMY_Elite.glb'
SCALE = 0.55            # the player's Mech Visual scale: the parts are the player's
HIP = 3.774             # both leg models put the hip this high (model units)
HALF = 1.7              # the collider's half height: the root is the elite's middle
WEIGHTS = {8: ('Golem Elite Melee', 3.5), 9: ('Golem Elite Ranged', 2.5)}   # the golems' weights run from about 5 to 14

def setv(script, name, kind, cls='Enemy', **kw):
    f = next((x for x in script['fields'] if x['name'] == name), None)
    if f is None: f = field(cls, name, kind); script['fields'].append(f)
    for k, v in kw.items(): f[k] = pf.F(v) if k in ('single', 'real') else v
def ent(ents, parent, name, transform=None, **co):
    co['Transform'] = transform or IDENT(); co['EntityName'] = {'name': name}; co['EntityTag'] = TAG()
    ents.append({'id': '454C4954%08X' % (len(ents) + 1), 'parent': parent, 'components': co}); return len(ents) - 1
def at(x=0, y=0, z=0, s=1):
    t = IDENT(); t['positions'] = vec(x, y, z); t['scale'] = vec(s, s, s); return t

def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args: print(__doc__); return 1
    repo = Repo(args[0]); apply = '--apply' in sys.argv; A = repo.assets
    P = lambda *p: os.path.join(A, *p)
    red_fill = repo.id('Materials/VFX/Telegraph_Red.mat'); red_edge = repo.id('Materials/glow_red.mat')

    # ---- 1. red hit boxes ----
    for f in sorted(glob.glob(P('Prefabs', 'Enemy', '*.cprefab')) + glob.glob(P('Prefabs', 'Zoo', '*.cprefab'))):
        if os.path.basename(f).startswith('Golem Elite'): continue
        doc = pf.Doc(f); log = []
        for e in doc.data['entities']:
            n = name_of(e); mr = e['components'].get('MeshRenderer')
            if not mr or not n.startswith('Telegraph') or n == 'Telegraph Fill': continue
            want = red_edge if n.startswith('Telegraph Edge') else red_fill
            if mr.get('materialAsset') != want: mr['materialAsset'] = want; log.append(n + ' red')
            if not n.startswith('Telegraph Edge') and 'MaterialParams' not in e['components']: e['components']['MaterialParams'] = MP(); log.append(n + ': MaterialParams')
        save(repo, doc, ['%d hit box piece(s) made red' % len(log)] if log else [], apply)

    # ---- 2. the elites ----
    golem = lambda n: pf.Doc(P('Prefabs', 'Enemy', 'Golem %s.cprefab' % n)).data['entities']
    def weapon(n):   # a golem's weapon model (with its enemy-themed materials) and, for guns, its muzzle socket
        es = golem(n); w = next(e for e in es if name_of(e) == 'Weapon Model'); m = next((e for e in es if name_of(e) == 'Weapon Muzzle'), None)
        co = {'MeshRenderer': copy.deepcopy(w['components']['MeshRenderer'])}
        if 'AnimatedModel' in w['components']: co['AnimatedModel'] = copy.deepcopy(w['components']['AnimatedModel'])
        return co, (copy.deepcopy(m['components']['SocketAttachment']) if m and 'SocketAttachment' in m['components'] else None)
    player = pf.Doc(P('Prefabs', 'Mech Player.cprefab')).data['entities']
    def model_of(es, name, parent_name=None):
        for e in es:
            if name_of(e) != name or 'MeshRenderer' not in e['components']: continue
            if parent_name and name_of(es[e['parent']]) != parent_name: continue
            co = {'MeshRenderer': copy.deepcopy(e['components']['MeshRenderer'])}
            if 'AnimatedModel' in e['components']: co['AnimatedModel'] = copy.deepcopy(e['components']['AnimatedModel'])
            return co
        raise SystemExit('no model entity ' + name)
    set_rig = pf.Doc(P('Prefabs', 'Torsos', 'Spinner Set Rig.cprefab')).data['entities']
    hip_of = lambda es, n: copy.deepcopy(next(e for e in es if name_of(e) == n)['components']['SocketAttachment'])

    # Pickups that did not exist: the Specialist head and the two pairs of legs (cloned from Part Dome Head).
    def pickup(name, part_id, model, upright):
        doc = pf.Doc(P('Prefabs', 'Parts', 'Part Dome Head.cprefab')); es = copy.deepcopy(doc.data['entities'])
        es[0]['components']['EntityName'] = {'name': name}
        for s in scripts_of(es[0], 'MechPart'):
            for f in s['fields']:
                if f['name'] == 'partId': f['text'] = part_id
        m = next(e for e in es if name_of(e) == 'Model'); m['components'].pop('AnimatedModel', None)
        m['components']['MeshRenderer'] = copy.deepcopy(model['MeshRenderer'])
        if 'AnimatedModel' in model and not upright: m['components']['AnimatedModel'] = copy.deepcopy(model['AnimatedModel'])
        # Legs are whole, Y-up models, not authored in a mount frame: turned back so they stand on the ground.
        if upright: m['components']['Transform']['rotation'] = vec(0.5, -0.5, -0.5, 0.5)
        for i, e in enumerate(es): e['id'] = '%016X' % ((fnv(name.encode()) + i) & 0xFFFFFFFFFFFFFFFF)
        return write_asset(repo, 'Prefabs/Parts/%s.cprefab' % name, {'version': doc.data.get('version', 3), 'name': name, 'entities': es}, apply)
    biped = model_of(player, 'Legs'); ball = model_of(set_rig, 'Legs Ball'); spec_head = model_of(player, 'Model', 'Part Head')
    dome_head = model_of(pf.Doc(P('Prefabs', 'Parts', 'Part Dome Head.cprefab')).data['entities'], 'Model')
    # On an elite the player's head and legs wear the enemy colours, like the golems' weapons: every textured
    # slot -> Enemy_Weapon (the enemy palette; the palettes are bands by height, so any of these UVs fit),
    # crystal slots -> Enemy_WeaponCrystal. The pickups they drop keep the player's colours.
    from add_icons_enemy_weapons import glb_materials
    enemy_body = repo.id('Materials/Enemy/Enemy_Weapon.mat'); enemy_crystal = repo.id('Materials/Enemy/Enemy_WeaponCrystal.mat')
    def enemy_look(co):
        co = copy.deepcopy(co); mr = co['MeshRenderer']
        names = glb_materials(os.path.join(A, *repo.names[mr['modelAsset']].split('/')))
        mr['materialOverrides'] = [enemy_crystal if 'Crystal' in n else enemy_body for n in names]; mr['materialAsset'] = 0
        return co
    head_pickup = pickup('Part Specialist Head', 'golem_head', spec_head, False)
    legs_pickups = [pickup('Part Biped Legs', 'fast_legs', biped, True), pickup('Part Ball Legs', 'big_ball_legs', ball, True)]
    legs = [('Legs Biped', enemy_look(biped), hip_of(player, 'Torso')), ('Legs Ball', enemy_look(ball), hip_of(set_rig, 'Torso Rig'))]
    heads = [('Head Specialist', enemy_look(spec_head), head_pickup),
             ('Head Dome', enemy_look(dome_head), repo.id('Prefabs/Parts/Part Dome Head.cprefab'))]
    part = lambda n: repo.id('Prefabs/Parts/Part %s.cprefab' % n)
    arms = {'sword': ('Arm Sword', 'Sword', part('Sword')), 'mace': ('Arm Mace', 'Mace', part('Mace')),
            'axe': ('Arm Throwing Axe', 'Throwing Axe', part('Throwing Axe')), 'blaster': ('Arm Blaster', 'Crossbow', part('Small Crossbow'))}
    shoulders = {'cannon': ('Shoulder Cannon', 'Cannon', part('Cannon')), 'sniper': ('Shoulder Sniper', 'Heavy Crossbow', part('Large Crossbow'))}
    elite = repo.id(ELITE); socket = lambda n, node: {'enabled': True, 'socketName': n, 'modelAsset': elite, 'node': repo.node(ELITE, node)}
    sound = lambda n: next((i for i, p in repo.names.items() if p.endswith('/' + n)), 0)

    def build(name, source, ranged, arm_keys, shoulder_keys):
        src = golem(source); ents = []
        root = copy.deepcopy(src[0]); root['id'] = '454C495400000001'; root['parent'] = -1
        co = root['components']; co['EntityName'] = {'name': name}; co['Transform'] = at()
        co['Collider']['size'] = vec(2.6, 2 * HALF, 2.2); co['Collider']['center'] = vec(0, 0, 0)
        co['RigidBody']['mass'] = pf.F(600)
        ffa = co['FlowFieldAgent']; ffa['baseOffset'] = pf.F(HALF); ffa['radius'] = pf.F(1.6)
        if not ranged: ffa['speed'] = pf.F(4.5); ffa['stoppingDistance'] = pf.F(3.0)
        s = scripts_of(root, 'Enemy')[0]
        setv(s, 'elite', 'Bool', boolean=True); setv(s, 'eliteFightsWithShoulder', 'Bool', boolean=ranged)
        setv(s, 'maximumHealth', 'Float', 'CombatHealth', single=600.0 if ranged else 750.0)
        setv(s, 'healthBarHeight', 'Float', single=2.5); setv(s, 'ragdollOnDeath', 'Bool', boolean=True)   # every model falls apart (EnemyElite.RagdollEliteParts)
        setv(s, 'dropChancePercent', 'Float', single=35.0); setv(s, 'rareDropChancePercent', 'Float', single=0.0)
        setv(s, 'rareDropPrefab', 'Prefab', assetId=0); setv(s, 'spawnCost', 'Int', integer=15)
        setv(s, 'dropSpawnHeight', 'Float', single=0.5)
        fight = [arms[k] for k in arm_keys] if not ranged else [shoulders[k] for k in shoulder_keys]
        worn = [shoulders[k] for k in shoulder_keys] if not ranged else [arms[k] for k in arm_keys]
        if not ranged:
            # Elite_MeleeSlash: 44 frames, the hit on frame 17 (0.57 s). Sword first; the mace is the second option.
            setv(s, 'attackAnimation', 'String', text='Slash'); setv(s, 'attackTypes', 'String', text='')
            setv(s, 'equippedWeaponId', 'String', text='sword'); setv(s, 'weaponDamageMultiplier', 'Float', single=0.35)
            setv(s, 'attackRange', 'Float', single=3.2); setv(s, 'weaponReach', 'Float', single=5.0); setv(s, 'meleeWidth', 'Float', single=5.5)
            setv(s, 'cooldown', 'Float', single=2.2); setv(s, 'fireDuration', 'Float', single=1.3); setv(s, 'releaseFrame', 'Float', single=0.44)
            setv(s, 'weaponContactSeconds', 'Float', single=0.0); setv(s, 'dropPrefab', 'Prefab', assetId=fight[0][2])
            setv(s, 'eliteAltWeaponId', 'String', text='mace'); setv(s, 'eliteAltDamageMultiplier', 'Float', single=0.3)
            setv(s, 'eliteAltDrop', 'Prefab', assetId=fight[1][2]); setv(s, 'eliteAltSound', 'AudioClip', assetId=sound('Mace_attack.wav'))
        else:
            # The cannon golem's own numbers; the sniper is the second option.
            heavy = scripts_of(golem('Heavy Crossbow')[0], 'Enemy')[0]; get = lambda n: next((f for f in heavy['fields'] if f['name'] == n), {})
            setv(s, 'dropPrefab', 'Prefab', assetId=fight[0][2])
            setv(s, 'eliteAltWeaponId', 'String', text=get('equippedWeaponId').get('text', 'large_crossbow'))
            setv(s, 'eliteAltDamageMultiplier', 'Float', single=0.25); setv(s, 'eliteAltProjectileSpeed', 'Float', single=float(pf.num(get('projectileSpeedMultiplier').get('single', 0.7))))
            setv(s, 'eliteAltBolt', 'Prefab', assetId=get('boltPrefab').get('assetId', 0)); setv(s, 'eliteAltFireVfx', 'Prefab', assetId=get('fireVfx').get('assetId', 0))
            setv(s, 'eliteAltDrop', 'Prefab', assetId=fight[1][2]); setv(s, 'eliteAltSound', 'AudioClip', assetId=get('attackSound').get('assetId', 0))
        for i, w in enumerate(worn[:4]): setv(s, 'eliteWornDrop%d' % (i + 1), 'Prefab', assetId=w[2])
        for i, h in enumerate(heads): setv(s, 'eliteHeadDrop%d' % (i + 1), 'Prefab', assetId=h[2])
        for i, l in enumerate(legs_pickups): setv(s, 'eliteLegsDrop%d' % (i + 1), 'Prefab', assetId=l)
        ents.append(root)
        for e in src[1:]:   # bars and hit box, as the golem has them
            n = name_of(e)
            if e.get('parent') != 0 or not (n.startswith('Health Bar') or (n.startswith('Telegraph') and n != 'Telegraph Fill')): continue
            c = copy.deepcopy(e); c['id'] = '454C4954%08X' % (len(ents) + 1); c['parent'] = 0
            if n.startswith('Health Bar'): c['components']['Transform']['positions']['y'] = pf.F(2.5)
            ents.append(c)
        visual = ent(ents, 0, 'Visual', at(0, -HALF, 0, SCALE))
        lo = ent(ents, visual, 'Legs Options')
        for n, co, hip in legs:
            l = ent(ents, lo, n, **copy.deepcopy(co)); ent(ents, l, 'Hip Mount', SocketAttachment=copy.deepcopy(hip))   # the Body moves under the chosen one
        body = ent(ents, visual, 'Body', at(0, HIP, 0), MeshRenderer=mesh(elite, repo.node(ELITE, 'Mount_Hip')), MaterialParams=MP(),
                   AnimatedModel=anim(repo.id('Animation/Set1/AC_ENEMY_Elite.animcontroller'), first_clip(repo, 'AC_ENEMY_Elite')))
        hm = ent(ents, body, 'Head Mount', SocketAttachment=socket('Head', 'Socket_Head'))
        for n, co, _ in heads: ent(ents, hm, n, **copy.deepcopy(co))
        am = ent(ents, body, 'Arm Mount', SocketAttachment=socket('Arm', 'Socket_Arm'))
        for k in arm_keys:
            co, _ = weapon(arms[k][1]); ent(ents, am, arms[k][0], **co)
        sm = ent(ents, body, 'Shoulder Mount', SocketAttachment=socket('Shoulder', 'Socket_Shoulder'))
        for k in shoulder_keys:
            co, muzzle = weapon(shoulders[k][1]); w = ent(ents, sm, shoulders[k][0], **co)
            if muzzle: ent(ents, w, 'Weapon Muzzle', SocketAttachment=muzzle)
        return write_asset(repo, 'Prefabs/Enemy/%s.cprefab' % name, {'version': pf.Doc(P('Prefabs', 'Enemy', 'Golem %s.cprefab' % source)).data.get('version', 3), 'name': name, 'entities': ents}, apply)
    made = {'Golem Elite Melee': build('Golem Elite Melee', 'Sword', False, ['sword', 'mace'], ['cannon', 'sniper']),
            'Golem Elite Ranged': build('Golem Elite Ranged', 'Cannon', True, ['sword', 'mace', 'axe', 'blaster'], ['cannon', 'sniper'])}

    # ---- 3. into the waves ----
    for path in sorted(glob.glob(P('Scenes', 'Game', 'Missions', '*.scene'))):
        doc = pf.Doc(path); log = []
        for e in doc.data['entities']:
            for s in scripts_of(e, 'Wave'):
                for slot, (name, weight) in WEIGHTS.items():
                    f = next((x for x in s['fields'] if x['name'] == 'enemy%d' % slot), None)
                    if f is not None and f.get('assetId') not in (0, made[name]): continue   # someone else's enemy is there
                    w = next((x for x in s['fields'] if x['name'] == 'weight%d' % slot), None)
                    if f is not None and f.get('assetId') == made[name] and w is not None and abs(float(pf.num(w.get('single', 0))) - weight) < 1e-6: continue
                    setv(s, 'enemy%d' % slot, 'Prefab', 'Wave', assetId=made[name]); setv(s, 'weight%d' % slot, 'Float', 'Wave', single=weight)
                    log.append('%s: slot %d = %s (weight %g)' % (name_of(e), slot, name, weight))
        save(repo, doc, log, apply)
    print('WRITTEN' if apply else 'Nothing was written. Run again with --apply.')
if __name__ == '__main__': sys.exit(main())
