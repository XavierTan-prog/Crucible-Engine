#!/usr/bin/env python3
# Begin Header *************************************************************************
"""
    \\file spinrig.py
    \\author Hugo Low Ren Hao (low.h@digipen.edu)
    \\brief
            The Spinner Torso mech, and its combo moves made out of its own clips (TWIN, bonk_pose, skew_pose). The disc's turn
            is given in degrees and counted through whole turns, so that it always goes on the same way.
"""
# End Header ***************************************************************************
"""Puts a pose of the Golem Torso on the Spinner Torso, one frame at a time. The rule is general: the chest's lean goes to the waist, its turn to the disc,
how high the upper arm is slides the floating elbow up its own path, and the weapon keeps its direction in the world."""
import os; from dualrig import *
LEAN = float(os.environ.get('LEAN', '1'))      # the disc is wide: the same lean moves its edge further than the Golem Torso's shoulders
YAW = {}; HT = .94; SKC = .60; SKW = .74; SKS = 1.007; BONKAT = (0., .30, 4.35)      # where Big bonk's mace lands, from the mech
sm_ = lambda x: max(0., min(1., x))**2*(3-2*max(0., min(1., x)))
# Two swords, four clicks. Each: the clip it is made of, its clip time over the move's time, the disc's turn in degrees (all start and end a whole number of half turns on)
SPIN4 = 360/2650      # one more turn at the speed the game's own spin has
def one_two(m, t): return m.yaw('SwordSlash1_Attack', t) if t < .70 else flow([(.70, m.yaw('SwordSlash1_Attack', .70)), (.86, 282), (.93, 345), (1.0, 366), (1.25, 360)], t)
def heavy(m, t): return m.yaw('SwordSlash2_Attack', t)-m.yaw('SwordSlash2_Attack', 0)
def back(m, t): return -170+flow([(0, 0), (.20, 14), (.30, 4), (.44, -190), (.56, -415), (.66, -528), (.78, -562), (1.1, -550)], t)
def four(m, t): return m.yaw('SwordSpin3_Attack', t) if t < .60 else m.yaw('SwordSpin3_Attack', .60)+360*(t-.60)/SPIN4 if t < .60+SPIN4 else m.yaw('SwordSpin3_Attack', t-SPIN4)+360
TWIN = {'OneTwo': ('SwordSlash1_Attack', [(0, 0), (.70, .70), (.90, .74), (1.15, .95)], one_two),
        'OneTwoOut': ('SwordSlash1_Attack', [(0, 0), (.70, .70), (.90, .74), (1.15, .95)], one_two),      # out of the last spin: the arms stay out, only the body winds up
        'Lower': ('SwordSpin3_Recover', [(0, 0), (.87, .87)], lambda m, t: 0),
        'Heavy': ('SwordSlash2_Attack', [(0, 0), (1.07, 1.07)], heavy),
        'Back': ('SwordSlash2_Attack', [(0, 0), (.24, .24), (.68, .60), (1.1, 1.0)], back),
        'Four': ('SwordSpin3_Attack', [(0, 0), (.60, .60), (.60+SPIN4, .66), (.80+SPIN4, .80), (1.47+SPIN4, 1.47)], four)}
