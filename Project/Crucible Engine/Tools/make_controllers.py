"""make_controllers.py - writes the Crucible animation controllers for the Set 1 golem parts, weapons and enemies.

Crucible controllers point at clips by NUMBER, and the numbers change every time a model gains or loses a clip.
This script holds every controller by clip NAME, reads the .glb files in Assets/Models to find today's numbers,
and writes the .animcontroller files. Since animation plan step 1 (18 Dec 2026) it also writes each state's
clip name ("clipName"), which the engine uses before the number, so a re-export no longer needs a run of this
to keep the right clips; run it again anyway after a re-export, to keep the numbers current.
Since animation plan step 6 (21 Dec 2026) a controller may also have layers (Controller.layer: states of their own,
put on top of the base layer's pose on some bones); the torsos' shoulder recoil is one (shoulder_recoil).

    python make_controllers.py "<repo>/Project/Crucible Engine"             report only, changes nothing
    python make_controllers.py "<repo>/Project/Crucible Engine" --apply     write the controllers

Naming: Assets/Animation/Set1/AC_<model file name>.animcontroller, so AC_LEGS_Biped drives LEGS_Biped.glb.
It never touches a controller outside Animation/Set1. It also writes Set1/README.md (every parameter, for scripts).

Whose a controller is (22 Dec 2026): every file this script writes carries "generatedBy". The Animator panel shows a
notice on such a file, and a Save there writes the panel's own layout ("editor") and drops the mark: the controller is
then the user's. This script leaves a controller with an "editor" section alone and says so ("KEPT"); --force writes
over it anyway. So: change a controller here OR in the panel, not both. Plain Python 3, nothing to install.

    python make_controllers.py "<repo>/Project/Crucible Engine" --apply --force     also over controllers saved in the panel
"""
import glob, json, os, re, struct, sys

NONE = 4294967295          # "no clip": the model's rest pose
GENERATED_BY = 'Tools/make_controllers.py'
ANY = 'Any'
# The Spinner's Spin: how fast its loop plays. The SpinLoop clip is one turn in 0.4 s (2.5 turns a second), so 1.5
# gives 3.75. SpinStart and SpinEnd stay as authored. MechPlayer's spinTurnsPerSecond (MechBodyAnimation.cs) is
# 2.5 x this: change the two together, or a spinning sword's hits no longer come once a turn.
SPIN_LOOP_SPEED = 1.5
# Stride matching (step 7c; the user's choice, 20 Dec 2026: "faster steps, no slide", then the same day "a mix": full for
# elites and ranged golems, at most 2 x the clip for the mech and melee golems, via AnimatedModel::strideMaxCadence on
# their prefabs, since they share these controllers). The walk / jog / strafe trees of
# the biped legs and the golems play at real speed / (the clip's feet x the entity's scale), within this range, so
# the feet cover the ground they move over. The characters move 2 to 6 times faster than their clips' feet at their
# drawn scale, so at speed the steps are quicker than the clip's own; foot planting holds what is left.
STRIDE_CADENCE = (0.5, 5.0)
# The heavy run clips (20 Dec 2026) are in the air most of each step, so measuring their feet reads low (the slow lift
# and reach near the ground count as "down"). Their planted feet move at exactly the speed they were built for
# (Engine_Import/build_heavy_run.py: game m/s / 0.55), so that is used instead of the measurement.
# Second pass the same day: 8 m/s (16 at auto-run), LongRun instead of Sprint, and backwards / back-diagonal clips.
AUTHORED_GROUND = {'LegsBiped_Run': 8.0 / 0.55, 'LegsBiped_LongRun': 16.0 / 0.55,
                   'LegsBiped_StrafeRun_L': 8.0 / 0.55, 'LegsBiped_StrafeRun_R': 8.0 / 0.55,
                   'LegsBiped_RunBack': 8.0 / 0.55, 'LegsBiped_JogBack': 3.343,
                   'LegsBiped_StrafeRunBack_L': 8.0 / 0.55, 'LegsBiped_StrafeRunBack_R': 8.0 / 0.55,
                   'LegsBiped_StrafeJogBack_L': 3.343, 'LegsBiped_StrafeJogBack_R': 3.343,
                   # third pass: the long run in the other directions (auto-run strafing / backing looked comical at 2 x)
                   'LegsBiped_StrafeLongRun_L': 16.0 / 0.55, 'LegsBiped_StrafeLongRun_R': 16.0 / 0.55, 'LegsBiped_LongRunBack': 16.0 / 0.55,
                   'LegsBiped_StrafeLongRunBack_L': 16.0 / 0.55, 'LegsBiped_StrafeLongRunBack_R': 16.0 / 0.55}

# ------------------------------------------------------------------------------------------------ builder
class Machine:
    """States and transitions: a controller's own (its base layer), or one of its layers' (animation plan step 6)."""
    def __init__(self):
        self.states, self.trans, self.exits = [], [], []

    def state(self, name, clip, speed=1.0, loop=True, speed_by=None, time_by=None):
        """speed_by: a Float parameter that multiplies the state's speed while it plays (the engine's "Speed x",
        22 Dec 2026): its "speedParameter". An engine built before that ignores it and plays at `speed`."""
        assert name not in [s['name'] for s in self.states], name
        # time_by: a Float parameter that GIVES the state's place in its cycle instead of the clock (the engine's "Time
        # from", 22 Dec 2026): its "timeParameter". For a clip kept in step with something else (the arms with the legs).
        self.states.append({'name': name, 'clip': clip, 'speed': float(speed), 'loop': loop, **({'speedBy': speed_by} if speed_by else {}),
                            **({'timeBy': time_by} if time_by else {})}); return name

    def tree(self, name, parameter, motions, speed=1.0, loop=True, stride=None, cadence=(1.0, 1.0)):
        """A 1D blend tree state (animation plan step 7b): motions = [(clip, threshold, speed), ...], thresholds increasing.
        The motions share one cycle, so their feet stay in step; the state's own clip is the first motion's."""
        assert name not in [s['name'] for s in self.states], name
        assert all(a[1] < b[1] for a, b in zip(motions, motions[1:])), (name, 'thresholds must increase')
        self.states.append({'name': name, 'clip': motions[0][0], 'speed': float(speed), 'loop': loop,
                            'blend': {'parameter': parameter, 'motions': [(c, float(th), float(sp)) for c, th, sp in motions],
                                      **({'stride': (stride, float(cadence[0]), float(cadence[1]))} if stride else {})}})
        return name

    def has(self, name):
        return name in [s['name'] for s in self.states]

    def go(self, src, dst, when=(), fade=0.05, exit=None, offset=0.0, again=False, cut=False, keep=False):
        """when: ('Name',) = trigger/bool is set, ('Name', False) = bool is off, ('Name', '>', 1.5) etc.
        cut: may start while a crossfade is still running ("Can interrupt a blend", animation plan step 1).
        keep: the destination starts at the source's place in its cycle ("Keep the cycle's place", 19 Dec)."""
        self.trans.append((src, dst, list(when), fade, exit, offset, again, cut, keep))

    def clip_names(self):
        return {s['clip'] for s in self.states if s['clip'] is not None} | {m[0] for s in self.states if 'blend' in s for m in s['blend']['motions']}

    def encode_machine(self, clips, params, ground):
        """Its "states" and "transitions", as the engine reads them (AnimatorControllerIO.cpp)."""
        p_index = {p['name']: i for i, p in enumerate(params)}
        s_index = {s['name']: i for i, s in enumerate(self.states)}
        def blend(b):   # as the engine writes it (AnimatorControllerIO.cpp); groundSpeed only when measured
            return {'type': '1D', 'parameter': p_index[b['parameter']],
                    **({'stride': {'parameter': p_index[b['stride'][0]], 'cadence': [b['stride'][1], b['stride'][2]]}} if 'stride' in b else {}),
                    'motions': [{'clip': clips.index(c), 'clipName': c, 'threshold': th, 'speed': sp,
                                 **({'groundSpeed': ground[c]} if ground.get(c, 0) > 0 else {})} for c, th, sp in b['motions']]}
        states = [{'name': s['name'], 'clip': NONE if s['clip'] is None else clips.index(s['clip']),
                   **({} if s['clip'] is None else {'clipName': s['clip']}),
                   **{k: v for k, v in s.items() if k not in ('name', 'clip', 'blend', 'speedBy', 'timeBy')},
                   **({'speedParameter': p_index[s['speedBy']]} if 'speedBy' in s else {}),
                   **({'timeParameter': p_index[s['timeBy']]} if 'timeBy' in s else {}),
                   **({'blend': blend(s['blend'])} if 'blend' in s else {})} for s in self.states]
        modes = {'>': 'Greater', '<': 'Less', '==': 'Equals', '!=': 'NotEqual'}
        out = []
        for src, dst, when, fade, exit_time, offset, again, cut, keep in self.trans:
            conds = []
            for w in when:
                kind = params[p_index[w[0]]]['type']
                if len(w) == 1:   conds.append({'parameter': p_index[w[0]], 'mode': 'If'})
                elif len(w) == 2: conds.append({'parameter': p_index[w[0]], 'mode': 'If' if w[1] else 'IfNot'})
                else:             conds.append({'parameter': p_index[w[0]], 'mode': modes[w[1]],
                                                'value': int(w[2]) if kind == 'Integer' else float(w[2])})
            t = {'from': ANY if src == ANY else s_index[src], 'to': s_index[dst], 'duration': fade, 'offset': offset,
                 'hasExitTime': exit_time is not None, 'exitTime': 1.0 if exit_time is None else exit_time,
                 'canTransitionToSelf': again, **({'interruptible': True} if cut else {}),
                 **({'keepPhase': True} if keep else {}), 'conditions': conds}
            out.append(t)
        return states, out

