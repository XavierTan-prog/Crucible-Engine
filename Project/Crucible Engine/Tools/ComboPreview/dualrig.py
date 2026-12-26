#!/usr/bin/env python3
# Begin Header *************************************************************************
"""
    \\file dualrig.py
    \\author Hugo Low Ren Hao (low.h@digipen.edu)
    \\brief
            The Golem Torso mech from its .glb models, posed one frame at a time in plain Python: reads the models and their
            clips (Glb, Part, Mech) and puts the hands and weapons where a move wants them (Solver). glTF axes: +x is the
            mech's left, +y up, +z ahead, metres and degrees.
"""
# End Header ***************************************************************************
"""The mech as a pure-Python skeleton: reads the .glb parts, plays their clips and bakes the new dual melee moves.
The poses are in moves.py. Axes are glTF's: +X the mech's left, +Y up, +Z ahead. No packages needed."""
import json, math, struct, os

# ---- small vector and quaternion helpers (quaternions are x, y, z, w, as in glTF)
def add(a, b): return (a[0]+b[0], a[1]+b[1], a[2]+b[2])
def sub(a, b): return (a[0]-b[0], a[1]-b[1], a[2]-b[2])
def mul(a, k): return (a[0]*k, a[1]*k, a[2]*k)
def dot(a, b): return a[0]*b[0]+a[1]*b[1]+a[2]*b[2]
def cross(a, b): return (a[1]*b[2]-a[2]*b[1], a[2]*b[0]-a[0]*b[2], a[0]*b[1]-a[1]*b[0])
def size(a): return math.sqrt(dot(a, a))
def norm(a): n = size(a) or 1.0; return (a[0]/n, a[1]/n, a[2]/n)
ONE = (0.0, 0.0, 0.0, 1.0)
def qmul(a, b):
    ax, ay, az, aw = a; bx, by, bz, bw = b
    return (aw*bx+ax*bw+ay*bz-az*by, aw*by-ax*bz+ay*bw+az*bx, aw*bz+ax*by-ay*bx+az*bw, aw*bw-ax*bx-ay*by-az*bz)
def qinv(q): return (-q[0], -q[1], -q[2], q[3])
def qnorm(q): n = math.sqrt(sum(c*c for c in q)) or 1.0; return tuple(c/n for c in q)
def turn(q, v): u = (q[0], q[1], q[2]); t = mul(cross(u, v), 2.0); return add(add(v, mul(t, q[3])), cross(u, t))
def axis(a, ang): s = math.sin(ang/2); return (a[0]*s, a[1]*s, a[2]*s, math.cos(ang/2))
def between(a, b):
    r = dot(a, b) + 1.0
    if r < 1e-6: return qnorm((-a[1], a[0], 0.0, 0.0) if abs(a[0]) > abs(a[2]) else (0.0, -a[2], a[1], 0.0))
    c = cross(a, b); return qnorm((c[0], c[1], c[2], r))
def slerp(a, b, k):
    d = sum(x*y for x, y in zip(a, b))
    if d < 0: b = tuple(-c for c in b); d = -d
    if d > 0.9995: return qnorm(tuple(x+(y-x)*k for x, y in zip(a, b)))
    th = math.acos(d); s = math.sin(th); u = math.sin((1-k)*th)/s; v = math.sin(k*th)/s
    return tuple(x*u+y*v for x, y in zip(a, b))

