#!/usr/bin/env python3
# Begin Header *************************************************************************
"""
    \\file preview.py
    \\author Hugo Low Ren Hao (low.h@digipen.edu)
    \\brief
            Renders a show (shows.py) to numbered pictures, in Blender. make_clip.py runs it for you:

                blender --background --python preview.py -- <Assets/Models> <out folder> <show> <t,t,... | all> [fps] [width]

            The models are drawn as they are; the effects are stand-ins and not the game's.
"""
# End Header ***************************************************************************
import bpy, sys, os, math, random, json
from mathutils import Matrix, Vector, Quaternion
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from dualrig import *
import moves; from moves import POSES, crush_thrust, string
import shows
A = sys.argv[sys.argv.index('--')+1:]; MODELS, OUT, SHOW, WHAT = A[:4]; FPS = int(A[4]) if len(A) > 4 else 50; W = int(A[5]) if len(A) > 5 else 960
os.makedirs(OUT, exist_ok=True); show = shows.SHOWS[SHOW]; random.seed(4)
bpy.ops.wm.read_factory_settings(use_empty=True); sc = bpy.context.scene
C = Matrix(((1, 0, 0, 0), (0, 0, -1, 0), (0, 1, 0, 0), (0, 0, 0, 1))); Ci = C.inverted()
B = lambda v: Vector((v[0], -v[2], v[1]))                       # glTF axes -> Blender's
lin = lambda h: tuple((c/12.92 if c <= .04045 else ((c+.055)/1.055)**2.4) for c in (int(h[i:i+2], 16)/255 for i in (1, 3, 5)))
# ---- materials
def lit(name, col, rough=.85, emit=None, power=0):
    m = bpy.data.materials.new(name); m.use_nodes = True; b = m.node_tree.nodes['Principled BSDF']; b.inputs['Base Color'].default_value = (*lin(col), 1); b.inputs['Roughness'].default_value = rough
    if emit: b.inputs['Emission Color'].default_value = (*lin(emit), 1); b.inputs['Emission Strength'].default_value = power
    return m
def glow(name, col, power=3., additive=True, soft=False, vcol=False):
    """unlit and see-through; the object's own alpha (color[3]) fades it"""
    m = bpy.data.materials.new(name); m.use_nodes = True; t = m.node_tree; t.nodes.clear(); N = t.nodes.new; L = t.links.new
    out, em, tr, info = N('ShaderNodeOutputMaterial'), N('ShaderNodeEmission'), N('ShaderNodeBsdfTransparent'), N('ShaderNodeObjectInfo')
    em.inputs['Color'].default_value = (*lin(col), 1); a = info.outputs['Alpha']
    def times(x, y): n = N('ShaderNodeMath'); n.operation = 'MULTIPLY'; L(x, n.inputs[0]); (L(y, n.inputs[1]) if not isinstance(y, float) else setattr(n.inputs[1], 'default_value', y)); return n.outputs[0]
    if vcol: v = N('ShaderNodeVertexColor'); v.layer_name = 'Col'; a = times(a, v.outputs['Alpha'])
    if soft:
        co, g, r = N('ShaderNodeTexCoord'), N('ShaderNodeTexGradient'), N('ShaderNodeMath'); g.gradient_type = 'SPHERICAL'; L(co.outputs['Object'], g.inputs['Vector']); r.operation = 'POWER'; r.inputs[1].default_value = 1.4; L(g.outputs['Fac'], r.inputs[0]); a = times(a, r.outputs[0])
    if additive: L(times(a, float(power)), em.inputs['Strength']); s = N('ShaderNodeAddShader'); L(tr.outputs[0], s.inputs[0]); L(em.outputs[0], s.inputs[1])
    else: em.inputs['Strength'].default_value = power; s = N('ShaderNodeMixShader'); L(a, s.inputs[0]); L(tr.outputs[0], s.inputs[1]); L(em.outputs[0], s.inputs[2])
    L(s.outputs[0], out.inputs['Surface']); m.surface_render_method = 'BLENDED'; m.use_transparency_overlap = True; return m