class Layer(Machine):
    """A layer above a controller's states (animation plan step 6): its own states and transitions on the same
    parameters, put on top of the pose below it on the bones of its mask (every bone if none), by its weight.
    'Additive': what its clips do since their first frame is added (a recoil on top of a swing); 'Override': its pose
    replaces the one below. A state with no clip shows nothing: the pose below shows through."""
    def __init__(self, name, blend, weight, mask):
        super().__init__()
        self.name, self.blend, self.weight, self.mask = name, blend, float(weight), list(mask)

class Controller(Machine):
    def __init__(self, out, model, about):
        super().__init__()
        self.out, self.model, self.about = out, model, about
        self.params, self.notes = [], []
        self.feet = []        # [(upper, lower)]: measure the trees' ground speeds from these legs (step 7c)
        self.ground = {}      # filled by main(): {clip: ground speed}
        self.layers = []      # step 6

    def param(self, name, kind, default=None, note='', reset=False):
        """reset (a Trigger only): "Reset when the state changes" (animation plan step 1): if no transition has used it
        by the time the next state change starts, it is dropped, so it cannot go off later in a state it was not
        meant for."""
        if default is None:
            default = {'Float': 0.0, 'Integer': 0, 'Bool': False, 'Trigger': False}[kind]
        assert not reset or kind == 'Trigger', name
        self.params.append({'name': name, 'type': kind, 'default': default, **({'resetOnStateChange': True} if reset else {})})
        self.notes.append(note)

    def layer(self, name, blend='Override', weight=1.0, mask=()):
        assert name not in [l.name for l in self.layers] and name != 'Base Layer', name
        assert blend in ('Override', 'Additive') and 0.0 <= weight <= 1.0, (blend, weight)
        l = Layer(name, blend, weight, mask); self.layers.append(l); return l

    def clip_names(self):
        names = Machine.clip_names(self)
        for l in self.layers: names |= l.clip_names()
        return names

    def encode(self, clips):
        missing = sorted(c for c in self.clip_names() if c not in clips)
        if missing:
            raise KeyError(f'{self.model}.glb has no clip named {missing}')
        states, out = self.encode_machine(clips, self.params, self.ground)
        doc = {'version': 1, 'entryState': 0, 'parameters': self.params, 'states': states, 'transitions': out}
        if self.layers:   # only with layers, so the other files stay as they were
            doc['layers'] = []
            for l in self.layers:
                s, tr = l.encode_machine(clips, self.params, self.ground)
                doc['layers'].append({'name': l.name, 'blend': l.blend, 'weight': l.weight, 'mask': l.mask,
                                      'entryState': 0, 'states': s, 'transitions': tr})
        doc['generatedBy'] = GENERATED_BY   # the engine ignores it; the Animator panel shows a notice (see the top)
        return json.dumps(doc, indent=2)

# ------------------------------------------------------------------------------------------------ shared pieces
SIDES = (('L', 0), ('R', 1))
# The blend into a melee attack. MechPlayer starts an attack only once the body's last move has reached its
# cancel frame (after its hit), so this blends the new swing in from the last one's follow-through
# (19 Dec 2026: 0.1 to try; it was 0.05).
ATTACK_FADE = 0.1
PAIR_FADE = 0.14      # the same for the four clicks of two swords, whose clips were made to follow one another
# The mace combos (20 Dec 2026, the user: "the attack rate is too slow to feel satisfying"): the first attack plays as
# authored, every attack that follows it in the chain plays this much faster. The same clips, only the states' speed.
# Specialist: slam 2 and the chained slam 1 (Combo 2 and 3) on the torso, head, legs and the mace itself.
# Spinner: the looping hit (MaceSpin_Hit) on the torso and the mace; its start and its wind-down stay at 1.
# The scripts ask the animator when a hit comes (Animator.EventTime, which knows a state's speed), so since 22 Dec 2026
# this is the only place the number is typed for the game; Tools/animation_events.py has it as MACE_CHAIN, for where
# it puts the Trail windows.
MACE_CHAIN_SPEED = 1.2
# The Specialist's sword attacks (22 Dec 2026, the user, set first in the Animator panel on the torso's left side): the three
# attack states play this much faster, on both sides and on the legs, torso and head alike; their recovers stay at 1.
# Tools/animation_events.py has the same number as SWORD (for where it puts the Trail windows).
SWORD_SPEED = 1.2
WEAPON = {'Sword': 1, 'Mace': 2, 'Axe': 3}
# Combo numbers above 3 are the hits of a finisher (MechPlayer.DualMelee.cs, Own Swing): one weapon alone never plays them.
CRUSH = SKEWER = 4
BONK = 5
# The four clicks of two swords (26 Dec 2026). Here Side is the arm that LEADS the combo, not the one that hits: the
# first click's clip has a hit of each arm in it, and all four are one movement.
JABS, HEAVY, WHIRL, TWIN_SPIN = 6, 7, 8, 9
# One hit of the Spinner's chain with two maces. Side is the arm that hits, as with one weapon.
TWIN_MACE = 10

def melee_params(c):
    c.param('Attack', 'Trigger', note='start the melee move chosen by Weapon / Combo / Side')
    c.param('Weapon', 'Integer', 0, '1 = sword, 2 = mace, 3 = throwing axe')
    c.param('Combo', 'Integer', 1, 'which hit of the combo: 1, 2 or 3; 4 and 5 = the hits of the finishers (sword and mace); 6 to 9 = the four clicks of two swords, Side is the arm that leads; 10 = two maces on the Spinner')
    c.param('Side', 'Integer', 0, 'which arm holds the weapon: 0 = left, 1 = right')

# Attack speed (22 Dec 2026): every melee state (the swings, their recovers, the Spinner's mace combo, the mace's own
# slams) plays at its speed x this Float parameter, 1 by default, so nothing plays differently until a script sets it
# (MechAnimation.AttackSpeed: an attack-speed buff; set it on every part, or they fall out of step). The clips' Hit
# and Cancel come that much sooner by themselves: the scripts ask the animator when (Animator.EventTime).
ATTACK_SPEED = 'AttackSpeed'
def attack_speed(c):
    if ATTACK_SPEED not in [p['name'] for p in c.params]:
        c.param(ATTACK_SPEED, 'Float', 1.0, 'x the speed of every melee state (1 = as authored): an attack-speed buff')
    return ATTACK_SPEED

def strike(c, prefix, base, weapon, combo, attack, recover, side, side_value, speed=1.0):
    """Any -> attack -> recover -> base. Firing Attack again (next Combo, or the other arm) cuts in from wherever
    it is, a running crossfade included (cut=True): otherwise an attack that comes within the last one's 0.05 s
    blend waits for it and plays late against a hit timed from the press (the left / right melee trouble, 18 Dec).
    Since 19 Dec MechPlayer only sends Attack once the last move has reached its cancel frame, so the cut is into
    its follow-through, never before its hit."""
    a = c.state(f'{attack}_{side}', f'{prefix}{attack}_{side}', speed=speed, loop=False, speed_by=attack_speed(c))
    when = [('Attack',), ('Weapon', '==', WEAPON[weapon]), ('Side', '==', side_value)]
    if combo:
        when.append(('Combo', '==', combo))
    c.go(ANY, a, when, fade=ATTACK_FADE, again=True, cut=True)
    if recover:
        r = f'{recover}_{side}'
        if not c.has(r):
            c.state(r, f'{prefix}{recover}_{side}', loop=False, speed_by=attack_speed(c))
            c.exits.append((r, base, 0.15))
        c.exits.append((a, r, 0.03))
    else:
        c.exits.append((a, base, 0.15))

