#!/usr/bin/env python3
# Begin Header *************************************************************************
"""
    \\file bake_golem.py
    \\author Hugo Low Ren Hao (low.h@digipen.edu)
    \\brief
            The Golem Torso's combo moves as keys for Tools/append_clips.py:

                python bake_golem.py <Assets/Models> <out>        writes <out>_torso.json, <out>_head.json and <out>_mace.json

            Change a move in moves.py, look at it with make_clip.py, then bake it.
"""
# End Header ***************************************************************************
import sys, json; from dualrig import Mech, Solver; from moves import *; import moves
MODELS = sys.argv[1] if len(sys.argv) > 1 else ''; FPS = 60
OUT = {}      # file -> clip -> keys
def bake(name_of, mech, fn, t0, t1, parts):
    n = round((t1-t0)*FPS); times = [round(i/FPS, 6) for i in range(n+1)]; rows = []; legs = None
    for i in range(n+1):
        fn(t0+(t1-t0)*i/n); rows.append({p: mech_part(mech, p).get() for p in parts}); l = mech.legs.get()
        assert legs is None or all(sum((a-b)**2 for a, b in zip(x[0], y[0])) < 1e-8 and abs(abs(sum(a*b for a, b in zip(x[1], y[1])))-1) < 1e-6 for x, y in zip(l, legs)), 'the legs move'; legs = legs or l
    for p in parts:
        part = mech_part(mech, p); rest = part.stand; bones = {}
        for k, node in enumerate(part.nodes):
            if node is None: continue
            tr = [list(r[p][k][0]) for r in rows]; ro = [list(r[p][k][1]) for r in rows]
            for a, b in zip(ro, ro[1:]):
                if sum(x*y for x, y in zip(a, b)) < 0: b[:] = [-x for x in b]
            assert all(abs(r[p][k][2]-rest[k][2]) < 1e-6 for r in rows), node.name
            d = {}
            if any(max(abs(x-y) for x, y in zip(v, rest[k][0])) > 1e-5 for v in tr): d['translation'] = tr
            if any(abs(sum(x*y for x, y in zip(v, rest[k][1]))) < 1-1e-7 for v in ro): d['rotation'] = ro
            if d:
                assert node.mesh is None or node.name in ('x',), (p, node.name, 'a mesh moves, not a bone'); bones[node.name] = {a: [[round(x, 6) for x in v] for v in b] for a, b in d.items()}
        OUT.setdefault(p, {})[name_of[p]] = {'times': times, 'bones': bones}; print(p, name_of[p], n+1, 'keys', {a: ''.join(x[0] for x in b) for a, b in bones.items()})
def mech_part(m, p): return m.torso if p == 'torso' else m.head if p == 'head' else m.arms[p == 'macea' and 0 or m.kinds.index('mace')]
# ---- Crush and skewer: two clips cut out of one movement, the second starts 0.6 s into the first
def crush_and_skewer():
    for mace in 'LR':
        sword = 'R' if mace == 'L' else 'L'; m = Mech(MODELS, *(('mace', 'sword') if mace == 'L' else ('sword', 'mace'))); s = Solver(m); fn = lambda t: moves.crush_thrust(m, s, t, mace == 'R')
        bake({'torso': 'TorsoSpecialist_MaceCrush_Attack_'+mace, 'head': 'HeadSpecialist_MaceCrush_Attack_'+mace, 'mace': 'Mace_SlamCrush_Attack_'+mace}, m, fn, 0, .9, ('torso', 'head', 'mace'))
        bake({'torso': 'TorsoSpecialist_SwordSkewer_Attack_'+sword, 'head': 'HeadSpecialist_SwordSkewer_Attack_'+sword}, m, fn, .6, 2.5, ('torso', 'head'))
