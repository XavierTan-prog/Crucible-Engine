#!/usr/bin/env python3
# Begin Header *************************************************************************
"""
    \\file moves.py
    \\author Hugo Low Ren Hao (low.h@digipen.edu)
    \\brief
            The Golem Torso's combo moves as keys over time (POSES and the functions after it). It has every version that was
            tried, because later ones build on earlier ones. In the game: crush_thrust (Crush and skewer), POSES["BonkTop"]
            (Big bonk), whirl and whirl3 (two swords). Docs/PairCombos.md has the way from here into the game.
"""
# End Header ***************************************************************************
import math
# Poses are lists of keys. The left hand leads; it is mirrored for the right.
POSES = {
  
  'ChainBonk': [
    { 't': 0, 'hip': [0, -.2, 0.97], 'la': [.14, .75], 'lb': [-.14, .45], 'body': [18, 12, 0], 'a': [.4, .7, .5], 'aw': [.1, .9, -.2], 'b': [-.1, -.45, 1], 'bw': [.05, -.68, .75] },
    { 't': .32, 'ease': 'out', 'hip': [0, -.02, 0.92], 'body': [0, 22, 0], 'chest': [-6, 0, 0], 'a': [.3, 1, .05], 'aw': [0, .7, -.7], 'b': [-.2, -.4, .95], 'bw': [0, -.5, .85] },
    { 't': .50, 'ease': 'in', 'hip': [0, -.05, 1.0], 'body': [8, 6, 0], 'chest': [0, 0, 0], 'a': [.2, .75, .7], 'aw': [0, .95, .25], 'b': [-.35, -.1, .9], 'bw': [-.1, .1, 1] },
    { 't': .60, 'ease': 'line', 'hip': [0, -.26, 1.07], 'body': [26, -14, 0], 'chest': [6, 0, 0], 'a': [.1, -.38, 1], 'aw': [-.05, -.62, .8], 'b': [-.4, .25, .75], 'bw': [-.1, .75, .55] },
    { 't': .78, 'ease': 'out', 'hip': [0, -.2, 0.97], 'body': [18, -12, 0], 'chest': [0, 0, 0], 'a': [.1, -.45, 1], 'aw': [-.05, -.68, .75], 'b': [-.4, .7, .5], 'bw': [-.1, .9, -.2] },
    { 't': 1.45, 'ease': 'io', 'rest': True },
  ],
  
  'BigBonk': [
    { 't': 0 },
    { 't': .22, 'ease': 'out', 'hip': [0, -.36, .05], 'body': [26, 24, 0], 'a': [.5, -.75, -.4], 'aw': [.3, -.6, -.7], 'b': [-.5, -.6, .2], 'bw': [-.3, -.7, .3] },
    { 't': .45, 'ease': 'in', 'hip': [0, .08, .5], 'feet': .1, 'body': [-2, -22, 0], 'a': [.05, .05, 1], 'aw': [-.1, .45, .9], 'b': [-.6, .3, -.5], 'bw': [-.3, .5, -.8] },
    { 't': .74, 'ease': 'out', 'hip': [0, .8, .72], 'feet': .95, 'body': [-14, -14, 0], 'chest': [-12, 0, 0], 'a': [.6, .75, .3], 'aw': [.45, .85, -.1], 'b': [-.2, 1, 0], 'bw': [.05, .65, -.75] },
    { 't': 1.06, 'ease': 'io', 'hip': [0, 1.05, .9], 'feet': 1.3, 'body': [-18, -18, 0], 'chest': [-16, 0, 0], 'a': [.8, .4, .2], 'aw': [.7, .6, -.3], 'b': [-.2, 1, -.12], 'bw': [.05, .4, -.9] },
    { 't': 1.24, 'ease': 'in', 'hip': [0, .7, 1.05], 'feet': .9, 'body': [6, -4, 0], 'chest': [0, 0, 0], 'a': [.85, .1, -.2], 'aw': [.7, .35, -.6], 'b': [-.1, .75, .7], 'bw': [.05, .95, .2] },
    { 't': 1.34, 'ease': 'line', 'hip': [0, -.45, 1.15], 'feet': 0, 'la': [.2, .7], 'lb': [-.15, 1.4], 'body': [40, 16, 0], 'chest': [14, 0, 0], 'a': [.8, 0, -.6], 'aw': [.6, .4, -.8], 'b': [.12, -.45, 1], 'bw': [0, -.8, .6] },
    { 't': 1.52, 'ease': 'out', 'hip': [0, -.54, 1.15], 'body': [44, 18, 0] },
    { 't': 1.74, 'ease': 'io' },
    { 't': 2.35, 'ease': 'io', 'rest': True },
  ],
  'CutDown': [
    { 't': 0, 'hip': [0, -.12, .35], 'la': [.14, .3], 'lb': [-.14, .3], 'body': [12, 14, 0], 'a': [.6, .8, 0], 'aw': [.3, .9, -.3], 'b': [.3, -.5, .8], 'bw': [.95, -.35, .25] },
    { 't': .10, 'ease': 'out', 'body': [2, 24, 0], 'a': [.55, .95, -.1], 'aw': [.35, .9, -.35], 'b': [0, -.5, .8], 'bw': [.6, -.4, .6] },
    { 't': .24, 'ease': 'in', 'hip': [0, -.18, .42], 'body': [14, -16, -4], 'a': [-.05, -.2, 1], 'aw': [-.45, -.3, .85], 'b': [-.5, .3, .2], 'bw': [-.3, .9, 0] },
    { 't': .38, 'ease': 'out', 'hip': [0, -.12, .35], 'body': [12, -14, 0], 'a': [-.3, -.5, .8], 'aw': [-.95, -.35, .25], 'b': [-.6, .8, 0], 'bw': [-.3, .9, -.3] },
    { 't': 1.0, 'ease': 'io', 'rest': True },
  ],
  'CutUp': [
    { 't': 0, 'hip': [0, -.2, .35], 'la': [.14, .3], 'lb': [-.14, .3], 'body': [14, 12, 0], 'a': [.7, 0, -.1], 'aw': [.75, .1, -.6], 'b': [.2, -.1, .9], 'bw': [.8, .3, .4] },
    { 't': .10, 'ease': 'out', 'body': [18, 24, 0], 'a': [.5, -.65, -.2], 'aw': [.6, -.55, -.5], 'b': [-.2, -.2, .8], 'bw': [.3, .4, .7] },
    { 't': .24, 'ease': 'in', 'hip': [0, -.04, .45], 'body': [0, -18, 4], 'a': [-.05, -.02, 1], 'aw': [-.35, .4, .85], 'b': [-.6, -.3, .1], 'bw': [-.6, .1, .3] },
    { 't': .38, 'ease': 'out', 'hip': [0, -.08, .4], 'body': [-4, -16, 0], 'a': [-.25, .75, .6], 'aw': [-.7, .75, .1], 'b': [-.7, 0, -.1], 'bw': [-.75, .1, -.6] },
    { 't': 1.0, 'ease': 'io', 'rest': True },
  ],
  'CrossCut': [
    { 't': 0, 'hip': [0, -.2, .4], 'la': [.14, .3], 'lb': [-.14, .3], 'body': [10, 0, 0], 'a': [.4, .4, .6], 'aw': [.2, .9, .3], 'b': [-.4, .4, .6], 'bw': [-.2, .9, .3] },
    { 't': .22, 'ease': 'out', 'hip': [0, .28, .5], 'feet': .28, 'body': [-14, 0, 0], 'chest': [-10, 0, 0], 'a': [.5, 1, 0], 'aw': [.45, .75, -.5], 'b': [-.5, 1, 0], 'bw': [-.45, .75, -.5] },
    { 't': .42, 'ease': 'io', 'hip': [0, .36, .65], 'feet': .36, 'body': [-18, 0, 0] },
    { 't': .54, 'ease': 'in', 'hip': [0, .1, .85], 'feet': .2, 'body': [6, 0, 0], 'chest': [0, 0, 0], 'a': [.2, .65, .8], 'aw': [.1, .9, .35], 'b': [-.2, .65, .8], 'bw': [-.1, .9, .35] },
    { 't': .62, 'ease': 'line', 'hip': [0, -.3, 1.05], 'feet': 0, 'la': [.15, 1.25], 'lb': [-.1, .5], 'body': [28, 0, 0], 'chest': [6, 0, 0], 'a': [-.12, -.1, 1], 'aw': [-.55, -.35, .75], 'b': [.12, -.1, 1], 'bw': [.55, -.35, .75] },
    { 't': .80, 'ease': 'out', 'hip': [0, -.36, 1.05], 'body': [32, 0, 0], 'a': [-.45, -.5, .7], 'aw': [-.95, -.4, .1], 'b': [.45, -.5, .7], 'bw': [.95, -.4, .1] },
    { 't': 1.15, 'ease': 'io' },
    { 't': 1.75, 'ease': 'io', 'rest': True },
  ],
  'CrushSkewer': [
    { 't': 0 },
    { 't': .30, 'ease': 'out', 'hip': [0, -.2, -.1], 'body': [8, 46, 0], 'a': [.75, .05, -.6], 'aw': [.55, .1, -.85], 'b': [-.4, -.5, .6], 'bw': [-.1, 0, 1] },
    { 't': .60, 'ease': 'in', 'hip': [0, -.22, .55], 'la': [0, .8], 'body': [12, -14, 0], 'a': [.1, -.45, 1], 'aw': [-.2, -.25, 1], 'b': [-.8, -.3, -.2], 'bw': [-.5, 0, .85] },
    { 't': 1.12, 'ease': 'io', 'turn': -360, 'hip': [0, -.2, .35], 'body': [6, -42, 0], 'a': [.7, -.45, .4], 'aw': [.7, .1, .7], 'b': [-.45, -.45, -.9], 'bw': [.05, .02, 1] },
    { 't': 1.40, 'ease': 'in', 'hip': [0, -.45, 1.05], 'lb': [0, 1.4], 'body': [16, 34, 0], 'a': [.7, -.1, -.7], 'aw': [.6, .1, -.8], 'b': [-.02, -.55, 1], 'bw': [.02, -.2, 1] },
    { 't': 1.62, 'ease': 'out', 'hip': [0, -.48, 1.1], 'body': [18, 38, 0] },
    { 't': 1.90, 'ease': 'io' },
    { 't': 2.5, 'ease': 'io', 'rest': True },
  ],
}
# A move can also be one line of keys per part of the body, so that they overlap: the hips go first, the mace last.
#   gap    metres the mace head is further from the arm than at rest     loose  0 = in line with the arm, 1 = where hw points
#   pin    1 = stuck in the floor at `floor`                             fa, fb each foot's own height, for a step
# Big bonk: a short cut whose turn runs on into the wind-up, a long charge, and the mace whipped over into the floor.
H = 1.62   # when the mace lands
POSES['BigBonk'] = dict(
    end=2.75, hits=(.38, H), floor=(-.08, .30, 3.6),
    hip=[(0, (.02, -.08, 0)), (.18, (.03, -.12, -.02)), (.38, (0, -.14, .22)), (.62, (-.10, -.22, .02)), (.95, (-.18, -.44, -.24)), (1.36, (-.20, -.60, -.34)), (1.44, (-.12, -.46, -.10)), (1.54, (0, -.24, .34)), (H, (.03, -.46, .56)), (H+.16, (.04, -.60, .60)), (H+.45, (.03, -.54, .55)), (2.75, None)],
    la=[(0, None), (.10, None), (.34, (.12, .55)), (2.10, (.12, .55)), (2.60, None)], fa=[(0, 0), (.10, 0), (.21, .10), (.34, 0), (2.10, 0), (2.34, .08), (2.60, 0)],
    lb=[(0, None), (.42, None), (.74, (-.16, -.42)), (2.75, (-.16, -.42))], fb=[(0, 0), (.42, 0), (.57, .10), (.74, 0), (2.75, 0)],
    body=[(0, (4, 14, 0)), (.18, (8, 22, 0)), (.38, (13, -8, 0)), (.62, (8, -34, 2)), (.95, (-5, -56, 9)), (1.36, (-10, -68, 14)), (1.44, (-3, -54, 9)), (1.54, (14, -4, 0)), (H, (34, 24, -4)), (H+.16, (42, 32, -5)), (H+.45, (38, 28, -4)), (2.75, None)],
    chest=[(0, None), (.20, (0, 6, 0)), (.42, (2, -4, 0)), (.95, (-4, -12, 0)), (1.40, (-8, -16, 0)), (1.50, (-6, -10, 0)), (H-.02, (8, 8, 0)), (H+.18, (14, 10, 0)), (H+.45, (11, 8, 0)), (2.75, None)],
    a=[(0, (.85, .35, -.15)), (.18, (.95, 0, -.25)), (.38, (.10, -.34, 1)), (.52, (-.42, -.35, .85)), (.95, (-.10, -.62, .75)), (1.40, (-.05, -.66, .72)), (H, (.55, -.70, .20)), (H+.45, (.55, -.74, .15)), (2.75, None)],
    aw=[(0, (.45, .85, -.4)), (.18, (.75, .35, -.7)), (.38, (-.15, -.38, 1)), (.52, (-.95, -.25, .45)), (.95, (-.62, -.55, .55)), (1.40, (-.55, -.62, .55)), (H, (.45, -.55, .55)), (H+.45, (.42, -.62, .5)), (2.75, None)],
    b=[(0, None), (.38, (-.55, -.80, -.10)), (.62, (-.72, -.55, -.45)), (.95, (-.62, -.12, -.80)), (1.38, (-.55, .10, -.88)), (1.47, (-.55, .55, -.55)), (1.54, (-.30, .95, .15)), (H-.03, (-.05, .30, 1)), (H+.02, (.06, -.42, .95)), (H+.18, (.08, -.62, .85)), (H+.45, (.05, -.60, .80)), (2.75, None)],
    bw=[(0, None), (.38, (-.25, -.95, -.20)), (.62, (-.45, -.75, -.50)), (.95, (-.40, -.30, -.90)), (1.38, (-.35, -.05, -.95)), (1.47, (-.40, .35, -.85)), (1.54, (-.20, 1, -.10)), (H-.03, (0, .35, 1)), (H+.02, (.02, -.55, .85)), (H+.45, (0, -.65, .75)), (2.75, None)],
    gap=[(0, 0), (.55, 0), (.95, .42), (1.36, .80), (1.46, 1.05), (1.55, 1.75), (H, 1.55), (2.02, 1.55), (2.24, -.10), (2.36, .09), (2.50, -.03), (2.62, 0), (2.75, 0)],
    hw=[(0, (-.3, -.9, -.3)), (.95, (-.42, -.42, -.80)), (1.38, (-.40, -.20, -.90)), (1.47, (-.40, .10, -.90)), (1.53, (-.30, .85, -.55)), (1.57, (-.15, .95, .22)), (H-.02, (-.05, .12, 1)), (H, (-.02, -.60, .75)), (2.75, (0, -.7, .7))],
    loose=[(0, 0), (.5, 0), (.95, 1), (H, 1), (2.02, 1), (2.24, 0), (2.75, 0)],
    pin=[(0, 0), (H-.015, 0), (H, 1), (1.98, 1), (2.14, 0), (2.75, 0)])
# a shorter hold and a heavier, slower strike: the times between these moments are stretched to fit
def retime(move, knots):
    def f(t):
        for (a, x), (b, y) in zip(knots, knots[1:]):
            if t <= b: return x+(t-a)*(y-x)/(b-a)
        return t
    for k, v in move.items():
        if isinstance(v, list): move[k] = [(f(t), x) for t, x in v]