def pair_strike(c, prefix, base, combo, attack, side, side_value, back, rested=0.31, weapon='Sword', fade=PAIR_FADE):
    """One click of the two swords: Any -> attack, which plays to its end (the clip itself holds the last pose for a while: a
    clip that does not loop stops there, so an exit time above 1 would never come) and then takes `back` seconds to go to rest. rested: the blend from rest, longer than the one from the click before, because
    clicks 2 to 4 start in the pose of that click's end. None: the first click, which starts at rest anyway.
    fade: the blend from everything else."""
    a = c.state(f'{attack}_{side}', f'{prefix}{attack}_{side}', loop=False, speed_by=attack_speed(c))
    when = [('Attack',), ('Weapon', '==', WEAPON[weapon]), ('Side', '==', side_value), ('Combo', '==', combo)]
    if rested is not None:
        c.go(base, a, when, fade=rested, cut=True)      # before the one from Any: the first that fits is taken
    c.go(ANY, a, when, fade=fade, again=True, cut=True)
    c.exits.append((a, base, back))

def specialist_melee(c, prefix, base):
    for side, v in SIDES:
        strike(c, prefix, base, 'Sword', 1, 'SwordSlash1_Attack', 'SwordSlash1_Recover', side, v, speed=SWORD_SPEED)
        strike(c, prefix, base, 'Sword', 2, 'SwordSlash2_Attack', 'SwordSlash2_Recover', side, v, speed=SWORD_SPEED)
        strike(c, prefix, base, 'Sword', 3, 'SwordThrust3_Attack', 'SwordThrust3_Recover', side, v, speed=SWORD_SPEED)
        strike(c, prefix, base, 'Mace', 1, 'MaceSlam1_Attack', 'MaceSlam1_Recover', side, v)
        strike(c, prefix, base, 'Mace', 2, 'MaceSlam2_Attack', 'MaceSlam2_Recover', side, v, speed=MACE_CHAIN_SPEED)
        strike(c, prefix, base, 'Mace', 3, 'MaceSlam1_AttackChain', 'MaceSlam1_Recover', side, v, speed=MACE_CHAIN_SPEED)
        strike(c, prefix, base, 'Axe', None, 'AxeThrow', None, side, v)
        # The finisher "Crush and skewer" of a mace and a sword (25 Dec 2026). Two clips cut from one movement: the
        # second starts where the first is 0.6 s in, and the first plays on past that point, so the blend between them
        # mixes the same pose with itself and does not show. The second ends at rest: no recover state. Side is the arm that
        # hits, so a mace on the left arm plays MaceCrush_Attack_L and then SwordSkewer_Attack_R.
        strike(c, prefix, base, 'Mace', CRUSH, 'MaceCrush_Attack', None, side, v)
        strike(c, prefix, base, 'Sword', SKEWER, 'SwordSkewer_Attack', None, side, v)
        # The finisher "Big bonk" (25 Dec 2026): one clip from pulling the mace back to having it at rest again.
        strike(c, prefix, base, 'Mace', BONK, 'MaceBonk_Attack', None, side, v)
        # Two swords in four clicks (26 Dec 2026): the pose of a click is held for a
        # while and then goes back slowly. So each clip holds the pose of its follow-through at its end, for about 0.45 s
        # after the next click could have come. A click in that time blends out of that very pose.
        pair_strike(c, prefix, base, JABS, 'SwordJabs_Attack', side, v, back=0.75, rested=None)
        pair_strike(c, prefix, base, HEAVY, 'SwordHeavy_Attack', side, v, back=0.75)
        pair_strike(c, prefix, base, WHIRL, 'SwordWhirl_Attack', side, v, back=0.75)
        pair_strike(c, prefix, base, TWIN_SPIN, 'SwordTwinSpin_Attack', side, v, back=0.95)

def spinner_pairs(c, prefix, base):
    """The Spinner with a melee weapon on both arms (26 Dec 2026). The states are named as on the Specialist, so the
    scripts ask both torsos for the same ones. Every clip was made out of the Spinner's own swings with one weapon:
    the disc goes on turning from one click to the next, and never back in between."""
    for side, v in SIDES:
        # Two swords. All three hold their last pose until about 0.45 s after the next click could have come. The blends
        # are short, because each clip starts where the one before is at that moment; the last one's arms have further to go.
        # The first click's clip starts with the arms out, as the spin at the end leaves them, so from rest it blends too.
        pair_strike(c, prefix, base, JABS, 'SwordJabs_Attack', side, v, back=0.75, fade=0.10)
        pair_strike(c, prefix, base, HEAVY, 'SwordHeavy_Attack', side, v, back=0.75, fade=0.06)
        pair_strike(c, prefix, base, WHIRL, 'SwordWhirl_Attack', side, v, back=0.75, fade=0.06)
        pair_strike(c, prefix, base, TWIN_SPIN, 'SwordTwinSpin_Attack', side, v, back=0.15)   # it ends at rest
        # Sword, sword, mace: the disc goes on the way the second slash turned it.
        pair_strike(c, prefix, base, BONK, 'MaceBonk_Attack', side, v, back=0.2, rested=None, weapon='Mace', fade=0.1)
        # Mace, mace, sword: one clip with both hits, the crush and the sweep. It starts where a turn of the mace combo ends.
        pair_strike(c, prefix, base, CRUSH, 'MaceCrush_Attack', side, v, back=0.2, weapon='Mace', fade=0.1)
        # Two maces: the swing of the mace combo from where the other mace's hit has turned the disc to.
        pair_strike(c, prefix, base, TWIN_MACE, 'MaceTwin_Attack', side, v, back=0.15, weapon='Mace')

def finish(c):
    for src, dst, fade in c.exits:    # "when the clip ends" links go last: lowest priority
        c.go(src, dst, fade=fade, exit=1.0)

