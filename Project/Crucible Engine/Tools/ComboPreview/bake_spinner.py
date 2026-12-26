#!/usr/bin/env python3
# Begin Header *************************************************************************
"""
    \\file bake_spinner.py
    \\author Hugo Low Ren Hao (low.h@digipen.edu)
    \\brief
            The Spinner Torso's combo moves as keys for Tools/append_clips.py:

                python bake_spinner.py <Assets/Models> <out>      writes <out>_torso.json and <out>_mace.json

            Each is posed once with the right arm leading (the mace on the right); the left version is its mirror image.
"""
# End Header ***************************************************************************
import sys, json; from spinrig import *
FPS = 60
def held(clip, frame):      # one more key: the engine leaves a clip that does not loop at its end at the latest, so a pose that stays has to be in the clip
    clip['times'] = clip['times']+[round(frame/30, 6)]
    for paths in clip['bones'].values():
        for v in paths.values(): v.append(list(v[-1]))
class Baker:
    def __init__(self, models): self.models = models; self.torso = {}; self.mace = {}
    def rows(self, kinds, pose, frames):
        m = SpinMech(self.models, *kinds); out = []
        for k in range(frames*2+1): pose(m, k/FPS); out.append((m.torso.get(), m.arms[1].get()))
        return m, out
    @staticmethod
    def other(n): return n[:-2]+('.R' if n.endswith('.L') else '.L') if n[-2:] in ('.L', '.R') else n
    def keys(self, part, rows, mirrored):
        rest = part.stand; idx = {n.name: n.index for n in part.nodes if n}; bones = {}
        for n in part.nodes:
            if n is None: continue
            src = idx[self.other(n.name)] if mirrored else n.index
            if n.mesh is not None:
                assert all(size(sub(r[src][0], rest[src][0])) < 1e-5 for r in rows), n.name; continue      # only bones may move
            tr = [list(r[src][0]) for r in rows]; ro = [list(r[src][1]) for r in rows]
            if mirrored: tr = [[-t[0], t[1], t[2]] for t in tr]; ro = [[q[0], -q[1], -q[2], q[3]] for q in ro]
            for a, b in zip(ro, ro[1:]):
                if sum(x*y for x, y in zip(a, b)) < 0: b[:] = [-x for x in b]
            d = {}
            if any(max(abs(x-y) for x, y in zip(v, rest[n.index][0])) > 1e-5 for v in tr): d['translation'] = tr
            if any(abs(sum(x*y for x, y in zip(v, rest[n.index][1]))) < 1-1e-7 for v in ro): d['rotation'] = ro
            if d: bones[n.name] = {a: [[round(x, 6) for x in v] for v in b] for a, b in d.items()}
        return {'times': [round(k/FPS, 6) for k in range(len(rows))], 'bones': bones}
    def move(self, name, kinds, pose, frames, mace=None, hold=0):
        """frames: how long it moves, at 30 a second; hold: it keeps its last pose until this frame"""
        m, rows = self.rows(kinds, pose, frames)
        for side in 'RL':
            self.torso['TorsoSpinner_%s_%s' % (name, side)] = self.keys(m.torso, [r[0] for r in rows], side == 'L')
            if hold: held(self.torso['TorsoSpinner_%s_%s' % (name, side)], hold)
            if mace: self.mace['Mace_%s_%s' % (mace, side)] = self.keys(m.arms[1], [r[1] for r in rows], side == 'L')
def play(move): return lambda m, t: m.twin([(0, move, 0)], t)
def four(m, t): m.twin([(0, 'Four', 0), (1.60, 'Lower', .05)], t)
def bonk(m, t):      # the arm's own mace goes home right after the slam: the game hides it then, a copy lies in the floor (MechPlayer.StuckMace.cs)
    m.twin([(0, 'Bonk', 0)], min(t, HT)) if t <= HT else m.twin([(0, 'Bonk', 0)], t)
    if t > HT:
        A = m.arms[1]; h = A.by['Float_MaceHead']
        if not hasattr(m, 'low') : keep = [p.get() for p in m.parts]; m.twin([(0, 'Bonk', 0)], HT); m.low = (h.t, h.r); [p.put(x) for p, x in zip(m.parts, keep)]
        A.pose(); k = sm_((t-HT-.06)/.36); h.t, h.r = tuple(lerp(m.low[0], h.t, k)), slerp(m.low[1], h.r, k)
CUT = .42      # the chain starts where the wind-up has brought the disc to: there the other mace's hit leaves it
def chain(m, t):
    T, A = m.torso, m.arms[1]; m.stand(t); [a.pose() for a in m.arms]; t += CUT
    if t < 1.4: T.pose('TorsoSpinner_MaceSpin_Start_R', t); A.pose('Mace_Spin_Start', t)
    else: T.pose('TorsoSpinner_MaceSpin_End_R', min(.933, t-1.4)); A.pose('Mace_Spin_End', min(.933, t-1.4))
def bake(models):
    b = Baker(models); S = ('sword', 'sword'); X = ('sword', 'mace')
    b.move('SwordJabs_Attack', S, play('OneTwoOut'), 38, hold=45); b.move('SwordHeavy_Attack', S, play('Heavy'), 32, hold=40); b.move('SwordWhirl_Attack', S, play('Back'), 33, hold=42); b.move('SwordTwinSpin_Attack', S, four, 74)
    b.move('MaceBonk_Attack', X, bonk, 89, 'SpinBonk_Attack'); b.move('MaceCrush_Attack', X, play('Skew'), 67, 'SpinCrush_Attack'); b.move('MaceTwin_Attack', ('mace', 'mace'), chain, 57, 'SpinTwin_Attack')
    return b
if __name__ == '__main__':
    b = bake(sys.argv[1]); json.dump(b.torso, open(sys.argv[2]+'_torso.json', 'w')); json.dump(b.mace, open(sys.argv[2]+'_mace.json', 'w'))
    for d in (b.torso, b.mace):
        for c, k in d.items(): print(c, '%.3f s' % k['times'][-1], len(k['bones']), 'bones', ' '.join(k['bones']) if c.endswith('_R') else '')