# ---- .glb
class Glb:
    def __init__(self, path):
        self.path = path; d = open(path, 'rb').read(); n = struct.unpack('<I', d[12:16])[0]
        self.raw_json = d[20:20+n]; self.j = json.loads(self.raw_json); self.bin = d[28+n:28+n+struct.unpack('<I', d[20+n:24+n])[0]]
        self.clips = {a['name']: a for a in self.j.get('animations', [])}; self._cache = {}
    def read(self, i):
        if i in self._cache: return self._cache[i]
        a = self.j['accessors'][i]; v = self.j['bufferViews'][a['bufferView']]
        n = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}[a['type']]; f = {5126: 'f', 5123: 'H', 5125: 'I', 5121: 'B'}[a['componentType']]
        step = v.get('byteStride') or n*struct.calcsize(f); o = v.get('byteOffset', 0) + a.get('byteOffset', 0)
        out = [struct.unpack_from('<%d%s' % (n, f), self.bin, o+k*step) for k in range(a['count'])]
        self._cache[i] = out; return out
    def length(self, clip): a = self.clips[clip]; return max(self.read(s['input'])[-1][0] for s in a['samplers'])
    def sample(self, clip, t):
        """{(node index, path): value} at time t"""
        a = self.clips[clip]; out = {}
        for c in a['channels']:
            s = a['samplers'][c['sampler']]; ts = self.read(s['input']); vs = self.read(s['output']); path = c['target']['path']
            i = 0
            while i < len(ts)-1 and ts[i+1][0] <= t: i += 1
            v = vs[i]
            if s.get('interpolation', 'LINEAR') == 'LINEAR' and i < len(ts)-1 and t > ts[i][0]:
                k = (t-ts[i][0])/(ts[i+1][0]-ts[i][0]); w = vs[i+1]
                v = slerp(v, w, k) if path == 'rotation' else tuple(x+(y-x)*k for x, y in zip(v, w))
            out[(c['target']['node'], path)] = v
        return out

class Node:
    __slots__ = ('name', 'parent', 't', 'r', 's', 'mesh', 'index', 'kids', 'form')      # form: a mesh's own stretch, on top of s
    def __init__(self, name, parent=None, t=(0., 0., 0.), r=ONE, s=1.0):
        self.name, self.parent, self.t, self.r, self.s, self.mesh, self.index, self.kids = name, parent, t, r, s, None, -1, []; self.form = (1., 1., 1.)
        if parent: parent.kids.append(self)
    def world(self):
        """position, rotation, scale"""
        if not self.parent: return self.t, self.r, self.s
        p, q, s = self.parent.world(); return add(p, turn(q, mul(self.t, s))), qmul(q, self.r), s*self.s
    def at(self): return self.world()[0]
    def point(self, v): p, q, s = self.world(); return add(p, turn(q, mul(tuple(x*f for x, f in zip(v, self.form)), s)))
    def local(self, v): p, q, s = self.world(); return tuple(x/f/s for x, f in zip(turn(qinv(q), sub(v, p)), self.form))

class Part:
    def __init__(self, glb, holder):
        self.glb = glb; js = glb.j['nodes']; self.nodes = [None]*len(js)
        def make(i, parent):
            n = js[i]; sc = n.get('scale', [1, 1, 1])
            o = Node(n['name'], parent, tuple(n.get('translation', (0., 0., 0.))), tuple(n.get('rotation', ONE)), sc[0]); o.mesh = n.get('mesh'); o.form = tuple(x/sc[0] for x in sc); o.index = i; self.nodes[i] = o
            for c in n.get('children', []): make(c, o)
        for i in glb.j['scenes'][0]['nodes']: make(i, holder)
        self.by = {n.name: n for n in self.nodes if n}; self.stand = [(n.t, n.r, n.s) for n in self.nodes]
    def pose(self, clip=None, t=0.0):
        for n, (a, b, c) in zip(self.nodes, self.stand): n.t, n.r, n.s = a, b, c
        if clip:
            for (i, path), v in self.glb.sample(clip, t).items():
                n = self.nodes[i]
                if path == 'rotation': n.r = tuple(v)
                elif path == 'translation': n.t = tuple(v)
                elif n.mesh is None: n.s = v[0]
    def get(self): return [(n.t, n.r, n.s) for n in self.nodes]
    def put(self, p):
        for n, (a, b, c) in zip(self.nodes, p): n.t, n.r, n.s = a, b, c