# ------------------------------------------------------------------------------------------------ legs
def legs(out, model, prefix, by_heading=False):
    c = Controller(out, model, 'Legs. Pose and Speed are what MechPlayer sends, as with the old "Mech Legs" controller, but the cycle plays slower for the same speed (see the tiers in make_controllers.py); the rest is new.')
    c.exits = []
    c.param('Pose', 'Integer', 0, '0 stand, 1 move, 2 boost, 3 boost stop, 4 in the air (MechPlayer.LegPose)')
    c.param('Speed', 'Float', 0.0, 'ground speed in m/s; picks how fast the jog plays')
    c.param('Strafe', 'Float', 0.0, 'above 0.6 = moving left, below -0.6 = moving right, else forward')
    melee_params(c)
    c.param('PowerUp', 'Trigger', note='play the power-up clip once')
    c.feet = [('LegUpper.L', 'LegLower.L'), ('LegUpper.R', 'LegLower.R')] if model == 'LEGS_Biped' else []
    if by_heading:
        # The ball legs (19 Dec): which lean plays goes by where the movement points. Ahead, diagonals included,
        # leans forward; straight sideways leans into the strafe; backwards leans back (the forward
        # lean looked wrong going back; it held the idle pose until the back clips were made, 20 Dec). The ball's roll comes from RollingBall.cs, not a clip.
        c.param('Forward', 'Float', 1.0, '+1 moving straight ahead, -1 straight back, 0 sideways (MechAnimation.Ahead); 1 when standing')
        c.about = 'Legs (ball). As AC_LEGS_Biped, but the lean goes by Forward: ahead (Forward above 0.3) leans forward, sideways (between -0.3 and 0.3) strafes, backwards (below -0.3) leans back. The ball rolls by RollingBall.cs.'
    idle = c.state('Neutral', prefix + 'Idle')
    # How fast the cycle plays at each ground speed. The jog covers 3.9 m/s at speed 1, so matching the feet exactly
    # would be Speed / 3.9; the faster rates sit below that on purpose (a 10 m/s mech at 2.6 cycles a second looks
    # frantic). The old "Mech Legs" tiers were 1 / 2 / 3.3 / 4.
    # Step 7b (19 Dec): one blend tree per direction instead of six states. Each motion sits at the MIDDLE of the speed
    # band its old tier state covered, at that tier's rate, so at those speeds the legs play exactly as before; between
    # them the rate changes smoothly instead of in steps, and walk crossfades into jog (in step) between 2 and 3.5 m/s.
    # (clip, speed in m/s where it plays alone, rate)
    pace = ((0, 2.0, 1.2), (1, 3.5, 0.95), (1, 5.5, 1.25), (1, 7.75, 1.6), (1, 10.5, 2.0), (1, 13.0, 2.4))
    ground = [(idle, [('Pose', '==', 0)], 0.0)]
    stepping = set()   # the walk / jog / strafe trees: switching among them keeps the stride's place
    if by_heading:
        side = [('Forward', '<', 0.3), ('Forward', '>', -0.3)]
        headings = (('Locomotion', ('Walk', 'Jog'), [('Forward', '>', 0.3)]),
                    ('Strafe Left', ('StrafeWalk_L', 'StrafeJog_L'), side + [('Strafe', '>', 0.0)]),
                    ('Strafe Right', ('StrafeWalk_R', 'StrafeJog_R'), side + [('Strafe', '<', 0.0)]))
    else:
        # The biped (20 Dec 2026): six headings from Strafe and Forward (the two parts of the movement's direction, so
        # Strafe^2 + Forward^2 = 1 while moving). Ahead within 37 degrees runs forward; straight back within 22 degrees
        # runs backwards; back diagonals (22 to 68 degrees off straight back) have their own clips; the rest strafes.
        c.param('Forward', 'Float', 1.0, '+1 moving straight ahead, -1 straight back, 0 sideways (MechAnimation.Ahead); 1 when standing')
        headings = (('Locomotion', ('Walk', 'Jog'), [('Strafe', '>', -0.6), ('Strafe', '<', 0.6), ('Forward', '>', 0.0)]),
                    ('Strafe Left', ('StrafeWalk_L', 'StrafeJog_L'), [('Strafe', '>', 0.6), ('Forward', '>', -0.38)]),
                    ('Strafe Right', ('StrafeWalk_R', 'StrafeJog_R'), [('Strafe', '<', -0.6), ('Forward', '>', -0.38)]),
                    ('Backward', (None, 'JogBack'), [('Forward', '<', 0.0), ('Strafe', '>', -0.38), ('Strafe', '<', 0.38)]),
                    ('Back Left', (None, 'StrafeJogBack_L'), [('Forward', '<', -0.38), ('Strafe', '>', 0.38)]),
                    ('Back Right', (None, 'StrafeJogBack_R'), [('Forward', '<', -0.38), ('Strafe', '<', -0.38)]))
    for label, clips, strafe in headings:
        matched = dict(stride='Speed', cadence=STRIDE_CADENCE) if model == 'LEGS_Biped' else {}   # the ball's roll has no feet
        # Matched trees play every motion at the clip's own rate: the cadence is then "x the clip", and a character's
        # cap (AnimatedModel::strideMaxCadence) means just that. The hand-set rates in `pace` are for the ball legs.
        # 20 Dec 2026: the biped mech and the elites move at 2.3 m/s (Fast Legs: the jog clip at its own pace with 1.25 x
        # steps) and the mech auto-runs at 4.6 (the jog at 2 x, its strideMaxCadence); the walk only while starting off.
        # 20 Dec 2026, later: back to the original speeds (Fast Legs 10 m/s, auto-run 20) with heavy run clips that
        # cover that ground with distance per step (LegsBiped_Run made for 10 m/s in game, _Sprint for 20, _StrafeRun_L/_R
        # for 10; Engine_Import/build_heavy_run.py), so the steps stay at about 2 a second instead of the jog played faster.
        # Each motion sits at the game speed its clip covers at its own pace (file speed x the mech's 0.55).
        # Second pass the same day ("airborne for slightly too long"): 0.8 x those speeds (Fast Legs 8, auto-run 16), the
        # clips rebuilt for them with a longer stance; LongRun (a full sprint) instead of Sprint; and clips of their own
        # for backwards and the back diagonals (no walk there: the jog-paced clip plays slower below 2.3 m/s).
        heavy = {'Jog': [('Run', 8.0), ('LongRun', 16.0)],
                 'StrafeJog_L': [('StrafeRun_L', 8.0), ('StrafeLongRun_L', 16.0)], 'StrafeJog_R': [('StrafeRun_R', 8.0), ('StrafeLongRun_R', 16.0)],
                 'JogBack': [('RunBack', 8.0), ('LongRunBack', 16.0)],
                 'StrafeJogBack_L': [('StrafeRunBack_L', 8.0), ('StrafeLongRunBack_L', 16.0)], 'StrafeJogBack_R': [('StrafeRunBack_R', 8.0), ('StrafeLongRunBack_R', 16.0)]}
        motions = ([(prefix + clips[0], 0.95, 1.0)] if clips[0] else []) + [(prefix + clips[1], 2.3, 1.0)] + [(prefix + n_, at, 1.0) for n_, at in heavy[clips[1]]] if matched else \
                  [(prefix + clips[which], at, rate) for which, at, rate in pace]
        s_ = c.tree(label, 'Speed', motions, **matched); stepping.add(s_)
        ground.append((s_, [('Pose', '==', 1)] + strafe, 0.0))
    if by_heading:   # backwards: the cap leans back into it (LegsBall_WalkBack / _JogBack, 20 Dec 2026; it held the idle pose before)
        back = c.tree('Backward', 'Speed', [(prefix + ('WalkBack', 'JogBack')[which], at, rate) for which, at, rate in pace]); stepping.add(back)
        ground.append((back, [('Pose', '==', 1), ('Forward', '<', -0.3)], 0.0))
    boost = c.state('Boost', prefix + 'Dash', loop=False)
    stop = c.state('BoostStop', prefix + 'Dash', loop=False)
    jump = c.state('Jump', prefix + 'JumpAir')
    power = c.state('PowerUp', prefix + 'PowerUp', loop=False)
    ground += [(stop, [('Pose', '==', 3)], 0.6), (jump, [('Pose', '==', 4)], 0.0)]
    specialist_melee(c, prefix, idle)                                   # attacks first: they beat everything
    c.go(ANY, power, [('PowerUp',)], fade=0.1)
    c.go(ANY, boost, [('Pose', '==', 2)], fade=0.08)                    # a boost cuts into anything, attacks included
    c.exits.append((power, idle, 0.2))
    sources = [g[0] for g in ground] + [boost]
    for dst, when, offset in ground:                                    # movement only swaps between movement states,
        for src in sources:                                             # so it can never cut an attack short
            if src != dst:
                fade = 0.2 if by_heading and 'Backward' in (src, dst) else 0.08   # into / out of the lean: slower
                c.go(src, dst, when, fade=fade, offset=offset, keep=src in stepping and dst in stepping)
    finish(c)
    return c

# ------------------------------------------------------------------------------------------------ torsos and heads
def torso_specialist(out):
    P = 'TorsoSpecialist_'
    c = Controller(out, 'TORSO_Specialist', 'Specialist torso.'); c.exits = []
    melee_params(c)
    c.param('ShoulderFire', 'Trigger', note='recoil when the shoulder weapon fires')
    c.param('ShoulderSide', 'Integer', 0, 'which shoulder fired: 0 = left, 1 = right')
    c.param('PowerUp', 'Trigger', note='play the power-up clip once')
    idle = c.state('Idle', P + 'Idle')
    specialist_melee(c, P, idle)
    s = c.state('PowerUp', P + 'PowerUp', loop=False)
    c.go(ANY, s, [('PowerUp',)], fade=0.1); c.exits.append((s, idle, 0.2))
    finish(c)
    run_swing(c, P, mask=('TorsoUpper', 'Shoulder.L', 'Shoulder.R', 'ArmUpper.L', 'ArmUpper.R'))   # under the recoil
    shoulder_recoil(c, [(f'CannonFire_{side}', f'Torso_CannonFire_{side}', [('ShoulderSide', '==', v)]) for side, v in SIDES],
                    mask=('TorsoLower', 'TorsoUpper', 'Shoulder.L', 'Shoulder.R'))
    return c

# The shoulder recoil (animation plan step 6, 21 Dec 2026): an Additive layer "Recoil" on the torso, so the kick goes on
# top of whatever the body plays (a swing, the mace combo, walking) instead of waiting for it to end. The layer rests in
# "Empty" (no clip: nothing shows) and plays a recoil on ShoulderFire, again if fired again (it starts over from what
# showed); back to Empty at the clip's end. The recoil clips start and end at rest, so only their kick is added. The
# mask: the torso and shoulders (the user's choice): the arms keep their swing and get the kick only as children.
# MechAnimation.RecoilLayer names it for gameplay.
def shoulder_recoil(c, recoils, mask):
    r = c.layer('Recoil', 'Additive', mask=mask)
    empty = r.state('Empty', None)
    for name, clip, when in recoils:
        s = r.state(name, clip, loop=False)
        r.go(ANY, s, [('ShoulderFire',)] + when, fade=0.03, again=True, cut=True)
        r.exits.append((s, empty, 0.15))
    finish(r)

# The arm swing of the out-of-combat run (22 Dec 2026; the user: "a small arm swing animation for the sped up run (out
# of combat), for forward, the strafes and backwards"): an Override layer "RunSwing" on the torso, on the arms' bones
# only, under the Recoil layer (so a shoulder shot still kicks on top). Four states, one clip each
# (<Torso>_RunSwing_Forward / _Back / _Left / _Right, 22 frames, built by Lithomachia/Engine_Import/build_run_swing.py
# in step with the legs' run: left foot down on frame 0), each played where RunPhase says, not by the clock, so the arms
# keep time with the feet whatever the legs blend. Strafe and Forward choose the state as they do for the legs (+1 =
# to the mech's left; ahead). Its weight is 0 in the file: Assets/Scripts/Animation/RunSwing.cs fades it in while the
# mech auto-runs on legs that step, with the torso free, and gives it the legs' place every frame.
# MechAnimation.RunSwingLayer names it for gameplay.
def run_swing(c, prefix, mask):
    c.param('RunPhase', 'Float', 0.0, "run swing: the legs' place in their run cycle, 0..1 (0 = the left foot lands); RunSwing.cs sets it every frame")
    c.param('Strafe', 'Float', 0.0, 'run swing: +1 = moving to the left, -1 = to the right (as the legs get it)')
    c.param('Forward', 'Float', 1.0, 'run swing: +1 = moving ahead, -1 = backwards (as the legs get it)')
    r = c.layer('RunSwing', 'Override', weight=0.0, mask=mask)
    s = {d: r.state(d, f'{prefix}RunSwing_{d}', time_by='RunPhase') for d in ('Forward', 'Back', 'Left', 'Right')}
    mid = [('Strafe', '<', 0.6), ('Strafe', '>', -0.6)]
    want = {'Forward': mid + [('Forward', '>', -0.05)], 'Back': mid + [('Forward', '<', -0.05)],
            'Left': [('Strafe', '>', 0.6)], 'Right': [('Strafe', '<', -0.6)]}
    for src in s:
        for dst in s:
            if src != dst:
                r.go(src, dst, want[dst], fade=0.15)

