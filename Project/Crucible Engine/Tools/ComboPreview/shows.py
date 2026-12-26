#!/usr/bin/env python3
# Begin Header *************************************************************************
"""
    \\file shows.py
    \\author Hugo Low Ren Hao (low.h@digipen.edu)
    \\brief
            What a preview clip shows: which weapons, which move when, the hit stops, the clicks, the effects and the camera.
            SHOWS has them by name. GAME is the game's own camera.
"""
# End Header ***************************************************************************
"""What each preview shows. Times in seconds of pose time; effects are placed with after(), which adds the hit stops before it."""
import math
from dualrig import *
FOE = 3.0                      # how far ahead the golem stands
def after(show, p): return p+sum(s for at, s in show['stops'] if at < p-1e-6)
def ease(x): x = max(0., min(1., x)); return x*x*(3-2*x)
from moves import POSES, LOOSE, HOME
S1, S2, F = .35, .97, 1.55       # first cut, second cut, finisher: their starts
H1, H2 = S1+.36, S2+.36          # when the two cuts land
def cycle(s): w = max(0, (s-2.3)/(8-2.3)); return 2.3*1.0*(1-w)+8*.867*w      # metres in one round of the legs' clip at this speed
def bonk(MOVE, spin, walk=0, body=None, spinner=None, FOE=FOE):      # walk: metres a second; the finisher then starts out of the walk, without the two cuts
    F = .95 if walk else 1.55; H1, H2 = (-9, -9) if walk else (S1+.36, S2+.36)
    if spinner: H1, H2, F = spinner[:3]
    BIG = {}; BH = spinner[3] if spinner else POSES[MOVE]['hits'][-1]; B2 = F+BH; POP = B2+LOOSE   # the slam, and when the mace comes loose
    def big_fx(k):
        t = lambda p: after(BIG, p)
        for h, tilt in (() if walk else ((H1, .7), (H2, -.7))): k['streak']((0, 1.35, FOE-.45), t(h), 'sword', 2.6, .06, tilt, .16); k['shakes'](t(h), .05, .22); k['light']((0, 1.6, FOE-1), t(h), '#5fe0ff', 200, .18)
        k['dust']((-.2, 0, -.5), t(F+.30), 5, .8, .7, .3); k['charge'](t(F+.20), t(F+(.96 if spin else .56)), 'mace')
        b = t(B2); at = (0, 0, 4.35) if spinner else (-.05, 0, 3.6); go = (0, 0, 0); far = at; long = (1, 1)
        if body: at = far = (at[0], 0, at[2]+flow(body, BH)[1])
        if spin < 0: f = POSES[MOVE]['floor']; at = (f[0], 0, f[2]); go = (-4.5, 0, -.6); far = (at[0]-.8, 0, at[2]-.1); long = (1.35, .75)   # it comes in at a slant from the left: the ground sprays on to the right
        k['cracks'](far, b, 3.3, 'mace', 3., 7, 12, long); k['cracks'](far, b, 1.7, 'hot', 1.4, 11, 9, long); k['ring'](at, b+.02, 'dust', .4, 4.2, .38)
        k['slabs'](far, b, 1.6, 9, .8); k['dust'](at, b+.04, 14, 3.9, 1.5, .5, mul(go, .4)); k['rubble']((at[0], .3, at[2]), b, 20, 5.6-(1.8 if spin < 0 else 0), .17, toward=go); k['rubble']((at[0], .3, at[2]), b, 8, 5., .06, 'amber', True, toward=go); k['shakes'](b, .34, .7); k['light']((at[0], .9, at[2]-.5), b, '#ffb257', 1500, .3)
        if BIG['stuck']: k['shakes'](t(B2+HOME), .07, .25)
        k['rubble']((at[0], .2, at[2]), t(POP), 12, 3.4, .13); k['dust'](at, t(POP), 7, 1.4, 1.0, .5); k['shakes'](t(POP), .06, .2)
    def big_foe(n, t, clock, p):
        y = z = tip = 0
        for h, d in ((H1, .08), (H2, .08)):
            if p > h: z += d*ease((p-h)/.12)*(not walk)
        sq = ease((p-B2)/.03)*(1-ease((p-POP)/.35)) if p > B2 else 0
        if p > B2: z += .45*ease((p-B2)/.3)
        n.t = (0, -.42*sq, FOE+z); n.r = qmul(axis((0, 1, 0), math.pi), axis((1, 0, 0), -.16*sq))
    def big_cam(t):
        k = ease((t-after(BIG, F+.05))/.5); g = way(max(0, t-(.10 if t > B2+.1 else 0)))[0]*(.6 if t > B2+.1 else 1); return (-9.6-1.7*k, 2.4-.4*k, 5.8+.4*k+g), (0, 1.75+.95*k, 1.15+g)
    def way(p):
        """where the mech is (0 at the slam) and its speed: it walks in, never stops, and backs off while the mace is stuck"""
        if not walk: return 0, 0, 0
        v = lambda x: walk if x < B2+.05 else walk-2*walk*ease((x-B2-.05)/.45) if x < B2+1.2 else -walk*(1-ease((x-B2-1.2)/.3))
        a, b = sorted((p, B2)); n = 60; at = [v(a+(b-a)*(i+.5)/n) for i in range(n)]; d = sum(at)*(b-a)/n; c = sum(abs(x)/cycle(abs(x)) for x in at)*(b-a)/n; return (d if p > B2 else -d), v(p), (c if p > B2 else -c)
    BIG.update(way=way, walk=walk, stuck=B2 if MOVE in ('SpinBack', 'SpinArc', 'SpinLow', 'SpinHill', 'SpinHump', 'SpinDrive', 'BonkTop', 'SpinTop') else 0, lens=32, hands=('sword', 'mace'), length=4.6+BH-.86, stops=[(H1, .04), (H2, .05), (B2, .10)],
        segments=[(0, 'idle', None, 0), (S1, 'swing', ('SwordSlash1_Attack', 0, .733/.36), .07), (S2, 'swing', ('SwordSlash2_Attack', 0, .667/.36), .07), (F, 'move', (MOVE, False), .14)],
        trails=[(H1-.13, H1+.1, 0), (H2-.13, H2+.1, 0), (F+BH-(.66 if spin else .24), F+BH+.02, 1)], effects=big_fx, foe=big_foe, camera=big_cam)
    if body: BIG['body'] = lambda p: flow(body, p-F)      # the whole mech as one piece: metres up, metres ahead, degrees it leans forward about its feet
    if walk: BIG.update(length=BIG['length']-.5, stops=[(B2, .10)], segments=[(0, 'idle', None, 0), (F, 'move', (MOVE, False), .14)], trails=[(B2-.66, B2+.02, 1)])
    return BIG

# ---- mace first: two bonks, a sideways crush with the mace, a whole turn, and the sword goes straight through
SKW = {}; SKH = 1.42
M1, M2, G = .35, 1.17, 2.02
N1, N2 = M1+.50, M2+.50
from moves import SC, SK, CC
K1, K2 = G+SC, G+SK
def skw_fx(k):
    t = lambda p: after(SKW, p)
    for i, h in enumerate((N1, N2)):
        at = (0, 0, FOE-.7); k['cracks'](at, t(h), 1.5, 'mace', 1.2, 3+i, 9); k['ring'](at, t(h), 'white', .3, 2., .4); k['dust'](at, t(h), 6, 1.3, .9); k['shakes'](t(h), .1, .3); k['light']((0, 1, FOE-1), t(h), '#ffb257', 500, .25)
    a = t(K1); k['rubble']((0, 1.1, FOE-.3), a, 14, 5.5, .13); k['rubble']((0, 1.1, FOE-.3), a, 9, 5, .06, 'amber', True); k['dust']((0, 0, FOE-.2), a, 9, 1.8, 1.2); k['shakes'](a, .18, .35); k['light']((0, 1.4, FOE-1.2), a, '#ffb257', 450, .25)
    b = t(K2); o = (.1, SKH, FOE+.3); k['lance'](o, b, 7.5, .5)
    k['ring']((.1, SKH, FOE+.9), b, 'blue', .2, 1.6, .35, face=(0, 0, 1)); k['dust']((.1, 0, 1.35), t(G+SK-.04), 8, 1.3, .9, .5); k['shakes'](t(G+SK-.04), .08, .2)
    k['rubble'](o, b, 18, 6, .08, 'blue', True); k['dust']((0, 0, FOE), b, 10, 1.8, 1.2); k['shakes'](b, .24, .5); k['light']((0, 1.8, FOE-.8), b, '#5fe0ff', 650, .3)