SKN = .84      # Crush and skewer: the sweep lands here, .24 s behind the crush; SKS is the moment of the old, slower take that is shown then
def herm(a, b, va, vb, T, t): x = t/T; return a*(1+2*x)*(1-x)**2+b*x*x*(3-2*x)+T*(va*x*(1-x)**2-vb*x*x*(1-x))
def warp(t): return t if t <= SKC else t+SKS-SKN if t >= SKN else herm(SKC, SKS, 1, 1, SKN-SKC, t-SKC)
BC = lambda t: flow([(0, 0), (.40, .42), (HT, .92), (9, .92)], t)      # which moment of the game's own mace wind-up the arm and the chain show
class SpinMech(Mech):
    def __init__(self, models, left, right):
        g = lambda f: Glb(os.path.join(models, f)); w = {'sword': 'Golem1 Weapons/ARM_CrystalSword.glb', 'mace': 'Golem1 Weapons/ARM_CrystalMace.glb'}
        self.root = Node('root', s=SCALE); self.kinds = [left, right]; self.legs = Part(g('Golem model/LEGS_Ball.glb'), self.root)
        self.torso = self.fit(self.legs, 'Socket_Hip', g('Golem model/TORSO_Spinner.glb'), 'Mount_Hip'); self.head = self.fit(self.torso, 'Socket_Head', g('Golem model/HEAD_Dome.glb'), 'Mount_Head')
        self.arms = [self.fit(self.torso, 'Socket_Arm.'+s, g(w[k]), 'Mount_Arm') for s, k in (('L', left), ('R', right))]; self.parts = [self.legs, self.torso, self.head]+self.arms
        self.tips = [(a.by['Marker_SwordBase'], a.by['Marker_SwordTip']) if k == 'sword' else (a.by['Mount_Arm'], a.by['Float_MaceHead']) for a, k in zip(self.arms, self.kinds)]; self.rest_ = None
    drift = None
    def stand(self, p):
        c = 'LegsBall_Idle' if not self.drift else {(0, 1): 'LegsBall_Jog', (1, 0): 'LegsBall_StrafeJog_L', (-1, 0): 'LegsBall_StrafeJog_R', (0, -1): 'LegsBall_JogBack'}[self.drift['way']]; self.legs.pose(c, p % self.legs.glb.length(c)); self.head.pose()
    move = None      # p -> (x, z, lean): where the whole mech is and how far it leans (degrees, about the ball's middle); None = it stands still
    def twin(self, plan, p):
        """moves made of the Spinner's own clips: plan = [(start, move, fade)]"""
        self.stand(p); self.root.t = (0., 0., 0.); [a.pose() for a in self.arms]; now = None; bonk = None
        if self.move: self.moved(p)
        for start, move, fade in plan:
            if p < start: break
            new = self.twin_pose(move, p-start); k = 1. if fade <= 0 else min(1., (p-start)/fade); now = new if now is None or k >= 1 else Mech.blend([now], [new], k)[0]
            if move == 'Bonk': bonk = start
        self.torso.put(now); self.mace_clip(plan, p)
        skew = [a for a, m, _ in plan if m == 'Skew' and p >= a]
        if skew: self.skew_arm(warp(p-skew[0]))
        if bonk is not None: self.drag(p-bonk)
        if bonk is not None: self.bonk_mace(plan, bonk, p)
    def moved(self, p):
        x, z, lean = self.move(p); self.root.t = (x, 0., z); L = self.legs.by['Ball_Lean']; w = L.parent.world()[1]
        L.r = qnorm(qmul(qinv(w), qmul(axis((1, 0, 0), lean*RAD), qmul(w, L.r))))
        B = self.legs.by['Ball_Roll']; w = B.parent.world()[1]; d = math.hypot(x, z); far = d/(1.45*SCALE)      # the ball turns as far as it goes, as RollingBall.cs does it
        if d > 1e-6: B.r = qnorm(qmul(qinv(w), qmul(axis((z/d, 0, -x/d), far), w)))
    def bonk_mace(self, plan, start, p):
        """Big bonk's mace: the game's own wind-up clip, its chain longer in the swing; it lies where it hit, then flies home"""
        A = self.arms[1]; h = A.by['Float_MaceHead']; t = p-start; g = A.glb
        def swing(t):
            A.pose('Mace_Spin_Start', BC(t)); u, v, r = A.by['Mount_Arm'].at(), h.at(), h.world()[1]; k = flow([(0, 1), (.40, 1), (.60, 1.0), (.74, 1.05), (.86, 1.5), (HT, 1.6)], t); x = lerp(u, v, k); d = max(0., min(1., (t-.80)/(HT-.80)))**1.6; x = (x[0], max(BONKAT[1], x[1]), x[2])
            foot = self.root.at(); f = (foot[0]+BONKAT[0], BONKAT[1], foot[2]+BONKAT[2]); return tuple(lerp(x, f, d)), r
        if t <= HT+1e-6: at, r = swing(t)
        else:
            if not hasattr(self, 'hit') or self.hit[0] != start: self.hit = (start, None); keep = [q.get() for q in self.parts], self.root.t; self.twin(plan, start+HT); self.hit = (start, (h.at(), h.world()[1])); [q.put(x) for q, x in zip(self.parts, keep[0])]; self.root.t = keep[1]
            if self.hit[1] is None: return
            a0, r0 = self.hit[1]; q = t-HT; A.pose(); a1, r1 = h.at(), h.world()[1]; u = max(0., (q-.83)/.30); k = 0 if u <= 0 else 1 if u >= 1 else .06*sm_(u/.3)+.94*max(0., (u-.18)/.82)**2.2; jig = .05*math.sin(q*75)*sm_((q-.67)/.14) if q < .83 else 0
            at = add(lerp(a0, a1, k), (0, .5*math.sin(math.pi*k)+abs(jig)*.4, 0)); at = (at[0]+jig, at[1], at[2]); r = slerp(r0, r1, k)
        h.t = h.parent.local(at); h.r = qnorm(qmul(qinv(h.parent.world()[1]), r))
    def mace_clip(self, plan, p):      # the mace's own clips beside the torso's
        for start, move, fade in plan:
            if p < start: continue
            t = p-start; A = self.arms[1]; t = warp(t) if move == 'Skew' else t
            if move == 'MaceSpin_Start_R': A.pose('Mace_Spin_Start', min(1.4, t))
            elif move == 'MaceSpin_Hit_R': A.pose('Mace_Spin_Hit', min(1., t*1.2))
            elif move == 'Skew': A.pose('Mace_Spin_Hit', .667) if t < .80 else A.pose('Mace_Spin_End', min(.93, (t-.80)/1.1))
            elif move == 'Idle' and start > 0: A.pose()
    def skew_pose(self, t):
        """Crush and skewer out of the game's mace spin: the disc turns back once, the mace crushes sideways, the same turn pulls the sword back, and it stabs"""
        real = t; t = warp(t); T = self.torso; T.pose('TorsoSpinner_SwordSpin3_Attack_L', .9); out = T.get(); T.pose('TorsoSpinner_Idle', 0); rest = T.get(); T.pose('TorsoSpinner_MaceSpin_Hit_R', .82 if t < .80 else .82); up = T.get(); T.pose('TorsoSpinner_MaceSpin_End_R', max(0., min(.93, (t-.80)/1.1))); down = T.get()
        P = list(rest); a, b = flow([(0, 0), (.10, 0), (.50, 1), (1.65, 1), (2.25, 0)], t), sm_((t-.75)/.15)
        for n in T.nodes:
            if not n: continue
            i = n.index; mix = lambda u, v, k: (tuple(lerp(u[0], v[0], k)), slerp(u[1], v[1], k), u[2]+(v[2]-u[2])*k)
            if n.name.endswith('.L'): P[i] = mix(rest[i], out[i], a)
            elif n.name.endswith('.R'): P[i] = mix(up[i], down[i], b)
        c = max(.30, min(1.06, .30+(t-SKW))); d = T.by['Disc_Spin'].index; i = T.by['TorsoLower'].index; w = T.by['TorsoLower'].parent.world()[1]; lean = lambda ahead, side, q: qnorm(qmul(qinv(w), qmul(qmul(axis((1, 0, 0), ahead*RAD), axis((0, 0, 1), side*RAD)), qmul(w, q))))
        T.pose('TorsoSpinner_SwordSlash2_Attack_L', c); own = T.get(); r_ = T.by['Disc_Spin'].r; y2 = math.degrees(2*math.atan2(r_[1], r_[3])); y2 = (y2+260) % 360-260      # the game's slash back with the left sword: from -198 round to 0
        x = min(1, real/SKC); y1 = 91+360*(.06*x+.94*x**2.4)      # on the way the last mace hit went, never back: half a turn to wind up, then one full spin with the crush in its middle and the sweep at its end
        y1 = y1; y = y1 if real < SKC else 720+y2 if real >= SKN else herm(451, 626+6.6, 1050, 940, SKN-SKC, real-SKC)      # the crush takes speed out of the disc, but it never stops: it carries the sword round
        crush = lean(flow([(0, 30), (.20, 25), (.40, 15), (SKC, 15), (.68, 0), (9, 0)], t), flow([(0, 0), (.33, -6), (SKC, 7), (.70, 0), (9, 0)], t), rest[i][1]); k = sm_((t-SKC)/.46); more = flow([(0, 0), (SKW, 0), (.85, -4), (SKS, 9), (SKS+.08, 11), (1.40, 6), (1.7, 0), (9, 0)], t)
        P[d] = (P[d][0], axis((0, 1, 0), y*RAD), P[d][2]); P[i] = (P[i][0], lean(more, 0, slerp(slerp(crush, own[i][1], k), rest[i][1], sm_((t-1.55)/.6))), P[i][2]); return P
    def skew_arm(self, t):
        """the sword reaches further out for the sweep: the floating arm slides away from the disc"""
        out = flow([(0, 0), (SKC, 0), (.80, -.10), (SKS-.05, .75), (SKS+.10, .85), (1.35, .5), (1.8, 0), (9, 0)], t)
        if out: a = self.torso.by['ArmUpper.L']; f, tip = self.tips[0]; a.t = a.parent.local(add(a.at(), mul(norm(sub(tip.at(), f.at())), out)))
    def drag(self, t):      # Big bonk: the sword is dragged behind the turning disc instead of cutting through whatever stands in front
        k = flow([(0, 0), (.12, 0), (.45, 1), (HT, 1), (1.3, .3), (1.6, 0), (9, 0)], t)
        if k <= 0: return
        a = self.torso.by['ArmUpper.L']; up = turn(self.torso.by['Disc_Spin'].world()[1], turn(qinv(self.up0()), (0, 1, 0))); a.r = qnorm(qmul(qinv(a.parent.world()[1]), qmul(axis(norm(up), -72*k*RAD), a.world()[1])))
    def up0(self):      # the disc's own turn axis is its local y
        return ONE
    def bonk_pose(self, t):
        """the game's MaceSpin_Start, pulled further back and leaning more, held while the mace is stuck, a tug, then its own MaceSpin_End"""
        T = self.torso; t += (1-.94)*sm_((t-HT)/.2) if t > HT else 0
        T.pose('TorsoSpinner_SwordSlash2_Attack_L', 1.06); out = T.get(); T.pose('TorsoSpinner_MaceSpin_End_R', .93); down = T.get()
        if t < HT:      # one motion: the disc goes on the way the slash before turned it, faster and faster, all the way round; the tilt grows with it, so the mace climbs over the back and comes down in front
            T.pose('TorsoSpinner_MaceSpin_Start_R', BC(t)); arm = T.get(); T.pose('TorsoSpinner_Idle', 0); y = 451*(.10*(t/HT)+.90*(t/HT)**2.3); tilt = flow([(0, 0), (.30, 3), (.62, 19), (.80, 27), (HT, 34)], t); P = T.get()
            for n in T.nodes:
                if n and n.name.endswith('.R'): P[n.index] = arm[n.index]
        elif t < 1.95: T.pose('TorsoSpinner_MaceSpin_Start_R', 1.0+.4*sm_((t-1.0)/.4)); P = T.get(); y = 451+flow([(HT, 0), (1.06, 9), (1.5, 0), (9, 0)], t); tilt = 32+flow([(HT, 2), (1.06, 6), (1.4, 2), (1.68, 0), (1.90, -8), (1.95, -9.5)], t)
        else: x = min(.93, (t-1.95)/1.15); T.pose('TorsoSpinner_MaceSpin_End_R', x); P = T.get(); y = self.yaw('MaceSpin_End', x)+360; tilt = None
        d = T.by['Disc_Spin'].index; P[d] = (P[d][0], axis((0, 1, 0), y*RAD), P[d][2]); i = T.by['TorsoLower'].index; w = T.by['TorsoLower'].parent.world()[1]
        if tilt is not None: P[i] = (P[i][0], qnorm(qmul(qinv(w), qmul(axis((1, 0, 0), tilt*RAD), qmul(w, down[i][1])))), P[i][2])
        else: P[i] = (P[i][0], qnorm(qmul(qinv(w), qmul(axis((1, 0, 0), flow([(1.95, -11.5), (2.05, -12), (2.35, -3), (2.8, 0), (9, 0)], t)*RAD), qmul(w, P[i][1])))), P[i][2])
        k = sm_((t-1.6)/.9)
        for n in T.nodes:
            if n and n.name.endswith('.L'): a, b = out[n.index], down[n.index]; P[n.index] = (tuple(lerp(a[0], b[0], k)), slerp(a[1], b[1], k), a[2])      # the sword stays out as a counterweight and comes down with the disc
        return P
    def clip(self, name, t, arms=None):      # one of the torso's clips on both sides at once: the body and the right arm from _R, the left arm from _L
        T = self.torso; c = 'TorsoSpinner_'+name; L = T.glb.length(c+'_R'); t = max(0., min(L, t)); T.pose(c+'_L', t); left = T.get(); T.pose(c+'_R', t); P = T.get()
        if arms is not None: up = self.clip(name, arms)
        for n in T.nodes:
            if n and n.name.endswith('.L'): P[n.index] = left[n.index]
            if n and arms is not None and n.name[-2:] in ('.L', '.R'): P[n.index] = up[n.index]
        return P
    def twin_pose(self, move, t):
        T = self.torso
        if move == 'Idle': T.pose('TorsoSpinner_Idle', t % T.glb.length('TorsoSpinner_Idle')); return T.get()
        if move == 'Bonk': return self.bonk_pose(t)
        if move == 'Skew': return self.skew_pose(t)
        if move == 'MaceSpin_Hit_R': T.pose('TorsoSpinner_'+move, min(1., t*1.2)); return T.get()
        if move[-2:] in ('_L', '_R'): c = 'TorsoSpinner_'+move; T.pose(c, min(t, T.glb.length(c))); return T.get()
        name, when, turn_ = TWIN[move]; x = flow(when, t); P = self.clip(name, x, max(x, .60) if move == 'OneTwoOut' else None); d = T.by['Disc_Spin'].index; P[d] = (P[d][0], axis((0, 1, 0), turn_(self, t)*RAD), P[d][2]); return P
    def yaw(self, name, t):      # how far the disc has turned in the game's own clip, in degrees, counted through whole turns
        if name not in YAW:
            T = self.torso; c = 'TorsoSpinner_'+name+'_R'; L = T.glb.length(c); n = int(L*400); keep = T.get(); out = []; last = None
            for k in range(n+1):
                T.pose(c, L*k/n); r = T.by['Disc_Spin'].r; y = math.degrees(2*math.atan2(r[1], r[3])); y = y if last is None else last+(y-last+540)%360-180; out.append(y); last = y
            YAW[name] = (L, out); T.put(keep)
        L, out = YAW[name]; x = max(0., min(1., t/L))*(len(out)-1); i = min(len(out)-2, int(x)); return out[i]+(out[i+1]-out[i])*(x-i)
    def own(self, plan, p, side='R'):
        """the Spinner's own clips, as its controller plays them: plan = [(start, state, fade)], each cuts into the one before"""
        T = self.torso; self.stand(p); self.root.t = (0., 0., 0.)
        for a in self.arms: a.pose()
        now = None
        for start, state, fade in plan:
            if p < start: break
            c = 'TorsoSpinner_'+state; L = T.glb.length(c); T.pose(c, (p-start) % L if state == 'Idle' else min(L, p-start)); k = 1. if fade <= 0 else min(1., (p-start)/fade); new = T.get()
            now = new if now is None or k >= 1 else Mech.blend([now], [new], k)[0]
        T.put(now)
    def follow(self, G, extra=0.):
        T, g = self.torso, G.torso
        if self.rest_ is None: keep = G.get(); G.idle(); self.rest_ = g.by['TorsoUpper'].world()[1]; G.put(keep)
        self.root.t, self.root.r = G.root.t, G.root.r; self.stand(0); T.pose('TorsoSpinner_Idle', 0); q = qmul(g.by['TorsoUpper'].world()[1], qinv(self.rest_)); up = turn(q, (0, 1, 0))
        lean = between((0, 1, 0), up); yaw = qnorm((0, qmul(qinv(lean), q)[1], 0, qmul(qinv(lean), q)[3])); lean = slerp(ONE, lean, LEAN)
        n = T.by['TorsoLower']; w = n.parent.world()[1]; n.r = qnorm(qmul(qinv(w), qmul(lean, qmul(w, n.r))))
        d = T.by['Disc_Spin']; w = d.parent.world()[1]; d.r = qnorm(qmul(qinv(w), qmul(qmul(lean, qmul(yaw, qinv(lean))), qmul(w, d.r))))
        for i, s in enumerate('LR'):
            sh, el, so = (g.by[x+s].at() for x in ('Shoulder.', 'ArmUpper.', 'Socket_Arm.')); v = turn(qinv(g.by['TorsoUpper'].world()[1]), norm(sub(so, sh))); v = norm(sub(so, sh)); e = math.degrees(math.asin(max(-1, min(1, dot(v, up))))); k = max(0., min(1., (e+70)/65)); x = -1 if i else 1
            a = T.by['ArmUpper.'+s]; at = lerp((2.78, -.86, -.05), (3.87, .03, -.18), k); at = (at[0], at[1]-.25*4*k*(1-k)*.6, at[2])      # the path the elbow takes in the Spinner's own clips
            f = turn(qinv(qmul(lean, yaw)), v); az = 80*RAD*max(-1., min(1., f[2]*1.15))*k*extra; c, s_ = math.cos(az), math.sin(az); at = (at[0]*c-at[2]*s_, at[1], at[0]*s_+at[2]*c); at = (at[0]*x, at[1], at[2])      # extra: how far the elbow may go round the disc by itself
            a.t = a.parent.local(d.point(at)); arm = self.arms[i]; sock = T.by['Socket_Arm.'+s]; want = g.by['Socket_Arm.'+s].world()[1]; GH = next(n for n in G.arms[i].nodes if n and n.parent and n.parent.name == 'holder').parent
            a.r = qnorm(qmul(qinv(a.parent.world()[1]), qmul(qmul(GH.world()[1], qinv(next(n for n in arm.nodes if n and n.parent and n.parent.name == 'holder').parent.r)), qinv(sock.r)))); arm.put(G.arms[i].get())
            if self.kinds[i] == 'sword':      # a blade that would cut through the disc: the elbow drops (or rises) until it is clear of it
                for _ in range(12):
                    A, Z = sock.at(), self.tips[i][1].at(); V = [d.local(lerp(A, Z, j/16)) for j in range(1, 17)]; V = [v_ for v_ in V if math.hypot(v_[0], v_[2]) < 3.0]
                    if not V: break
                    side = -1; lack = max(.62-side*v_[1] for v_ in V)
                    if lack <= .001: break
                    at = (at[0], at[1]+side*lack, at[2]); a.t = a.parent.local(d.point(at))
            if self.kinds[i] == 'mace': 
                for n in ('Float_MaceHead',): arm.by[n].t = arm.by[n].parent.local(G.arms[i].by[n].at())      # the mace keeps its path, so it lands where the hit is