retime(POSES['BigBonk'], [(0, 0), (.95, .95), (1.36, 1.26), (1.40, 1.30), (H, H), (9, 9)])
# Crush and skewer: the mace (the leading arm, a) swings sideways through the golem on a long gap; its weight drags the torso round,
# and that turn is the wind-up of the sword. One heavy step, and the blade goes straight through.
SC, SK = .64, 1.50   # the crush, the skewer
POSES['CrushSkewer'] = dict(
    end=2.55, hits=(SC, SK), whip='a',
    hip=[(0, None), (.30, (.10, -.24, -.16)), (.46, (.11, -.32, -.20)), (.56, (.03, -.22, .12)), (SC, (-.04, -.28, .32)), (.86, (-.10, -.34, .12)), (1.24, (-.13, -.48, -.08)), (1.34, (-.05, -.36, .22)), (SK, (.03, -.50, .92)), (SK+.16, (.04, -.58, .98)), (1.92, (.03, -.54, .94)), (2.55, None)],
    la=[(0, None), (.06, None), (.28, (.16, .50)), (2.55, (.16, .50))], fa=[(0, 0), (.06, 0), (.17, .10), (.28, 0), (2.55, 0)],
    lb=[(0, None), (.20, None), (.42, (-.18, -.34)), (1.26, (-.18, -.34)), (1.45, (-.10, 1.25)), (2.05, (-.10, 1.25)), (2.45, None)], fb=[(0, 0), (.20, 0), (.31, .08), (.42, 0), (1.26, 0), (1.36, .16), (1.45, 0), (2.05, 0), (2.25, .08), (2.45, 0)],
    body=[(0, None), (.28, (4, 46, -4)), (.46, (2, 58, -7)), (.55, (8, 32, 0)), (SC, (20, -16, 6)), (.80, (17, -48, 6)), (1.0, (8, -60, 3)), (1.24, (5, -70, 2)), (1.35, (10, -42, 0)), (SK, (22, 32, -2)), (SK+.16, (27, 40, -3)), (1.92, (24, 37, -2)), (2.55, None)],
    chest=[(0, None), (.46, (-4, 12, 0)), (.55, (0, 8, 0)), (SC, (4, -8, 0)), (.90, (2, -12, 0)), (1.24, (-2, -14, 0)), (SK, (4, 10, 0)), (1.92, (5, 10, 0)), (2.55, None)],
    a=[(0, None), (.28, (.82, -.35, -.50)), (.46, (.80, -.15, -.72)), (.56, (.95, -.35, .30)), (SC, (.35, -.58, .95)), (.78, (-.45, -.50, .90)), (1.0, (-.70, -.32, .60)), (1.26, (-.62, -.46, .55)), (SK, (.35, -.70, .35)), (SK+.16, (.75, -.62, -.12)), (1.92, (.72, -.66, -.10)), (2.55, None)],
    aw=[(0, None), (.28, (.60, -.30, -.70)), (.46, (.60, -.08, -.85)), (.56, (1, -.30, -.10)), (SC, (.45, -.45, .90)), (.78, (-.60, -.35, .80)), (1.0, (-.95, -.28, .30)), (1.26, (-.88, -.42, .25)), (SK, (.10, -.85, .40)), (SK+.16, (.50, -.80, -.30)), (1.92, (.48, -.84, -.25)), (2.55, None)],
    b=[(0, None), (.28, (-.45, -.72, .35)), (SC, (-.75, -.52, 0)), (.90, (-.75, -.38, -.55)), (1.24, (-.55, -.32, -.90)), (1.35, (-.60, -.36, -.35)), (SK, (.02, -.46, 1)), (SK+.16, (.05, -.50, 1)), (1.92, (.04, -.52, 1)), (2.55, None)],
    bw=[(0, None), (.28, (-.20, -.50, .80)), (SC, (-.30, -.20, .95)), (.90, (-.15, -.02, 1)), (1.24, (.02, .02, 1)), (SK, (.02, -.13, 1)), (1.92, (.02, -.16, 1)), (2.55, None)],
    gap=[(0, 0), (.18, 0), (.46, .55), (.58, 1.20), (SC, 1.25), (.80, 1.05), (1.10, .40), (1.30, .15), (1.45, -.06), (1.55, .03), (1.65, 0), (2.55, 0)],
    hw=[(0, (.3, -.9, 0)), (.30, (.55, -.40, -.72)), (.46, (.50, -.12, -.88)), (.55, (.92, -.30, -.50)), (.60, (.85, -.48, .40)), (SC, (.28, -.50, .95)), (.74, (-.60, -.28, .85)), (.95, (-1, -.20, .20)), (1.26, (-.80, -.55, -.10)), (2.55, (0, -.9, 0))],
    loose=[(0, 0), (.15, 0), (.40, 1), (1.10, 1), (1.40, 0), (2.55, 0)], pin=[(0, 0)])
# Cross cut: no jump. Both blades are drawn up and back while the mech sinks, then one step and both fall across each other.
CC = .74
def cross_arm(s, d):   # one arm; s mirrors it, d lets the second blade fall a moment later
    return ([(0, (.4*s, .4, .6)), (.30, (.85*s, .50, -.35)), (.56+d, (.78*s, .70, -.58)), (.66+d, (.62*s, .85, .30)), (CC, (.06*s, -.05, 1)), (.86, (-.40*s, -.60, .70)), (1.25, (-.38*s, -.66, .66)), (1.95, None)],
            [(0, (.2*s, .9, .3)), (.30, (.65*s, .60, -.60)), (.56+d, (.55*s, .40, -.88)), (.66+d, (.45*s, .95, -.20)), (CC, (-.45*s, -.05, .90)), (.86, (-.88*s, -.50, .25)), (1.25, (-.86*s, -.54, .25)), (1.95, None)])
A, AW = cross_arm(1, 0); B_, BW = cross_arm(-1, .02)
POSES['CrossCut'] = dict(
    end=1.95, hits=(CC,),
    hip=[(0, (0, -.14, .32)), (.30, (0, -.34, -.14)), (.56, (0, -.48, -.22)), (.66, (0, -.36, .15)), (CC, (0, -.42, .58)), (.90, (0, -.60, .68)), (1.25, (0, -.56, .65)), (1.95, None)],
    la=[(0, (.14, .3)), (.54, (.16, .3)), (.70, (.17, .95)), (1.35, (.17, .95)), (1.75, None)], fa=[(0, 0), (.54, 0), (.62, .15), (.70, 0), (1.35, 0), (1.55, .08), (1.75, 0)],
    lb=[(0, (-.14, .3)), (.06, (-.14, .3)), (.28, (-.18, -.30)), (1.95, (-.18, -.30))], fb=[(0, 0), (.06, 0), (.17, .09), (.28, 0), (1.95, 0)],
    body=[(0, (10, 0, 0)), (.30, (-8, 0, 0)), (.56, (-15, 0, 0)), (.66, (0, 0, 0)), (CC, (24, 0, 0)), (.90, (37, 0, 0)), (1.25, (33, 0, 0)), (1.95, None)],
    chest=[(0, None), (.30, (-6, 0, 0)), (.56, (-12, 0, 0)), (.66, (-8, 0, 0)), (CC, (8, 0, 0)), (.92, (13, 0, 0)), (1.25, (10, 0, 0)), (1.95, None)],
    a=A, aw=AW, b=B_, bw=BW)
# Quick to hit, slow to recover: the wind-ups are short, and the weight shows after the hit.
H1_, H = H, 1.22         # the big bonk's slam came at H1_
retime(POSES['BigBonk'], [(0, 0), (.38, .34), (.95, .70), (1.26, .86), (H1_, H), (9, 9-H1_+H)])
def recover(move, at, new):
    """the keys after `at` seconds are replaced by these, given in seconds after the slam; the rest pose ends every line"""
    for k, v in new.items(): move[k] = [x for x in move[k] if x[0] <= at+1e-6] + [(H+t, x) for t, x in v]
# The mace is stuck. The mech hangs bent over it, sinks for a grip, heaves it out with hips and back, and only then stands up.
recover(POSES['BigBonk'], H+.03, dict(
    hip=[(.14, (.04, -.62, .60)), (.42, (.03, -.60, .57)), (.54, (.03, -.68, .50)), (.68, (-.03, -.44, .06)), (.90, (-.04, -.36, -.06)), (1.15, (-.02, -.24, 0)), (1.60, None)],
    body=[(.14, (44, 32, -5)), (.42, (41, 30, -4)), (.54, (46, 25, -4)), (.68, (27, 2, 3)), (.90, (15, -15, 5)), (1.15, (12, -8, 3)), (1.60, None)],
    chest=[(.16, (14, 10, 0)), (.54, (13, 8, 0)), (.70, (-2, -5, 0)), (1.15, (3, -2, 0)), (1.60, None)],
    a=[(.16, (.55, -.74, .15)), (.54, (.58, -.72, .10)), (.75, (.66, -.68, .02)), (1.15, (.55, -.80, .05)), (1.60, None)],
    aw=[(.16, (.42, -.62, .50)), (.54, (.45, -.60, .45)), (.75, (.52, -.62, .30)), (1.60, None)],
    b=[(.04, (.06, -.45, .95)), (.18, (.08, -.62, .85)), (.54, (.05, -.60, .88)), (.68, (-.12, -.42, .95)), (.90, (-.40, -.78, .42)), (1.15, (-.42, -.86, .12)), (1.60, None)],
    bw=[(.04, (.02, -.58, .85)), (.54, (0, -.64, .76)), (.68, (.02, -.45, .90)), (.90, (-.12, -.82, .45)), (1.60, None)],
    gap=[(.62, 1.55), (.90, -.10), (1.01, .09), (1.13, -.03), (1.24, 0)], hw=[(1.60, (0, -.7, .7))], loose=[(.62, 1), (.90, 0)], pin=[(.60, 1), (.74, 0)],
    la=[(1.10, (.12, .55)), (1.50, None)], fa=[(1.10, 0), (1.30, .08), (1.50, 0)], lb=[(1.60, (-.16, -.42))], fb=[(1.60, 0)]))
POSES['BigBonk'].update(end=H+1.6, hits=(.34, H))
retime(POSES['CrushSkewer'], [(0, 0), (.46, .36), (SC, .52), (1.24, .96), (SK, 1.18), (1.92, 1.82), (2.55, 2.65)]); SC, SK = .52, 1.18; POSES['CrushSkewer'].update(end=2.65, hits=(SC, SK))
retime(POSES['CrossCut'], [(0, 0), (.30, .20), (.56, .40), (CC, .56), (1.25, 1.25), (1.95, 2.05)]); CC = .56; POSES['CrossCut'].update(end=2.05, hits=(CC,))
# No sword cut in it any more: the last normal cut's turn unwinds straight into the haymaker, one hit. The sword arm is the counterweight.
def lead_in(move, until, new):
    for k, v in new.items(): move[k] = v+[x for x in move[k] if x[0] >= until-1e-6]
lead_in(POSES['BigBonk'], .70, dict(
    hip=[(0, None), (.29, (-.03, -.22, .02))], body=[(0, (8, 18, 0)), (.29, (9, -16, 2))], chest=[(0, None)],
    a=[(0, (.60, .20, -.10)), (.33, (.45, -.42, .45))], aw=[(0, (.40, .60, -.30)), (.33, (.15, -.55, .75))],
    b=[(0, None), (.33, (-.66, -.64, -.25))], bw=[(0, None), (.33, (-.40, -.85, -.40))],
    gap=[(0, 0), (.25, 0)], loose=[(0, 0), (.20, 0)], hw=[(0, (-.3, -.9, -.3))],
    la=[(0, None), (.06, None), (.36, (.12, .55))], fa=[(0, 0), (.06, 0), (.21, .10), (.36, 0)], lb=[(0, None), (.32, None), (.66, (-.16, -.42))], fb=[(0, 0), (.32, 0), (.49, .10), (.66, 0)]))
for k, at, after in (('a', (.78, -.52, -.30), (.74, -.62, -.18)), ('aw', (.52, -.42, -.72), (.52, -.55, -.55))):
    POSES['BigBonk'][k] = [x for x in POSES['BigBonk'][k] if x[0] < H-1e-6]+[(H, at), (H+.16, after), (H+.75, after), (H+1.6, None)]
retime(POSES['BigBonk'], [(0, 0), (.70, .34), (.86, .50), (H, .86), (H+.42, 1.48), (H+1.6, 2.72)]); H = .86; POSES['BigBonk'].update(end=2.72, hits=(H,))

# Two ways to spin into the slam. yaw turns the whole mech (degrees, positive = to the left), ya and yb are the feet stepping round after it.
def shifted(move, at, by): return {k: [(t+by, x) for t, x in v if t > at] if isinstance(v, list) else v for k, v in move.items()}
def joined(head, tail): return {k: head.get(k, [])+v if isinstance(v, list) else v for k, v in tail.items()}
HB = 1.10
# over the top: a whole turn to the left with the mace trailing wide behind, and the turn carries it over the head
POSES['BigBonkSpin'] = joined(dict(
    hip=[(0, None), (.22, (.02, -.26, -.02)), (.50, (0, -.30, -.04)), (.70, (-.08, -.36, -.14))], body=[(0, (8, 18, 0)), (.16, (8, 10, 0)), (.38, (8, -28, 6)), (.62, (4, -50, 9))], chest=[(0, None), (.38, (0, -8, 0))],
    a=[(0, (.60, .20, -.10)), (.24, (.80, -.42, .30)), (.55, (.72, -.48, .40))], aw=[(0, (.40, .60, -.30)), (.24, (.75, -.45, .40)), (.55, (.60, -.50, .60))],
    b=[(0, None), (.20, (-.70, -.60, .10)), (.38, (-.88, -.10, -.35)), (.54, (-.82, .18, -.52)), (.70, (-.66, .06, -.78))], bw=[(0, None), (.20, (-.50, -.80, 0)), (.38, (-.85, -.20, -.45)), (.54, (-.80, .10, -.60)), (.70, (-.50, 0, -.90))],
    gap=[(0, 0), (.16, 0), (.38, .60), (.56, 1.05), (.70, 1.10)], loose=[(0, 0), (.14, 0), (.34, 1)], pin=[(0, 0)], hw=[(0, (-.4, -.9, -.2)), (.24, (-.55, -.60, -.50)), (.40, (-.62, .02, -.75)), (.54, (-.60, .16, -.78)), (.70, (-.50, 0, -.90))]),
    shifted({k: v for k, v in POSES['BigBonk'].items() if k not in ('la', 'lb', 'fa', 'fb')}, .45, HB-H))
POSES['BigBonkSpin'].update(end=2.72+HB-H, hits=(HB,), yaw=[(0, 0), (.10, 0), (.34, 62), (.52, 160), (.68, 258), (.82, 325), (.96, 354), (HB, 360), (9, 360)],
    ya=[(0, 0), (.14, 0), (.32, 110), (.50, 110), (.68, 300), (.86, 300), (1.0, 360), (9, 360)], fa=[(0, 0), (.14, 0), (.23, .12), (.32, 0), (.50, 0), (.59, .13), (.68, 0), (.86, 0), (.93, .07), (1.0, 0), (9, 0)],
    yb=[(0, 0), (.32, 0), (.50, 210), (.68, 210), (.86, 360), (9, 360)], fb=[(0, 0), (.32, 0), (.41, .13), (.50, 0), (.68, 0), (.77, .13), (.86, 0), (9, 0)],
    la=[(0, None), (.86, None), (1.0, (.12, .55)), (HB+1.30, (.12, .55)), (HB+1.75, None)], lb=[(0, None), (.68, None), (.86, (-.16, -.42)), (9, (-.16, -.42))])