SWORD, MACE, HOT = '#5fe0ff', '#ffb257', '#fff3dc'
# ---- the models: every mesh is rigid, so each frame just gives it the matrix of its node
def load(glb):
    before = set(bpy.data.objects); bpy.ops.import_scene.gltf(filepath=glb.path); new = [o for o in bpy.data.objects if o not in before]; got = {}
    names = {n['name']: i for i, n in enumerate(glb.j['nodes']) if 'mesh' in n}
    for o in new:
        if o.type == 'MESH':
            n = o.name if o.name in names else o.name.rsplit('.', 1)[0]
            if n in names and names[n] not in got: got[names[n]] = o
    for o in new:
        if o in got.values(): o.parent = None; o.animation_data_clear()
        else: bpy.data.objects.remove(o)
    assert len(got) == len(names), (glb.path, len(got), len(names))
    for i, o in got.items(): o.name = 'part%d_%d' % (len(bpy.data.objects), i)   # so the same model can be loaded twice
    return got

MODELS_ = MODELS; mech = Mech(MODELS, *show['hands']); solver = Solver(mech); drawn = []
from spinrig import SpinMech; SPIN = SpinMech(MODELS, *show['hands']) if 'own' in show or 'twin' in show or os.environ.get('TORSO') == 'spinner' else None      # a show made of the Spinner's clips is drawn with the Spinner; EXTRA = float(os.environ.get('EXTRA', '1')); at_ = [0.]
if SPIN and 'drift' in show: SPIN.drift = show['drift']; SPIN.move = lambda p: (show['drift']['go'](p)[0], show['drift']['go'](p)[1]+show['drift']['body'](p)[1], show['drift']['body'](p)[2])
def spin_():
    if SPIN: SPIN.own(show['own'], at_[0]) if 'own' in show else SPIN.twin(show['twin'], at_[0]) if 'twin' in show else SPIN.follow(mech, EXTRA)
for p in (SPIN or mech).parts:
    for i, o in load(p.glb).items():
        if SPIN and show.get('empty') is not None and p is SPIN.arms[show['empty']]: o.hide_render = True
        drawn.append((p.nodes[i], o))
stone = bpy.data.materials.get('PARTS_GolemSet1_Mat'); gem = bpy.data.materials.get('PARTS_WeaponSet1_Crystal') or lit('gem', '#19d38c', .3, '#19d38c', 1)
for n, o in drawn:
    if not o.data.materials: o.data.materials.append(gem if 'phere' in n.name or 'Visor' in n.name else stone)
golem = Part(Glb(os.path.join(MODELS, 'ENEMY_Fodder.glb')), Node('golem', s=SCALE*show.get('golem', 1.))); foe = golem.nodes[0]
while foe.parent: foe = foe.parent
crystal = Mech.fit(None, golem, 'Socket_Head', Glb(os.path.join(MODELS, 'ENEMYPART_Head.glb')), 'Mount_Shoulder')
for q in (golem, crystal):
    for i, o in load(q.glb).items(): drawn.append((q.nodes[i], o))
def place():
    spin_()
    for n, o in drawn:
        p, q, s = n.world(); o.matrix_world = C @ (Matrix.Translation(p) @ Quaternion((q[3], q[0], q[1], q[2])).to_matrix().to_4x4() @ Matrix.Diagonal((s*n.form[0], s*n.form[1], s*n.form[2], 1))) @ Ci
# ---- the place
def mesh(name, verts, faces, mat, smooth=False):
    m = bpy.data.meshes.new(name); m.from_pydata([tuple(v) for v in verts], [], faces); m.materials.append(mat); o = bpy.data.objects.new(name, m); sc.collection.objects.link(o); return o
random.seed(9); G = 34; hs = [[0 if abs(x-G/2) < 9 and abs(y-G/2) < 9 else random.random()*.25 for x in range(G+1)] for y in range(G+1)]
cell = 2.2; o = mesh('ground', [((x-G/2)*cell, (y-G/2)*cell, hs[y][x]) for y in range(G+1) for x in range(G+1)], [(y*(G+1)+x, y*(G+1)+x+1, (y+1)*(G+1)+x+1, (y+1)*(G+1)+x) for y in range(G) for x in range(G)], lit('ground', '#5f8a4a', 1))
for i in range(26):
    a = random.random()*6.283; r = 13+random.random()*16; s = .5+random.random()*1.8; bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=1, radius=s, location=(math.cos(a)*r, math.sin(a)*r, 0)); k = bpy.context.object; k.scale = (1, .8+random.random()*.4, .6+random.random()); k.rotation_euler = (random.random(), random.random(), a); k.data.materials.append(lit('rock', random.choice(['#7d7a6c', '#8b8574', '#6b7264']), 1))