def head_specialist(out):
    P = 'HeadSpecialist_'
    c = Controller(out, 'HEAD_Specialist', 'Specialist head: follows the torso through every melee move.'); c.exits = []
    melee_params(c)
    c.param('PowerUp', 'Trigger', note='play the power-up clip once')
    idle = c.state('Idle', P + 'Idle')
    specialist_melee(c, P, idle)
    s = c.state('PowerUp', P + 'PowerUp', loop=False)
    c.go(ANY, s, [('PowerUp',)], fade=0.1); c.exits.append((s, idle, 0.2))
    finish(c)
    return c

def held_combo(c, base, start, hit, end, when, clip=lambda n: n):
    """start -> hit (loops, one hit per loop, while AttackHeld) -> end -> base. The loop plays at MACE_CHAIN_SPEED."""
    by = attack_speed(c)
    a = c.state(start, clip(start), loop=False, speed_by=by); h = c.state(hit, clip(hit), speed=MACE_CHAIN_SPEED, speed_by=by)
    e = c.state(end, clip(end), loop=False, speed_by=by)
    # From ANY state, a running crossfade included (20 Dec 2026). It used to start from rest only, so a combo asked for
    # while the part was anywhere else (the torso still in a sword swing's follow-through or a shoulder recoil, the
    # mace in its recover, a wind-down running a frame or a loop late) waited there with its trigger set and played
    # late, while MechPlayer's hits, timed from the moment it asked (MechMaceCombo), landed on time: hits and effects
    # with no swing under them. It cannot restart itself: the script fires Attack once, at the combo's start, and
    # only when its last combo has wound down.
    c.go(ANY, a, when, fade=ATTACK_FADE, cut=True)
    c.go(a, e, [('AttackHeld', False)], fade=0.05, exit=1.0)          # let go during the first hit: one hit, then end
    c.go(a, h, fade=0.0, exit=1.0)
    c.go(h, e, [('AttackHeld', False)], fade=0.05, exit=0.999)        # checked at the end of every loop
    c.exits.append((e, base, 0.15))

def torso_spinner(out):
    P = 'TorsoSpinner_'
    c = Controller(out, 'TORSO_Spinner', 'Spinner torso.'); c.exits = []
    melee_params(c)
    c.param('AttackHeld', 'Bool', False, 'mace only: keep true while the attack button is held; the hits repeat until it goes false')
    c.param('Spin', 'Bool', False, 'special ability: true = spin up and keep spinning, false = wind down')
    c.param('ShoulderFire', 'Trigger', note='recoil when the shoulder weapon fires')
    idle = c.state('Idle', P + 'Idle')
    for side, v in SIDES:
        strike(c, P, idle, 'Sword', 1, 'SwordSlash1_Attack', 'SwordSlash1_Recover', side, v)
        strike(c, P, idle, 'Sword', 2, 'SwordSlash2_Attack', 'SwordSlash2_Recover', side, v)
        strike(c, P, idle, 'Sword', 3, 'SwordSpin3_Attack', 'SwordSpin3_Recover', side, v)
        strike(c, P, idle, 'Axe', None, 'AxeThrow', None, side, v)
        held_combo(c, idle, f'MaceSpin_Start_{side}', f'MaceSpin_Hit_{side}', f'MaceSpin_End_{side}',
                   [('Attack',), ('Weapon', '==', WEAPON['Mace']), ('Side', '==', v), ('Combo', '<', CRUSH)], clip=lambda n: P + n)
    spinner_pairs(c, P, idle)
    a = c.state('SpinStart', P + 'SpinStart', loop=False); l = c.state('SpinLoop', P + 'SpinLoop', speed=SPIN_LOOP_SPEED); e = c.state('SpinEnd', P + 'SpinEnd', loop=False)
    c.go(idle, a, [('Spin',)], fade=0.08)
    c.go(a, l, fade=0.0, exit=1.0)
    c.go(l, e, [('Spin', False)], fade=0.0, exit=0.999)
    c.exits.append((e, idle, 0.15))
    finish(c)
    run_swing(c, P, mask=('Disc_Spin', 'ArmUpper.L', 'ArmUpper.R'))   # the disc rocks, the arms tip under it
    # The arms hang from the spinning disc on the lower torso, so they get only TorsoLower's part of the kick.
    shoulder_recoil(c, [('ShoulderFire', P + 'ShoulderFire', [])], mask=('TorsoLower', 'TorsoUpper'))
    return c

# ------------------------------------------------------------------------------------------------ weapons
def weapon_base(out, model, about):
    c = Controller(out, model, about); c.exits = []
    c.param('Fire', 'Trigger', note='what MechPart sends when an attack is accepted')
    c.param('Idle', 'Bool', False, 'sent by MechPart; this weapon has no idle clip, so it does nothing')
    c.state('Hold', None)
    return c

def sword(out):
    return weapon_base(out, 'ARM_CrystalSword', 'Crystal sword. It has no clips of its own (the body swings it), so this only holds the rest pose and accepts what MechPart sends.')

def blaster(out):
    c = weapon_base(out, 'ARM_Blaster', 'Arm blaster.')
    c.param('Spin', 'Bool', False, "Spinner's special ability: same value as the torso's Spin")
    c.param('SwordSpin', 'Trigger', note="Spinner's sword hit 3: fire it on the OTHER arm's blaster so it points outward")
    f = c.state('Fire', 'Blaster_Fire', loop=False)
    c.go('Hold', f, [('Fire',)], fade=0.0); c.go(f, f, [('Fire',)], fade=0.0, again=True); c.exits.append((f, 'Hold', 0.04))
    a = c.state('SpinStart', 'Blaster_SpinStart', loop=False); l = c.state('SpinLoop', 'Blaster_SpinLoop', speed=SPIN_LOOP_SPEED); e = c.state('SpinEnd', 'Blaster_SpinEnd', loop=False)
    c.go('Hold', a, [('Spin',)], fade=0.08); c.go(a, l, fade=0.0, exit=1.0); c.go(l, e, [('Spin', False)], fade=0.0, exit=0.999)
    c.exits.append((e, 'Hold', 0.1))
    s = c.state('SwordSpin3_Attack', 'Blaster_SwordSpin3_Attack', loop=False); r = c.state('SwordSpin3_Recover', 'Blaster_SwordSpin3_Recover', loop=False)
    c.go(ANY, s, [('SwordSpin',)], fade=0.05); c.exits += [(s, r, 0.03), (r, 'Hold', 0.1)]
    finish(c); return c