# the backhand: a whole turn to the right, its back to the enemy; the mace arm comes round last and falls at a slant from high outside
POSES['BigBonkBack'] = joined(dict(
    hip=[(0, None), (.24, (-.02, -.28, -.04)), (.60, (0, -.28, 0)), (.92, (0, -.20, .16)), (HB, (-.02, -.44, .50))],
    body=[(0, (8, 18, 0)), (.24, (12, 26, 0)), (.50, (8, 30, -5)), (.74, (4, 30, -8)), (.96, (2, 30, -8)), (HB, (26, 32, 8))], chest=[(0, None), (.24, (2, 8, 0)), (.80, (-4, 12, 0)), (.98, (-6, 10, 0)), (HB, (8, 0, 0))],
    a=[(0, (.60, .20, -.10)), (.24, (.80, -.45, .10)), (.60, (.85, -.42, -.20)), (HB, (.78, -.52, -.30))], aw=[(0, (.40, .60, -.30)), (.24, (.75, -.55, .10)), (.60, (.78, -.45, -.35)), (HB, (.52, -.42, -.72))],
    b=[(0, None), (.24, (-.10, -.66, .75)), (.50, (-.30, -.30, .95)), (.72, (-.50, .10, .85)), (.90, (-.58, .42, .72)), (1.0, (-.50, .45, .80)), (HB, (-.28, -.42, .92))], bw=[(0, None), (.24, (0, -.72, .70)), (.50, (-.05, -.30, .95)), (.72, (-.25, .15, .95)), (.90, (-.35, .50, .80)), (1.0, (-.40, .50, .80)), (HB, (-.25, -.55, .80))],
    gap=[(0, 0), (.20, 0), (.50, .55), (.74, 1.10), (.96, 1.70), (HB, 1.55)], loose=[(0, 0), (.16, 0), (.44, 1), (HB, 1)], pin=[(0, 0), (HB-.015, 0), (HB, 1)],
    hw=[(0, (-.2, -.9, .3)), (.24, (.10, -.70, .70)), (.50, (.42, -.18, .90)), (.74, (.36, .20, .92)), (.92, (.24, .62, .80)), (1.01, (-.10, .62, .80)), (1.06, (-.26, .10, .97)), (HB, (-.26, -.60, .80))]),
    shifted({k: v for k, v in POSES['BigBonk'].items() if k not in ('la', 'lb', 'fa', 'fb')}, H+.10, HB-H))
POSES['BigBonkBack'].update(end=2.72+HB-H, hits=(HB,), floor=(.10, .30, 3.6), yaw=[(0, 0), (.20, 0), (.46, -62), (.66, -148), (.82, -230), (.96, -300), (HB, -344), (HB+.22, -360), (9, -360)],
    yb=[(0, 0), (.20, 0), (.40, -110), (.60, -110), (.80, -290), (HB+.02, -290), (HB+.18, -360), (9, -360)], fb=[(0, 0), (.20, 0), (.30, .12), (.40, 0), (.60, 0), (.70, .13), (.80, 0), (HB+.02, 0), (HB+.10, .05), (HB+.18, 0), (9, 0)],
    ya=[(0, 0), (.40, 0), (.60, -205), (.82, -205), (1.02, -360), (9, -360)], fa=[(0, 0), (.40, 0), (.50, .13), (.60, 0), (.82, 0), (.92, .14), (1.02, 0), (9, 0)],
    la=[(0, None), (.82, None), (1.02, (.10, .55)), (HB+1.30, (.10, .55)), (HB+1.75, None)], lb=[(0, None), (.60, None), (.80, (-.16, -.25)), (9, (-.16, -.25))])

# The backhand again: one flat sweep. The mace never rises once it turns; near the end its path curves down and it comes in at a slant.
FALL = POSES['BigBonkBack']
for k, v in dict(
    hip=[(0, None), (.24, (-.02, -.26, -.04)), (.60, (0, -.28, 0)), (.92, (.02, -.32, .10)), (HB, (-.02, -.50, .30))],
    body=[(0, (8, 18, 0)), (.24, (10, 26, 0)), (.50, (10, 30, -3)), (.74, (12, 30, 0)), (.94, (18, 30, 8)), (HB, (32, 30, 14))], chest=[(0, None), (.24, (2, 8, 0)), (.80, (3, 10, 0)), (.98, (6, 6, 4)), (HB, (10, -2, 6))],
    b=[(0, None), (.24, (-.12, -.24, .96)), (.50, (-.30, -.20, .95)), (.72, (-.50, -.20, .85)), (.90, (-.58, -.24, .78)), (1.0, (-.50, -.34, .82)), (HB, (-.30, -.56, .84))],
    bw=[(0, None), (.24, (0, -.30, .95)), (.50, (-.05, -.24, .97)), (.72, (-.25, -.20, .95)), (.90, (-.40, -.24, .88)), (1.0, (-.42, -.40, .82)), (HB, (-.30, -.66, .72))],
    gap=[(0, 0), (.14, 0), (.50, .60), (.74, 1.05), (.96, 1.32), (HB, 1.20)], hw=[(0, (-.2, -.9, .3)), (.24, (.20, -.3, .90)), (.50, (.42, -.3, .90)), (.74, (.38, -.3, .92)), (.92, (.40, -.3, .90)), (1.02, (.30, -.3, .94)), (HB, (-.12, -.3, .98)), (HB+.05, (-.45, -.3, .88))],
    pin=[(0, 0), (HB-.001, 0), (HB, 1)]).items(): FALL[k] = v+[x for x in FALL[k] if x[0] > HB+1e-6]
FALL['high'] = [(0, 1.07), (.22, 1.80), (.80, 1.78), (.92, 1.68), (1.0, 1.36), (HB, .30), (HB+.05, -.40), (9, -.40)]; FALL['level'] = [(0, 0), (.20, 1), (HB+.2, 1), (HB+.4, 0), (9, 0)]
FALL['yaw'] = [(0, 0), (.20, 0), (.46, -60), (.66, -142), (.82, -218), (.96, -286), (HB, -340), (HB+.05, -354), (HB+.20, -360), (9, -360)]
FALL['floor'] = (-0.00, .30, 3.64)   # where the sweep ends by itself, so nothing snaps there

# The legs are left alone. The top half does the whole move and turns on the hips, so one set of clips works standing and walking.
def top_half(move):
    out = {k: v for k, v in move.items() if k not in ('hip', 'feet', 'la', 'lb', 'fa', 'fb', 'ya', 'yb', 'yaw')}
    if 'yaw' in move: out['turn'] = move['yaw']
    return out
SPIN = POSES['SpinBack'] = top_half(POSES['BigBonkBack'])
SPIN['high'] = [(0, 1.07), (.22, 1.80), (.84, 1.78), (.94, 1.70), (1.01, 1.38), (1.055, .92), (HB, .30), (HB+.05, -.55), (9, -.55)]
SPIN['high'] = [(0, 1.07), (.22, 1.80), (.90, 1.78), (.98, 1.66), (1.04, 1.24), (HB, .30), (HB+.05, -.95), (9, -.95)]
SPIN['turn'] = [(0, 0), (.20, 0), (.46, -60), (.66, -142), (.82, -222), (.95, -292), (HB, -346), (HB+.06, -356), (HB+.20, -360), (9, -360)]
SPIN['turn'] = [(0, 0), (.20, 0), (.46, -60), (.66, -142), (.82, -220), (.95, -288), (HB, -340), (HB+.06, -353), (HB+.20, -360), (9, -360)]
SPIN['floor'] = (-.11, .30, 2.80)    # where the sweep ends by itself
POSES['BonkTop'] = top_half(POSES['BigBonk']); POSES['SpinTop'] = top_half(POSES['BigBonkSpin'])
for n in ('BonkTop', 'SpinTop'):     # no knees to sink with: the mace stretches further instead, down to the floor
    e = POSES[n]['hits'][-1]; POSES[n]['gap'] = [(t, 2.25 if e-1e-6 <= t <= e+.84 else x) for t, x in POSES[n]['gap']]

# The mace stays where it hit while the mech may walk away; then a yank, and it flies home (a copy of the mace in the game).
# LOOSE = the yank tears it out, HOME = it is back on the arm; seconds after the slam.
LOOSE, HOME = .83, 1.13
def let_go(move):
    e = move['hits'][-1]
    for k, v in dict(
        body=[(.12, (36, 26, 6)), (.34, (27, 18, 2)), (.62, (14, 16, 0)), (.76, (17, 24, 0)), (LOOSE+.08, (2, -20, 2)), (HOME-.03, (4, -12, 2)), (HOME+.07, (1, -24, 5)), (HOME+.30, (10, -10, 1)), (1.75, None)],
        chest=[(.14, (10, 2, 3)), (.62, (5, 4, 0)), (LOOSE+.08, (-4, -8, 0)), (HOME+.07, (-6, -10, 0)), (1.75, None)],
        a=[(.20, (.74, -.60, -.10)), (.62, (.70, -.66, .10)), (LOOSE+.08, (.66, -.58, .42)), (HOME+.07, (.72, -.55, .40)), (1.75, None)], aw=[(.20, (.52, -.55, -.45)), (.62, (.45, -.70, .20)), (LOOSE+.08, (.45, -.55, .60)), (1.75, None)],
        b=[(.10, (-.16, -.62, .84)), (.40, (-.10, -.52, .90)), (.76, (-.08, -.46, .94)), (LOOSE+.08, (-.55, -.42, .30)), (HOME-.03, (-.58, -.40, .42)), (HOME+.07, (-.66, -.52, .02)), (HOME+.32, (-.52, -.80, .10)), (1.75, None)],
        bw=[(.10, (-.06, -.66, .74)), (.76, (0, -.52, .85)), (LOOSE+.08, (-.30, -.30, .85)), (HOME-.03, (-.30, -.30, .85)), (HOME+.07, (-.45, -.70, .10)), (HOME+.32, (-.20, -.90, .25)), (1.75, None)],
        gap=[(LOOSE, move['gap'][0][1]), (HOME, 0), (HOME+.06, -.12), (HOME+.18, .10), (HOME+.30, -.03), (HOME+.42, 0)], loose=[(LOOSE, 1), (HOME-.05, 0)], pin=[(LOOSE, 1), (HOME-.08, 0)], hw=[(1.75, (0, -.7, .7))],
        level=[(.2, 1), (.4, 0)]).items():
        if k in move: move[k] = [x for x in move[k] if x[0] <= e+.051 and not (k == 'level' and x[0] > e)]+[(e+t, x) for t, x in v]
    move['end'] = e+1.75; return move
for n in ('SpinBack', 'BonkTop', 'SpinTop'): let_go(POSES[n])
POSES['SkewTop'] = top_half(POSES['CrushSkewer']); POSES['CrossTop'] = top_half(POSES['CrossCut'])
def set_at(move, chan, t, v): move[chan] = [(x, v if abs(x-t) < 1e-4 else y) for x, y in move[chan]]
# no lunge and no sink any more, so both strikes aim lower to stay on the golem
for t in (SK, 1.4238095238095236, 1.8199999999999998): set_at(POSES['SkewTop'], 'b', t, (.03, -.80, 1.)); set_at(POSES['SkewTop'], 'bw', t, (.02, -.34, 1.))
set_at(POSES['SkewTop'], 'body', SK, (28, 42, -3))
for c, s_ in (('a', 1), ('b', -1)): set_at(POSES['CrossTop'], c, CC, (.06*s_, -.50, 1.)); set_at(POSES['CrossTop'], c+'w', CC, (-.45*s_, -.22, .9))
for n in ('CutDown', 'CutUp'): POSES[n+'Top'] = [{k: v for k, v in key.items() if k not in ('hip', 'feet', 'la', 'lb')} for key in POSES[n]]
for n in ('BonkTop', 'SpinTop'):     # steeper at the end, so it comes down on the golem and not behind it
    e = POSES[n]['hits'][-1]; m = POSES[n]; m['hw'] = [(t, x) for t, x in m['hw'] if t < e-.012]+[(e, (.04, -.90, .52)), (e+.05, (.06, -.98, .20)), (e+1.75, (0, -.7, .7))]
    m['gap'] = [(t, 2.05 if x == 2.25 else x) for t, x in m['gap']]
# ---- C starts a little higher; the cross cut starts with the arms crossed up high and cuts an X on the way down
POSES['SpinBack']['high'] = [(0, 1.07), (.24, 2.42), (.86, 2.40), (.95, 2.22), (1.03, 1.55), (HB, .30), (HB+.05, -.95), (9, -.95)]
X_ = POSES['CrossTop']
X_['body'] = [(0, (10, 0, 0)), (.20, (-4, 0, 0)), (.40, (-13, 0, 0)), (.49, (0, 0, 0)), (CC, (22, 0, 0)), (.78, (34, 0, 0)), (1.25, (30, 0, 0)), (2.05, None)]
def side(v, s): return (v[0]*s, v[1], v[2])
for c, s_, d_, lift, fwd in (('a', 1, 0, 0, .22), ('b', -1, .012, .12, -.12)):     # the right arm passes a little later, higher and further back, so the two do not go through each other
    X_[c] = [(0, side((.4, .4, .6), s_)), (.20, side((-.45, .80+lift, .62+fwd), s_)), (.40, side((-1.05, .80+lift, .42+fwd), s_)), (.47+d_, side((-1.0, .55+lift, .80), s_)), (CC-.02+d_, side((-.62, -.12+lift*.5, 1.), s_)), (CC+.01+d_, side((-.26, -.48+lift*.5, 1.), s_)), (.64+d_, side((.55, -.75, .70), s_)), (.76, side((.80, -.78, .32), s_)), (1.25, side((.76, -.80, .32), s_)), (2.05, None)]
    X_[c+'w'] = [(0, side((.2, .9, .3), s_)), (.20, side((-.55, .85, .22), s_)), (.40, side((-.95, .68, -.10), s_)), (.47+d_, side((-.95, .55, .35), s_)), (CC-.02+d_, side((-.42, -.05, 1.), s_)), (CC+.01+d_, side((.02, -.42, .95), s_)), (.64+d_, side((.65, -.62, .55), s_)), (.76, side((.85, -.55, .15), s_)), (1.25, side((.82, -.60, .18), s_)), (2.05, None)]