if show.get('stones'):      # a long walk: no rocks in the way, and small patches on the ground so that the speed can be seen
    for o_ in list(bpy.data.objects):
        if o_.name.startswith('Icosphere') and (abs(o_.location.x) < 5.5 or 'drift' in show and (abs(o_.location.x) < 9 or abs(o_.location.y) < 13)): bpy.data.objects.remove(o_)
    R_ = random.Random(4)
    for i in range(420 if 'drift' in show else 150):
        x_, y_, r_ = R_.uniform(-34, 34) if 'drift' in show else R_.uniform(-13, 13), R_.uniform(-34, 34), R_.uniform(.12, .5); n_ = 7; vs_ = [(x_+math.cos(j/n_*6.283)*r_*R_.uniform(.7, 1.2), y_+math.sin(j/n_*6.283)*r_*R_.uniform(.7, 1.2), .012) for j in range(n_)]; mesh('patch', vs_, [tuple(range(n_))], lit('patch', R_.choice(['#4c7a3d', '#739c56', '#8a8468']), 1))
w = bpy.data.worlds.new('w'); sc.world = w; w.use_nodes = True; w.node_tree.nodes['Background'].inputs[0].default_value = (*lin('#a9cbe6'), 1); w.node_tree.nodes['Background'].inputs[1].default_value = .75
sun = bpy.data.lights.new('sun', 'SUN'); sun.energy = 3.4; sun.angle = .05; sun.color = (1, .93, .8); so = bpy.data.objects.new('sun', sun); so.rotation_euler = Vector((.75, .3, -1)).to_track_quat('-Z', 'Y').to_euler(); sc.collection.objects.link(so)
pl = bpy.data.lights.new('hit', 'POINT'); pl.shadow_soft_size = .6; hitlight = bpy.data.objects.new('hit', pl); sc.collection.objects.link(hitlight)
cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam; cam.data.lens = show.get('lens', 35)
# ---- effects: each is an object and a function of its own time
live = []; shake = []; lights = []
def fx(o, at, life, tick): o.hide_render = True; live.append((o, at, life, tick))
def alpha(o, a): o.color = (1, 1, 1, max(0., a))
M = dict(sword=glow('sword', SWORD, 5), swordw=glow('swordw', '#ffffff', 6), mace=glow('mace', MACE, 4), hot=glow('hot', HOT, 4), amber=glow('amber', MACE, 2.2, False), blue=glow('blue', SWORD, 2.2, False), white=glow('white', HOT, 1.6, False), dark=glow('dark', '#1d2a16', .25, False), dust=glow('dust', '#d6c9a8', .75, False, True), heat=glow('heat', MACE, 1.1, True, True), rock=lit('rubble', '#6d6656', 1), earth=lit('earth', '#5d4f3b', 1))
def ring(at, when, mat, a, b, life=.5, up=.05, face=None):
    n = 64; vs = [(math.cos(i/n*6.2832)*r, math.sin(i/n*6.2832)*r, 0) for i in range(n) for r in (.82, 1)]; o = mesh('ring', vs, [(2*i, 2*i+1, (2*i+3) % (2*n), (2*i+2) % (2*n)) for i in range(n)], M[mat]); o.location = B((at[0], up if face is None else at[1], at[2]))
    if face: o.rotation_euler = B(face).to_track_quat('Z', 'Y').to_euler()
    def tick(k, t): s = a+(b-a)*(1-(1-k)**3); o.scale = (s, s, s); alpha(o, .95*(1-k))
    fx(o, when, life, tick)