def skw_foe(n, t, clock, p):
    y = z = tip = side = 0
    for h in (N1, N2):
        if p > h: z += .1*ease((p-h)/.12)
    if p > K1: q = p-K1; z += .35*ease(q/.2); side = .35*math.sin(min(1, q/.5)*math.pi); y = .10*math.sin(min(1, q/.35)*math.pi)
    if p > K2: q = p-K2; z += 5*(1-(1-min(1, q/.55))**2.2); y = .5*math.sin(min(1, q/.5)*math.pi); tip = -.6*ease(q/.12)*(1-ease((q-.5)/.4))
    n.t = (0, y, FOE+z); n.r = qmul(qmul(axis((0, 1, 0), math.pi), axis((1, 0, 0), tip)), axis((0, 0, 1), side))
def skw_cam(t):
    k = ease((t-after(SKW, G))/.8); w = ease((t-after(SKW, K2))/.5); return (-9.6-2.2*w, 2.5-.4*k, 6.4+2.6*w), (0, 1.8, 1.4+2.6*w)
SKW.update(hands=('sword', 'mace'), length=5.2, stops=[(N1, .05), (N2, .06), (K1, .09), (K2, .12)],
    segments=[(0, 'idle', None, 0), (M1, 'swing', ('MaceSlam1_Attack', 1, .833/.50), .07), (M2, 'swing', ('MaceSlam2_Attack', 1, .833/.50), .07), (G, 'move', ('SkewTop', True), .12)],
    trails=[(N1-.11, N1+.05, 1), (N2-.11, N2+.05, 1), (G+SC-.12, G+SC+.16, 1), (G+SK-.12, G+SK+.06, 0)], effects=skw_fx, foe=skw_foe, camera=skw_cam)

# ---- two swords: four quick cuts, the arms taking turns, then both blades at once; the cross hangs, then bursts
CRX = {}
C0 = .35; STEP = .40; CUT = [C0+i*STEP for i in range(4)]; X = CUT[3]+STEP; X1 = X+CC; HANG = .24
def crx_fx(k):
    t = lambda p: after(CRX, p); q = (0, 1.45, FOE-.2)
    for i, c in enumerate(CUT): h = t(c+.24); k['streak'](q, h, 'sword', 3.2, .08, (-.8, -.8, .8, .8)[i]*(1 if i % 2 else -1), .2); k['rubble'](q, h, 4, 3.6, .05, 'blue', True); k['shakes'](h, .06, .22); k['light']((0, 1.7, FOE-1.1), h, '#5fe0ff', 260, .18)
    a = t(X1); q = (0, 1.55, FOE-.05)
    for tilt in (.75, -.75): k['streak'](q, a, 'sword', 5.8, .2, tilt, .5); k['streak'](q, a, 'swordw', 5.3, .08, tilt, .46)
    k['shakes'](a, .1, .3); k['light']((0, 1.8, FOE-1.2), a, '#5fe0ff', 350, .3); b = a+HANG+.05
    k['rubble'](q, b, 30, 6, .1, 'blue', True); k['ring'](q, b, 'blue', .3, 2.9, .4, face=(0, 0, 1)); k['dust']((0, 0, FOE-.3), b, 10, 2., 1.2); k['shakes'](b, .22, .5); k['light']((0, 1.8, FOE-1.), b, '#9befff', 650, .3)
def crx_foe(n, t, clock, p):
    y = z = tip = 0
    for i, c in enumerate(CUT):
        if p > c+.24: z += .06*ease((p-c-.24)/.1)
    b = clock(X1)+.07+HANG+.05
    if t > b: q = t-b; z += 1.5*(1-(1-min(1, q/.5))**2.2); y = .55*math.sin(min(1, q/.45)*math.pi); tip = -.6*ease(q/.12)*(1-ease((q-.5)/.4))
    n.t = (0, y, FOE+z); n.r = qmul(axis((0, 1, 0), math.pi), axis((1, 0, 0), tip))
def crx_cam(t):
    k = ease((t-after(CRX, X))/.5); return (-9.2-.4*k, 2.6-.4*k, 7.8), (0, 2.0+.15*k, 1.55)
CRX.update(hands=('sword', 'sword'), length=4.7, stops=[(c+.24, .03) for c in CUT]+[(X1, .07)],
    segments=[(0, 'idle', None, 0)]+[(c, 'move', (n, bool(i % 2)), .07) for i, (c, n) in enumerate(zip(CUT, ('CutDownTop', 'CutDownTop', 'CutUpTop', 'CutUpTop')))]+[(X, 'move', ('CrossTop', False), .08)],
    trails=[(c+.08, c+.33, i % 2) for i, c in enumerate(CUT)]+[(X+CC-.14, X+CC+.12, 0), (X+CC-.14, X+CC+.12, 1)], effects=crx_fx, foe=crx_foe, camera=crx_cam)
# ---- Crush and skewer with the normal combo's thrust
SKT = {}; THY = 1.85
M1, M2, G = .35, 1.17, 2.02
N1, N2 = M1+.50, M2+.50
from moves import SK2
K1, K2T = G+SC, G+SK2
def skt_fx(k):
    t = lambda p: after(SKT, p)
    for i, h in enumerate((N1, N2)):
        at = (0, 0, FOE-.7); k['cracks'](at, t(h), 1.5, 'mace', 1.2, 3+i, 9); k['ring'](at, t(h), 'white', .3, 2., .4); k['dust'](at, t(h), 6, 1.3, .9); k['shakes'](t(h), .1, .3); k['light']((0, 1, FOE-1), t(h), '#ffb257', 500, .25)
    a = t(K1); k['rubble']((0, 1.1, FOE-.3), a, 14, 5.5, .13); k['rubble']((0, 1.1, FOE-.3), a, 9, 5, .06, 'amber', True); k['dust']((0, 0, FOE-.2), a, 9, 1.8, 1.2); k['shakes'](a, .18, .35); k['light']((0, 1.4, FOE-1.2), a, '#ffb257', 450, .25)
    b = t(K2T); o = (-.32, THY, FOE+.3); k['lance'](o, b, 7.5, .5)
    k['ring']((-.32, THY, FOE+.9), b, 'blue', .2, 1.6, .35, face=(0, 0, 1)); k['dust']((.1, 0, 1.35), t(G+SK2-.04), 8, 1.3, .9, .5); k['shakes'](t(G+SK2-.04), .08, .2)
    k['rubble'](o, b, 18, 6, .08, 'blue', True); k['dust']((0, 0, FOE), b, 10, 1.8, 1.2); k['shakes'](b, .32, .55); k['light']((0, 1.8, FOE-.8), b, '#5fe0ff', 650, .3)