# ---- C in an arc, up and then down. The rise is part of the spin: no stop at the top, and it falls faster and faster into the floor
ARC = POSES['SpinArc'] = dict(POSES['SpinBack']); TOP, PEAK = 3.75, .66
def arc(t): return 1.35+(TOP-1.35)*math.sin(math.pi/2*(t-.16)/(PEAK-.16)) if t < PEAK else .30+(TOP-.30)*(1-((t-PEAK)/(HB-PEAK))**2.6)
ARC['high'] = [(0, 1.07)]+[(round(.16+i*.04, 3), arc(.16+i*.04)) for i in range(23)]+[(HB, .30), (HB+.05, -.95), (9, -.95)]
def lift(t): return max(0., math.sin(math.pi*min(1, max(0, (t-.16)/(1.06-.16)))))      # the arm goes up and down with it
for c, much in (('b', .62), ('bw', .50)): ARC[c] = [(t, v if v is None or t > HB-.001 else (v[0], v[1]+much*lift(t), v[2])) for t, v in ARC[c]]
ARC['body'] = [(t, v if v is None or t > .95 else (v[0]-11*lift(t), v[1], v[2])) for t, v in ARC['body']]
# ---- a wider cross cut. It hits at the same moment as before
BIGX = POSES['CrossBig'] = dict(X_, end=2.30)
BIGX['body'] = [(0, (10, 0, 0)), (.14, (4, 12, 0)), (.30, (-20, 24, -4)), (.44, (-29, 30, -6)), (.51, (-6, 10, -2)), (CC, (30, -10, 3)), (.66, (50, -22, 5)), (.82, (55, -24, 5)), (1.40, (49, -20, 4)), (1.85, (14, -4, 1)), (2.30, None)]
BIGX['chest'] = [(0, None), (.14, (4, 0, 0)), (.30, (-14, 6, 0)), (.44, (-21, 8, 0)), (.51, (-12, 0, 0)), (CC, (10, -4, 0)), (.68, (19, -6, 0)), (1.40, (16, -5, 0)), (1.85, (3, 0, 0)), (2.30, None)]
for c, s_, d_, lift_, fwd in (('a', 1, 0, 0, .22), ('b', -1, .012, .12, -.12)):
    k = lambda *v: side(v, s_)
    BIGX[c] = [(0, k(.4, .4, .6)), (.12, k(.75, -.10, .60)), (.26, k(-.45, .85+lift_, .55+fwd)), (.38, k(-1.0, 1.35+lift_, .10+fwd)), (.45, k(-1.05, 1.35+lift_, 0+fwd)), (.505+d_, k(-1.0, .60+lift_, .80)), (CC-.015+d_, k(-.62, -.14+lift_*.5, 1.)), (CC+.012+d_, k(-.22, -.52+lift_*.5, 1.)), (.63+d_, k(.70, -.62, .55)), (.74+d_, k(1.0, -.36, -.30)), (.90, k(1.0, -.28, -.50)), (1.40, k(.98, -.42, -.36)), (1.85, k(.62, -.80, .10)), (2.30, None)]
    BIGX[c+'w'] = [(0, k(.2, .9, .3)), (.12, k(.80, .35, .50)), (.26, k(-.55, .95, .10)), (.38, k(-.85, .95, -.30)), (.45, k(-.90, .90, -.42)), (.505+d_, k(-.98, .60, .30)), (CC-.015+d_, k(-.42, -.05, 1.)), (CC+.012+d_, k(.06, -.44, .95)), (.63+d_, k(.80, -.50, .35)), (.74+d_, k(.80, -.20, -.58)), (.90, k(.72, -.08, -.72)), (1.40, k(.74, -.30, -.60)), (1.85, k(.45, -.88, -.05)), (2.30, None)]
    BIGX['gap'+c] = [(0, 0), (.14, 0), (.42, .55), (.50, .75), (CC, 1.0), (.66, .85), (.82, .55), (1.40, .45), (1.62, -.04), (1.76, .03), (1.90, 0)]
# ---- Crush and skewer with the thrust of the normal sword combo: its own clips, at the game's speed for them; only the mace crush before it is new
# The mace hit is also the thrust's wind-up: the turn that throws the mace pulls the sword back. A short held moment, then the stab.
TH, TS, TB, SK2 = .79, 1.2, (.58, .84), .98      # where the arm is fully out in the clip (its Hit event is at .767), how fast the game plays it, when the crush turns into it, and when it stabs
CRT = POSES['CrushTurn'] = dict(POSES['SkewTop'])
CRT['b'] = [(0, None), (.20, (-.50, -.66, .40)), (.36, (-.62, -.50, .25)), (SC, (-.78, -.36, -.42)), (.62, (-.70, -.30, -.72)), (9, (-.70, -.30, -.72))]
CRT['bw'] = [(0, None), (.20, (-.25, -.45, .85)), (.36, (-.20, -.25, .95)), (SC, (-.08, .0, 1.)), (9, (-.04, .02, 1.))]
def crush_thrust(mech, solver, t, mirror=True):
    arm = 0 if mirror else 1; u = max(.36, TH+(t-SK2)*TS); full = 1.2; k = max(0., min(1., (t-TB[0])/(TB[1]-TB[0]))); k = k*k*(3-2*k)
    if k < 1: solver.at(solver.keys(CRT, mirror), t, mirror); was = mech.get()
    if k > 0:
        if u <= full: mech.swing('SwordThrust3_Attack', arm, u)
        else: mech.swing('SwordThrust3_Recover', arm, (u-full)/TS*.9)      # a little slower than the game's: a finisher recovers slowly
        if k < 1: mech.put(mech.blend(was, mech.get(), k))
from dualrig import flow, axis, RAD
thrust_ = crush_thrust
def crush_thrust(mech, solver, t, mirror=True):
    thrust_(mech, solver, t, mirror); lean = flow([(TB[0], 0), (SK2-.13, -3.), (SK2, 8.), (SK2+.5, 8.), (SK2+1.0, 0)], t) if t > TB[0] else 0      # the whole torso goes into the stab: it comes down onto a golem of half our size
    if lean: solver.spin(solver.lower, axis((1, 0, 0), lean*RAD))
# ---- C starts low, about where the mace hangs, and swings up from there. Same high point, same landing; only the way up is new
LOW = POSES['SpinLow'] = dict(ARC); REST = .98
def climb(t): u = max(0., min(1., (t-.10)/(PEAK-.10))); return u*u*(3-2*u)      # slow off the ground, fastest at the mech's side, flat at the top
LOW['high'] = [(0, 1.07), (.08, 1.0)]+[(round(.12+i*.03, 3), REST+(TOP-REST)*climb(.12+i*.03)) for i in range(18)]+[(t, h) for t, h in ARC['high'] if t > PEAK+.001]
LOW['level'] = [(0, 0), (.12, 1)]+[x for x in ARC['level'] if x[0] > .3]
LOW['turn'] = [(0, 0), (.06, 0), (.20, -14), (.34, -42), (.50, -86)]+[x for x in ARC['turn'] if x[0] > .6]
LOW['b'] = [(0, None), (.12, (-.40, -.86, .52)), (.24, (-.38, -.74, .72)), (.38, (-.36, -.28, .90))]+[x for x in ARC['b'] if x[0] > .45]
LOW['bw'] = [(0, None), (.12, (-.16, -.90, .42)), (.24, (-.14, -.72, .70)), (.38, (-.12, -.30, .92))]+[x for x in ARC['bw'] if x[0] > .45]
LOW['body'] = [(0, (8, 18, 0)), (.16, (17, 24, -6)), (.30, (13, 28, -6))]+[x for x in ARC['body'] if x[0] > .45]      # it bends down to the mace, then the swing pulls the torso up
LOW['gap'] = [(0, 0), (.10, 0), (.30, .35)]+[x for x in ARC['gap'] if x[0] > .45]
LOW['turn'] = [(0, 0), (.10, -7), (.20, -21), (.34, -50), (.50, -94)]+[x for x in ARC['turn'] if x[0] > .6]      # no stop before the spin: it is already turning while the mace is still low
LOW['b'] = [(0, None), (.20, (-.40, -.80, .62)), (.34, (-.38, -.42, .86))]+[x for x in ARC['b'] if x[0] > .45]
LOW['bw'] = [(0, None), (.20, (-.16, -.80, .60)), (.34, (-.14, -.42, .90))]+[x for x in ARC['bw'] if x[0] > .45]
LOW['loose'] = [(0, 0), (.08, 0), (.40, 1)]+[x for x in ARC['loose'] if x[0] > .5]
# ---- C with more time going up and down, less at the top. The height is a hill: a steady climb, one short high point, then straight down
HILL = POSES['SpinHill'] = dict(LOW); PK = .80      # the high point, on the spin's old clock; stretched below
def hill(t):
    if t < PK:
        u = max(0., (t-.08)/(PK-.08)); a, b = .16, .14; full = 1-a/2-b/2      # speeds up over the first sixth, climbs steadily, rounds off only at the very end
        s = u*u/(2*a) if u < a else u-a/2 if u < 1-b else full-(1-u)**2/(2*b); return REST+(TOP-REST)*s/full
    return .30+(TOP-.30)*(1-((t-PK)/(HB-PK))**1.75)
HILL['high'] = [(0, 1.07), (.08, 1.0)]+[(round(.11+i*.03, 3), hill(.11+i*.03)) for i in range(33) if .11+i*.03 < HB-.005]+[(HB, .30), (HB+.05, -.95), (9, -.95)]
def raise_(t): return max(0., (hill(t)-1.6)/(TOP-1.6))      # the arm goes up and down with the mace
HILL['b'] = [x for x in LOW['b'] if x[0] < .3]+[(t, (x, -.62+1.04*raise_(t), z)) for t, x, z in ((.36, -.37, .88), (.50, -.30, .95), (.66, -.44, .88), (.80, -.55, .82), (.92, -.58, .78))]+[(1.01, (-.50, -.16, .82))]+[x for x in LOW['b'] if x[0] > 1.05]
HILL['bw'] = [x for x in LOW['bw'] if x[0] < .3]+[(t, (x, -.60+.92*raise_(t), z)) for t, x, z in ((.36, -.13, .92), (.50, -.05, .97), (.66, -.18, .96), (.80, -.32, .92), (.92, -.40, .88))]+[(1.01, (-.42, -.24, .82))]+[x for x in LOW['bw'] if x[0] > 1.05]
HILL['level'] = [(0, 0), (.08, 0), (.32, 1)]+[x for x in HILL['level'] if x[0] > .4]
retime(HILL, [(0, 0), (.08, .08), (PK, PK+.08), (HB, HB+.08), (9, 9.08)]); HILL.update(hits=(HB+.08,), end=LOW['end']+.08)      # the climb gets .08 s more; the fall and everything after the slam keep their speed
# ---- the first four hits of two swords are the one-handed sword's own slashes 1 and 2, done with both hands
# (when, frame of the clip) around the hit; the clips run at about the game's speed (1.2) through the strike itself
FRAMES = {'SwordSlash1_Attack': [(-.46, 3), (-.20, 14), (-.12, 18), (0, 22.6), (.05, 24.6), (.22, 28), (.55, 33)], 'SwordSlash2_Attack': [(-.46, 2), (-.20, 11), (-.12, 15.5), (0, 20.2), (.05, 22.6), (.22, 27), (.55, 31)]}
STRING = [(.46, 1, 'SwordSlash1_Attack'), (.84, 0, 'SwordSlash1_Attack'), (1.38, 1, 'SwordSlash2_Attack'), (1.76, 0, 'SwordSlash2_Attack')]      # hit time, arm (1 = right), clip
FLOWING = [(.46, 1, 'SwordSlash1_Attack'), (.84, 0, 'SwordSlash1_Attack'), (1.24, 0, 'SwordSlash2_Attack'), (1.62, 1, 'SwordSlash2_Attack')]
from dualrig import *
def string(mech, solver, t, hits):
    def one(i): h, arm, clip = hits[i]; mech.swing(clip, arm, flow([(a, float(f)) for a, f in FRAMES[clip]], t-h)/30)
    i = 0
    while i < len(hits)-1 and t > hits[i][0]+.07: i += 1
    one(i)
    if i:      # the end of one slash runs into the wind-up of the next: the same turn of the torso carries both
        a, b = hits[i-1][0]+.07, hits[i][0]-.13; k = max(0., min(1., (t-a)/(b-a)))
        if k < 1: to = mech.get(); one(i-1); mech.put(mech.blend(mech.get(), to, k*k*(3-2*k)))
    yaw, lean = [(0, 0)], [(0, 0)]      # more than the one-handed swing: further back before each hit, further through after it
    for h, arm, clip in hits:
        s = (1 if arm else -1)*(1 if '1' in clip else -1); up = '2' in clip
        if len(yaw) > 1 and h-last > .45: lean += [((last+h)/2-.05, -20)]      # the one place where the torso turns all the way back: it rises a little, so the blades clear the floor
        yaw += [(h-.14, -13*s), (h+.07, 13*s)]; lean += [(h-.14, 5 if up else -9), (h+.07, -9 if up else 8)]; last = h
    solver.spin(solver.lower, qmul(axis((0, 1, 0), flow(yaw, t)*RAD), axis((1, 0, 0), flow(lean, t)*RAD)))
    for (h0, *_), (h1, *_) in zip(hits, hits[1:]):      # there the arms swing out wide as well: the blades would drag through the floor
        if h1-h0 > .45 and h0+.10 < t < h1-.14:
            out = 34*math.sin(math.pi*(t-h0-.10)/(h1-h0-.24)); face = turn(mech.torso.by['TorsoUpper'].world()[1], (0, 0, 1)); face = norm((face[0], 0, face[2]))
            for n, s in (('.L', 1), ('.R', -1)): solver.spin(mech.torso.by['Shoulder'+n], axis(face, out*s*RAD))
# ---- swings and a thrust that flow into each other: left swing, right thrust, left swing back, right swing back, then the cross cut
# One line of the torso runs through all four hits: each hit ends turned the way the next one winds up. The thrust turns less than the one-handed one, so the pull back is short.
FRAMES['SwordThrust3_Attack'] = [(-.40, 8), (-.22, 14), (-.10, 19.5), (-.04, 22), (0, 23.7), (.07, 25), (.30, 30)]
MIX = [(.46, 0, 'SwordSlash1_Attack'), (.86, 1, 'SwordThrust3_Attack'), (1.32, 0, 'SwordSlash2_Attack'), (1.70, 1, 'SwordSlash2_Attack')]
M1_, M2_, M3_, M4_ = [h for h, *_ in MIX]
MYAW = [(0, 0), (.24, 52), (.33, 50), (M1_, -8), (M1_+.09, -58), (M2_-.14, -66), (M2_, 14), (M2_+.08, 30), (M2_+.16, 24), (M3_-.13, -62), (M3_, -4), (M3_+.10, 58), (M4_-.13, 72), (M4_, 6), (M4_+.10, -58), (M4_+.30, -62)]
MLEAN = [(0, 0), (.28, -9), (M1_+.07, 8), (M2_-.16, -4), (M2_-.04, -3), (M2_+.06, 8), (M2_+.14, 8), (M3_-.13, 3), (M3_+.09, -9), (M4_-.13, 3), (M4_+.09, -10), (M4_+.30, -8)]
GUARD = [(0, 0), (M1_+.10, 0), (M2_-.10, 1), (M3_-.15, 1), (M3_-.03, 0), (9, 0)]       # the left blade waits low at the right hip, as in a sheath, and is drawn up from there
def upto(keys, end, drift=1.):       # the line of a string that ends at `end`: it stays there, and sinks a little back
    out = [k for k in keys if k[0] <= end+1e-6]; v = out[-1][1]; return out+[(end+.9, v*drift)]