def mace(out):
    c = weapon_base(out, 'ARM_CrystalMace', 'Crystal mace. Fire alone plays slam 1, so it works with MechPart as it is.')
    c.param('Attack', 'Trigger', note='start the move chosen by Style / Combo')
    c.param('Combo', 'Integer', 1, 'Style 0 only: 1 = slam 1, 2 = slam 2, 3 = slam 1 again straight after slam 2, 4 = the crush and 5 = the big bonk of the finishers with a sword')
    c.param('Side', 'Integer', 0, 'which arm holds it: 0 = left, 1 = right. Only 4 and 5 ask: the head swings out to the side')
    c.param('Style', 'Integer', 0, '0 = Specialist slams, 1 = Spinner spin combo, 2 = Spinner with a weapon on both arms (Combo 4, 5 and 10)')
    c.param('AttackHeld', 'Bool', False, 'Style 1: keep true while the button is held')
    for combo, attack, recover in ((1, 'Slam1_Attack', 'Slam1_Recover'), (2, 'Slam2_Attack', 'Slam2_Recover'), (3, 'Slam1_AttackChain', 'Slam1_Recover')):
        a = c.state(attack, 'Mace_' + attack, speed=1.0 if combo == 1 else MACE_CHAIN_SPEED, loop=False, speed_by=attack_speed(c))
        c.go(ANY, a, [('Attack',), ('Style', '==', 0), ('Combo', '==', combo)], fade=0.05, again=True, cut=True)   # cut: in step with the torso, whose slams cut in too
        if not c.has(recover):
            c.state(recover, 'Mace_' + recover, loop=False, speed_by=attack_speed(c)); c.exits.append((recover, 'Hold', 0.15))
        c.exits.append((a, recover, 0.03))
    for side, v in SIDES:   # its head flies out on its shards here, so it is another clip on each arm
        for name, combo in (('SlamCrush', CRUSH), ('SlamBonk', BONK)):
            a = c.state(f'{name}_Attack_{side}', f'Mace_{name}_Attack_{side}', loop=False, speed_by=attack_speed(c))
            c.go(ANY, a, [('Attack',), ('Style', '==', 0), ('Combo', '==', combo), ('Side', '==', v)], fade=ATTACK_FADE, again=True, cut=True)
            c.exits.append((a, 'Hold', 0.15))
        for name, combo, fade in (('Crush', CRUSH, 0.1), ('Bonk', BONK, 0.1), ('Twin', TWIN_MACE, PAIR_FADE)):   # the Spinner's, in step with its torso (spinner_pairs)
            a = c.state(f'Spin_{name}_Attack_{side}', f'Mace_Spin{name}_Attack_{side}', loop=False, speed_by=attack_speed(c))
            c.go(ANY, a, [('Attack',), ('Style', '==', 2), ('Combo', '==', combo), ('Side', '==', v)], fade=fade, again=True, cut=True)
            c.exits.append((a, 'Hold', 0.15))
    c.go(ANY, 'Slam1_Attack', [('Fire',)], fade=0.05, again=True)
    held_combo(c, 'Hold', 'Spin_Start', 'Spin_Hit', 'Spin_End', [('Attack',), ('Style', '==', 1)], clip=lambda n: 'Mace_' + n)
    finish(c); return c

def axe(out):
    c = weapon_base(out, 'ARM_ThrowingAxe', 'Throwing axe. Fire alone plays the throw, so it works with MechPart as it is.')
    c.param('Side', 'Integer', 0, 'which arm holds it: 0 = left, 1 = right')
    c.param('Flying', 'Bool', False, 'for the thrown copy of the axe: true = spin flat in the air')
    c.param('Catch', 'Trigger', note='the axe is back: play the catch')
    for side, v in SIDES:
        s = c.state(f'Throw_{side}', f'Axe_Throw_{side}', loop=False)
        c.go(ANY, s, [('Fire',), ('Side', '==', v)], fade=0.05, again=True); c.exits.append((s, 'Hold', 0.1))
    f = c.state('SpinLoop', 'Axe_SpinLoop')
    c.go('Hold', f, [('Flying',)], fade=0.0); c.go(f, 'Hold', [('Flying', False)], fade=0.0)
    k = c.state('Catch', 'Axe_Catch', loop=False)
    c.go(ANY, k, [('Catch',)], fade=0.0, again=True); c.exits.append((k, 'Hold', 0.1))
    finish(c); return c

def axe_flying(out):
    c = Controller(out, 'ARM_ThrowingAxe', 'The thrown axe in the air (Prefabs/Player/Projectile Axe Boomerang): just the flat spin loop, no parameters.')
    c.state('SpinLoop', 'Axe_SpinLoop')
    return c

def shoulder(out, model, prefix, reload=False):
    c = weapon_base(out, model, 'Shoulder weapon. Fire alone works with MechPart; Charge / Cancel are for a charged shot.')
    c.param('Charge', 'Trigger', note='start charging: ChargeStart, then ChargeLoop until Fire or Cancel')
    c.param('Cancel', 'Trigger', note='stop charging without firing', reset=True)   # one sent outside a charge must not stop the next
    a = c.state('ChargeStart', prefix + 'ChargeStart', loop=False); l = c.state('ChargeLoop', prefix + 'ChargeLoop'); f = c.state('Fire', prefix + 'Fire', loop=False)
    c.go(ANY, f, [('Fire',)], fade=0.04, again=True)
    c.go('Hold', a, [('Charge',)], fade=0.1)
    c.go(a, 'Hold', [('Cancel',)], fade=0.2); c.go(l, 'Hold', [('Cancel',)], fade=0.2)
    c.go(a, l, fade=0.0, exit=1.0)
    c.exits.append((f, 'Hold', 0.1))
    if reload:
        c.param('Reload', 'Trigger', note='grow a new bolt')
        r = c.state('Reload', prefix + 'Reload', loop=False)
        c.go('Hold', r, [('Reload',)], fade=0.05); c.go(f, r, [('Reload',)], fade=0.05, exit=0.62); c.exits.append((r, 'Hold', 0.1))
    finish(c); return c

# ------------------------------------------------------------------------------------------------ enemies
def fodder_params(c):
    c.param('Speed', 'Float', 0.0, 'm/s'); c.param('Strafe', 'Float', 0.0, 'above 0.6 = left, below -0.6 = right')
    c.param('Hit', 'Trigger', note='play a hit reaction'); c.param('HitDirection', 'Integer', 0, '0 front, 1 back, 2 left, 3 right')
    c.param('Charge', 'Trigger', note='cannon: start charging'); c.param('Fire', 'Trigger', note='cannon: fire')
    # Cancel resets when the state changes (22 Dec 2026): EnemyWeapon.CancelAttack sends it whenever an attack is called
    # off, also before its slash has started (a slash can start later than its attack since step 5) or after a hit
    # reaction took the body. Nothing used it there, it stayed set, and it cut the NEXT slash 0.08 s in while the
    # damage still landed: a hit with no swing.
    c.param('Cancel', 'Trigger', note='stop an attack or a charge', reset=True); c.param('Attack', 'Trigger', note='melee attack')

def fodder(out):
    """Same states, order and timings as the team's "Enemy Fodder" controller (so EnemyAnimation drives it unchanged), plus sword attacks."""
    P = 'Fodder_'
    c = Controller(out, 'ENEMY_Fodder', 'Fodder enemy. Behaves like the old "Enemy Fodder" controller; AttackType is new. Needs the NEW ENEMY_Fodder.glb (19 clips).')
    fodder_params(c)
    c.param('AttackType', 'Integer', 0, 'which melee clip Attack plays: 0 slash (as before), 1 sword slash left, 2 sword slash right, 3 sword slam')
    idle = c.state('Idle', P + 'Idle')
    # Step 7b (19 Dec): walk and jog blend by Speed in one tree per direction (they switched at 2.9 m/s before; now
    # they crossfade, in step, from 2.0 to 3.8 m/s, half and half at 2.9). Both still play at their own rate.
    c.feet = [('LegFront_Upper.L', 'LegFront_Lower.L'), ('LegBack_Upper.L', 'LegBack_Lower.L'),
              ('LegFront_Upper.R', 'LegFront_Lower.R'), ('LegBack_Upper.R', 'LegBack_Lower.R')]
    move = [c.tree('Move', 'Speed', [(P + 'Walk', 2.0, 1.0), (P + 'Jog', 3.8, 1.0)], stride='Speed', cadence=STRIDE_CADENCE),
            c.tree('StrafeLeft', 'Speed', [(P + 'StrafeWalk_L', 2.0, 1.0), (P + 'StrafeJog_L', 3.8, 1.0)], stride='Speed', cadence=STRIDE_CADENCE),
            c.tree('StrafeRight', 'Speed', [(P + 'StrafeWalk_R', 2.0, 1.0), (P + 'StrafeJog_R', 3.8, 1.0)], stride='Speed', cadence=STRIDE_CADENCE)]
    hits = [c.state(n, P + 'HitReact_' + k, loop=False) for n, k in (('HitFront', 'Front'), ('HitBack', 'Back'), ('HitLeft', 'Left'), ('HitRight', 'Right'))]
    cs = c.state('CannonChargeStart', P + 'CannonChargeStart', loop=False); cl = c.state('CannonChargeLoop', P + 'CannonChargeLoop')
    cf = c.state('CannonFire', P + 'CannonFire', loop=False); ms = c.state('MeleeSlash', P + 'MeleeSlash', speed=1.19, loop=False)
    swords = [c.state(n, P + n, speed=1.19, loop=False) for n in ('SwordSlash_L', 'SwordSlash_R', 'SwordSlam')]   # same speed-up as MeleeSlash, so the hit lands when the enemy's attack does
    # Order = priority. The attacks first, then the hit reactions, then the cancels (22 Dec 2026): a golem hit in
    # mid-slash gets Hit and Cancel in one frame, and with the cancels first it faded to Idle for 0.25 s before the
    # reaction began (0.28 s late). The reactions may also interrupt a blend, so one never waits for a fade.
    for i, s in enumerate(swords):
        c.go(ANY, s, [('Attack',), ('AttackType', '==', i + 1)], fade=0.05)
    c.go(ANY, ms, [('Attack',)], fade=0.05)
    c.go(ANY, cf, [('Fire',)], fade=0.05); c.go(ANY, cs, [('Charge',)], fade=0.15)
    for i, h in enumerate(hits):
        c.go(ANY, h, [('Hit',), ('HitDirection', '==', i)], fade=0.05, cut=True)
    for s in swords:
        c.go(s, idle, [('Cancel',)], fade=0.25); c.go(s, idle, fade=0.25, exit=0.9)
    c.go(ms, idle, [('Cancel',)], fade=0.25); c.go(ms, idle, fade=0.25, exit=0.9)
    c.go(cs, idle, [('Cancel',)], fade=0.25); c.go(cl, idle, [('Cancel',)], fade=0.25)
    c.go(cs, cl, fade=0.1, exit=1.0); c.go(cf, idle, fade=0.3, exit=0.71)
    for h in hits:
        c.go(h, idle, fade=0.2, exit=0.6)
    moving = [('Speed', '>', 0.3)]
    mid = [('Strafe', '<', 0.6), ('Strafe', '>', -0.6)]; left = [('Strafe', '>', 0.6)]; right = [('Strafe', '<', -0.6)]
    want = {idle: [('Speed', '<', 0.3)], move[0]: moving + mid, move[1]: moving + left, move[2]: moving + right}
    for src in [idle] + move:
        for dst in [idle] + move:
            if src != dst:
                c.go(src, dst, want[dst], fade=0.25, keep=src in move and dst in move)   # walk / jog / strafe keep the stride's place
    return c