# ---- Big bonk
P = dict(POSES['BonkTop']); e = P['hits'][-1]; LEN = 2.6      # whole frames: 78
# the arm's own mace goes home right after the slam (it is hidden then: a copy lies in the floor, MechPlayer.StuckMace.cs)
for k, v in dict(pin=[(e+.10, 1), (e+.32, 0)], gap=[(e+.10, None), (e+.40, 0), (HOME+e, 0), (HOME+e+.06, -.12), (HOME+e+.18, .10), (HOME+e+.30, -.03), (HOME+e+.42, 0)], loose=[(e+.10, 1), (e+.40, 0)]).items():
    old = [x for x in P[k] if x[0] <= e+1e-6]; P[k] = old+[(t, old[-1][1] if x is None else x) for t, x in v]
last = lambda t: t if t < 2.4 else 2.4+(t-2.4)*(P['end']-2.4)/(LEN-2.4)
def big_bonk():
    for mace in 'RL':
        m = Mech(MODELS, *(('mace', 'sword') if mace == 'L' else ('sword', 'mace'))); s = Solver(m)
        d, g = s.keys(POSES['BonkTop'], mace == 'L'), s.keys(P, mace == 'L')
        bake({'torso': 'TorsoSpecialist_MaceBonk_Attack_'+mace, 'head': 'HeadSpecialist_MaceBonk_Attack_'+mace}, m, lambda t: s.at(d, last(t), mace == 'L'), 0, LEN, ('torso', 'head'))
        bake({'mace': 'Mace_SlamBonk_Attack_'+mace}, m, lambda t: s.at(g, last(t), mace == 'L'), 0, LEN, ('mace',))
# ---- two swords, one clip a click; the last frames of a clip hold its pose
CLIPS = [('SwordJabs_Attack', 0, .9), ('SwordHeavy_Attack', 1, 31/30), ('SwordWhirl_Attack', 2, .9), ('SwordTwinSpin_Attack', 3, 1.)]
class Side:      # moves.whirl works with the left arm leading; this turns it round for the other one
    def __init__(self, s, mirror): self.s, self.mirror, self.rest, self.look, self.neck, self.spin = s, mirror, s.keys(dict(), mirror)['rest_'], s.look, s.neck, s.spin
    def solve(self, p, _): self.p = p; self.s.solve(p, self.mirror)
def pose(m, side, i, u):
    t = min(WB[i]+u, WE[i])
    if i == 3: whirl3(m, side, t)
    else: whirl(m, side, t, WROUND if i == 2 else WHELD)
    s = side.s; s.solve(side.p, side.mirror); T = side.p['turn']*(-1 if side.mirror else 1); w = s.neck.world()[1]; s.spin(s.neck, qmul(slerp(qmul(axis((0, 1, 0), T*RAD), s.look), w, .35), qinv(w)))
HOLD = {'SwordJabs_Attack': 38, 'SwordHeavy_Attack': 42, 'SwordWhirl_Attack': 39, 'SwordTwinSpin_Attack': 43}      # the clips keep their last pose until this frame (30 a second). It has to be in the clip: the engine leaves a clip that does not loop at its end at the latest
def held(clip, frame):
    clip['times'] = clip['times']+[round(frame/30, 6)]
    for paths in clip['bones'].values():
        for v in paths.values(): v.append(list(v[-1]))
def two_swords():
    m = Mech(MODELS, 'sword', 'sword'); s = Solver(m)
    for lead in 'LR':
        side = Side(s, lead == 'R')
        for clip, i, length in CLIPS: bake({'torso': 'TorsoSpecialist_%s_%s' % (clip, lead), 'head': 'HeadSpecialist_%s_%s' % (clip, lead)}, m, lambda u: pose(m, side, i, u), 0, length, ('torso', 'head')); [held(OUT[p]['%s_%s_%s' % (n, clip, lead)], HOLD[clip]) for p, n in (('torso', 'TorsoSpecialist'), ('head', 'HeadSpecialist'))]
if __name__ == '__main__':
    crush_and_skewer(); big_bonk(); two_swords()
    for p in OUT: json.dump(OUT[p], open('%s_%s.json' % (sys.argv[2], p), 'w'))