SCALE = .55
class Mech:
    def __init__(self, models, left, right):
        g = lambda f: Glb(os.path.join(models, f)); w = {'sword': 'Golem1 Weapons/ARM_CrystalSword.glb', 'mace': 'Golem1 Weapons/ARM_CrystalMace.glb'}
        self.root = Node('root', s=SCALE); self.kinds = [left, right]
        self.legs = Part(g('Golem model/LEGS_Biped.glb'), self.root)
        self.torso = self.fit(self.legs, 'Socket_Hip', g('Golem model/TORSO_Specialist.glb'), 'Mount_Hip')
        self.head = self.fit(self.torso, 'Socket_Head', g('Golem model/HEAD_Specialist.glb'), 'Mount_Head')
        self.arms = [self.fit(self.torso, 'Socket_Arm.'+s, g(w[k]), 'Mount_Arm') for s, k in (('L', left), ('R', right))]
        self.parts = [self.legs, self.torso, self.head] + self.arms
        self.tips = [(a.by['Marker_SwordBase'], a.by['Marker_SwordTip']) if k == 'sword' else (a.by['Mount_Arm'], a.by['Float_MaceHead']) for a, k in zip(self.arms, self.kinds)]
        self.idle(); self.solver = None
    def fit(self, body, socket, glb, mount):
        m = next(n for n in glb.j['nodes'] if n['name'] == mount); q = qinv(tuple(m.get('rotation', ONE))); t = turn(q, mul(tuple(m.get('translation', (0, 0, 0))), -1))
        return Part(glb, Node('holder', body.by[socket], t, q))
    def idle(self, t=0.0):
        L = self.legs.glb.length('LegsBiped_Idle'); self.legs.pose('LegsBiped_Idle', t % L)
        self.torso.pose('TorsoSpecialist_Idle', t % self.torso.glb.length('TorsoSpecialist_Idle')); self.head.pose('HeadSpecialist_Idle', t % self.head.glb.length('HeadSpecialist_Idle'))
        for a in self.arms: a.pose()
    def swing(self, clip, arm, t):
        """one of the game's own swings: the torso, and the weapon if it has a clip"""
        self.idle(); s = '_LR'[arm+1]; g = self.torso.glb; n = 'TorsoSpecialist_'+clip+'_'+s; self.torso.pose(n, min(t, g.length(n)))
        m = 'Mace_'+clip[4:]
        if self.kinds[arm] == 'mace' and m in self.arms[arm].glb.clips: self.arms[arm].pose(m, min(t, self.arms[arm].glb.length(m)))
    def get(self): return [p.get() for p in self.parts]
    def put(self, s):
        for p, x in zip(self.parts, s): p.put(x)
    @staticmethod
    def blend(a, b, k): return [[(tuple(x+(y-x)*k for x, y in zip(p[0], q[0])), slerp(p[1], q[1], k), p[2]+(q[2]-p[2])*k) for p, q in zip(u, v)] for u, v in zip(a, b)]

EASE = {'io': lambda x: x*x*(3-2*x), 'in': lambda x: x*x*x*.6+x*x*.4, 'out': lambda x: 1-(1-x)**2.4, 'line': lambda x: x}
RAD = math.pi/180
def lerp(x, y, k): return [v+(w-v)*k for v, w in zip(x, y)] if isinstance(x, (list, tuple)) else x+(y-x)*k
def arc(x, y, k): u, v = norm(x), norm(y); return turn(slerp(ONE, between(u, v), k), u)
def angles(b): return qmul(qmul(axis((0, 1, 0), b[1]*RAD), axis((1, 0, 0), b[0]*RAD)), axis((0, 0, 1), b[2]*RAD))