def skt_vortex(k):
    """the same move: the crush is stone and earth, the stab a whirlwind that takes that earth along"""
    t = lambda p: after(SKT, p); m = k['mech']
    for i, h in enumerate((N1, N2)):
        at = (0, 0, FOE-.7); k['cracks'](at, t(h), 1.5, 'mace', 1.2, 3+i, 9); k['ring'](at, t(h), 'white', .3, 2., .4); k['dust'](at, t(h), 6, 1.3, .9); k['shakes'](t(h), .1, .3); k['light']((0, 1, FOE-1), t(h), '#ffb257', 500, .25)
    a, b = t(K1), t(K2T); F = (0, 0, FOE-.1); tip = lambda: m.tips[0][1].at(); hand = lambda: m.tips[0][0].at()
    # the crush: heavy and low, brown and amber
    k['cracks'](F, a, 3.0, 'mace', 1.5, 9, 13); k['ring'](F, a, 'amber', .5, 3.6, .40); k['dust'](F, a, 20, 3.6, 1.25, .22); k['slabs'](F, a, 1.55, 9, .55, 1.1); k['rubble']((0, .3, FOE-.2), a, 16, 6, .15, 'rock', False, 1.5); k['rubble']((0, 1.1, FOE-.3), a, 10, 5, .06, 'amber', True); k['shakes'](a, .26, .40); k['light']((0, 1.2, FOE-1.3), a, '#ffb257', 620, .28)
    # drawn in while the sword charges
    k['pull_in'](F, a, b, 20, tip, 'rock', .17); k['pull_in'](F, a+.04, b, 16, tip, 'dust', .85, 2.9)
    for j in range(2): k['helix'](hand, a+.20, 'blue', 2.6, -1.2, 1.5, .25, .22, j*3.1416, b-a-.18, 16, .16, 0, .15)
    # the stab: blue and white, round the blade and past its tip, wide enough to show on both sides of the body
    o = (-.32, THY, FOE+.3); H = (-.32, THY+.1, .9)
    for j in range(3): k['helix'](H, b-.02, 'blue', 10.5, 1.35, .60, 3.0, .85, j*2.0944, .66, 13, .11, 5)
    for j in range(3): k['helix'](H, b, 'swordw', 9.5, 1.35, .55, 2.75, .13, j*2.0944+.35, .46, 15, .10, 6)
    k['lance'](o, b, 9.5, .5)
    for i, (z, r) in enumerate(((1.6, 1.7), (3.6, 2.3), (6.0, 3.0))): k['ring']((-.32, THY+.1, H[2]+z), b+.02+.045*i, 'blue', .3, r, .32, face=(0, 0, 1))
    k['dust']((.1, 0, 1.35), t(G+SK2-.04), 10, 1.6, 1., .5); k['shakes'](t(G+SK2-.04), .08, .2); k['rubble'](o, b, 22, 6, .08, 'blue', True, toward=(0, 0, 5)); k['shakes'](b, .38, .6); k['light']((0, 1.8, FOE-.8), b, '#5fe0ff', 800, .32)
def skt_foe(n, t, clock, p):
    y = z = tip = side = 0
    for h in (N1, N2):
        if p > h: z += .1*ease((p-h)/.12)
    if p > K1: q = p-K1; z += .20*ease(q/.2); side = .35*math.sin(min(1, q/.5)*math.pi); y = .10*math.sin(min(1, q/.35)*math.pi)
    if p > K2T: q = p-K2T; z += 5*(1-(1-min(1, q/.55))**2.2); y = .5*math.sin(min(1, q/.5)*math.pi); tip = -.6*ease(q/.12)*(1-ease((q-.5)/.4))
    n.t = (0, y, FOE+z); n.r = qmul(qmul(axis((0, 1, 0), math.pi), axis((1, 0, 0), tip)), axis((0, 0, 1), side))
def skt_cam(t):
    k = ease((t-after(SKT, G))/.8); w = ease((t-after(SKT, K2T))/.5); return (-9.6-2.2*w, 2.5-.4*k, 6.4+2.6*w), (0, 1.8, 1.4+2.6*w)
SKT.update(hands=('sword', 'mace'), length=5.0, stops=[(N1, .05), (N2, .06), (K1, .09), (K2T, .15)],
    segments=[(0, 'idle', None, 0), (M1, 'swing', ('MaceSlam1_Attack', 1, .833/.50), .07), (M2, 'swing', ('MaceSlam2_Attack', 1, .833/.50), .07), (G, 'thrust', (None, True), .12)],
    trails=[(N1-.11, N1+.05, 1), (N2-.11, N2+.05, 1), (G+SC-.12, G+SC+.16, 1), (G+SK2-.13, G+SK2+.08, 0)], effects=skt_fx, foe=skt_foe, camera=skt_cam)

# ---- the same with a bigger last hit
CRB = {}
def crb_fx(k):
    t = lambda p: after(CRB, p); q = (0, 1.45, FOE-.2)
    for i, c in enumerate(CUT): h = t(c+.24); k['streak'](q, h, 'sword', 3.2, .08, (-.8, -.8, .8, .8)[i]*(1 if i % 2 else -1), .2); k['rubble'](q, h, 4, 3.6, .05, 'blue', True); k['shakes'](h, .06, .22); k['light']((0, 1.7, FOE-1.1), h, '#5fe0ff', 260, .18)
    a = t(X1); q = (0, 1.55, FOE-.05)
    for tilt in (.75, -.75): k['streak'](q, a, 'sword', 7.4, .26, tilt, .55); k['streak'](q, a, 'swordw', 6.8, .10, tilt, .5)
    k['shakes'](a, .2, .35); k['light']((0, 1.8, FOE-1.2), a, '#5fe0ff', 350, .3); b = a+HANG+.05
    k['rubble'](q, b, 40, 7.5, .12, 'blue', True); k['ring'](q, b, 'blue', .3, 2.9, .4, face=(0, 0, 1)); k['dust']((0, 0, .5), t(X+.52), 9, 1.8, 1.0, .5); k['dust']((0, 0, FOE-.3), b, 14, 2., 1.2); k['shakes'](b, .28, .55); k['light']((0, 1.8, FOE-1.), b, '#9befff', 650, .3)
def crb_foe(n, t, clock, p):
    y = z = tip = 0
    for i, c in enumerate(CUT):
        if p > c+.24: z += .06*ease((p-c-.24)/.1)
    b = clock(X1)+.10+HANG+.05
    if t > b: q = t-b; z += 2.4*(1-(1-min(1, q/.5))**2.2); y = .75*math.sin(min(1, q/.45)*math.pi); tip = -.6*ease(q/.12)*(1-ease((q-.5)/.4))
    n.t = (0, y, FOE+z); n.r = qmul(axis((0, 1, 0), math.pi), axis((1, 0, 0), tip))
def crb_cam(t):
    k = ease((t-after(CRB, X))/.5); return (-9.2-1.3*k, 2.6-.4*k, 7.8+.5*k), (0, 2.1+.35*k, 1.55)
CRB.update(hands=('sword', 'sword'), length=4.95, stops=[(c+.24, .03) for c in CUT]+[(X1, .10)],
    segments=[(0, 'idle', None, 0)]+[(c, 'move', (n, bool(i % 2)), .07) for i, (c, n) in enumerate(zip(CUT, ('CutDownTop', 'CutDownTop', 'CutUpTop', 'CutUpTop')))]+[(X, 'move', ('CrossBig', False), .08)],
    trails=[(c+.08, c+.33, i % 2) for i, c in enumerate(CUT)]+[(X+CC-.13, X+CC+.17, 0), (X+CC-.13, X+CC+.17, 1)], effects=crb_fx, foe=crb_foe, camera=crb_cam)