def cracks(at, when, radius, mat, life=2.2, seed=7, arms=12, long=(1, 1)):
    R = random.Random(seed); vs, fs = [], []
    def run(x, y, a, length, wide):
        px, py, pw = x, y, wide
        while length > 0 and pw > .012:
            n = radius*(.06+R.random()*.07); a2 = a+(R.random()-.5)*.95; x2, y2 = px+math.cos(a2)*n, py+math.sin(a2)*n; w2 = pw*.86; c, s = -math.sin(a2), math.cos(a2); i = len(vs)
            vs.extend([(px+c*pw, py+s*pw, 0), (px-c*pw, py-s*pw, 0), (x2-c*w2, y2-s*w2, 0), (x2+c*w2, y2+s*w2, 0)]); fs.append((i, i+1, i+2, i+3))
            if R.random() < .3: run(x2, y2, a2+R.choice((-1, 1))*.85, length*.45, w2*.6)
            px, py, pw = x2, y2, w2; length -= n
    for i in range(arms): run(0, 0, i/arms*6.283+R.random()*.35, radius*(.65+R.random()*.35), radius*.035)
    for layer, z in ((M['dark'], .012), (M[mat], .02)):
        o = mesh('crack', vs, fs, layer); o.location = B((at[0], z+seed*.0007, at[2])); hot = layer is not M['dark']
        def tick(k, t, o=o, hot=hot): s = min(1, .3+t*11); o.scale = (s*long[0], s*long[1], 1); alpha(o, max(0, 1-k*2.1) if hot else .85*min(1, (1-k)*3))
        fx(o, when, life, tick)
def dust(at, when, n, spread, size_=1.1, up=.6, toward=(0, 0, 0)):
    for i in range(n):
        a = i/n*6.283+random.random()*.4; r = spread*(.65+random.random()*.5); o = mesh('dust', [(-1, -1, 0), (1, -1, 0), (1, 1, 0), (-1, 1, 0)], [(0, 1, 2, 3)], M['dust']); h = up*(.5+random.random()); z = random.random()
        def tick(k, t, o=o, a=a, r=r, h=h, z=z): e = 1-(1-k)**2; s = size_*(.35+e*.8); o.location = B((at[0]+(math.cos(a)*r+toward[0])*e, .2+h*e, at[2]+(math.sin(a)*r+toward[2])*e)); o.scale = (s, s, s); o.rotation_euler = cam.rotation_euler; alpha(o, .5*(1-k)**1.2)
        fx(o, when, .75+random.random()*.55, tick)
def rubble(at, when, n, speed=5., size_=.16, mat='rock', long=False, up=1., life=(.7, .5), toward=(0, 0, 0)):
    for i in range(n):
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=1, radius=1); o = bpy.context.object
        for v in o.data.vertices: v.co *= .6+random.random()*.6
        o.data.materials.clear(); o.data.materials.append(M[mat]); s = size_*(.45+random.random()); a = random.random()*6.283; v = mul((math.cos(a), (.4+random.random()*1.1)*up, math.sin(a)), speed*(.4+random.random()*.7)); v = add(v, mul(toward, .4+random.random()*.8)); l = life[0]+random.random()*life[1]
        def tick(k, t, o=o, s=s, v=v, i=i): y = max(.06, at[1]+v[1]*t-7*t*t); g = s*min(1, (1-k)*3); o.location = B((at[0]+v[0]*t, y, at[2]+v[2]*t)); o.scale = (g*.45, g*.45, g*2.4) if long else (g, g, g); o.rotation_euler = B(v).to_track_quat('Z', 'Y').to_euler() if long else (t*8+i, t*6, i); alpha(o, 1-k)
        fx(o, when, l, tick)
def slabs(at, when, radius, n, tall=.9, life=1.7):
    for i in range(n):
        a = i/n*6.283+.2+random.random()*.12; h = tall*(.65+random.random()*.7); w_ = .3+random.random()*.16; wait = random.random()*.05; tip = .5+random.random()*.25
        o = mesh('slab', [(-w_, -.13, 0), (w_, -.13, 0), (w_*.9, .13, 0), (-w_*.9, .13, 0), (-w_*.55, -.07, h*.8), (w_*.4, -.07, h), (w_*.35, .08, h*.95), (-w_*.5, .08, h*.75)], [(0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7), (4, 5, 6, 7), (0, 3, 2, 1)], M['earth' if i % 3 == 0 else 'rock']); d = Vector((math.cos(a), math.sin(a), 0)); r = radius*(.92+random.random()*.16); base = B((at[0], 0, at[2]))+d*r
        o.rotation_mode = 'QUATERNION'; o.rotation_quaternion = Quaternion(d.cross(Vector((0, 0, 1))), -tip) @ Quaternion((0, 0, 1), a-math.pi/2)
        def tick(k, t, o=o, h=h, wait=wait, base=base): u = min(1, max(0, t-wait)/.08); down = max(0, (k-.62)/.38); o.location = base+Vector((0, 0, h*(u*1.05-1.1-down*down*1.1)))
        fx(o, when, life, tick)