def flow(keys, t):
    """a smooth line through (time, value) keys that never overshoots them (monotone cubic); values are numbers or tuples"""
    if t <= keys[0][0]: return keys[0][1]
    if t >= keys[-1][0]: return keys[-1][1]
    i = 0
    while keys[i+1][0] < t: i += 1
    many = isinstance(keys[0][1], (list, tuple)); get = lambda k, c: keys[k][1][c] if many else keys[k][1]; out = []
    h = keys[i+1][0]-keys[i][0]; u = (t-keys[i][0])/h
    for c in range(len(keys[0][1]) if many else 1):
        d = lambda k: (get(k+1, c)-get(k, c))/(keys[k+1][0]-keys[k][0])
        def slope(k):
            if k == 0 or k == len(keys)-1: return 0.
            a, b = d(k-1), d(k)
            if a*b <= 0: return 0.
            x, y = keys[k][0]-keys[k-1][0], keys[k+1][0]-keys[k][0]; p, q = 2*y+x, y+2*x; return (p+q)/(p/a+q/b)
        a, b = get(i, c), get(i+1, c); out.append(a*(1+2*u)*(1-u)**2+slope(i)*h*u*(1-u)**2+b*u*u*(3-2*u)+slope(i+1)*h*u*u*(u-1))
    return tuple(out) if many else out[0]