SHOWS = {'BigBonk': bonk('BigBonk', 0), 'BigBonkSpin': bonk('BigBonkSpin', 1), 'BigBonkBack': bonk('BigBonkBack', -1), 'SpinBack': bonk('SpinBack', -1), 'SpinBackWalk': bonk('SpinBack', -1, 4.8), 'BonkTop': bonk('BonkTop', 0), 'SpinTop': bonk('SpinTop', 1), 'CrushSkewer': SKW, 'CrossCut': CRX}
# ---- other places to look from: the game's own camera (Zoo Scene: pivot 1.8 m up, 12 degrees down, then 1.4 m right, 0.6 m up, 9 m back, 60 degrees high), and the front
GAME = dict(camera=lambda t: ((-1.4, 4.258, -8.678), (-1.4, 4.258-2.079, -8.678+9.781)), lens=17.54)
def front(show, at): return dict(camera=lambda t: (lambda w: ((8.2+4.6*w, 2.9+.3*w, 8.2+3.8*w), (0, 1.75, 1.7+2.4*w)))(ease((t-after(show, at))/.5)), lens=35)
SHOWS.update(SkewGame=dict(SKW, **GAME), SkewFront=dict(SKW, **front(SKW, K2)), SpinBackGame=dict(SHOWS['SpinBack'], **GAME), CrossGame=dict(CRX, **GAME))
SHOWS.update(SpinArc=bonk('SpinArc', -1), SpinArcWalk=bonk('SpinArc', -1, 4.8)); SHOWS['CrossBig'] = CRB; SHOWS['Thrust'] = SKT; SHOWS['ThrustGame'] = dict(SKT, **GAME); SHOWS['ThrustFront'] = dict(SKT, **front(SKT, K2T)); SHOWS['CrossBigGame'] = dict(CRB, **GAME); SHOWS['SpinArcGame'] = dict(SHOWS['SpinArc'], **GAME)
def stride(mech, way, p):
    """the legs as the game's blend trees play them: Jog (made for 2.3 m/s) and Run (made for 8), or their backwards clips, mixed by speed; the pace keeps the feet on the ground"""
    z, v, c = way(p); g = mech.legs.glb; back = 'Back' if v < 0 else ''; J, R = 'LegsBiped_Jog'+back, 'LegsBiped_Run'+back; j, r = g.length(J), g.length(R); s = abs(v); k = min(1, s/2.3)
    if k <= .01: return
    w = max(0, (s-2.3)/(8-2.3)); u = (c+.4) % 1; L = mech.legs; was = L.get(); L.pose(J, u*j); a = L.get(); L.pose(R, u*r); b = L.get()
    L.put(Mech.blend([was], Mech.blend([a], [b], w), k)[0])
def home(mech, solver_at, arm, t, hit, at0, look):
    """the mace as the game would show it: from the slam a copy lies where it hit (at0 = world position, rotation of its head); torn out it flies to the arm, slowly at first.
    look(t) must already have posed the mech for t."""
    from moves import LOOSE, HOME
    part = mech.arms[arm]; hold = part.nodes[[n.name for n in part.nodes].index('Rig_Arm_CrystalMace')].parent; q = t-hit
    if not 0 <= q < HOME: return
    at0 = ((at0[0][0], max(.30, at0[0][1]), at0[0][2]), at0[1])   # on the ground, however the legs lean
    head = part.by['Float_MaceHead']; part.pose(); p1, r1, _ = head.world(); u = max(0., (q-LOOSE)/(HOME-LOOSE)); k = .06*ease(u/.3)+.94*max(0., (u-.18)/.82)**2.2
    jig = .05*math.sin(q*75)*ease((q-LOOSE+.16)/.14) if q < LOOSE else 0
    p = add(add(mul(at0[0], 1-k), mul(p1, k)), (jig, .9*math.sin(math.pi*k)*(1-k*.4)+abs(jig)*.6, 0)); r = slerp(at0[1], r1, k)
    hp, hr, hs = hold.world(); dq = qmul(r, qinv(r1)); np_ = add(p, turn(dq, sub(hp, p1))); nr = qmul(dq, hr); a, b, s = hold.parent.world()
    hold.t = mul(turn(qinv(b), sub(np_, a)), 1/s); hold.r = qmul(qinv(b), nr)
SHOWS.update(SpinLow=bonk('SpinLow', -1), SpinLowWalk=bonk('SpinLow', -1, 4.8)); SHOWS['SpinLowGame'] = dict(SHOWS['SpinLow'], **GAME)
SHOWS.update(SpinHill=bonk('SpinHill', -1), SpinHillWalk=bonk('SpinHill', -1, 4.8)); SHOWS['SpinHillGame'] = dict(SHOWS['SpinHill'], **GAME)

# ---- two swords with the one-handed slashes on both hands, then the cross cut as it was before the exaggerated one
def swords(hits):
    S = {}; C0 = .35; H = [C0+h for h, _, _ in hits]; X = H[-1]+.20; X1 = X+CC
    def fx(k):
        t = lambda p: after(S, p); q = (0, 1.5, FOE-.2)
        for h_, (_, arm, _c) in zip(H, hits):
            h = t(h_)
            if 'Thrust' in _c: o = (-.2, 1.8, FOE+.1); k['lance'](o, h, 3.6, .3); k['ring'](o, h, 'blue', .15, 1.1, .28, face=(0, 0, 1)); k['rubble'](o, h, 9, 5, .06, 'blue', True); k['shakes'](h, .14, .3); k['light']((0, 1.7, FOE-1.1), h, '#5fe0ff', 450, .22); continue
            k['streak'](q, h, 'sword', 4.2, .11, .8 if arm else -.8, .22); k['rubble'](q, h, 7, 4.4, .06, 'blue', True); k['shakes'](h, .10, .26); k['light']((0, 1.7, FOE-1.1), h, '#5fe0ff', 380, .2)
        a = t(X1); q = (0, 1.55, FOE-.05)
        for tilt in (.75, -.75): k['streak'](q, a, 'sword', 5.8, .2, tilt, .5); k['streak'](q, a, 'swordw', 5.3, .08, tilt, .46)
        k['shakes'](a, .1, .3); k['light']((0, 1.8, FOE-1.2), a, '#5fe0ff', 350, .3); b = a+HANG+.05
        k['rubble'](q, b, 30, 6, .1, 'blue', True); k['ring'](q, b, 'blue', .3, 2.9, .4, face=(0, 0, 1)); k['dust']((0, 0, FOE-.3), b, 10, 2., 1.2); k['shakes'](b, .22, .5); k['light']((0, 1.8, FOE-1.), b, '#9befff', 650, .3)
    def foe(n, t, clock, p):
        y = z = tip = 0
        for h in H:
            if p > h: z += .06*ease((p-h)/.1)
        b = clock(X1)+.07+HANG+.05
        if t > b: q = t-b; z += 1.5*(1-(1-min(1, q/.5))**2.2); y = .55*math.sin(min(1, q/.45)*math.pi); tip = -.6*ease(q/.12)*(1-ease((q-.5)/.4))
        n.t = (0, y, FOE+z); n.r = qmul(axis((0, 1, 0), math.pi), axis((1, 0, 0), tip))
    def cam(t): k = ease((t-after(S, X))/.5); return (-9.4-.2*k, 2.6-.4*k, 7.8), (0, 2.0+.15*k, 1.55)
    S.update(hands=('sword', 'sword'), length=X+3.0, stops=[(h, .04) for h in H]+[(X1, .07)],
        segments=[(0, 'idle', None, 0), (C0, 'cuts', (hits, None), .10), (X, 'move', ('CrossTop', False), .16)],
        trails=[(h-.13, h+.08, arm) for h, (_, arm, _c) in zip(H, hits)]+[(X+CC-.14, X+CC+.12, 0), (X+CC-.14, X+CC+.12, 1)], effects=fx, foe=foe, camera=cam)
    return S