if __name__ == '__main__':
    import sys, shows, moves
    from moves import *
    M = sys.argv[1]
    def dist(p, q, a, b):      # two pieces of line
        return min(size(sub(lerp(p, q, i/8), lerp(a, b, j/8))) for i in range(9) for j in range(9))
    for name, hands, end, f in (('two swords', ('sword', 'sword'), 3.4, lambda m, s, t: clicked(m, s, t, TWICEHIGH)), ('Big bonk A', ('sword', 'mace'), 1.3, lambda m, s, t: s.at(s.keys(POSES['BonkTop'], False), t, False)), ('Crush and skewer', ('mace', 'sword'), 1.4, lambda m, s, t: crush_thrust(m, s, t, False))):
        for extra in (0., 1.):
            G, Q = Mech(M, *hands), SpinMech(M, *hands); s = Solver(G); worst = [0, 0]; close = 9; body = 9; low = 9; head = 9; aw = [0, 0]; dy = [0, 0]
            for k in range(int(end*50)):
                f(G, s, k/50); Q.follow(G, extra); h = Q.head.by['Neck'].at(); c = Q.torso.by['Core_Chest'].at()
                for i in (0, 1):
                    a, b = Q.tips[i]; hand = Q.torso.by['Socket_Arm.'+'LR'[i]].at(); worst[i] = max(worst[i], size(sub(b.at(), G.tips[i][1].at()))); low = min(low, b.at()[1]); dy[i] = max(dy[i], abs(b.at()[1]-G.tips[i][1].at()[1])) if k/50 > .3 else 0; head = min(head, min(size(sub(lerp(hand, b.at(), j/8), h)) for j in range(9)))
                    if Q.kinds[i] == 'mace': aw[i] = max(aw[i], size(sub(b.at(), hand)))
                A = [(Q.torso.by['Socket_Arm.'+x].at(), Q.tips[i][1].at()) for i, x in enumerate('LR')]; close = min(close, dist(*A[0], *A[1]))
            print('%-17s elbow round the disc %.0f | tips away from the Golem Torso\'s: L %.2f R %.2f m | the two weapons at least %.2f apart | weapon to head joint %.2f | lowest %.2f | mace head from hand up to L %.2f R %.2f | tip height off by L %.2f R %.2f' % (name, extra, *worst, close, head, low, *aw, *dy))