def mixed(mech, solver, t, hits):
    many = len(hits); last = hits[-1][0]; stay = many < len(MIX)
    myaw, mlean = (upto(MYAW, last+.105, .93), upto(MLEAN, last+.125, .8)) if stay else (MYAW, MLEAN); guard = [k for k in GUARD if k[0] <= last+.101] or [(0, 0)]
    # when each part of the body leaves one hit for the next: the torso and the free arm go first, the arm that just hit follows through
    def pose_(i): h, arm, clip = hits[i]; mech.swing(clip, arm, flow([(a, float(f)) for a, f in FRAMES[clip]], t-h)/30); return mech.get()
    part = mech.parts.index(mech.torso); names = [n and n.name for n in mech.torso.nodes]
    def side_of(n): return None if n is None else 0 if n.endswith('.L') and 'Head' not in n else 1 if n.endswith('.R') and 'Head' not in n else 2
    out = pose_(0)
    for i in range(1, len(hits)):
        a, b = hits[i-1][0], hits[i][0]
        if t < a: break
        nxt = pose_(i); k_ = lambda x, y: (lambda k: k*k*(3-2*k))(max(0., min(1., (t-x)/(y-x))))
        late, soon = k_(a+.09, b-.10), k_(a+.02, b-.13); full = Mech.blend(out, nxt, soon); slow = Mech.blend(out, nxt, late); q = []
        for n, f, s in zip(names, full[part], slow[part]): q.append(s if side_of(n) == hits[i-1][1] else f)
        full[part] = q; out = full
    mech.put(out)
    up = mech.torso.by['TorsoUpper']; face = turn(up.world()[1], (0, 0, 1)); now = math.atan2(face[0], face[2]); want = flow(myaw, t)*RAD
    solver.spin(solver.lower, qmul(axis((0, 1, 0), want-now), axis((1, 0, 0), flow(mlean, t)*RAD)))
    # the thrusting arm keeps pointing at the enemy although the torso turns less than in the clip
    w = max(0., 1-abs(t-M2_-.05)/.13); w = w*w*(3-2*w)
    if many == 2 and t > M2_+.05: w = 1.
    if w and many > 1: solver.spin(mech.torso.by['Shoulder.R'], axis((0, 1, 0), flow([(M2_-.08, 0), (M2_, 14*RAD), (M2_+.08, 28*RAD), (M2_+.2, 28*RAD)], t)*w))
    g = flow(guard, t)
    if g > 0:
        yaw = axis((0, 1, 0), want); sh, uarm, hand, fr, to = solver.arm[0]; keep = [(n, n.r) for n in (sh, uarm, hand)]; d = lambda a, b: norm(sub(b.at(), a.at()))
        arm_, blade = turn(yaw, norm((-.42, -.86, .42))), turn(yaw, norm((-.86, -.36, -.06)))
        solver.spin(sh, slerp(ONE, between(d(sh, hand), arm_), .55))
        for _ in range(6): r = size(sub(hand.at(), sh.at())); solver.spin(uarm, between(d(uarm, hand), norm(sub(add(sh.at(), mul(arm_, r)), uarm.at()))))
        solver.spin(hand, between(d(fr, to), blade))
        for n, r in keep: n.r = slerp(r, n.r, g)
# ---- C in a bigger arc. The height is half a sine wave over the way the mace travels round the mech: low where it hangs, one high round top behind the mech, down into the floor
HUMP = POSES['SpinHump'] = dict(LOW); TOP5, SKEW = 5.1, 1.42
def hump(t):
    s = min(1., max(0., flow(LOW['turn'], t)/-340.))**SKEW
    return 1.20+(.30-1.20)*s+(TOP5-.75)*math.sin(math.pi*s)
HUMP['high'] = [(0, 1.07), (.05, 1.12)]+[(round(.10+i*.025, 3), hump(.10+i*.025)) for i in range(40) if .10+i*.025 < HB-.005]+[(HB, .30), (HB+.05, -.95), (9, -.95)]
HUMP['level'] = [(0, 0), (.02, 0), (.12, 1)]+[x for x in ARC['level'] if x[0] > .4]
def raise5(t): return max(0., (hump(t)-1.5)/(TOP5-1.5))
HUMP['b'] = [(0, None), (.12, (-.44, -.86, .30))]+[(t, (x, -.66+1.36*raise5(t), z)) for t, x, z in ((.24, -.46, .52), (.36, -.44, .74), (.50, -.36, .90), (.62, -.42, .86), (.74, -.50, .80), (.84, -.54, .76), (.94, -.52, .80), (1.02, -.44, .86))]+[x for x in LOW['b'] if x[0] > 1.05]
HUMP['bw'] = [(0, None), (.12, (-.22, -.90, .28))]+[(t, (x, -.62+1.30*raise5(t), z)) for t, x, z in ((.24, -.26, .54), (.36, -.22, .76), (.50, -.10, .93), (.62, -.16, .94), (.74, -.28, .90), (.84, -.36, .86), (.94, -.40, .86), (1.02, -.38, .86))]+[x for x in LOW['bw'] if x[0] > 1.05]
HUMP['body'] = [(0, (8, 18, 0)), (.14, (16, 22, -5)), (.30, (6, 28, -6)), (.50, (-8, 30, -4)), (.74, (-17, 30, 0)), (.92, (-6, 30, 6))]+[x for x in ARC['body'] if x[0] > 1.05]      # it bends down to the mace, leans back under the high point and then throws itself down after it
HUMP['gap'] = [(0, 0), (.08, 0), (.24, .30), (.50, .85), (.74, 1.45), (.92, 1.55), (HB, 1.20)]+[x for x in ARC['gap'] if x[0] > HB+.001]
retime(HUMP, [(0, 0), (.08, .08), (.74, .82), (HB, HB+.08), (9, 9.08)]); HUMP.update(hits=(HB+.08,), end=LOW['end']+.08)

# ---- no snap back to neutral. A swing keeps its end pose for HOLD seconds, then takes BACK seconds to go back; a click at any moment starts the next swing from where the body is
HOLD, BACK = .45, .75
BEGIN = [0, M1_+.08, M2_+.10, M3_+.08, M4_+.20]                     # where on the string each step starts
HITS_ = [M1_, M2_, M3_, M4_, M4_+.20+CC]
LAND = [h-b for h, b in zip(HITS_, BEGIN)]                          # seconds from the click to the hit
SET = [.12, .12, .12, .12]                                          # after the hit: the swing has run out, the hold begins. From here on a click can start the next one
def one_step(mech, solver, i, u):
    '''step i, u seconds after its click, without a next click'''
    if i == 4: solver.at(solver.keys(POSES['CrossTop'], False), u, False); return
    mixed(mech, solver, BEGIN[i]+u, MIX[:i+1]); k = (u-LAND[i]-SET[i]-HOLD)/BACK
    if k > 0:
        a = mech.get(); mech.idle(0); k = min(1, k); mech.put(mech.blend(a, mech.get(), k*k*k*(k*(k*6-15)+10)))      # starts and ends softly
def clicked(mech, solver, t, plan):
    '''plan: (when, step) of every click that starts a swing'''
    mech.idle(0)
    for j, (at, i) in enumerate(plan):
        if t < at: break
        was = mech.get(); one_step(mech, solver, i, t-at); late = i and at-plan[j-1][0]-LAND[plan[j-1][1]]-SET[0] > .05
        k = min(1, (t-at)/(.14 if i == 0 else .16 if i == 4 else .20 if late else .10))
        if k < 1: mech.put(mech.blend(was, mech.get(), k*k*(3-2*k)))
def plan_of(waits):
    '''waits: for each step (step, seconds between the end of the swing before it and its click)'''
    out = []; t = 0
    for j, (i, w) in enumerate(waits):
        if j: p = waits[j-1][0]; t += (BEGIN[i]-BEGIN[p] if i == p+1 and not w else LAND[p]+SET[p]+w)
        out.append((round(t, 4), i))
    return out
HALF = HOLD+BACK/2
FASTC = plan_of([(0, 0), (1, 0), (2, 0), (3, 0), (4, 0)]); LATEC = plan_of([(0, 0), (1, HALF), (2, .25), (3, HALF), (4, HALF)]); STOPC = plan_of([(0, 0), (0, HOLD+BACK+.35), (1, 0)])

# ---- fast clicks without the twitching. The body turned back 7 times in 2 s, 120 degrees each time, because every hit wound the torso up again.
# Now the body has one slow line through the string and turns back only where a hit needs it: the thrust and the left swing back are one long turn. The arms do the rest: each has almost a second between its own hits
MIX_OLD = [h for h, *_ in MIX]
HITS4 = [.46, .92, 1.40, 1.86]; ARMS4 = [0, 1, 0, 1]
YAW = [(0, 0), (.25, 48), (.32, 46), (.46, -6), (.60, -44), (.71, -50), (.92, 4), (1.06, 20), (1.22, 27), (1.40, 41), (1.56, 60), (1.66, 62), (1.86, 6), (2.00, -42), (2.12, -48)]
PITCH = [(0, 10), (.28, -6), (.48, 22), (.66, 33), (.92, 36), (1.08, 31), (1.44, 6), (1.66, 6), (1.86, 1), (2.04, -7)]      # it bows into the first two hits and rises through the other two
ROLL = [(0, 0), (.46, -3), (.64, -10), (.92, -2), (1.20, 6), (1.50, 12), (1.66, 11), (1.86, 1), (2.04, -8)]
SHEATH = [(0, 0), (.62, 0), (.82, 1), (1.23, 1), (1.33, 0), (9, 0)]
DRAWN = [(0, 0), (1.00, 0), (1.22, 1), (1.36, 1), (1.68, 0), (9, 0)]      # after the thrust the right arm draws back beside the shoulder, the blade still pointing ahead: the left one passes below it
DRAW_A, DRAW_B = (-.9, -.15, .15), (0, .2, 1)
def sm(x, a, b): k = max(0., min(1., (x-a)/(b-a))); return k*k*(3-2*k)
def ypr(y, p, r): return qmul(qmul(axis((0, 1, 0), y*RAD), axis((1, 0, 0), p*RAD)), axis((0, 0, 1), r*RAD))
TURNED = {}
def was_turned(mech, solver, i, d):      # how the chest stood around hit i in the mix of swings and a thrust above, whose cuts are the ones to keep
    if id(mech) not in TURNED:
        keep = mech.get(); T = TURNED[id(mech)] = {}
        for j in range(4):
            for k in range(-13, 11):
                mech.idle(0); mixed(mech, solver, MIX_OLD[j]+k/100, MIX); q = mech.torso.by['TorsoUpper'].world()[1]
                T[j, k] = qmul(axis((0, 1, 0), 14*RAD), q) if j == 1 else q
                if j == 0: T[9, k] = (q[0], -q[1], -q[2], q[3])      # the first swing seen in a mirror: the right swing of the all-swing string
        mech.put(keep)
    d = max(-.13, min(.0999, d))*100; k = math.floor(d); T = TURNED[id(mech)]; i = 9 if i == 1 and WAY["mix"] is SWINGS["mix"] else i; return slerp(T[i, k], T[i, min(10, k+1)], d-k)
THRUST = dict(hip=((-.42, -.86, .42), (-.86, -.36, -.06)), draw=(DRAW_A, DRAW_B), mix=MIX, yaw=YAW, drawn=DRAWN, right=(1.22, 1.34)); WAY = THRUST
# A swing instead of the thrust. Right swing and left swing back both turn the body to its left, so they share one long turn as the thrust did
SWINGS = dict(hip=((-.30, -.90, .10), (-.75, -.50, -.45)), mix=[MIX[0], (MIX[1][0], 1, 'SwordSlash1_Attack'), MIX[2], MIX[3]], draw=((.30, -.20, .90), (.70, .60, -.20)), drawn=[(0, 0), (1.00, 0), (1.20, 1), (1.69, 1), (1.79, 0), (9, 0)], right=(1.30, 1.46),      # the left blade waits at the right hip, the right one comes up in front of the left shoulder, so the left one passes below it
    yaw=[(0, 0), (.25, 48), (.32, 46), (.46, -6), (.60, -44), (.71, -50), (.92, 2), (1.07, 27), (1.22, 33), (1.40, 45), (1.56, 60), (1.66, 62), (1.86, 6), (2.00, -42), (2.12, -48)])
def heavy(mech, solver, t, sink=0., more=0., nod=0.):
    part = mech.parts.index(mech.torso); names = [n.name if n else '' for n in mech.torso.nodes]
    def own(i, tau=None):       # both arms as swing i has them, tau seconds from its hit
        c = WAY['mix'][i][2]; mech.swing(c, MIX[i][1], flow([(a, float(f)) for a, f in FRAMES[c]], t-HITS4[i] if tau is None else tau)/30); return mech.get()[part]
    a0, a1, a2, a3 = [own(i) for i in range(4)]
    mix = lambda p, q, k: Mech.blend([p], [q], k)[0]
    left = mix(a0, a2, sm(t, .80, 1.02)); right = mix(mix(a0, a1, sm(t, .40, .70)), a3, sm(t, *WAY['right']))
    mech.idle(0); body = mech.torso.get(); mech.torso.put([left[k] if n.endswith('.L') else right[k] if n.endswith('.R') else body[k] for k, n in enumerate(names)])
    yaw = flow(WAY['yaw'], t)*(1-.07*sink)+more; want = ypr(yaw, flow(PITCH, t)+2.5*sink+nod, flow(ROLL, t)); up = mech.torso.by['TorsoUpper']
    if WAY.get('waist'): solver.spin(solver.lower, axis((0, 1, 0), yaw*WAY['waist']*RAD))      # the waist takes more of the turn, so the whole torso goes round and not only the chest
    solver.spin(solver.lower, slerp(ONE, qmul(want, qinv(up.world()[1])), .5)); solver.spin(up, qmul(want, qinv(up.world()[1])))      # half of the turn in the waist, half in the chest
    # where a blade hits, the arm makes up for what the body no longer turns: the cut goes through the enemy as before
    for i, (h, arm) in enumerate(zip(HITS4, ARMS4)):
        w = sm(t, h-.24, h-.06)*(1-sm(t, h+.06, h+.30))
        if w: solver.spin(mech.torso.by['Shoulder'+('.L', '.R')[arm]], slerp(ONE, qmul(was_turned(mech, solver, i, t-h), qinv(want)), w))
    for i, keys, arm_, blade in ((0, SHEATH, *WAY['hip']), (1, WAY['drawn'], *WAY['draw'])):
        g = flow(keys, t)
        if g <= 0: continue
        turn_ = axis((0, 1, 0), yaw*RAD); sh, uarm, hand, fr, to = solver.arm[i]; keep = [(n, n.r) for n in (sh, uarm, hand)]; d = lambda a, b: norm(sub(b.at(), a.at())); arm_, blade = turn(turn_, norm(arm_)), turn(turn_, norm(blade))
        solver.spin(sh, slerp(ONE, between(d(sh, hand), arm_), .55))
        for _ in range(6): r = size(sub(hand.at(), sh.at())); solver.spin(uarm, between(d(uarm, hand), norm(sub(add(sh.at(), mul(arm_, r)), uarm.at()))))
        solver.spin(hand, between(d(fr, to), blade))
        for n, r in keep: n.r = slerp(r, n.r, g)
    w = solver.neck.world()[1]; solver.spin(solver.neck, qmul(slerp(solver.look, w, .35), qinv(w)))      # it keeps its eyes on the enemy
BEGIN = [0, .54, 1.00, 1.48, 2.06]; HITS_ = HITS4+[2.06+CC]; LAND = [h-b for h, b in zip(HITS_, BEGIN)]
def one_step(mech, solver, i, u):
    if i == 4: solver.at(solver.keys(POSES['CrossTop'], False), u, False); return
    v = u-LAND[i]-.06; t = BEGIN[i]+u if v < 0 else HITS4[i]+.06+.11*(1-math.exp(-v/.11))       # the swing runs out softly into the pose that stays
    heavy(mech, solver, t, sm(v, .1, .6)); k = (u-LAND[i]-SET[i]-HOLD)/BACK
    if k > 0: a = mech.get(); mech.idle(0); k = min(1, k); mech.put(mech.blend(a, mech.get(), k*k*k*(k*(k*6-15)+10)))