from moves import STRING, FLOWING
SHOWS['Swords'] = swords(STRING); SHOWS['SwordsGame'] = dict(SHOWS['Swords'], **GAME); SHOWS['SwordsFlow'] = swords(FLOWING); SHOWS['SwordsFlowGame'] = dict(SHOWS['SwordsFlow'], **GAME)
from moves import MIX
SHOWS['SwordsMix'] = swords(MIX); SHOWS['SwordsMixGame'] = dict(SHOWS['SwordsMix'], **GAME)
SHOWS.update(SpinHump=bonk('SpinHump', -1), SpinHumpWalk=bonk('SpinHump', -1, 4.8)); SHOWS['SpinHumpGame'] = dict(SHOWS['SpinHump'], **GAME)
SHOWS['SpinHumpLine'] = dict(SHOWS['SpinHump'], path=(1.55+.10, 1.55+POSES['SpinHump']['hits'][-1], 1))
SHOWS['SpinHumpGameLine'] = dict(SHOWS['SpinHumpGame'], path=SHOWS['SpinHumpLine']['path'])

from moves import LAND as LAND_, FASTC, LATEC, STOPC, PUNCHA, PUNCHB, SWINGA, SWINGB, TWINS, FLAMS, REAPS, FANS
def clicks_(plan, tail):
    '''two swords by clicks: every swing keeps its pose, then goes back slowly'''
    S = {}; C0 = .35; P = getattr(plan, 'P', None); LAND = plan.land if P else LAND_; still, hard = (P['hold'], P['shake']) if P else (.04, 1.); one = [(at, i) for at, i in plan if i < 4]; hits = [(plan.way['mix'] if P else MIX)[i] for _, i in one]; H = [C0+at+LAND[i] for at, i in one]; X = C0+plan[-1][0] if plan[-1][1] == 4 else 99; X1 = X+CC
    if hasattr(plan, 'cuts'): two = [(C0+at+c[0], c) for at, i in one for c in plan.cuts[i]]; H = [h for h, _ in two]; hits = [c for _, c in two]      # more than one cut in a click
    held = [{'Sla': .035, 'Jab': .03, 'Heavy': .07, 'Back': .08, 'Spin1': .04, 'Spin2': .15}.get(c[2], still) for c in hits]
    def fx(k):
        t = lambda p: after(S, p); q = (0, 1.5, FOE-.2)
        for h_, (_, arm, _c) in zip(H, hits):
            h = t(h_)
            if 'Thrust' in _c: o = (-.2, 1.8, FOE+.1); k['lance'](o, h, 3.6, .3); k['ring'](o, h, 'blue', .15, 1.1, .28, face=(0, 0, 1)); k['rubble'](o, h, 9, 5, .06, 'blue', True); k['shakes'](h, .14*hard, .3); k['light']((0, 1.7, FOE-1.1), h, '#5fe0ff', 450, .22); continue
            if _c in ('Sla', 'Slash'):      # a short cut, then the big one
                big = _c == 'Slash'; tilt = (.34 if h_ < H[2] else .22) if not big else (.42 if arm else .12)
                if getattr(plan, 'long', 0): k['streak']((0, 1.55, FOE-.2), h, 'swordw', 2.2 if big else 1.2, .10 if big else .05, plan.tilt[H.index(h_)] if hasattr(plan, 'tilt') else .35 if h_ < H[2] else -1.05 if arm else 1.05, .14)      # only a flash where it bites: the long trail shows the cut
                else: k['streak']((0, 1.72 if not big else 1.45, FOE-.2), h, 'sword', 5.2 if big else 3.6, .17 if big else .08, tilt, .30 if big else .16)
                if big and not getattr(plan, 'long', 0): k['streak']((0, 1.45, FOE-.2), h, 'swordw', 4.7, .07, tilt, .27)
                if big: k['dust']((0, 0, FOE-.3), h, 6, 1.6, .9)
                k['rubble'](q, h, 16 if big else 5, 5.4 if big else 4., .08 if big else .05, 'blue', True); k['shakes'](h, .20 if big else .07, .4 if big else .15); k['light']((0, 1.7, FOE-1.1), h, '#5fe0ff', 520 if big else 260, .25 if big else .12); continue
            if _c == 'Spin1':      # the first blade of the last spin: a hard cut, gone again at once
                k['streak'](q, h, 'sword', 6.0, .16, .16, .26); k['streak'](q, h, 'swordw', 5.4, .06, .16, .22); k['rubble'](q, h, 12, 5.4, .07, 'blue', True); k['shakes'](h, .16, .3); k['light']((0, 1.7, FOE-1.1), h, '#5fe0ff', 560, .22); continue
            if _c == 'Spin2':      # the second one right behind it, then everything bursts where the golem stops
                k['streak'](q, h, 'sword', 7.0, .24, -.20, .42); k['streak'](q, h, 'swordw', 6.4, .10, -.20, .38); b = h+.15; o = (0, 1.5, FOE-.1)
                k['ring'](o, b, 'blue', .3, 3.3, .42, face=(0, 0, 1)); k['ring']((0, 0, 0), b, 'blue', 1.6, 5.4, .5); k['ring']((0, 0, 0), b+.05, 'sword', 1.0, 4.2, .4)
                k['rubble'](o, b, 40, 7, .11, 'blue', True); k['dust']((0, 0, .4), b, 18, 3.6, 1.3); k['shakes'](h, .16, .2); k['shakes'](b, .34, .55); k['light']((0, 1.8, FOE-1.), b, '#b8f4ff', 900, .34); continue
            if arm == 2:      # both blades at once: two cuts one above the other, and the weight of it
                for up, late_ in ((.32, 0), (-.30, .045)): k['streak']((0, 1.5+up, FOE-.2), h+late_, 'sword', 5.0, .15, .30, .30); k['streak']((0, 1.5+up, FOE-.2), h+late_, 'swordw', 4.5, .06, .30, .26)
                k['rubble'](q, h, 16, 5.4, .08, 'blue', True); k['dust']((0, 0, FOE-.3), h, 6, 1.6, .9); k['shakes'](h, .10*hard, .4); k['light']((0, 1.7, FOE-1.1), h, '#5fe0ff', 520, .25); continue
            tl = getattr(plan, 'flat', .8)*(.6 if _c == 'Back' else 1); w = {'Jab': .72, 'Heavy': 1.25, 'Back': 1.35}.get(_c, 1.); k['streak'](q, h, 'sword', 4.2*w, .11*w, tl if arm else -tl, .22*w); k['rubble'](q, h, round(7*w*w), 4.4*w, .06, 'blue', True); k['shakes'](h, .10*hard*w*w, .26*w); k['light']((0, 1.7, FOE-1.1), h, '#5fe0ff', 380*w, .2)      # the quick two are small, the heavy ones big
        if X > 90: return
        a = t(X1); q = (0, 1.55, FOE-.05)
        for tilt in (.75, -.75): k['streak'](q, a, 'sword', 5.8, .2, tilt, .5); k['streak'](q, a, 'swordw', 5.3, .08, tilt, .46)
        k['shakes'](a, .1, .3); k['light']((0, 1.8, FOE-1.2), a, '#5fe0ff', 350, .3); b = a+HANG+.05
        k['rubble'](q, b, 30, 6, .1, 'blue', True); k['ring'](q, b, 'blue', .3, 2.9, .4, face=(0, 0, 1)); k['dust']((0, 0, FOE-.3), b, 10, 2., 1.2); k['shakes'](b, .22, .5); k['light']((0, 1.8, FOE-1.), b, '#9befff', 650, .3)
    def foe(n, t, clock, p):
        y = z = tip = 0
        for h in H:
            if p > h: z += (.16 if P and P['shake'] > 1.9 else .06)*ease((p-h)/.1)
        b = clock(X1)+.07+HANG+.05
        if hits and hits[-1][2] == 'Spin2': b = clock(H[-1])+.15
        if (X < 90 or hits[-1][2] == 'Spin2') and t > b: q = t-b; z += 1.5*(1-(1-min(1, q/.5))**2.2); y = .55*math.sin(min(1, q/.45)*math.pi); tip = -.6*ease(q/.12)*(1-ease((q-.5)/.4))
        n.t = (0, y, FOE+z); n.r = qmul(axis((0, 1, 0), math.pi), axis((1, 0, 0), tip))
    def cam(t): k = ease((t-after(S, X))/.5) if X < 90 else 0; return (-9.4-.2*k, 2.6-.4*k, 7.8), (0, 2.0+.15*k, 1.55)
    S.update(hands=('sword', 'sword'), length=C0+plan[-1][0]+tail+sum(held), stops=list(zip(H, held))+([(X1, .07)] if X < 90 else []), clicks=[C0+at for at, _ in plan],
        segments=[(0, 'idle', None, 0), (C0, 'clicks', plan, .0001)],
        trails=[(h-.13, h+.08+.04*(arm == 2), k_) for h, (_, arm, _c) in zip(H, hits) for k_ in ((0, 1) if arm == 2 else (arm,))]+([(X1-.14, X1+.12, 0), (X1-.14, X1+.12, 1)] if X < 90 else []), effects=fx, foe=foe, camera=cam)
    if getattr(plan, 'long', 0): S['keep'] = .25; S['trails'] = [(h-.12, h+.16, arm) for h, (_, arm, _c) in zip(H, hits)]+[(X1-.16, X1+.14, 0), (X1-.16, X1+.14, 1)]      # as long as the game's own sword trail: 0.25 s
    if getattr(plan, 'spin', None):      # the extra effect: both blades draw one bright ring all the way round, kept longer than a normal trail
        at = C0+plan[-1][0]; S['trails'] = [x for x in S['trails'] if x[1] < at]+[(at+plan.spin[0], at+plan.spin[1], n) for n in (0, 1)]; S['keepfor'] = (at+plan.spin[0]-.05, .26)
    return S