def elite(out):
    c = Controller(out, 'ENEMY_Elite', 'Elite (Corrupted Helix torso). Takes the same parameters as the fodder, so EnemyAnimation can drive it; '
                   'it has an idle, a melee slash and a shoulder-fire recoil so far, so Speed / Strafe / Hit / Charge do nothing yet.')
    c.exits = []
    fodder_params(c)
    rest = c.state('Idle', 'Elite_Idle')
    m = c.state('MeleeSlash', 'Elite_MeleeSlash', loop=False); f = c.state('ShoulderFire', 'Elite_ShoulderFire', loop=False)
    c.go(ANY, m, [('Attack',)], fade=0.05); c.go(ANY, f, [('Fire',)], fade=0.03, again=True)
    c.go(m, rest, [('Cancel',)], fade=0.25); c.go(f, rest, [('Cancel',)], fade=0.25)
    c.exits += [(m, rest, 0.2), (f, rest, 0.2)]
    finish(c); return c

OUT = 'Animation/Set1/AC_{}.animcontroller'
def controllers():
    o = lambda model: OUT.format(model)
    return [legs(o('LEGS_Biped'), 'LEGS_Biped', 'LegsBiped_'), legs(o('LEGS_Ball'), 'LEGS_Ball', 'LegsBall_', by_heading=True),
            torso_specialist(o('TORSO_Specialist')), head_specialist(o('HEAD_Specialist')), torso_spinner(o('TORSO_Spinner')),
            sword(o('ARM_CrystalSword')), blaster(o('ARM_Blaster')), mace(o('ARM_CrystalMace')), axe(o('ARM_ThrowingAxe')), axe_flying(o('ARM_ThrowingAxe_Flying')),
            shoulder(o('SHOULDER_Cannon'), 'SHOULDER_Cannon', 'Cannon_'), shoulder(o('SHOULDER_Sniper'), 'SHOULDER_Sniper', 'Sniper_', reload=True),
            fodder(o('ENEMY_Fodder')), elite(o('ENEMY_Elite'))]

# ------------------------------------------------------------------------------------------------ files
# ---- ground speeds (animation plan step 7c, 19 Dec 2026) -----------------------------------------------
# How fast each locomotion clip's planted feet move over the ground at rate 1, in model units per second, read from
# the feet: the tip of each leg's lower bone (as far as its meshes reach along the bone, as the engine's FootPlanter
# finds it), while that foot is down (within 12 % of its lift above its lowest point). Plain Python, no numpy.
def _glb(path):
    with open(path, 'rb') as f:
        data = f.read()
    n = struct.unpack('<I', data[12:16])[0]
    g = json.loads(data[20:20 + n])
    off = 20 + n; size = struct.unpack('<I', data[off:off + 4])[0]
    return g, data[off + 8:off + 8 + size]

def _read(g, b, index):
    a = g['accessors'][index]; v = g['bufferViews'][a['bufferView']]
    fmt, width = {5126: ('f', 4), 5123: ('H', 2), 5125: ('I', 4), 5121: ('B', 1)}[a['componentType']]
    k = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}[a['type']]
    start = v.get('byteOffset', 0) + a.get('byteOffset', 0); stride = v.get('byteStride', width * k)
    return [struct.unpack('<' + fmt * k, b[start + i * stride:start + i * stride + width * k]) for i in range(a['count'])]