def clicked(mech, solver, t, plan):
    mech.idle(0)
    for j, (at, i) in enumerate(plan):
        if t < at: break
        was = mech.get(); one_step(mech, solver, i, t-at); late = i and at-plan[j-1][0]-LAND[plan[j-1][1]]-SET[0] > .08
        k = min(1, (t-at)/(.14 if i == 0 else .34 if i == 4 else .31 if late else .14))
        if k < 1: mech.put(mech.blend(was, mech.get(), k*k*(3-2*k)))
FASTC = plan_of([(0, 0), (1, 0), (2, 0), (3, 0), (4, 0)]); LATEC = plan_of([(0, 0), (1, HALF), (2, .25), (3, HALF), (4, HALF)]); STOPC = plan_of([(0, 0), (0, HOLD+BACK+.35), (1, 0)])
"""end"""

# ---- uneven timing, for weight. The body keeps its few turns; time does the rest: a slow heavy wind-up, a strike that speeds up into the enemy, a dead stop, then the next one
# wind0/wind: seconds of wind-up (first swing, the others). strike: from the wound-up pose through the enemy. stop: seconds after the hit until the next can start. coil/kick: degrees the body winds further / is thrown on by the hit
PUNCH = {'a little': dict(wind0=.31, wind=.24, strike=.15, p=1.4, stop=.13, coil=5, kick=4, hold=.05, shake=1.15),
         'clearly': dict(wind0=.36, wind=.31, strike=.125, p=1.6, stop=.20, coil=11, kick=8, hold=.08, shake=1.4)}
FROM = [0, .59, 1.05, 1.53]; TOP = [.30, .72, 1.20, 1.66]; OVER = .03      # on the string's own clock: where a swing starts, where it is wound up, how far past the hit it still runs at full speed
TURN = [-1, 1, 1, -1]; COIL = [1, 1, 0, 1]; NOD = [1, 1, -.5, -.6]; LOAD = [-.5, -.5, 1.2, 1.2]      # the first two lean back before they come down, the two rising ones bow down into it first
class Plan(list): pass
def punchy(name, steps, way=THRUST):
    P = PUNCH[name]; f = [(h-a)/(h+OVER-a) for h, a in zip(HITS4, TOP)]
    land = [(P['wind'] if i else P['wind0'])+P['strike']*f[i]**(1/P['p']) for i in range(4)]+[CC]
    out = Plan(); t = 0
    for j, i in enumerate(steps):
        if j: t += land[steps[j-1]]+P['stop']+(.05 if i == 4 else 0)
        out.append((round(t, 4), i))
    out.P, out.land, out.way = P, land, way; return out
def punch_step(mech, solver, i, u, plan):
    global WAY
    P = plan.P; WAY = plan.way
    if i == 4: solver.at(solver.keys(POSES['CrossTop'], False), u, False); return
    w = P['wind'] if i else P['wind0']; a, b, end = FROM[i], TOP[i], HITS4[i]+OVER; q = u-plan.land[i]
    if u < w: x = u/w; t = a+(b-a)*(.92*sm(x, 0, .8)+.08*x)                       # wound up early, then it only creeps
    elif u < w+P['strike']: t = b+(end-b)*((u-w)/P['strike'])**P['p']              # faster and faster into the enemy
    else: v = P['p']*(end-b)/P['strike']; t = end+.10*(1-math.exp(-(u-w-P['strike'])*v/.10))   # and stopped dead
    coil = P['coil']*sm(u, 0, w*.9)*(1-sm(u, w, plan.land[i])); kick = P['kick']*sm(q, -.01, .05)*math.exp(-max(0, q-.05)/.13)
    heavy(mech, solver, t, sm(q, .15, .7), TURN[i]*(kick-COIL[i]*coil), NOD[i]*kick+LOAD[i]*coil)
    k = (q-SET[i]-HOLD)/BACK
    if k > 0: a = mech.get(); mech.idle(0); k = min(1, k); mech.put(mech.blend(a, mech.get(), k*k*k*(k*(k*6-15)+10)))
def clicked(mech, solver, t, plan):
    P = getattr(plan, 'P', None); step = (lambda i, u: punch_step(mech, solver, i, u, plan)) if P else lambda i, u: one_step(mech, solver, i, u)
    land = plan.land if P else LAND; mech.idle(0)
    for j, (at, i) in enumerate(plan):
        if t < at: break
        was = mech.get(); step(i, t-at); late = i and at-plan[j-1][0]-land[plan[j-1][1]]-(P['stop'] if P else SET[0]) > .08
        k = min(1, (t-at)/(.14 if i == 0 else .34 if i == 4 else .31 if late else .14))
        if k < 1: mech.put(mech.blend(was, mech.get(), k*k*(3-2*k)))
PUNCHA, PUNCHB = punchy('a little', range(5)), punchy('clearly', range(5))

# ---- big bonk C with a shoulder that leads the mace. The path of the mace stays the same; shoulder, arm and lean follow it
E9 = HUMP['hits'][-1]
DRIVE = POSES['SpinDrive'] = dict(HUMP); DRIVE['drive'] = dict(like=HUMP, until=HUMP['end'],
    w=[(0, 0), (.12, 1), (E9+HOME-.18, 1), (E9+HOME, 0)], lead=[(0, .02), (.3, .035), (E9-.12, .035), (E9, 0)],
    body=[(0, (0, 0, 0)), (.16, (0, 0, 5)), (.45, (0, 0, -3)), (.82, (-3, 0, -17)), (.90, (-2, 0, -16)), (E9-.05, (5, 0, 9)), (E9+.04, (6, 0, 11)), (E9+.5, (2, 0, 4)), (9, (0, 0, 0))],      # the shoulder dips to the mace, is lifted highest under its high point and thrown down ahead of it
    chest=[(0, (0, 0, 0)), (.16, (0, 0, 4)), (.45, (0, 0, -3)), (.82, (0, 0, -14)), (.90, (0, 0, -13)), (E9-.05, (0, 0, 7)), (E9+.04, (0, 0, 9)), (E9+.5, (0, 0, 3)), (9, (0, 0, 0))])

SWINGA, SWINGB = punchy('a little', range(5), SWINGS), punchy('clearly', range(5), SWINGS)

# ---- both swords move together on every hit: a sweep to the left, a sweep back to the right, then the cross cut.
# Each hit ends where the next one is wound up. The body goes first, then the arms, then the blades, which hang back and whip through; the right blade is a moment behind the left.
T1, T2, REST2 = .62, .74, .30      # click to hit for both sweeps, and hit to the moment the next can start
G2 = T1+REST2; HT2 = G2+T2         # on one clock: the second click, the second hit
TWIN = dict(
    yaw=[(0, 0), (.34, -58), (.48, -64), (T1, 6), (T1+.10, 52), (T1+.20, 56), (G2, 54), (G2+.34, 68), (G2+.58, 72), (HT2, -4), (HT2+.10, -52), (HT2+.20, -57), (9, -57)],
    pitch=[(0, 8), (.34, -9), (.48, -11), (T1, 16), (T1+.12, 27), (T1+.24, 25), (G2+.36, 32), (G2+.58, 33), (HT2, 12), (HT2+.12, -3), (HT2+.24, -1), (9, -1)],
    roll=[(0, 0), (.40, -9), (.48, -9), (T1, -2), (T1+.12, -12), (G2+.36, -15), (G2+.58, -15), (HT2, -3), (HT2+.12, -10), (9, -9)],
    al=[(0, None), (.36, -30), (.48, -32), (T1, 6), (T1+.10, 44), (T1+.22, 48), (G2+.40, 60), (G2+.58, 62), (HT2, 12), (HT2+.10, -26), (HT2+.22, -30), (9, -30)],       # the arms, degrees to the left of where the chest faces
    ar=[(0, None), (.36, -62), (.48, -66), (T1, -12), (T1+.10, 26), (T1+.22, 30), (G2+.40, 32), (G2+.58, 33), (HT2, -8), (HT2+.10, -46), (HT2+.22, -52), (9, -52)],
    el=[(0, None), (.36, 14), (.48, 16), (T1, -22), (T1+.10, -32), (G2+.40, -35), (G2+.58, -35), (HT2, -20), (HT2+.10, 20), (9, 17)],        # how far up the left arm points
    er=[(0, None), (.36, -10), (.48, -8), (T1, -40), (T1+.10, -48), (G2+.40, -52), (G2+.58, -52), (HT2, -34), (HT2+.10, -4), (9, -7)],
    wl=[(0, 0), (.36, -46), (.50, -58), (T1, -10), (T1+.09, 40), (T1+.24, 34), (G2+.40, 46), (G2+.60, 56), (HT2, 10), (HT2+.09, -42), (HT2+.24, -35), (9, -35)],       # the blades, degrees ahead of their arm
    wr=[(0, 0), (.36, -44), (.50, -56), (T1, -10), (T1+.09, 42), (T1+.24, 36), (G2+.40, 46), (G2+.60, 56), (HT2, 10), (HT2+.09, -40), (HT2+.24, -33), (9, -33)],
    vl=[(0, None), (.36, 34), (.50, 36), (T1, -20), (T1+.10, -24), (G2+.58, -22), (HT2, -18), (HT2+.10, 38), (9, 34)],
    vr=[(0, None), (.36, 14), (.50, 16), (T1, -28), (T1+.10, -30), (G2+.58, -30), (HT2, -26), (HT2+.10, 14), (9, 10)])
LAG = LAG_ = dict(yaw=0, pitch=0, roll=.01, al=.0, el=.0, ar=.022, er=.022, wl=.012, vl=.012, wr=.034, vr=.034)
def polar(v): v = norm(v); return math.atan2(v[0], v[2])/RAD, math.asin(max(-1, min(1, v[1])))/RAD
def ray(az, el): return (math.sin(az*RAD)*math.cos(el*RAD), math.sin(el*RAD), math.cos(az*RAD)*math.cos(el*RAD))
def twin(mech, solver, t, way=None):
    way = way or TWIN; LAG = way.get('lag', LAG_); R_ = solver.rest; (al, el), (wl, vl), (ar, er), (wr, vr) = [polar(R_[k]) for k in ('a', 'aw', 'b', 'bw')]; first = dict(al=al, el=el, vl=vl, ar=ar, er=er, vr=vr, wl=(wl-al+180) % 360-180, wr=(wr-ar+180) % 360-180)
    g = lambda k: flow([(x, first[k] if x == 0 and k in first else v) for x, v in way[k]], t-LAG[k]); yaw = g('yaw'); p = dict(R_)
    p.update(body=(g('pitch')*.6, yaw*.5, g('roll')*.6), chest=(g('pitch')*.4, yaw*.5, g('roll')*.4)); yl, yr = [flow(way['yaw'], t-LAG[k]) for k in ('al', 'ar')]
    L, R = yl+g('al'), yr+g('ar'); p.update(a=ray(L, g('el')), aw=ray(L+g('wl'), g('vl')), b=ray(R, g('er')), bw=ray(R+g('wr'), g('vr'))); solver.solve(p, False)
    w = solver.neck.world()[1]; solver.spin(solver.neck, qmul(slerp(solver.look, w, .35), qinv(w)))
def twin_step(mech, solver, i, u, plan):
    if i == 4: solver.at(solver.keys(POSES['CrossTop'], False), u, False); return
    land = plan.land[i]; stay = land+REST2-.02; twin(mech, solver, (0, G2)[i]+min(u, stay)); k = (u-land-.12-HOLD)/BACK
    if k > 0: a = mech.get(); mech.idle(0); k = min(1, k); mech.put(mech.blend(a, mech.get(), k*k*k*(k*(k*6-15)+10)))
def twins(steps):
    out = Plan(); out.land = [T1, T2, 0, 0, CC]; t = 0
    for j, i in enumerate(steps):
        if j: t += out.land[steps[j-1]]+REST2
        out.append((round(t, 4), i))
    out.P = dict(hold=.08, shake=2.0, stop=REST2); out.way = dict(mix=[(T1, 2, 'Twin'), (HT2, 2, 'Twin')]); out.step = twin_step; return out
TWINS = twins((0, 1, 4))
def clicked(mech, solver, t, plan):
    P = getattr(plan, 'P', None); f = getattr(plan, 'step', punch_step); step = (lambda i, u: f(mech, solver, i, u, plan)) if P else lambda i, u: one_step(mech, solver, i, u)
    land = plan.land if P else LAND; mech.idle(0)
    for j, (at, i) in enumerate(plan):
        if t < at: break
        was = mech.get(); step(i, t-at); late = i and at-plan[j-1][0]-land[plan[j-1][1]]-(P['stop'] if P else SET[0]) > .08
        k = min(1, (t-at)/(.14 if i == 0 else .34 if i == 4 else .31 if late else .14))
        if k < 1: mech.put(mech.blend(was, mech.get(), k*k*(3-2*k)))

# ---- double slash: one click is one turn of the body with two cuts in it. The first sword is the short one, the second rides on the same turn half a beat later and is the big one.
# On the way back the other sword goes first, so the big cut is always the arm that swings from the outside.
GAP = .15; FA, FB = .54, .54+GAP; GF = FB+REST2; FC, FD = GF+.60, GF+.60+GAP      # first cut, second cut, the second click, its two cuts
FLAM = dict(
    yaw=[(0, 0), (.30, -56), (.42, -62), (FA, -16), (FB, 20), (FB+.10, 54), (FB+.20, 57), (GF, 55), (GF+.32, 68), (GF+.48, 72), (FC, 18), (FD, -18), (FD+.10, -52), (FD+.20, -56), (9, -56)],
    pitch=[(0, 8), (.30, -8), (.42, -10), (FA, 8), (FB, 20), (FB+.12, 28), (GF, 26), (GF+.32, 32), (GF+.48, 33), (FC, 20), (FD, 5), (FD+.12, -5), (FD+.24, -2), (9, -2)],
    roll=[(0, 0), (.42, -9), (FA, -4), (FB, -4), (FB+.12, -12), (GF+.48, -15), (FC, -7), (FD, -4), (FD+.12, -10), (9, -9)],
    al=[(0, None), (.32, -30), (.42, -32), (FA, 16), (FA+.09, 60), (FB, 62), (FB+.10, 48), (GF+.48, 62), (FC, 74), (FC+.03, 74), (FD, 20), (FD+.10, -26), (FD+.22, -30), (9, -30)],
    ar=[(0, None), (.32, -62), (.42, -66), (FA, -74), (FA+.03, -74), (FB, -20), (FB+.10, 26), (FB+.22, 30), (GF+.48, 34), (FC, -16), (FC+.09, -58), (FD, -60), (FD+.10, -50), (9, -52)],
    el=[(0, None), (.32, 14), (.42, 16), (FA, -20), (FA+.10, -30), (GF+.48, -35), (FC, -35), (FD, -18), (FD+.10, 20), (9, 17)],
    er=[(0, None), (.32, 0), (.42, 3), (FA, 7), (FB, -38), (FB+.10, -48), (GF+.48, -52), (FC, -34), (FC+.10, -10), (FD, -4), (9, -6)],
    wl=[(0, 0), (.32, -46), (.44, -58), (FA, -8), (FA+.09, 40), (FB, 36), (GF+.32, 46), (GF+.50, 56), (FC, 62), (FC+.03, 62), (FD, 12), (FD+.09, -42), (FD+.24, -35), (9, -35)],
    wr=[(0, 0), (.32, -44), (.44, -56), (FA, -62), (FA+.03, -62), (FB, -10), (FB+.09, 42), (FB+.24, 36), (GF+.50, 54), (FC, 8), (FC+.09, -40), (FD, -36), (9, -33)],
    vl=[(0, None), (.32, 34), (.44, 36), (FA, -18), (FA+.10, -24), (GF+.50, -22), (FC, -22), (FD, -14), (FD+.10, 38), (9, 34)],
    vr=[(0, None), (.32, 20), (.44, 24), (FA, 30), (FB, -26), (FB+.10, -30), (GF+.50, -30), (FC, -24), (FC+.10, 8), (FD, 14), (9, 10)])