def streak(at, when, mat, length, wide, tilt, life, facing=(0, 0, 1), grow=.05):
    """a straight blade of light across the target"""
    o = mesh('streak', [(-length/2, 0, 0), (0, 0, wide), (length/2, 0, 0), (0, 0, -wide), (0, wide, 0), (0, -wide, 0)], [(0, 1, 4), (1, 2, 4), (2, 3, 4), (3, 0, 4), (0, 1, 5), (1, 2, 5), (2, 3, 5), (3, 0, 5)], M[mat]); o.location = B(at); o.rotation_euler = (0, tilt, 0)
    def tick(k, t): s = min(1, t/grow); f = 1 if k < .6 else (1-k)/.4; o.scale = (s, f, f); alpha(o, f)
    fx(o, when, life, tick)
def lance(at, when, length, life=.42):
    for mat, r in (('sword', .17), ('swordw', .06)):
        n = 14; o = mesh('lance', [(math.cos(i/n*6.283)*r, 0, math.sin(i/n*6.283)*r) for i in range(n)]+[(0, -length, 0)], [(i, (i+1) % n, n) for i in range(n)], M[mat]); o.location = B(at)
        def tick(k, t, o=o): s = 1.25-k; o.scale = (s, min(1, k*6), s); alpha(o, 1-k)
        fx(o, when, life, tick)
def charge(when, until, mat):
    """the wind-up gathers weight: pebbles leave the floor and hang, and the mace heats up"""
    for i in range(16):
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=1, radius=1); o = bpy.context.object; o.data.materials.clear(); o.data.materials.append(M['rock']); a = random.random()*6.283; r = .7+random.random()*1.5; s = .03+random.random()*.06; h = .25+random.random()*.9; wait = random.random()*.35; L = until-when+.35
        def tick(k, t, o=o, a=a, r=r, s=s, h=h, wait=wait, i=i):
            u = max(0, t-wait); up = h*(1-math.exp(-2.2*u)) if t < until-when else max(0, h*(1-math.exp(-2.2*(until-when-wait)))-9*(t-until+when)**2); o.location = B((math.cos(a)*r, .03+up, math.sin(a)*r)); o.scale = (s, s, s); o.rotation_euler = (u*1.5+i, u, i)
        fx(o, when, L, tick)
    o = mesh('heat', [(-1, -1, 0), (1, -1, 0), (1, 1, 0), (-1, 1, 0)], [(0, 1, 2, 3)], M['heat'])
    def tick(k, t): p = mech.tips[1][1].at(); d = norm(sub((-11, 2, 6), p)); o.location = B(add(p, mul(d, .1))); o.rotation_euler = cam.rotation_euler; s = .7+.5*k; o.scale = (s, s, s); alpha(o, .75*k*k)
    fx(o, when, until-when+.12, tick)
def helix(origin, when, mat, length, turns, r0, r1, wide, phase, life, spin=14., rise=.10, fly=2.5, fade=.45):
    """one ribbon wound round the line of the thrust (forward = +z), wider and wider: a mesh that is spun, stretched out and faded - in the engine a small model, like the Spin Ring"""
    n = 110; vs = []
    for i in range(n+1):
        u = i/n; a = phase+turns*6.2832*u; r = r0+(r1-r0)*u**1.25; w = wide*(.35+.9*u)*min(1, u*7, (1-u)*5+.02); c, s_ = math.cos(a), math.sin(a)
        vs += [(c*r, -(u*length-w), s_*r), (c*r*1.06, -(u*length+w), s_*r*1.06)]
    o = mesh('helix', vs, [(2*i, 2*i+1, 2*i+3, 2*i+2) for i in range(n)], M[mat])
    def tick(k, t):
        g = 1-(1-min(1, t/rise))**2; p = origin() if callable(origin) else origin; o.location = B(add(p, (0, 0, fly*max(0, t-rise)))); w = .72+.28*g+.35*max(0, k-.3); o.scale = (w, max(.02, g), w); o.rotation_euler = (0, spin*t, 0); alpha(o, (.5 if mat == 'blue' else .9)*min(1, t/.03)*(1 if k < 1-fade else (1-k)/fade))
    fx(o, when, life, tick)