SHOWS['ClickFast'] = clicks_(FASTC, 2.6); SHOWS['ClickLate'] = clicks_(LATEC, 2.6); SHOWS['ClickStop'] = clicks_(STOPC, 2.1); SHOWS['PunchA'] = clicks_(PUNCHA, 2.6); SHOWS['PunchB'] = clicks_(PUNCHB, 2.6)
for n in ('ClickFast', 'ClickLate', 'ClickStop', 'PunchA', 'PunchB'): SHOWS[n+'Game'] = dict(SHOWS[n], **GAME)

SHOWS['SpinDrive'] = bonk('SpinDrive', -1); SHOWS['SpinDriveGame'] = dict(SHOWS['SpinDrive'], **GAME)
SHOWS['SpinDriveLine'] = dict(SHOWS['SpinDrive'], path=SHOWS['SpinHumpLine']['path']); SHOWS['SpinDriveGameLine'] = dict(SHOWS['SpinDriveGame'], path=SHOWS['SpinHumpLine']['path'])

SHOWS['SwingA'] = clicks_(SWINGA, 2.6); SHOWS['SwingB'] = clicks_(SWINGB, 2.6)
for n in ('SwingA', 'SwingB'): SHOWS[n+'Game'] = dict(SHOWS[n], **GAME)

SHOWS['Twin'] = clicks_(TWINS, 2.6); SHOWS['TwinGame'] = dict(SHOWS['Twin'], **GAME)

SHOWS['Flam'] = clicks_(FLAMS, 2.6); SHOWS['FlamGame'] = dict(SHOWS['Flam'], **GAME)

SHOWS['Reap'] = clicks_(REAPS, 2.6); SHOWS['ReapGame'] = dict(SHOWS['Reap'], **GAME)

SHOWS['Fan'] = clicks_(FANS, 2.6); SHOWS['FanGame'] = dict(SHOWS['Fan'], **GAME)

from moves import ROCKA, ROCKB
SHOWS['RockA'] = clicks_(ROCKA, 2.6); SHOWS['RockB'] = clicks_(ROCKB, 2.6)
for n in ('RockA', 'RockB'): SHOWS[n+'Game'] = dict(SHOWS[n], **GAME)

from moves import ROCKS
SHOWS['RockS'] = clicks_(ROCKS, 2.6); SHOWS['RockSGame'] = dict(SHOWS['RockS'], **GAME)

from moves import SWIPES
SHOWS['Swipe'] = clicks_(SWIPES, 2.6); SHOWS['SwipeGame'] = dict(SHOWS['Swipe'], **GAME)
SHOWS['SwipeFront'] = dict(SHOWS['Swipe'], camera=lambda t: ((3.4, 3.0, 11.5), (0, 1.75, .6)), lens=35)

from moves import WHIRL, WHIRLSTOP
SHOWS['Whirl'] = clicks_(WHIRL, 2.6); SHOWS['WhirlGame'] = dict(SHOWS['Whirl'], **GAME); SHOWS['WhirlStop'] = clicks_(WHIRLSTOP, 2.4); SHOWS['WhirlStopGame'] = dict(SHOWS['WhirlStop'], **GAME)
from moves import TWICE
SHOWS['Twice'] = clicks_(TWICE, 2.6); SHOWS['TwiceGame'] = dict(SHOWS['Twice'], **GAME)
from dualrig import flow
# The whole mech moves on a big hit, the legs keep their pose
WEIGHT = [(0, (0, 0, 0)), (.20, (-.03, -.10, -2)), (.50, (-.08, -.38, -7)), (.66, (-.03, -.33, -5)), (.86, (-.16, .15, 8)), (.96, (-.20, .22, 10)), (1.28, (-.05, .02, -2)), (1.62, (0, 0, 0))]
SHOWS['BonkA'] = bonk('BonkTop', 0); SHOWS['BonkABody'] = bonk('BonkTop', 0, body=WEIGHT)
for n in ('BonkA', 'BonkABody'): SHOWS[n+'Game'] = dict(SHOWS[n], **GAME)

# The same while walking: the legs run at the game's own speed (8 m/s, 60 % of it during the finisher), the enemy backs off as fast so that it stays in reach
def walked(S, a, b, fast=8., slow=4.8, start=-19.5):
    v = lambda p: fast+(slow-fast)*ease((p-a)/.2)*(1-ease((p-b)/.4)); step = .005; Z = [start]; C_ = [0.]
    for i in range(int((S['length']+1)/step)): x = v((i+.5)*step); Z.append(Z[-1]+x*step); C_.append(C_[-1]+step*x/cycle(x))
    def way(p): i = max(0., p)/step; j = min(int(i), len(Z)-2); f = min(1, i-j); return Z[j]+(Z[j+1]-Z[j])*f, v(p), C_[j]+(C_[j+1]-C_[j])*f
    def clock(t):
        lost = 0
        for at, sec in S['stops']:
            if t > at+lost: lost += min(sec, t-at-lost)
        return t-lost
    go = lambda t: way(clock(t))[0]
    def fx(k):
        k = dict(k)
        for n in ('streak', 'ring', 'rubble', 'dust', 'light', 'lance', 'cracks', 'slabs'): k[n] = (lambda f: lambda at, when, *x, **y: f((at[0], at[1], at[2]+go(when)), when, *x, **y))(k[n])
        S['effects'](k)
    def foe(n, t, c, p): S['foe'](n, t, c, p); n.t = (n.t[0], n.t[1], n.t[2]+way(p)[0])
    def cam(t): e, l = S['camera'](t); z = go(t); return (e[0], e[1], e[2]+z), (l[0], l[1], l[2]+z)
    return dict(S, walk=fast, way=way, effects=fx, foe=foe, camera=cam, stones=True)
_a = .35+TWICE[3][0]
SHOWS['TwiceWalk'] = walked(SHOWS['TwiceGame'], _a, _a+TWICE.land[3]+.79)
from moves import TWICEHIGH
SHOWS['High'] = clicks_(TWICEHIGH, 2.6); SHOWS['HighGame'] = dict(SHOWS['High'], **GAME); SHOWS['HighWalk'] = walked(SHOWS['HighGame'], _a, _a+TWICE.land[3]+.79)