class Solver:
    """Works the rig's bones out from a pose: where the hips, hands, weapons and feet are."""
    def __init__(self, mech):
        self.m = mech; mech.idle(); self.start = mech.get(); T, L, H = mech.torso.by, mech.legs.by, mech.head.by
        self.lower, self.upper, self.hips, self.neck = T['TorsoLower'], T['TorsoUpper'], L['Hips'], H['Neck']
        self.arm = [(T['Shoulder.'+s], T['ArmUpper.'+s], T['Socket_Arm.'+s]) + mech.tips[i] for i, s in enumerate('LR')]
        self.leg = []
        for s in 'LR':
            up, low = L['LegUpper.'+s], L['LegLower.'+s]; best = None
            def walk(n):
                nonlocal best
                if n.mesh is not None:
                    g = mech.legs.glb
                    for p in g.j['meshes'][n.mesh]['primitives']:
                        for v in g.read(p['attributes']['POSITION']):
                            w = n.point(v)
                            if best is None or w[1] < best[1]: best = w
                for k in n.kids: walk(k)
            walk(low); a, b = up.at(), low.at()
            self.leg.append((up, low, low.local(best), best, norm(cross(sub(b, a), sub(best, b)))))
        d = lambda a, b: norm(sub(b.at(), a.at())); A, B = self.arm
        self.rest = dict(hip=(0, 0, 0), feet=0, body=(0, 0, 0), chest=(0, 0, 0), turn=0, la=(0, 0), lb=(0, 0), a=d(A[0], A[2]), aw=d(A[3], A[4]), b=d(B[0], B[2]), bw=d(B[3], B[4]))
        self.look = self.neck.world()[1]
    @staticmethod
    def spin(o, q): p = o.parent.world()[1]; o.r = qnorm(qmul(qmul(qmul(qinv(p), q), p), o.r))
    def flail(self, p, mirror):
        """the other arm's mace: its head hangs on nothing but its own weight, so it can drift from the arm, trail behind it and stick in the floor"""
        i = int(mirror) if p.get('whip') == 'a' else int(not mirror)   # whip says which arm carries it: a leads, b is the other one
        if self.m.kinds[i] != 'mace' or 'gap' not in p: return
        s = -1 if mirror else 1; m = lambda v: (v[0]*s, v[1], v[2]); by = self.m.arms[i].by; head = by['Float_MaceHead']; hand = by['Mount_Arm'].at(); was = head.at()
        along = norm(sub(was, hand)); reach = size(sub(was, hand)); loose = p['loose']; to = norm(add(mul(along, 1-loose), mul(turn(axis((0, 1, 0), (p['turn']+p.get('yaw', 0))*s*RAD), norm(m(p['hw']))), loose)))
        at = add(hand, mul(to, reach+p['gap'])); pin = p['pin']
        if p.get('level'):                                  # the head keeps to a height of its own (metres) at the same distance from the arm
            L = reach+p['gap']; dy = max(-.97*L, min(.97*L, p['high']-hand[1])); flat = norm((to[0], 0, to[2])); at = lerp(at, add(add(hand, (0, dy, 0)), mul(flat, math.sqrt(L*L-dy*dy))), p['level'])
        at = add(mul(at, 1-pin), mul(m(self.pinned), pin)) if pin else at
        chain = lambda k: add(add(mul(hand, (1-k)**2), mul(add(hand, mul(along, (reach+p['gap'])*.55)), 2*k*(1-k))), mul(at, k*k))   # the links hang in a curve from the arm to the head
        far = min(1., p['gap']/.6) if p['gap'] > 0 else 0.
        for name, near, wide in (('Float_Shard2', .19, .30), ('Float_Shard1', .32, .62)):
            n = by[name]; o = n.at(); k = near+(wide-near)*far; n.t = n.parent.local(add(chain(k), mul(sub(o, add(hand, mul(along, reach*near))), 1-.7*far)))
        head.t = head.parent.local(at); a = norm(sub(at, chain(.8))); self.spin(head, between(along, a))
    def solve(self, p, mirror):
        self.m.put(self.start); s = -1 if mirror else 1; spin = self.spin
        m = lambda v: (v[0]*s, v[1], v[2]); d3 = lambda v: (v[0], v[1]*s, v[2]*s); round_ = p['turn']+p.get('yaw', 0); whole = axis((0, 1, 0), round_*s*RAD); heel = lambda k: axis((0, 1, 0), p.get(k, 0)*s*RAD)
        h = self.hips; spin(h, heel('yaw')); h.t = add(h.t, h.parent.local(add(h.parent.at(), m(p['hip']))))
        spin(self.lower, qmul(qmul(whole, angles(d3(p['body']))), qinv(heel('yaw'))))
        tq = axis((0, 1, 0), (round_+p['body'][1])*s*RAD); spin(self.upper, qmul(qmul(tq, angles(d3(p['chest']))), qinv(tq)))
        d = lambda a, b: norm(sub(b.at(), a.at())); A, B = (self.arm[1], self.arm[0]) if mirror else self.arm
        for (sh, up, hand, fr, to), want, weapon in ((A, p['a'], p['aw']), (B, p['b'], p['bw'])):
            want = turn(whole, norm(m(want))); spin(sh, slerp(ONE, between(d(sh, hand), want), .55))
            for _ in range(6):
                reach = size(sub(hand.at(), sh.at())); goal = add(sh.at(), mul(want, reach)); spin(up, between(d(up, hand), norm(sub(goal, up.at()))))
            spin(hand, between(d(fr, to), turn(whole, norm(m(weapon)))))
        for i, k in ((int(mirror), 'gapa'), (int(not mirror), 'gapb')):     # a sword drifts away from its arm the way it points, metres
            if p.get(k) and self.m.kinds[i] == 'sword':
                _, _, _, fr, to = self.arm[i]; way = mul(d(fr, to), p[k])
                for n, far in [(n, .55 if n.name == 'Float_SwordBase' else 1) for n in self.m.arms[i].by['Mount_Arm'].kids]: n.t = n.parent.local(add(n.at(), mul(way, far)))
        fa, fb = (self.leg[1], self.leg[0]) if mirror else self.leg
        for (up, low, foot, stand, hinge), off, lift, own in ((fa, p['la'], p.get('fa', 0), 'ya'), (fb, p['lb'], p.get('fb', 0), 'yb')):
            hinge = turn(heel('yaw'), hinge); at = turn(heel(own), (stand[0]+off[0]*s, 0, stand[2]+off[1]))   # each foot steps round on its own
            goal = (at[0], stand[1]+p['feet']+lift, at[2]); a, b, f = up.at(), low.at(), low.point(foot); n, k = size(sub(b, a)), size(sub(f, b)); r = min(size(sub(goal, a)), (n+k)*.995)
            ang = lambda dd: math.acos(max(-1, min(1, (n*n+k*k-dd*dd)/(2*n*k)))); spin(low, axis(hinge, ang(size(sub(f, a)))-ang(r)))
            spin(up, between(norm(sub(low.point(foot), a)), norm(sub(goal, a))))
        w = self.neck.world()[1]; look = qmul(whole, self.look); spin(self.neck, qmul(slerp(look, w, .3), qinv(w)))
    def driven(self, full, p, t, mirror):
        """the mace keeps the path of another move to the centimetre; the shoulder rises and falls with it and the arm points where the mace is about to go, so the body pulls it"""
        D = full['drive']; s = -1 if mirror else 1; m = lambda v: (v[0]*s, v[1], v[2]); i = int(not mirror)
        if 'path_' not in D:
            keep = self.m.get(); other = dict(D['like'], rest_=self.rest); kinds = self.m.kinds; D['path_'] = []       # always worked out on the rig as it stands, mace on the right
            if kinds[1] != 'mace': raise SystemExit('work out the path on the rig with the mace on the right first')
            for k in range(int(D['until']*100)+30): self.at(other, k/100, False); D['path_'].append(self.m.arms[1].by['Float_MaceHead'].at())
            self.m.put(keep)
        def mace(x): x = max(0, min(len(D['path_'])-1.001, x*100)); k = int(x); return lerp(D['path_'][k], D['path_'][k+1], x-k)
        w = flow(D['w'], t); p = dict(p); p['body'] = add(p['body'], mul(flow(D['body'], t), w)); p['chest'] = add(p['chest'], mul(flow(D['chest'], t), w)); self.solve(p, mirror)
        if w > 0:
            back = qinv(axis((0, 1, 0), (p['turn']+p.get('yaw', 0))*RAD)); sh = m(self.arm[i][0].at()); aim = norm(sub(mace(t+flow(D['lead'], t)), sh)); own = turn(back, aim)
            p['b'] = arc(norm(p['b']), own, w); self.solve(p, mirror); hand = m(self.arm[i][2].at())
            p['bw'] = arc(norm(p['bw']), turn(back, norm(add(mul(aim, .5), mul(norm(sub(mace(t), hand)), .5)))), w); self.solve(p, mirror)
            p['high'] = mace(t)[1]; self.pinned = mace(t); p['pin'] = max(p['pin'], w); p['loose'] = max(p['loose'], w)
        self.flail(p, mirror)
    def keys(self, move, mirror=False):
        rest = dict(self.rest)
        if mirror: f = lambda v: (-v[0], v[1], v[2]); r = self.rest; rest.update(a=f(r['b']), aw=f(r['bw']), b=f(r['a']), bw=f(r['aw']))
        if isinstance(move, dict): return dict(move, rest_=rest)
        full = []
        for k in move:
            prev = full[-1] if full else rest
            full.append(dict(rest, turn=round(prev['turn']/360)*360, t=k['t'], ease=k['ease']) if k.get('rest') else dict(prev, **k))
        return full
    def at(self, full, t, mirror=False):
        if isinstance(full, dict):                          # every part of the body has keys of its own, so they overlap instead of stopping together
            rest = full['rest_']; p = {}
            for n in ('hip', 'feet', 'body', 'chest', 'turn', 'la', 'lb', 'a', 'aw', 'b', 'bw', 'fa', 'fb', 'yaw', 'ya', 'yb'): p[n] = flow([(x, rest[n] if v is None else v) for x, v in full[n]], t) if n in full else rest.get(n, 0)
            self.pinned = full.get('floor', (0, 0, 0))
            for n in ('gap', 'gapa', 'gapb', 'hw', 'loose', 'pin', 'high', 'level'):
                if n in full: p[n] = flow(full[n], t)
            p['whip'] = full.get('whip', 'b')
            if 'drive' in full: return self.driven(full, p, t, mirror)
            self.solve(p, mirror); return self.flail(p, mirror)
        i = 1
        while i < len(full)-1 and full[i]['t'] < t: i += 1
        x, y = full[i-1], full[i]; k = EASE[y['ease']](max(0, min(1, (t-x['t'])/(y['t']-x['t'])))); p = {n: lerp(x[n], y[n], k) for n in ('hip', 'feet', 'body', 'chest', 'turn', 'la', 'lb')}
        p.update({n: arc(x[n], y[n], k) for n in ('a', 'aw', 'b', 'bw')}); self.solve(p, mirror)