def pull_in(at, when, until, n, target, mat='rock', size_=.15, reach=2.6, blast=17., life=.55, floor=True):
    """stones the crush throws up: they rise, are sucked round and round into the sword's line, and leave with the stab"""
    R = random.Random(11 if mat == 'rock' else 5)
    for i in range(n):
        if mat == 'dust': o = mesh('puff', [(-1, -1, 0), (1, -1, 0), (1, 1, 0), (-1, 1, 0)], [(0, 1, 2, 3)], M['dust'])
        else:
            bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=1, radius=1); o = bpy.context.object
            for v in o.data.vertices: v.co *= .6+R.random()*.6
            o.data.materials.clear(); o.data.materials.append(M[mat])
        s = size_*(.5+R.random()); a = i/n*6.2832+R.random()*.5; r = reach*(.45+R.random()*.75); h = .5+R.random()*2.2; z0 = R.random(); L = until-when; turn_ = 5.5+R.random()*3
        def tick(k, t, o=o, s=s, a=a, r=r, h=h, z0=z0, i=i, turn_=turn_):
            p = target(); up = min(1, t/.16); up = 1-(1-up)**2; q = max(0, min(1, (t-.12)/(L-.12))); e = q*q*(3-2*q); thrown = (at[0]+math.cos(a)*r*up, .1+h*up, at[2]+math.sin(a)*r*up)
            rr = 1.7*(1-e)+.45; b = a+turn_*e; ring_ = (p[0]+math.cos(b)*rr, p[1]+math.sin(b)*rr, p[2]+.2+z0*1.6); pos = tuple(x+(y-x)*e for x, y in zip(thrown, ring_)); f = 1
            if t > L: v = t-L; rr = .45+v*(2.2+2.2*z0); b += 13*v; pos = (p0[i % len(p0)][0]+math.cos(b)*rr, p0[0][1]+math.sin(b)*rr, p0[0][2]+.2+z0*1.6+blast*(.6+.6*z0)*v); f = max(0, 1-v/life)
            else: p0[:] = [p]
            pos = (pos[0], max(.08, pos[1]), pos[2]); o.location = B(pos)
            if mat == 'dust': g = s*(.5+.6*up)*(1-.45*e)*(1+max(0, t-L)*3); o.scale = (g, g, g); o.rotation_euler = cam.rotation_euler; alpha(o, .42*f)
            else: g = s*min(1, f*2.5); o.scale = (g, g, g); o.rotation_euler = (t*9+i, t*7, i); alpha(o, 1)
        p0 = [at]
        fx(o, when, until-when+life, tick)
def light(at, when, col, power, life=.3): lights.append((at, when, lin(col), power, life))
def shakes(when, power, life=.45): shake.append((when, power, life))
kit = dict(globals()); show['effects'](kit)
# ---- time: the story of the show, then what the clock says at a moment
base = show['segments']                 # (start, kind, data) in show time; stops = [(at, seconds)] hold the pose
ONE_ = mech.root.r
def pose_clock(t):
    lost = 0
    for at, sec in show['stops']:
        if t > at+lost: lost += min(sec, t-at-lost)
    return t-lost
def show_clock(p): return p+sum(sec for at, sec in show['stops'] if at < p)
holds = [(a.nodes[0].parent, a) for a in mech.arms]; holds = [next(n for n in a.nodes if n.name.startswith('Rig_Arm')).parent for a in mech.arms]; fitted = [(h.t, h.r) for h in holds]; stuck_at = None
def pose(p):
    global stuck_at
    at_[0] = p
    B2 = show.get('stuck')
    if B2 and p >= B2 and stuck_at is None: whole_pose(B2); stuck_at = mech.arms[1].by['Float_MaceHead'].world()[:2]; stuck_at = ((stuck_at[0][0], max(.3, stuck_at[0][1]), stuck_at[0][2]), stuck_at[1]) if 'body' in show or 'drift' in show else stuck_at      # the game never puts it lower than that either
    whole_pose(p)
    if B2 and p >= B2: shows.home(mech, None, 1, p, B2, stuck_at, None)