def own_sword(rounds):      # the Spinner's one-sword combo as the game plays it today: its own clips, each click taken at the Cancel of the swing before
    S = {}; C0 = .35; ONE = (('SwordSlash1', .70, .93333, (.48, .82)), ('SwordSlash2', .56667, .86667, (.34667, .68667)), ('SwordSpin3', .40, 1.33333, (.18, .92))); t = C0; own = [(0, 'Idle', 0)]; H = []; C = []; TR = []
    for n in range(rounds*3): name, hit, cancel, (a, b) = ONE[n % 3]; own.append((t, name+'_Attack_R', .1)); H.append(t+hit); C.append(t); TR.append((t+a, t+b, 1)); t += cancel
    end = own[-1][0]+1.46667; own += [(end, 'SwordSpin3_Recover_R', .03), (end+.86667, 'Idle', .15)]
    def fx(k):
        for i, h_ in enumerate(H):
            h = after(S, h_); q = (0, 1.5, FOE-.2); w = 1.; k['streak'](q, h, 'sword', 4.2, .11, (-.3, .3, .1)[i % 3], .22); k['rubble'](q, h, 7, 4.4, .06, 'blue', True); k['shakes'](h, .06, .14); k['light']((0, 1.7, FOE-1.1), h, '#5fe0ff', 380, .2)
    def foe(n, t, clock, p): n.t = (0, 0, FOE+sum(.05*ease((p-h)/.1) for h in H if p > h)); n.r = axis((0, 1, 0), math.pi)
    S.update(hands=('sword', 'sword'), length=end+1.1+.07*len(H), stops=[(h, .07) for h in H], clicks=C, segments=[(0, 'idle', None, 0)], own=own, empty=0, keep=.25, trails=TR, effects=fx, foe=foe, **GAME); return S
SHOWS['OwnSword'] = own_sword(2)

def twin_sword(rounds):      # two swords on the Spinner, made of its own one-sword clips: four clicks a round
    S = {}; C0 = .35; R, L = 1, 0
    MOVES = (('OneTwo', 1.05, [(.68, R, 'Quick'), (.86, L, 'Quick')], [(.48, .82, R), (.66, 1.0, L)]), ('Heavy', .87, [(.56, L, 'Heavy')], [(.35, .69, L)]),
             ('Back', .95, [(.36, L, 'Turn'), (.60, R, 'Back')], [(.26, .70, R), (.26, .70, L)]), ('Four', 1.47, [(.40, R, 'Turn'), (.56, R, 'Turn'), (.70, R, 'Turn'), (.92, L, 'Last')], [(.18, 1.04, R), (.18, 1.04, L)]))
    t = C0; twin = [(0, 'Idle', 0)]; H = []; C = []; TR = []; DISC = 0
    for n in range(rounds*4):
        name, cancel, hits, trails = MOVES[n % 4]; twin.append((t, name+('Out' if n and name == 'OneTwo' else ''), .1 if name == 'OneTwo' else .06)); C.append(t); H += [(t+h, arm, kind) for h, arm, kind in hits]; TR += [(t+a, t+b, arm) for a, b, arm in trails]; last = t; t += cancel
    end = last+1.60; twin += [(end, 'Lower', .05), (end+.86667, 'Idle', .15)]; stop = {'Quick': .035, 'Heavy': .08, 'Turn': .03, 'Back': .08, 'Last': .15}
    def fx(k):
        for i, (h_, arm, kind) in enumerate(H):
            h = after(S, h_); q = (0, 1.55, FOE-.2); w = {'Quick': .9, 'Heavy': 1.3, 'Turn': 1., 'Back': 1.35, 'Last': 1.7}[kind]; way = -1 if kind in ('Heavy', 'Back') else 1
            k['streak'](q, h, 'sword', 4.2*w, .11*w, .25*way*(1 if arm else -1), .22*w); k['rubble'](q, h, round(7*w*w), 4.4*w, .06, 'blue', True); k['shakes'](h, .06*w*w, .16*w); k['light']((0, 1.7, FOE-1.1), h, '#5fe0ff', 330*w, .2)
            if kind == 'Last':      # the whole spin bursts outward: a ring on the ground all round the mech, as the hit goes all round
                b = h+.05; o = (0, 1.5, FOE-.1); k['ring'](o, b, 'blue', .3, 3.3, .42, face=(0, 0, 1)); k['ring']((0, 0, 0), b, 'blue', 1.6, 5.6, .5); k['ring']((0, 0, 0), b+.05, 'sword', 1.0, 4.4, .4); k['rubble'](o, b, 34, 6.6, .10, 'blue', True); k['dust']((0, 0, .4), b, 16, 3.6, 1.3); k['shakes'](b, .28, .5)
    ends = [h for h, _, kind in H if kind == 'Last']
    def foe(n, t, clock, p):
        z = sum({'Quick': .05, 'Turn': .03, 'Heavy': .12, 'Back': .12, 'Last': 0}[kind]*ease((p-h)/.1) for h, _, kind in H if p > h); y = tip = 0
        for b in ends:
            if p > b: q = p-b; z += 1.3*(1-(1-min(1, q/.5))**2.2)*(1-ease((q-.9)/.5) if b != ends[-1] else 1); y += .45*math.sin(min(1, q/.45)*math.pi); tip += -.5*ease(q/.12)*(1-ease((q-.5)/.4))
        n.t = (0, y, FOE+min(z, 1.9)); n.r = qmul(axis((0, 1, 0), math.pi), axis((1, 0, 0), tip))
    S.update(hands=('sword', 'sword'), length=end+1.1+sum(stop[k] for _, _, k in H), stops=[(h, stop[k]) for h, _, k in H], clicks=C, segments=[(0, 'idle', None, 0)], twin=twin, keep=.25, trails=TR, effects=fx, foe=foe, **GAME); return S
SHOWS['OwnTwin'] = twin_sword(2); SHOWS['OwnSword3'] = own_sword(3)

def own_bonk():      # Big bonk A on the Spinner: the game's own two sword slashes, then the game's own mace wind-up made bigger
    A = .35; B_ = A+.93333; C_ = B_+.86667; S = dict(bonk('BonkTop', 0, spinner=(A+.70, B_+.56667, C_, .94), FOE=4.0), **GAME)
    end = C_+1.89+.93*1.15; h1, h2, b = A+.70, B_+.56667, C_+.94
    S.update(twin=[(0, 'Idle', 0), (A, 'SwordSlash1_Attack_L', .1), (B_, 'SwordSlash2_Attack_L', .1), (C_, 'Bonk', .1), (end, 'Idle', .2)], segments=[(0, 'idle', None, 0)], stuck=0, clicks=[A, B_, C_], length=end+.6,
        stops=[(h1, .07), (h2, .07), (b, .10)], trails=[(A+.48, A+.82, 0), (B_+.34667, B_+.68667, 0), (b-.50, b+.02, 1)]); return S
SHOWS['OwnBonk'] = own_bonk()