FLAM['lag'] = dict(dict.fromkeys(LAG, 0.), roll=.01, wl=.01, vl=.01, wr=.01, vr=.01)
def flam_step(mech, solver, i, u, plan):
    if i == 4: solver.at(solver.keys(POSES['CrossTop'], False), u, False); return
    land = plan.land[i]; twin(mech, solver, (0, GF)[i]+min(u, land+REST2-.02), FLAM); k = (u-land-.12-HOLD)/BACK
    if k > 0: a = mech.get(); mech.idle(0); k = min(1, k); mech.put(mech.blend(a, mech.get(), k*k*k*(k*(k*6-15)+10)))
def flams(steps):
    out = Plan(); out.land = [FB, FD-GF, 0, 0, CC]; t = 0
    for j, i in enumerate(steps):
        if j: t += out.land[steps[j-1]]+REST2
        out.append((round(t, 4), i))
    out.way = dict(mix=[None]*4); out.P = dict(hold=.08, shake=2.0, stop=REST2); out.step = flam_step; out.cuts = {0: [(FA, 0, 'Sla'), (FB, 1, 'Slash')], 1: [(FC-GF, 1, 'Sla'), (FD-GF, 0, 'Slash')]}; return out
FLAMS = flams((0, 1, 4))

# ---- arm and blade as one straight piece, thrown from the shoulder by one turn of the body; it swings on a long way after the hit.
# Click 1: a wide, flat double slash to the left. Click 2: down low, then a rising double slash that ends high. Click 3: the cross cut falls from there.
GAP2 = .16; RA, RB = .54, .54+GAP2; GR = RB+.32; RC, RD = GR+.60, GR+.60+GAP2
REAP = dict(
    yaw=[(0, 0), (.30, -58), (.44, -66), (RA, -22), (RB, 24), (RB+.13, 62), (RB+.30, 70), (GR+.32, 74), (GR+.48, 76), (RC, 34), (RD, -8), (RD+.13, -42), (RD+.30, -50), (9, -49)],
    pitch=[(0, 8), (.30, -4), (.44, -6), (RA, 6), (RB, 18), (RB+.14, 24), (GR, 25), (GR+.32, 36), (GR+.48, 38), (RC, 24), (RD, 4), (RD+.13, -12), (RD+.30, -14), (9, -13)],
    roll=[(0, 0), (.44, -8), (RA, -4), (RB, -2), (RB+.14, -10), (GR+.32, -18), (GR+.48, -19), (RC, -8), (RD, 0), (RD+.13, -6), (9, -6)],
    al=[(0, None), (.32, -34), (.44, -36), (RA, 22), (RA+.10, 72), (RB, 82), (RB+.14, 72), (RB+.30, 70), (GR+.48, 66), (RC, 80), (RC+.07, 78), (RD, 10), (RD+.13, -18), (RD+.30, -24), (9, -24)],
    ar=[(0, None), (.32, -70), (.44, -76), (RA, -84), (RA+.07, -82), (RB, -24), (RB+.13, 28), (RB+.30, 34), (GR+.48, 30), (RC, -34), (RC+.11, -72), (RD, -80), (RD+.13, -62), (9, -60)],
    el=[(0, None), (.32, 16), (.44, 19), (RA, -21), (RA+.10, -27), (RB, -25), (GR, -26), (GR+.32, -40), (GR+.48, -46), (RC, -48), (RC+.07, -47), (RD, -14), (RD+.13, 50), (RD+.30, 60), (9, 58)],
    er=[(0, None), (.32, 12), (.44, 16), (RA, 20), (RA+.07, 18), (RB, -31), (RB+.13, -35), (GR, -34), (GR+.32, -42), (GR+.48, -46), (RC, -14), (RC+.11, 34), (RD, 44), (RD+.30, 48), (9, 46)],
    wl=[(0, 0), (.44, -14), (RA, -2), (RA+.10, 14), (RB, 10), (GR+.48, 16), (RC, 18), (RD, 2), (RD+.13, -14), (9, -10)],
    wr=[(0, 0), (.44, -14), (RA, -16), (RB, -2), (RB+.13, 14), (GR+.48, 16), (RC, 2), (RC+.11, -14), (RD, -10), (9, -8)])
REAP['vl'], REAP['vr'] = [[(0, None)]+[(t+.012, v) for t, v in REAP[k][1:]] for k in ('el', 'er')]
REAP['lag'] = dict(dict.fromkeys(LAG_, 0.), roll=.01, wl=.01, wr=.01)
def reap_step(mech, solver, i, u, plan):
    if i == 4: solver.at(solver.keys(POSES['CrossTop'], False), u, False); return
    land = plan.land[i]; twin(mech, solver, (0, GR)[i]+min(u, land+.30), REAP); k = (u-land-.14-HOLD)/BACK
    if k > 0: a = mech.get(); mech.idle(0); k = min(1, k); mech.put(mech.blend(a, mech.get(), k*k*k*(k*(k*6-15)+10)))
def reaps(steps):
    out = Plan(); out.land = [RB, RD-GR, 0, 0, CC]; t = 0
    for j, i in enumerate(steps):
        if j: t += out.land[steps[j-1]]+.32
        out.append((round(t, 4), i))
    out.way = dict(mix=[None]*4); out.P = dict(hold=.08, shake=2.0, stop=.32); out.step = reap_step; out.long = True
    out.cuts = {0: [(RA, 0, 'Sla'), (RB, 1, 'Slash')], 1: [(RC-GR, 1, 'Sla'), (RD-GR, 0, 'Slash')]}; return out
REAPS = reaps((0, 1, 4))

# ---- left, right, left, right from different angles. The arms take turns; every cut is its own line on the screen: flat, high right to low left, straight up, over the top to low right, then the cross.
# Still two cuts per click and one turn of the body per click (left on the first, right on the second), because it was the turning back at every hit that twitched.
# The trunk throws the arms: about 175 degrees of turn a click, it dips into the chops and rears up with the rising cut. Bigger turns, not more of them.
FP = .18; QA, QB = .60, .60+FP; GQ = QB+.36; QC, QD = GQ+.68, GQ+.68+FP
FAN = dict(
    yaw=[(0, 0), (.34, -78), (.50, -90), (QA, -34), (QB, 26), (QB+.13, 68), (QB+.32, 82), (GQ+.34, 92), (GQ+.52, 90), (QC, 8), (QD, -30), (QD+.13, -62), (QD+.32, -76), (9, -74)],
    pitch=[(0, 8), (.34, -6), (.50, -9), (QA, 8), (QA+.06, 10), (QB, 28), (QB+.14, 38), (GQ, 38), (GQ+.34, 45), (GQ+.52, 44), (QC, 8), (QC+.08, -12), (QD, 24), (QD+.13, 42), (QD+.32, 44), (9, 40)],
    roll=[(0, 0), (.50, 10), (QA, 4), (QB, -6), (QB+.14, -13), (GQ+.52, -16), (QC, -2), (QD, 8), (QD+.13, 14), (9, 12)],
    al=[(0, None), (.34, -22), (.50, -24), (QA, 32), (QA+.10, 72), (QB, 80), (QB+.14, 68), (GQ+.30, 50), (GQ+.52, 10), (QC, -8), (QC+.10, 10), (QD, 44), (QD+.13, 66), (9, 70)],
    ar=[(0, None), (.34, -34), (.50, -36), (QA, -50), (QA+.08, -48), (QB, -26), (QB+.13, 10), (QB+.32, 14), (GQ+.22, 4), (GQ+.52, -10), (QC, 20), (QC+.08, 38), (QD, 32), (QD+.13, -14), (QD+.32, -16), (9, -16)],
    el=[(0, None), (.34, -10), (.50, -10), (QA, -19), (QA+.10, -20), (QB, -18), (GQ, -26), (GQ+.34, -48), (GQ+.52, -54), (QC, -8), (QC+.10, 50), (QD, 56), (QD+.32, 52), (9, 50)],
    er=[(0, None), (.34, 48), (.50, 56), (QA, 62), (QA+.08, 50), (QB, -28), (QB+.13, -46), (GQ, -46), (GQ+.22, -8), (GQ+.52, 60), (QC, 74), (QC+.08, 58), (QD, -20), (QD+.13, -50), (QD+.32, -52), (9, -50)],
    wl=[(0, 0), (.50, -14), (QA, -2), (QA+.10, 12), (QB, 10), (GQ+.52, 8), (QC, 0), (9, 0)],
    wr=[(0, 0), (.50, -8), (QA, -8), (QB, -2), (QB+.13, 8), (GQ+.52, 0), (QC, 4), (QD, 0), (QD+.13, -8), (9, -6)])
FAN['vl'], FAN['vr'] = [[(0, None)]+[(t+.012, v) for t, v in FAN[k][1:]] for k in ('el', 'er')]
FAN['lag'] = REAP['lag']
def fan_step(mech, solver, i, u, plan):
    if i == 4: solver.at(solver.keys(POSES['CrossTop'], False), u, False); return
    land = plan.land[i]; twin(mech, solver, (0, GQ)[i]+min(u, land+.34), FAN); k = (u-land-.14-HOLD)/BACK
    if k > 0: a = mech.get(); mech.idle(0); k = min(1, k); mech.put(mech.blend(a, mech.get(), k*k*k*(k*(k*6-15)+10)))
def fans(steps):
    out = Plan(); out.land = [QB, QD-GQ, 0, 0, CC]; t = 0
    for j, i in enumerate(steps):
        if j: t += out.land[steps[j-1]]+.36
        out.append((round(t, 4), i))
    out.way = dict(mix=[None]*4); out.P = dict(hold=.08, shake=2.0, stop=.36); out.step = fan_step; out.long = True
    out.cuts = {0: [(QA, 0, 'Sla'), (QB, 1, 'Slash')], 1: [(QC-GQ, 0, 'Sla'), (QD-GQ, 1, 'Slash')]}; out.tilt = [0., .75, 1.45, -.95]; return out
FANS = fans((0, 1, 4))

# ---- left, right, left, right, then the cross, with the whole torso turning the way each sword cuts.
# Each arm repeats its own forward swing from All swings 1, like left and right hooks. The torso rocks right, left, right, left, and the end of one turn is the wind-up of the next: one heavy swing per hit.
# What twitched before was an extra wind-up per hit and the tipping forward and back. Here the bow stays the same all through, and the turn starts slowly, is fastest through the enemy and runs out into the next one.
BEAT = .58; H0 = .52; ROCKH = [H0+BEAT*k for k in range(4)]; RSTOP = .16; REND = .38*BEAT      # seconds between two hits, the hits, when the next click can start, when a turn has run out
ARMF = [(-.60, 9), (-.34, 12.5), (-.20, 14.5), (-.12, 18), (0, 22.6), (.05, 24.6), (.22, 28), (.55, 33)]      # the slash of All swings 1; it waits in its wind-up while the other arm hits
def rock_yaw(A):
    out = [(0, 0), (.26, .97*A), (.33, A)]; s = 1      # wound up to its left for the left swing
    for h in ROCKH:
        if h > H0: out += [(h-.44*BEAT, .90*A*s), (h-.24*BEAT, .62*A*s)]
        else: out += [(h-.10, .62*A*s)]
        out += [(h, -.02*A*s), (h+.12*BEAT, -.68*A*s), (h+.24*BEAT, -.93*A*s), (h+REND, -A*s)]; s = -s
    return out+[(9, A)]
def straighten(solver, g):
    if g <= 0: return
    for _, uarm, hand, fr, to in solver.arm:
        aim = norm(sub(to.at(), uarm.at())); d = norm(sub(hand.at(), uarm.at())); b = norm(sub(to.at(), fr.at())); blade = arc(b, aim, g)
        solver.spin(uarm, between(d, arc(d, aim, g))); solver.spin(hand, between(norm(sub(to.at(), fr.at())), blade))
def rock(mech, solver, t, way):
    global WAY
    WAY = SWINGS; part = mech.parts.index(mech.torso); names = [n.name if n else '' for n in mech.torso.nodes]; clip = 'SwordSlash1_Attack'
    def own(k): mech.swing(clip, k % 2, flow([(a, float(f)) for a, f in ARMF], t-ROCKH[k])/30); return mech.get()[part]
    def arm(k0): a, b = own(k0), own(k0+2); return Mech.blend([a], [b], sm(t, ROCKH[k0]+.24, ROCKH[k0+2]-.36))[0]      # after its hit an arm rides along, then rises into its next wind-up while the other one swings
    left, right = arm(0), arm(1); mech.idle(0); body = mech.torso.get(); mech.torso.put([left[k] if n.endswith('.L') else right[k] if n.endswith('.R') else body[k] for k, n in enumerate(names)])
    yaw, early = flow(way['yaw'], t), flow(way['yaw'], t+.03 if t > .3 else t); bow = way['bow']*sm(t, 0, .3); up = mech.torso.by['TorsoUpper']; q = lambda y: qmul(axis((0, 1, 0), y*RAD), qmul(axis((1, 0, 0), bow*RAD), axis((0, 0, 1), .10*y*RAD)))      # the shoulder that goes forward dips a little
    solver.spin(solver.lower, slerp(ONE, qmul(q(early), qinv(solver.lower.world()[1])), .5)); solver.spin(solver.lower, axis((0, 1, 0), early*.15*RAD)); solver.spin(up, qmul(q(yaw), qinv(up.world()[1])))      # the waist goes a moment before the chest and takes two thirds of the turn
    for k, h in enumerate(ROCKH):      # where a blade hits, its cut goes through the enemy the way it did in All swings 1
        w = sm(t, h-.20, h-.05)*(1-sm(t, h+.05, h+.24))
        if w: solver.spin(mech.torso.by['Shoulder'+('.L', '.R')[k % 2]], slerp(ONE, qmul(was_turned(mech, solver, k % 2, t-h), qinv(q(yaw))), w))
    # Nearly straight elbows for the first four swings. Upper arm and blade line up on the way from the shoulder to the tip, so every cut keeps its line and only the bend goes; a little of it stays, so the arm still whips
    straighten(solver, way.get('straight', 0)*sm(t, .02, .20))
    w = solver.neck.world()[1]; solver.spin(solver.neck, qmul(slerp(solver.look, w, .35), qinv(w)))
def rock_step(mech, solver, i, u, plan):
    if i == 4: solver.at(solver.keys(POSES['CrossTop'], False), u, False); return
    b = ROCKH[i-1]+RSTOP if i else 0; rock(mech, solver, min(b+u, ROCKH[i]+REND), plan.rock); k = (u-plan.land[i]-REND-HOLD)/BACK
    if k > 0: a = mech.get(); mech.idle(0); k = min(1, k); mech.put(mech.blend(a, mech.get(), k*k*k*(k*(k*6-15)+10)))
def rocks(steps, A, bow=14, straight=0):
    out = Plan(); out.land = [H0]+[BEAT-RSTOP]*3+[CC]; t = 0
    for j, i in enumerate(steps):
        if j: t += out.land[steps[j-1]]+(REND if i == 4 else RSTOP)
        out.append((round(t, 4), i))
    c = 'SwordSlash1_Attack'; out.rock = dict(yaw=rock_yaw(A), bow=bow, straight=straight); out.P = dict(hold=.06, shake=1.4, stop=RSTOP); out.way = dict(mix=[(h, k % 2, c) for k, h in enumerate(ROCKH)]); out.step = rock_step; return out