def whole_pose(p):
    mech.root.t = (0., 0., 0.); mech.root.r = ONE_
    for h, (a, b) in zip(holds, fitted): h.t, h.r = a, b
    pose_(p)
    if show.get('walk'): shows.stride(mech, show['way'], p); mech.root.t = (0., 0., show['way'](p)[0])
    if 'drift' in show: shows.drifted(mech, show['drift'], p)
    if 'body' in show: up, ahead, lean = show['body'](p); mech.root.t = (0., up, ahead); mech.root.r = axis((1, 0, 0), lean*RAD)
def pose_(p):
    seg = [i for i, s in enumerate(base) if s[0] <= p][-1]
    def one(i, p):
        t0, kind, d = base[i][:3]; t = p-t0
        if kind == 'idle': mech.idle(p)
        elif kind == 'swing': mech.swing(d[0], d[1], t*d[2])
        elif kind == 'cuts': (moves.mixed if any('Thrust' in c for _, _, c in d[0]) else string)(mech, solver, t, d[0])
        elif kind == 'clicks': moves.clicked(mech, solver, t, d)
        elif kind == 'thrust': crush_thrust(mech, solver, t, d[1])
        else: solver.at(solver.keys(POSES[d[0]], d[1]), t, d[1])
    k = min(1, (p-base[seg][0])/base[seg][3]) if seg else 1
    if k < 1:
        one(seg-1, base[seg][0]); a = mech.get(); one(seg, p); mech.put(Mech.blend(a, mech.get(), k*k*(3-2*k)))
    else: one(seg, p)
# ---- weapon ribbons, from finely sampled poses
trails = [mesh('trail', [(0, 0, 0)]*(26*4*2), [(i, i+1, i+3, i+2) for i in range(0, 26*4*2-2, 2)], glow('trail%d' % i, SWORD if k == 'sword' else MACE, 3.5 if k == 'sword' else 2.0, vcol=True)) for i, k in enumerate(mech.kinds)]
for o in trails: o.data.color_attributes.new('Col', 'FLOAT_COLOR', 'POINT')
def ribbon(p):
    N_ = 26*4; keep = show.get('keep', .11); keep = show['keepfor'][1] if 'keepfor' in show and p >= show['keepfor'][0] else keep; near = .06 if 'keep' in show else .35; in_ = .14 if 'keep' in show else .12; pts = [[], []]
    for i in range(N_):
        q = p-keep*i/(N_-1); 
        if i % 4 == 0 or True:
            pose(max(0, q))
            for a, (f, t) in enumerate((spin_(), (SPIN or mech).tips)[1]):
                on = any(x <= q <= y and z == a for x, y, z in show['trails']); u, v = f.at(), t.at()
                if mech.kinds[a] == 'mace': d = norm(sub(v, u)); f_, t_ = add(v, mul(d, -.22)), add(v, mul(d, .32))
                else: f_, t_ = add(u, mul(sub(v, u), near)), v
                pts[a].append((B(f_), B(t_), (1-i/(N_-1))**1.6 if on else 0))
    for o, ps in zip(trails, pts):
        for i, (u, v, al) in enumerate(ps):
            o.data.vertices[2*i].co = u; o.data.vertices[2*i+1].co = v; c = o.data.color_attributes['Col'].data; c[2*i].color = (1, 1, 1, al*in_); c[2*i+1].color = (1, 1, 1, al)
        o.hide_render = not any(x[2] for x in ps); o.data.update()
# ---- the way the mace's head travels, as a faint line in the air
if show.get('path'):
    t0, t1, arm_ = show['path']; line = bpy.data.curves.new('path', 'CURVE'); line.dimensions = '3D'; line.bevel_depth = .022; sp = line.splines.new('POLY'); n_ = 90; sp.points.add(n_-1)
    for i in range(n_): pose(t0+(t1-t0)*i/(n_-1)); sp.points[i].co = (*B(mech.arms[arm_].by['Float_MaceHead'].at()), 1)
    stuck_at = None; m_ = bpy.data.materials.new('path'); m_.use_nodes = True; nt = m_.node_tree; nt.nodes.clear(); e_ = nt.nodes.new('ShaderNodeEmission'); e_.inputs[0].default_value = (1, .93, .75, 1); e_.inputs[1].default_value = 1.
    tr = nt.nodes.new('ShaderNodeBsdfTransparent'); mx = nt.nodes.new('ShaderNodeMixShader'); mx.inputs[0].default_value = .6; o_ = nt.nodes.new('ShaderNodeOutputMaterial'); nt.links.new(tr.outputs[0], mx.inputs[1]); nt.links.new(e_.outputs[0], mx.inputs[2]); nt.links.new(mx.outputs[0], o_.inputs[0])
    m_.surface_render_method = 'BLENDED'; line.materials.append(m_); ob = bpy.data.objects.new('path', line); sc.collection.objects.link(ob); ob.visible_shadow = False