def _qmat(q):
    x, y, z, w = q; n = (x * x + y * y + z * z + w * w) ** 0.5 or 1.0; x, y, z, w = x / n, y / n, z / n, w / n
    return [[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
            [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
            [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]]

def _slerp(a, b, t):
    d = sum(p * q for p, q in zip(a, b))
    if d < 0: b, d = [-q for q in b], -d
    if d > 0.9995:
        r = [p + t * (q - p) for p, q in zip(a, b)]
    else:
        import math
        th = math.acos(min(1.0, d)); s = math.sin(th)
        r = [(math.sin((1 - t) * th) * p + math.sin(t * th) * q) / s for p, q in zip(a, b)]
    n = sum(x * x for x in r) ** 0.5 or 1.0
    return [x / n for x in r]

def _mul(A, B):
    return [[sum(A[i][k] * B[k][j] for k in range(4)) for j in range(4)] for i in range(4)]

def _inverse_rigid(M):   # rotation x scale + translation: the general 4x4 inverse by Gauss-Jordan
    n = 4; A = [row[:] + [1.0 if i == j else 0.0 for j in range(n)] for i, row in enumerate(M)]
    for c in range(n):
        p = max(range(c, n), key=lambda r: abs(A[r][c])); A[c], A[p] = A[p], A[c]
        piv = A[c][c]; A[c] = [x / piv for x in A[c]]
        for r in range(n):
            if r != c:
                f = A[r][c]; A[r] = [x - f * y for x, y in zip(A[r], A[c])]
    return [row[n:] for row in A]

def _apply(M, p):
    return [sum(M[i][k] * p[k] for k in range(3)) + M[i][3] for i in range(3)]

class _Rig:
    def __init__(self, path):
        self.g, self.b = _glb(path); self.nodes = self.g['nodes']
        self.parent = {c: i for i, n in enumerate(self.nodes) for c in n.get('children', [])}
        self.clips = {}
        for a in self.g.get('animations', []):
            chans = []
            for c in a['channels']:
                s = a['samplers'][c['sampler']]
                chans.append((c['target']['node'], c['target']['path'], [x[0] for x in _read(self.g, self.b, s['input'])], _read(self.g, self.b, s['output'])))
            self.clips[a.get('name', '')] = chans

    def joint(self, name):
        found = [i for i, n in enumerate(self.nodes) if n.get('name') == name]
        bare = [i for i in found if 'mesh' not in self.nodes[i]]
        return (bare or found or [None])[0]

    def span(self, clip):
        times = [x for _, _, ts, _ in self.clips[clip] for x in ts]
        return min(times), max(times)

    def world(self, clip, t):
        trs = {i: [list(n.get('translation', [0, 0, 0])), list(n.get('rotation', [0, 0, 0, 1])), list(n.get('scale', [1, 1, 1]))]
               for i, n in enumerate(self.nodes)}
        for node, path, times, values in (self.clips[clip] if clip else []):
            k = 0
            while k + 1 < len(times) and times[k + 1] <= t: k += 1
            k2 = min(k + 1, len(times) - 1)
            u = 0.0 if k == k2 or times[k2] == times[k] else min(1.0, max(0.0, (t - times[k]) / (times[k2] - times[k])))
            slot = {'translation': 0, 'rotation': 1, 'scale': 2}[path]
            a, b = list(values[k]), list(values[k2])
            trs[node][slot] = _slerp(a, b, u) if slot == 1 else [p + u * (q - p) for p, q in zip(a, b)]
        done = {}
        def w(i):
            if i in done: return done[i]
            tr, r, s = trs[i]; R = _qmat(r)
            M = [[R[r_][c] * s[c] for c in range(3)] + [tr[r_]] for r_ in range(3)] + [[0, 0, 0, 1]]
            done[i] = _mul(w(self.parent[i]), M) if i in self.parent else M
            return done[i]
        for i in range(len(self.nodes)): w(i)
        return done

    def tip(self, lower):
        rest = self.world(None, 0); inv = _inverse_rigid(rest[lower]); reach = 0.0
        for c in self.nodes[lower].get('children', []) + [lower]:
            if 'mesh' not in self.nodes[c]: continue
            M = _mul(inv, rest[c])
            for prim in self.g['meshes'][self.nodes[c]['mesh']]['primitives']:
                for v in _read(self.g, self.b, prim['attributes']['POSITION']):
                    reach = max(reach, _apply(M, v)[1])
        return reach

def ground_speeds(path, legs, clips, samples=120):
    """{clip: model units per second its planted feet move at rate 1}, averaged over the legs."""
    rig = _Rig(path); out = {}
    tips = [(rig.joint(lower), rig.tip(rig.joint(lower))) for _, lower in legs]
    for clip in clips:
        if clip not in rig.clips: continue
        t0, t1 = rig.span(clip); d = t1 - t0
        if d <= 0: continue
        speeds = []
        frames = [rig.world(clip, t0 + d * k / samples) for k in range(samples + 1)]
        for node, reach in tips:
            P = [_apply(f[node], [0.0, reach, 0.0]) for f in frames]
            ys = [p[1] for p in P]; low = min(ys); lift = max(ys) - low
            down = [y < low + max(0.03, 0.12 * lift) for y in ys]
            moves = [((P[k + 1][0] - P[k][0]) ** 2 + (P[k + 1][2] - P[k][2]) ** 2) ** 0.5 / (d / samples)
                     for k in range(samples) if down[k] and down[k + 1]]
            if moves: speeds.append(sum(moves) / len(moves))
        out[clip] = round(sum(speeds) / len(speeds), 3) if speeds else 0.0
    return out

def glb_clips(path):
    with open(path, 'rb') as f:
        data = f.read()
    n = struct.unpack('<I', data[12:16])[0]
    return [a.get('name', '') for a in json.loads(data[20:20 + n]).get('animations', [])]

def fnv(data):
    h = 1469598103934665603
    for b in data.replace(b'\r\n', b'\n'):
        h = ((h ^ b) * 1099511628211) & 0xFFFFFFFFFFFFFFFF
    return h

def read_meta(path):
    try:
        return dict(l.strip().split('=', 1) for l in open(path, encoding='utf-8', errors='ignore') if '=' in l)
    except OSError:
        return {}

def readme(done):
    out = ['# Set 1 animation controllers', '',
           'Written by `Tools/make_controllers.py`. Naming: `AC_` + the model\'s file name, so `AC_LEGS_Biped` drives `LEGS_Biped.glb`. '
           'Change a controller in the script OR in the Animator panel, not both: the panel shows a notice on a file the script wrote, a Save there makes it yours, and the script then leaves it alone (`--force` writes over it). Run the script again after every model re-export '
           '(controllers store clip numbers, and the numbers move when a model gains a clip; each state also names its clip, which the engine uses first).', '',
           'Scripts only set parameters (`SetTrigger`, `SetBool`, `SetInteger`, `SetFloat`). A part that does not have a parameter '
           'returns false and ignores it, so the same calls can be sent to legs, torso, head and weapon alike.', '',
           '## A melee hit', '',
           '1. On every body part (legs, torso, head): `SetInteger("Weapon", 1 sword / 2 mace / 3 axe)`, `SetInteger("Side", 0 left / 1 right)`, '
           '`SetInteger("Combo", 1..3)`, then `SetTrigger("Attack")`.',
           '2. The part plays the attack, then its recovery, then goes back to idle by itself.',
           '3. To chain, set the next `Combo` and fire `Attack` again. It cuts in at once, so wait for the clip\'s `cancel` marker '
           '(see `<MODEL>.clips.json`).',
           '4. Only fire `Attack` with a Weapon the part knows (1, 2, 3). A trigger nothing answers stays set and goes off later.',
           '5. The same goes for a blaster\'s `Fire` and `Spin`: they only start from idle, so one fired mid-attack waits and '
           'plays when the part is idle again. Call `ResetTrigger` if that is not wanted. `ShoulderFire` on the torsos plays at once, '
           'on top of whatever the torso does: its recoil is on the torso\'s `Recoil` layer (animation plan step 6).', '',
           'Mace on the Specialist: Combo 1 = slam 1, 2 = slam 2, 3 = slam 1 again straight after slam 2 (so loop 2, 3, 2, 3...). '
           'Mace on the Spinner: fire `Attack` once and hold `AttackHeld` true; it hits once a second until `AttackHeld` goes false.', '']
    for c, path, clips in done:
        out += [f'## {os.path.basename(path)[:-len(".animcontroller")]}', '', f'Model: `{c.model}.glb`. {c.about}', '',
                '| Parameter | Type | Default | What it does |', '|---|---|---|---|']
        out += [f'| `{p["name"]}` | {p["type"]} | {"" if p["type"] == "Trigger" else p["default"]} | {n} |' for p, n in zip(c.params, c.notes)]
        out += ['', 'States: ' + ', '.join(f'{s["name"]}' for s in c.states) + '.', '']
        for l in c.layers:   # step 6
            out += [f'Layer `{l.name}` ({l.blend}, weight {l.weight:g}, ' + (f'bones {", ".join(l.mask)}' if l.mask else 'every bone') +
                    '): ' + ', '.join(f'{s["name"]}' for s in l.states) + '.', '']
    return '\n'.join(out) + '\n'

def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args:
        print(__doc__); return 1
    assets = os.path.join(args[0], 'Assets'); apply = '--apply' in sys.argv; force = '--force' in sys.argv; kept = 0
    if not os.path.isdir(assets):
        print('No Assets folder in', args[0]); return 1
    done, failed = [], 0
    for c in controllers():
        found = sorted(glob.glob(os.path.join(assets, 'Models', '**', c.model + '.glb'), recursive=True))
        need = sorted(c.clip_names())   # the layers' clips too (step 6)
        good, old = {}, []
        for p in found:                                   # a project can hold several copies of a model, some of them old
            clips = glb_clips(p)
            if all(n in clips for n in need):
                good.setdefault(tuple(clips.index(n) for n in need), []).append((p, clips))
            else:
                old.append(os.path.relpath(p, assets).replace(os.sep, '/'))
        target = os.path.join(assets, *c.out.split('/'))
        if not found:
            print(f'SKIPPED {c.out}: no {c.model}.glb in Assets/Models'); failed += 1; continue
        if not good:
            print(f'SKIPPED {c.out}: no copy of {c.model}.glb has all its clips (an old export?): {", ".join(old)}'); failed += 1; continue
        if len(good) > 1:
            print(f'SKIPPED {c.out}: the copies of {c.model}.glb number their clips differently; re-copy the latest export over all of: '
                  + ', '.join(os.path.relpath(p, assets) for v in good.values() for p, _ in v)); failed += 1; continue
        copies = next(iter(good.values())); clips = copies[0][1]
        if c.feet:   # measure the trees' motions from the legs of the first good copy (step 7c)
            tree_clips = sorted({m[0] for s in c.states if 'blend' in s for m in s['blend']['motions']})
            c.ground = ground_speeds(copies[0][0], c.feet, tree_clips)
            c.ground.update({n: v for n, v in AUTHORED_GROUND.items() if n in tree_clips})
        text = c.encode(clips)
        try:
            on_disk = json.load(open(target, encoding='utf-8')); same = on_disk == json.loads(text)
        except (OSError, ValueError):
            on_disk = None; same = False
        if isinstance(on_disk, dict) and 'editor' in on_disk and not force:   # saved in the Animator panel: the user's now
            print(f'KEPT        {c.out}  (saved in the Animator panel; --force writes over it)'); kept += 1
            done.append((c, c.out, clips)); continue
        meta = read_meta(target + '.meta')
        guid = int(meta['guid'], 16) if 'guid' in meta else fnv(('crucible-set1:' + c.out).encode())
        print(f'{"same       " if same else "WROTE      " if apply else "would write"} {c.out}  ({len(c.states)} states, {len(c.trans)} transitions)')
        print('               for ' + ', '.join(os.path.relpath(p, assets).replace(os.sep, '/') for p, _ in copies))
        if old:
            print('               NOT for the older copy ' + ', '.join(old))
        if apply and not same:
            os.makedirs(os.path.dirname(target), exist_ok=True)
            open(target, 'w', encoding='utf-8', newline='\n').write(text)
        if apply and 'guid' not in meta:
            open(target + '.meta', 'w', encoding='utf-8', newline='\n').write(f'guid={guid:016X}\nhash={fnv(text.encode()):016X}\npath={c.out}\n')
        done.append((c, c.out, clips))
    if apply and done:
        path = os.path.join(assets, 'Animation', 'Set1', 'README.md'); os.makedirs(os.path.dirname(path), exist_ok=True)
        open(path, 'w', encoding='utf-8', newline='\n').write(readme(done))
    if kept:
        print(f'{kept} controller(s) kept as saved in the Animator panel: what this script says about them is not in them')
    if failed:
        print(f'{failed} controller(s) skipped: see above')
    if not apply:
        print('Nothing was written. Run again with --apply.')
    return 0

if __name__ == '__main__':
    sys.exit(main())