ROCKA, ROCKB = rocks(range(5), 62), rocks(range(5), 84)
ROCKS = rocks(range(5), 84, straight=.85)

# ---- flat swipes from a bent arm, below shoulder height.
# So: the elbow is bent about 90 degrees and pulled straight back beside the ribs, the sword lies level at chest height; then the arm opens into a flat swipe across the front. No arm goes above the shoulder, and the arm that isn't cutting stays tucked in. The torso turns as before.
# Directions are seen from the chest (0 = where it faces, 90 = the golem's left), for the left arm; the right one is its mirror. Seconds from its own hit: upper arm direction and height, sword direction and height
HOOK = [(-.36, 138, -28, 48, 2), (-.27, 146, -24, 55, 8), (-.18, 143, -23, 60, 9), (-.11, 114, -22, 57, 5), (-.05, 68, -23, 36, -5), (0, 30, -26, 5, -16), (.06, 8, -30, -14, -26), (.13, -3, -34, -23, -32), (.21, -7, -36, -27, -35),      # not quite flat: the cut comes in at shoulder height and leaves at the hip
    (.32, 28, -44, -12, -44), (.42, 78, -50, 6, -50), (.52, 112, -46, 26, -40), (.66, 130, -34, 42, -14)]      # the last four: down past its own side and back, sword low, out of the way of the other one
def hook_keys(k0):
    m = -1 if k0 else 1; out = []
    for h in (ROCKH[k0], ROCKH[k0+2]): out += [(h+t, (a*m, e, b*m, f)) for t, a, e, b, f in HOOK if h+t > .1]
    return ([] if not k0 else [(.22, (-84, -52, -14, -46)), (.46, (-124, -40, -36, -26))])+out
def swipe(mech, solver, t, way):
    R_ = solver.rest; p = dict(R_); Y = way['yaw']; yaw, early = flow(Y, t), flow(Y, t+.03 if t > .3 else t); bow = way['bow']*sm(t, 0, .3); e = early*.65; r = .06*yaw
    p.update(body=(bow*.6, e, r*.6), chest=(bow*.4, yaw-e, r*.4))
    for k0, a, w in ((0, 'a', 'aw'), (1, 'b', 'bw')):
        (za, ea), (zw, ew) = polar(R_[a]), polar(R_[w]); z, el, bz, bl = flow([(0, (za, ea, zw, ew))]+hook_keys(k0), t); p[a] = ray(yaw+z, el); p[w] = ray(yaw+bz, bl)
    solver.solve(p, False)
    w = solver.neck.world()[1]; solver.spin(solver.neck, qmul(slerp(solver.look, w, .35), qinv(w)))
def swipe_step(mech, solver, i, u, plan):
    if i == 4: solver.at(solver.keys(POSES['CrossTop'], False), u, False); return
    b = ROCKH[i-1]+RSTOP if i else 0; swipe(mech, solver, min(b+u, ROCKH[i]+REND), plan.rock); k = (u-plan.land[i]-REND-HOLD)/BACK
    if k > 0: a = mech.get(); mech.idle(0); k = min(1, k); mech.put(mech.blend(a, mech.get(), k*k*k*(k*(k*6-15)+10)))
def swipes(A): out = rocks(range(5), A, 12); out.step = swipe_step; out.flat = .34; return out
SWIPES = swipes(84)

# ---- two swords in four clicks: the first click has two quick cuts, the second a slower swing that leads into a spin, the third the spin's backhand, the fourth the ending.
# The spin follows the direction of the second click's swing, so the body never turns back in between.
# Click 1: two short snappy swipes, little turn. Click 2: the same left swipe, wound up longer. Click 3: the body goes on round the way that swing went, once, and the right sword comes out of it as a backhand. Click 4: the cross.
W1, W2 = .34, .62; W3 = W2+.16+.70; W4 = W3+.16+.58; WB, WE = [0, W2+.16, W3+.16], [W2+.20, W3+.26, W4+.26]      # the hits on one clock; where on it each click starts and where its swing has run out
WYAW = [(0, 0), (.16, 34), (.21, 34), (W1, -2), (W1+.06, -26), (W1+.12, -34), (W1+.16, -32), (W2, 2), (W2+.06, 24), (W2+.20, 44), (W3-.38, 92), (W3-.24, 106), (W3-.12, 72), (W3, -2), (W3+.07, -62)]      # the third hit turns further, to lead into the spin
WHELD = WYAW+[(W3+.14, -90), (W3+.26, -108), (9, -108)]                                                             # hit 3 settles
WROUND = WYAW+[(W3+.16, -100), (W3+.42, -172), (W4-.12, -262), (W4, -342), (W4+.07, -376), (W4+.26, -396), (9, -396)]      # or carries the body round: slow at first, fastest at the hit
WHOLE = [(0, 0), (W3+.07, 0), (W3+.42, -148), (W4-.12, -288), (W4, -350), (W4+.08, -360), (9, -360)]                      # how much of that the hips' joint turns; the rest is the twist of chest against hips
JAB = [(-.17, 116, -30, 44, 0), (-.11, 114, -28, 46, 2), (-.05, 70, -25, 30, -6), (0, 32, -26, 6, -14), (.05, 14, -28, -10, -20), (.11, 7, -30, -16, -24), (.24, 62, -42, 8, -26), (.36, 112, -36, 36, -12)]      # out and straight back, like a punch
def at_(h, keys): return [(h+t, tuple(v)) for t, *v in keys]
WL = at_(W1, JAB)+at_(W3, [(-.36, 138, -28, 48, 2), (-.27, 148, -24, 56, 8)]+[k for k in HOOK if -.2 < k[0] < .1]+[(.13, -10, -32, -34, -28), (.24, -20, -33, -48, -29), (.33, -8, -38, -36, -35), (.46, 60, -48, 0, -46), (.58, 108, -46, 24, -40)])+[(9, (112, -46, 26, -40))]
BACKHAND = [(-.38, 58, -40, -18, -24), (-.24, -14, -32, -88, -18), (-.14, -18, -28, -98, -17), (-.07, -8, -26, -58, -14), (0, 16, -24, 18, -10), (.06, 40, -24, 52, -8), (.13, 58, -25, 76, -9), (.26, 66, -28, 84, -14)]      # across the chest, elbow bent, then it opens the way the body turns
WR = [(.18, (96, -42, 26, -18))]+at_(W2, JAB[0:])+[(W3-.30, (124, -36, 40, -14)), (W3+.17, (126, -37, 38, -16))]+at_(W4, BACKHAND)+[(9, (66, -28, 84, -14))]
def whirl(mech, solver, t, line, sink=0, up=0, slant=0):
    R_ = solver.rest; p = dict(R_); full = lambda x: flow(WHOLE, x) if line is WROUND else 0.; T = full(t); t2 = t+.03 if t > .2 else t; yaw, early = flow(line, t)-T, flow(line, t2)-full(t2); bow = 6*sm(t, 0, .2)+6*sm(t, W2+.1, W3-.3)+(7*sm(t, W3-.12, W3+.10)-5*sm(t, W3+.2, W3+.5))+sink; e = early*.65; r = .06*yaw
    p.update(turn=T, body=(bow*.6, e, r*.6), chest=(bow*.4, yaw-e, r*.4))
    for keys, s, a, w in ((WL, 1, 'a', 'aw'), (WR, -1, 'b', 'bw')):
        (za, ea), (zw, ew) = polar(R_[a]), polar(R_[w]); z, el, bz, bl = flow([(0, (za*s, ea, zw*s, ew))]+keys, t); tip = lambda az: up-slant*math.cos((az+T)*RAD); p[a] = ray(yaw+z*s, el+tip(yaw+z*s)); p[w] = ray(yaw+bz*s, bl+tip(yaw+bz*s))      # up lifts both arms, slant tips the plane they turn in down towards the enemy
    solver.solve(p, False); look = qmul(axis((0, 1, 0), T*RAD), solver.look)
    w = solver.neck.world()[1]; solver.spin(solver.neck, qmul(slerp(look, w, .35), qinv(w)))
CROSSBY = True      # which arm leads the cross
def whirl_step(mech, solver, i, u, plan):
    if i == 4: solver.at(solver.keys(POSES['CrossTop'], CROSSBY), u, CROSSBY); return
    whirl(mech, solver, min(WB[i]+u, WE[i]), WROUND if i == 2 else WHELD); k = (WB[i]+u-WE[i]-HOLD)/BACK
    if k > 0: a = mech.get(); mech.idle(0); k = min(1, k); mech.put(mech.blend(a, mech.get(), k*k*k*(k*(k*6-15)+10)))
def whirls(steps, waits=()):
    out = Plan(); out.land = [W2, W3-WB[1], W4-WB[2], 0, CC]; t = 0
    for j, i in enumerate(steps):
        if j: t += out.land[steps[j-1]]+(.22 if i == 4 else .16)+(waits[j] if waits else 0)
        out.append((round(t, 4), i))
    out.way = dict(mix=[None]*4); out.P = dict(hold=.06, shake=1.4, stop=.16); out.step = whirl_step; out.flat = .34
    out.cuts = {0: [(W1, 0, 'Jab'), (W2, 1, 'Jab')], 1: [(W3-WB[1], 0, 'Heavy')], 2: [(W4-WB[2], 1, 'Back')]}; return out
WHIRL = whirls((0, 1, 2, 4)); WHIRLSTOP = whirls((0, 1))

# ---- another ending for two swords: one more spin that strikes with both, with extra effects on top.
# Click 4, second ending: out of the backhand it sinks and keeps creeping round (no turn back), then whips once round with both swords out low and wide. The right one lands first, the left one right behind it, then it stops dead.
WC = W4+.16; WD1, WD2 = WC+.47, WC+.57                                                                                # the click; the two hits
WTWICE = [k for k in WROUND if k[0] < W4+.2]+[(WC+.12, -396), (WC+.26, -412), (WD1, -640), (WD2, -758), (WD2+.06, -798), (WD2+.13, -808), (WD2+.30, -802), (9, -802)]
WHOLE2 = [k for k in WHOLE if k[0] < 9]+[(WC+.24, -364), (WD1, -586), (WD2, -702), (WD2+.07, -728), (WD2+.16, -734), (9, -734)]      # the hips take most of it, so the back is not wrung out at the end
SPINL = [(WC+.10, 112, -44, 40, -34), (WC+.27, 118, -48, 34, -44), (WC+.34, 114, -44, 54, -38), (WD1-.03, 92, -28, 104, -20), (WD2-.05, 62, -26, 72, -16), (WD2, 44, -26, 40, -15), (WD2+.05, 30, -28, 14, -17), (WD2+.12, 24, -31, 2, -21), (WD2+.3, 26, -33, 4, -24), (9, 26, -33, 4, -24)]      # forehand: tucked in while it goes past the enemy the first time, then it opens out, trails the arm and overtakes it at the hit
SPINR = [(WC+.10, 52, -34, 60, -20), (WC+.26, 34, -30, 14, -22), (WD1-.05, 62, -25, 46, -16), (WD1, 74, -24, 76, -14), (WD1+.06, 84, -25, 98, -15), (WD2+.06, 92, -30, 104, -22), (WD2+.3, 92, -34, 100, -27), (9, 92, -34, 100, -27)]          # backhand
def keys4(K): return [(t, tuple(v)) for t, *v in K]
WL2 = [k for k in WL if k[0] < WC]+keys4(SPINL); WR2 = [k for k in WR if k[0] < WC-.02]+keys4(SPINR)
WB.append(WC); WE.append(WD2+.30); HOLD2, BACK2 = .55, .95                                                           # it stands there longer: the heavy recovery
_whirl = whirl
def whirl2(mech, solver, t):
    global WL, WR, WHOLE, WROUND
    was = WL, WR, WHOLE, WROUND; WL, WR, WHOLE, WROUND = WL2, WR2, WHOLE2, WTWICE
    try: _whirl(mech, solver, t, WTWICE, 9*sm(t, WC, WC+.24)-3*sm(t, WC+.28, WD1)+6*sm(t, WD2-.06, WD2+.10))      # sinks into the coil and again into the stop
    finally: WL, WR, WHOLE, WROUND = was
_whirl_step = whirl_step
def whirl_step(mech, solver, i, u, plan):
    if i != 3: return _whirl_step(mech, solver, i, u, plan)
    whirl2(mech, solver, min(WB[3]+u, WE[3])); k = (WB[3]+u-WE[3]-HOLD2)/BACK2
    if k > 0: a = mech.get(); mech.idle(0); k = min(1, k); mech.put(mech.blend(a, mech.get(), k*k*k*(k*(k*6-15)+10)))
def spins(steps):
    out = whirls(steps); out.land[3] = WD2-WC; out.step = whirl_step; out.cuts[3] = [(WD1-WC, 1, 'Spin1'), (WD2-WC, 0, 'Spin2')]; out.spin = (WC+.27-WC, WD2+.10-WC); return out
TWICE = spins((0, 1, 2, 3))

# The plane of the last spin is raised a little, so that the swords are about level with the shoulders
SPINL3 = [(WC+.10, 112, -44, 40, -34), (WC+.27, 118, -40, 48, -36), (WC+.36, 110, -20, 84, -14), (WD1-.03, 92, -9, 104, -4), (WD2-.05, 62, -8, 72, -3), (WD2, 44, -8, 40, -3), (WD2+.05, 30, -10, 14, -5), (WD2+.12, 24, -14, 2, -9), (WD2+.3, 26, -20, 4, -15), (9, 26, -20, 4, -15)]
SPINR3 = [(WC+.10, 52, -30, 60, -14), (WC+.26, 34, -16, 14, -10), (WD1-.05, 62, -9, 46, -4), (WD1, 74, -8, 76, -3), (WD1+.06, 84, -9, 98, -4), (WD2+.06, 92, -13, 104, -8), (WD2+.3, 92, -20, 100, -15), (9, 92, -20, 100, -15)]
WL3 = [k for k in WL if k[0] < WC]+keys4(SPINL3); WR3 = [k for k in WR if k[0] < WC-.02]+keys4(SPINR3); SLANT = 8      # the small golems are only 1.4 m tall: the swords dip a little in front, where they hit
def whirl3(mech, solver, t):
    global WL, WR, WHOLE, WROUND
    was = WL, WR, WHOLE, WROUND; WL, WR, WHOLE, WROUND = WL3, WR3, WHOLE2, WTWICE
    try: whirl(mech, solver, t, WTWICE, 9*sm(t, WC, WC+.24)-7*sm(t, WC+.28, WD1)+6*sm(t, WD2-.02, WD2+.12), 0, SLANT*sm(t, WC+.26, WD1-.06)*(1-sm(t, WD2+.02, WD2+.2)))
    finally: WL, WR, WHOLE, WROUND = was
_step2 = whirl_step
def whirl_step(mech, solver, i, u, plan):
    if i != 3 or not getattr(plan, 'high', 0): return _step2(mech, solver, i, u, plan)
    whirl3(mech, solver, min(WB[3]+u, WE[3])); k = (WB[3]+u-WE[3]-HOLD2)/BACK2
    if k > 0: a = mech.get(); mech.idle(0); k = min(1, k); mech.put(mech.blend(a, mech.get(), k*k*k*(k*(k*6-15)+10)))
TWICEHIGH = spins((0, 1, 2, 3)); TWICEHIGH.high = 1