# The whole mech's lean on a big hit, seen while it moves forward, left, right and back. The mech keeps facing where it aims (faceCameraDirection), so only the travel changes
def drift(S, F, B2, over, way, fast, slow, body, spinner):
    """way = (x, z) the travel's direction as the mech sees it (+x = its left); fast before and after the finisher, slow during it; the golem keeps up until it is hit"""
    v = lambda p: fast+(slow-fast)*ease((p-F)/.08)*(1-ease((p-over)/.15)); step = .005; D = [-fast*F]; Y = [0.]
    for i in range(int((S['length']+1)/step)): x = v((i+.5)*step); D.append(D[-1]+x*step); Y.append(Y[-1]+step*x/(cycle(x)))
    def at(L, p): i = max(0., p)/step; j = min(int(i), len(L)-2); return L[j]+(L[j+1]-L[j])*min(1, i-j)
    def clock(t):
        lost = 0
        for a, sec in S['stops']:
            if t > a+lost: lost += min(sec, t-a-lost)
        return t-lost
    go = lambda p: (way[0]*at(D, p), way[1]*at(D, p)); lean = lambda p: flow(body, p-F) if body and p > F else (0, 0, 0)
    def fx(k):
        k = dict(k)
        def moved(f):
            def g(q, when, *x, **y): a, b = go(clock(when)); return f((q[0]+a, q[1], q[2]+b), when, *x, **y)
            return g
        for n in ('streak', 'ring', 'rubble', 'dust', 'light', 'lance', 'cracks', 'slabs'): k[n] = moved(k[n])
        S['effects'](k)
    def foe(n, t, c, p): S['foe'](n, t, c, p); a, b = go(min(p, B2)); n.t = (n.t[0]+a, n.t[1], n.t[2]+b)
    def cam(t): e, l = S['camera'](t); a, b = go(clock(t)); return (e[0]+a, e[1], e[2]+b), (l[0]+a, l[1], l[2]+b)
    return dict(S, effects=fx, foe=foe, camera=cam, stones=True, drift=dict(go=go, body=lean, v=lambda p: (way[0]*v(p), way[1]*v(p)), phase=lambda p: at(Y, p), way=way))
WAYS = dict(Fwd=(0, 1), Left=(1, 0), Right=(-1, 0), Back=(0, -1))
def late(S, F, B2, end):      # only the finisher, out of the walk
    d = F-.6; f = dict(S, length=S['length']-d-S['stops'][0][1]-S['stops'][1][1], stops=[(B2-d, .10)], clicks=[.6]); f['trails'] = [(a-d, b-d, n) for a, b, n in S['trails'] if a > F]; return f, d
def spin_walks():
    B = own_bonk(); F = .6; f = dict(bonk('BonkTop', 0, spinner=(-9, -9, F, .87), FOE=4.0), **GAME); f.update(twin=[(0, 'Idle', 0), (F, 'Bonk', .1), (F+1.82+.93*1.15, 'Idle', .2)], segments=[(0, 'idle', None, 0)], stuck=0, clicks=[F], length=F+3.4, stops=[(F+.87, .10)], trails=[(F+.45, F+.89, 1)])
    body = [(t*(1. if t <= .86 else 1.)+(.01 if t > .5 else 0), x) for t, x in WEIGHT]
    for n, w in WAYS.items(): SHOWS['SpinWalk'+n] = drift(f, F, F+.87, F+.87+1.2, w, 10., 6., body, True)
spin_walks()
def golem_walks():
    F = .6; f = dict(bonk('BonkTop', 0, walk=0, body=None), **GAME); m = 1.55-F
    g = dict(bonk('BonkTop', 0, spinner=(-9, -9, F, POSES['BonkTop']['hits'][-1]), FOE=3.0), **GAME); H = POSES['BonkTop']['hits'][-1]
    g.update(segments=[(0, 'idle', None, 0), (F, 'move', ('BonkTop', False), .14)], clicks=[F], length=F+3.4, stops=[(F+H, .10)], trails=[(F+H-.24, F+H+.02, 1)], stuck=F+H)
    for n, w in WAYS.items(): SHOWS['GolemWalk'+n] = drift(g, F, F+H, F+H+1.2, w, 8., 4.8, WEIGHT, False)
golem_walks()

def drifted(mech, d, p):      # the Golem Torso's two legs: the run clips of that direction, mixed by speed as in stride(), then the whole mech is moved and leans about its feet
    x, z = d['way']; g = mech.legs.glb; v = math.hypot(*d['v'](p)); side = 'Strafe' if x else ''; end = '_L' if x > 0 else '_R' if x < 0 else 'Back' if z < 0 else ''; J, R = 'LegsBiped_'+side+'Jog'+end, 'LegsBiped_'+side+'Run'+end
    w = max(0, min(1, (v-2.3)/(8-2.3))); u = (d['phase'](p)+.4) % 1; L = mech.legs; L.pose(J, u*g.length(J)); a = L.get(); L.pose(R, u*g.length(R)); b = L.get(); L.put(Mech.blend([a], [b], w)[0])
    up, ahead, lean = d['body'](p); a, b = d['go'](p); mech.root.t = (a, up, b+ahead); mech.root.r = axis((1, 0, 0), lean*RAD)

def own_skew():      # Crush and skewer on the Spinner: the game's own two mace hits (its slam, then once round and down again), then the finisher from where the second one ends
    A = .35; B_ = A+1.4; C_ = B_+.70; h1, h2, c, k_ = A+1.0, B_+.667/1.2, C_+.60, C_+.84; S = {}; X = 4.1; side = 0
    def fx(k):
        t = lambda p: after(S, p)
        for i, h in enumerate((h1, h2)):
            at = (0, 0, 4.1); k['cracks'](at, t(h), 1.5, 'mace', 1.2, 3+i, 9); k['ring'](at, t(h), 'white', .3, 2., .4); k['dust'](at, t(h), 6, 1.3, .9); k['shakes'](t(h), .1, .3); k['light']((0, 1, 3.7), t(h), '#ffb257', 500, .25)
        a = t(c); q = (0, 1.3, X-.4); k['rubble'](q, a, 14, 5.5, .13); k['rubble'](q, a, 9, 5, .06, 'amber', True); k['dust']((0, 0, X-.2), a, 9, 1.8, 1.2); k['shakes'](a, .18, .35); k['light']((0, 1.4, X-1.2), a, '#ffb257', 450, .25)
        b = t(k_); o = (side, 1.5, X-.3); k['streak'](o, b, 'sword', 7.6, .24, .16, .42); k['streak'](o, b, 'swordw', 7.0, .10, .16, .38); k['ring'](o, b, 'blue', .3, 2.6, .38, face=(0, 0, 1)); k['rubble'](o, b, 28, 6.4, .09, 'blue', True, toward=(3.5, 0, 1.5)); k['dust']((0, 0, X), b, 12, 2.4, 1.2); k['shakes'](b, .32, .55); k['light']((0, 1.8, X-.8), b, '#5fe0ff', 760, .3)
    def foe(n, t, clock, p):
        y = z = tip = roll = 0
        for h in (h1, h2):
            if p > h: z += .1*ease((p-h)/.12)
        if p > c: q = p-c; z += .15*ease(q/.2); roll = .35*math.sin(min(1, q/.5)*math.pi); y = .10*math.sin(min(1, q/.35)*math.pi)
        if p > k_: q = p-k_; z += 5*(1-(1-min(1, q/.55))**2.2); y = .5*math.sin(min(1, q/.5)*math.pi); tip = -.6*ease(q/.12)*(1-ease((q-.5)/.4))
        n.t = (0, y, X+z); n.r = qmul(qmul(axis((0, 1, 0), math.pi), axis((1, 0, 0), tip)), axis((0, 0, 1), roll))
    S.update(hands=('sword', 'mace'), length=C_+2.9, stops=[(h1, .07), (h2, .07), (c, .05), (k_, .12)], clicks=[A, B_, C_], segments=[(0, 'idle', None, 0)], effects=fx, foe=foe, keep=.18,
        twin=[(0, 'Idle', 0), (A, 'MaceSpin_Start_R', .1), (B_, 'MaceSpin_Hit_R', 0), (C_, 'Skew', .08), (C_+2.2, 'Idle', .2)], trails=[(h1-.30, h1, 1), (h2-.30, h2, 1), (c-.26, c+.10, 1), (c-.02, k_+.14, 0)], **GAME); return S
SHOWS['OwnSkew'] = own_skew()
SHOWS['VortexGame'] = dict(dict(SKT, **GAME), effects=skt_vortex)