# ---- a mark in the corner at every click
mark = None
if show.get('clicks'):
    tx = bpy.data.curves.new('mark', 'FONT'); tx.body = 'CLICK'; tx.size = .062; tx.align_x = 'LEFT'; mark = bpy.data.objects.new('mark', tx); sc.collection.objects.link(mark); mark.parent = cam; mark.visible_shadow = False
    z_ = 1.5; half = math.tan(cam.data.angle_x/2)*z_; mark.location = (-half*.93, -half*9/16*.86, -z_); mm = bpy.data.materials.new('mark'); mm.use_nodes = True; nt = mm.node_tree; nt.nodes.clear(); em = nt.nodes.new('ShaderNodeEmission'); ou = nt.nodes.new('ShaderNodeOutputMaterial'); nt.links.new(em.outputs[0], ou.inputs[0]); em.inputs[0].default_value = (1, .9, .55, 1); tx.materials.append(mm)
# ---- drawing
r = sc.render; r.engine = 'BLENDER_EEVEE'; r.resolution_x = W; r.resolution_y = W*9//16; r.image_settings.file_format = 'PNG'; r.film_transparent = False; sc.eevee.taa_render_samples = 24; r.threads_mode = 'FIXED'; r.threads = 2
sc.view_settings.view_transform = 'Standard'; sc.view_settings.exposure = -.1
def draw(t, path):
    p = pose_clock(t); ribbon(p); pose(p); golem.pose(show.get('foe_clip', 'Fodder_Idle') if show.get('foe_clip', 'Fodder_Idle') in golem.glb.clips else None, t % 1.5)
    show['foe'](foe, t, show_clock, p); place(); s = sum(pw*max(0, 1-(t-w_)/l)**2 for w_, pw, l in shake if 0 <= t-w_ < l); eye, look = show['camera'](t)
    j = Vector((math.sin(t*151)*s, math.sin(t*97+1)*s, math.sin(t*127+2)*s)); cam.location = B(eye)+j*.5; cam.rotation_euler = (B(look)+j-cam.location).to_track_quat('-Z', 'Y').to_euler()
    for o, w_, life, tick in live:
        k = (t-w_)/life; o.hide_render = not 0 <= k < 1
        if not o.hide_render: tick(k, t-w_)
    pl.energy = 0
    for at, w_, col, pw, life in lights:
        if 0 <= t-w_ < life: hitlight.location = B(at); pl.color = col; pl.energy = pw*(1-(t-w_)/life)**2
    if mark: mark.hide_render = not any(0 <= t-show_clock(c) < .22 for c in show['clicks'])
    r.filepath = path; bpy.ops.render.render(write_still=True)
if WHAT[:4] == 'half':
    n = int(round(show['length']*FPS)); json.dump({'frames': n, 'fps': FPS}, open(OUT+'/info.json', 'w'))
    for i in range(int(WHAT[4]), n, 2): draw(i/FPS, f'{OUT}/f{i:04d}.png')
elif WHAT == 'all':
    n = int(round(show['length']*FPS)); json.dump({'frames': n, 'fps': FPS}, open(OUT+'/info.json', 'w'))
    for i in range(n):
        if not os.path.exists(f'{OUT}/f{i:04d}.png'): draw(i/FPS, f'{OUT}/f{i:04d}.png')     # a stopped render goes on where it was
elif WHAT == 'some':                                                                         # every 8th frame, to look at first
    n = int(round(show['length']*FPS)); json.dump({'frames': n, 'fps': FPS}, open(OUT+'/info.json', 'w'))
    for i in range(0, n, 8):
        if not os.path.exists(f'{OUT}/f{i:04d}.png'): draw(i/FPS, f'{OUT}/f{i:04d}.png')
else:
    for i, t in enumerate(float(x) for x in WHAT.split(',')): draw(t, f'{OUT}/s{i:02d}.png')
print('DONE', len(live), 'effects')
