"""make_controllers.py - writes the Crucible animation controllers for the Set 1 golem parts, weapons and enemies.

Crucible controllers point at clips by NUMBER, and the numbers change every time a model gains or loses a clip.
This script holds every controller by clip NAME, reads the .glb files in Assets/Models to find today's numbers,
and writes the .animcontroller files. Since animation plan step 1 (18 Dec 2026) it also writes each state's
clip name ("clipName"), which the engine uses before the number, so a re-export no longer needs a run of this
to keep the right clips; run it again anyway after a re-export, to keep the numbers current.

    python make_controllers.py "<repo>/Project/Crucible Engine"             report only, changes nothing
    python make_controllers.py "<repo>/Project/Crucible Engine" --apply     write the controllers

Naming: Assets/Animation/Set1/AC_<model file name>.animcontroller, so AC_LEGS_Biped drives LEGS_Biped.glb.
It never touches a controller outside Animation/Set1. It also writes Set1/README.md (every parameter, for scripts).

WARNING: it overwrites the AC_ files. Changes made to them in the editor's Animator window are lost on the next
run; make lasting changes here instead. Plain Python 3, nothing to install.
"""
import glob, json, os, re, struct, sys

NONE = 4294967295          # "no clip": the model's rest pose
ANY = 'Any'
# The Spinner's Spin: how fast its loop plays. The SpinLoop clip is one turn in 0.4 s (2.5 turns a second), so 1.5
# gives 3.75. SpinStart and SpinEnd stay as authored. MechPlayer's spinTurnsPerSecond (MechBodyAnimation.cs) is
# 2.5 x this: change the two together, or a spinning sword's hits no longer come once a turn.
SPIN_LOOP_SPEED = 1.5

# ------------------------------------------------------------------------------------------------ builder
class Controller:
    def __init__(self, out, model, about):
        self.out, self.model, self.about = out, model, about
        self.params, self.states, self.trans, self.notes = [], [], [], []

    def param(self, name, kind, default=None, note=''):
        if default is None:
            default = {'Float': 0.0, 'Integer': 0, 'Bool': False, 'Trigger': False}[kind]
        self.params.append({'name': name, 'type': kind, 'default': default}); self.notes.append(note)

    def state(self, name, clip, speed=1.0, loop=True):
        assert name not in [s['name'] for s in self.states], name
        self.states.append({'name': name, 'clip': clip, 'speed': float(speed), 'loop': loop}); return name

    def has(self, name):
        return name in [s['name'] for s in self.states]

    def go(self, src, dst, when=(), fade=0.05, exit=None, offset=0.0, again=False, cut=False):
        """when: ('Name',) = trigger/bool is set, ('Name', False) = bool is off, ('Name', '>', 1.5) etc.
        cut: may start while a crossfade is still running ("Can interrupt a blend", animation plan step 1)."""
        self.trans.append((src, dst, list(when), fade, exit, offset, again, cut))

    def encode(self, clips):
        p_index = {p['name']: i for i, p in enumerate(self.params)}
        s_index = {s['name']: i for i, s in enumerate(self.states)}
        missing = sorted({s['clip'] for s in self.states if s['clip'] is not None and s['clip'] not in clips})
        if missing:
            raise KeyError(f'{self.model}.glb has no clip named {missing}')
        states = [{'name': s['name'], 'clip': NONE if s['clip'] is None else clips.index(s['clip']),
                   **({} if s['clip'] is None else {'clipName': s['clip']}),
                   **{k: v for k, v in s.items() if k not in ('name', 'clip')}} for s in self.states]
        modes = {'>': 'Greater', '<': 'Less', '==': 'Equals', '!=': 'NotEqual'}
        out = []
        for src, dst, when, fade, exit_time, offset, again, cut in self.trans:
            conds = []
            for w in when:
                kind = self.params[p_index[w[0]]]['type']
                if len(w) == 1:   conds.append({'parameter': p_index[w[0]], 'mode': 'If'})
                elif len(w) == 2: conds.append({'parameter': p_index[w[0]], 'mode': 'If' if w[1] else 'IfNot'})
                else:             conds.append({'parameter': p_index[w[0]], 'mode': modes[w[1]],
                                                'value': int(w[2]) if kind == 'Integer' else float(w[2])})
            t = {'from': ANY if src == ANY else s_index[src], 'to': s_index[dst], 'duration': fade, 'offset': offset,
                 'hasExitTime': exit_time is not None, 'exitTime': 1.0 if exit_time is None else exit_time,
                 'canTransitionToSelf': again, **({'interruptible': True} if cut else {}), 'conditions': conds}
            out.append(t)
        return json.dumps({'version': 1, 'entryState': 0, 'parameters': self.params, 'states': states, 'transitions': out}, indent=2)

# ------------------------------------------------------------------------------------------------ shared pieces
SIDES = (('L', 0), ('R', 1))
# The blend into a melee attack. MechPlayer starts an attack only once the body's last move has reached its
# cancel frame (after its hit), so this blends the new swing in from the last one's follow-through
# (19 Dec 2026: 0.1 to try; it was 0.05).
ATTACK_FADE = 0.1
WEAPON = {'Sword': 1, 'Mace': 2, 'Axe': 3}

def melee_params(c):
    c.param('Attack', 'Trigger', note='start the melee move chosen by Weapon / Combo / Side')
    c.param('Weapon', 'Integer', 0, '1 = sword, 2 = mace, 3 = throwing axe')
    c.param('Combo', 'Integer', 1, 'which hit of the combo: 1, 2 or 3')
    c.param('Side', 'Integer', 0, 'which arm holds the weapon: 0 = left, 1 = right')

def strike(c, prefix, base, weapon, combo, attack, recover, side, side_value):
    """Any -> attack -> recover -> base. Firing Attack again (next Combo, or the other arm) cuts in from wherever
    it is, a running crossfade included (cut=True): otherwise an attack that comes within the last one's 0.05 s
    blend waits for it and plays late against a hit timed from the press (the left / right melee trouble, 18 Dec).
    Since 19 Dec MechPlayer only sends Attack once the last move has reached its cancel frame, so the cut is into
    its follow-through, never before its hit."""
    a = c.state(f'{attack}_{side}', f'{prefix}{attack}_{side}', loop=False)
    when = [('Attack',), ('Weapon', '==', WEAPON[weapon]), ('Side', '==', side_value)]
    if combo:
        when.append(('Combo', '==', combo))
    c.go(ANY, a, when, fade=ATTACK_FADE, again=True, cut=True)
    if recover:
        r = f'{recover}_{side}'
        if not c.has(r):
            c.state(r, f'{prefix}{recover}_{side}', loop=False)
            c.exits.append((r, base, 0.15))
        c.exits.append((a, r, 0.03))
    else:
        c.exits.append((a, base, 0.15))

def specialist_melee(c, prefix, base):
    for side, v in SIDES:
        strike(c, prefix, base, 'Sword', 1, 'SwordSlash1_Attack', 'SwordSlash1_Recover', side, v)
        strike(c, prefix, base, 'Sword', 2, 'SwordSlash2_Attack', 'SwordSlash2_Recover', side, v)
        strike(c, prefix, base, 'Sword', 3, 'SwordThrust3_Attack', 'SwordThrust3_Recover', side, v)
        strike(c, prefix, base, 'Mace', 1, 'MaceSlam1_Attack', 'MaceSlam1_Recover', side, v)
        strike(c, prefix, base, 'Mace', 2, 'MaceSlam2_Attack', 'MaceSlam2_Recover', side, v)
        strike(c, prefix, base, 'Mace', 3, 'MaceSlam1_AttackChain', 'MaceSlam1_Recover', side, v)
        strike(c, prefix, base, 'Axe', None, 'AxeThrow', None, side, v)

def finish(c):
    for src, dst, fade in c.exits:           # "when the clip ends" links go last: lowest priority
        c.go(src, dst, fade=fade, exit=1.0)

# ------------------------------------------------------------------------------------------------ legs
def legs(out, model, prefix):
    c = Controller(out, model, 'Legs. Pose and Speed are what MechPlayer sends, as with the old "Mech Legs" controller, but the cycle plays slower for the same speed (see the tiers in make_controllers.py); the rest is new.')
    c.exits = []
    c.param('Pose', 'Integer', 0, '0 stand, 1 move, 2 boost, 3 boost stop, 4 in the air (MechPlayer.LegPose)')
    c.param('Speed', 'Float', 0.0, 'ground speed in m/s; picks how fast the jog plays')
    c.param('Strafe', 'Float', 0.0, 'above 0.6 = moving left, below -0.6 = moving right, else forward')
    melee_params(c)
    c.param('PowerUp', 'Trigger', note='play the power-up clip once')
    idle = c.state('Neutral', prefix + 'Idle')
    # How fast the cycle plays at each ground speed. The jog covers 3.9 m/s at speed 1, so matching the feet exactly
    # would be Speed / 3.9; the faster tiers sit below that on purpose (a 10 m/s mech at 2.6 cycles a second looks
    # frantic). The old "Mech Legs" tiers were 1 / 2 / 3.3 / 4. Below 2.5 m/s the walk clip is used instead.
    tiers = (('Walk', 0, 1.2, None, 2.5), ('Slow', 1, 0.95, 2.5, 4.5), ('', 1, 1.25, 4.5, 6.5), ('Fast', 1, 1.6, 6.5, 9.0),
             ('Run', 1, 2.0, 9.0, 12.0), ('Sprint', 1, 2.4, 12.0, None))
    ground = [(idle, [('Pose', '==', 0)], 0.0)]
    for label, clips, strafe in (('Locomotion', ('Walk', 'Jog'), [('Strafe', '>', -0.6), ('Strafe', '<', 0.6)]),
                                ('Strafe Left', ('StrafeWalk_L', 'StrafeJog_L'), [('Strafe', '>', 0.6)]),
                                ('Strafe Right', ('StrafeWalk_R', 'StrafeJog_R'), [('Strafe', '<', -0.6)])):
        for tier, which, speed, low, high in tiers:
            s_ = c.state(f'{label} {tier}'.strip(), prefix + clips[which], speed=speed)
            when = [('Pose', '==', 1)] + strafe
            if low is not None:  when.append(('Speed', '>', low))
            if high is not None: when.append(('Speed', '<', high))
            ground.append((s_, when, 0.0))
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
                c.go(src, dst, when, fade=0.08, offset=offset)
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
    fire = [c.state(f'CannonFire_{side}', f'Torso_CannonFire_{side}', loop=False) for side, _ in SIDES]
    for (side, v), s in zip(SIDES, fire):
        for src in [idle] + fire:                                       # from idle or another recoil: never cuts a melee move short
            c.go(src, s, [('ShoulderFire',), ('ShoulderSide', '==', v)], fade=0.03, again=True)
        c.exits.append((s, idle, 0.15))
    s = c.state('PowerUp', P + 'PowerUp', loop=False)
    c.go(ANY, s, [('PowerUp',)], fade=0.1); c.exits.append((s, idle, 0.2))
    finish(c)
    return c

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
    """start -> hit (loops, one hit per loop, while AttackHeld) -> end -> base."""
    a = c.state(start, clip(start), loop=False); h = c.state(hit, clip(hit)); e = c.state(end, clip(end), loop=False)
    c.go(base, a, when, fade=0.05)                                    # only from rest: it cannot restart itself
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
                   [('Attack',), ('Weapon', '==', WEAPON['Mace']), ('Side', '==', v)], clip=lambda n: P + n)
    s = c.state('ShoulderFire', P + 'ShoulderFire', loop=False)
    c.go(idle, s, [('ShoulderFire',)], fade=0.03); c.go(s, s, [('ShoulderFire',)], fade=0.03, again=True)
    c.exits.append((s, idle, 0.15))
    a = c.state('SpinStart', P + 'SpinStart', loop=False); l = c.state('SpinLoop', P + 'SpinLoop', speed=SPIN_LOOP_SPEED); e = c.state('SpinEnd', P + 'SpinEnd', loop=False)
    c.go(idle, a, [('Spin',)], fade=0.08)
    c.go(a, l, fade=0.0, exit=1.0)
    c.go(l, e, [('Spin', False)], fade=0.0, exit=0.999)
    c.exits.append((e, idle, 0.15))
    finish(c)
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
    c.param('Combo', 'Integer', 1, 'Style 0 only: 1 = slam 1, 2 = slam 2, 3 = slam 1 again straight after slam 2')
    c.param('Style', 'Integer', 0, '0 = Specialist slams, 1 = Spinner spin combo')
    c.param('AttackHeld', 'Bool', False, 'Style 1: keep true while the button is held')
    for combo, attack, recover in ((1, 'Slam1_Attack', 'Slam1_Recover'), (2, 'Slam2_Attack', 'Slam2_Recover'), (3, 'Slam1_AttackChain', 'Slam1_Recover')):
        a = c.state(attack, 'Mace_' + attack, loop=False)
        c.go(ANY, a, [('Attack',), ('Style', '==', 0), ('Combo', '==', combo)], fade=0.05, again=True)
        if not c.has(recover):
            c.state(recover, 'Mace_' + recover, loop=False); c.exits.append((recover, 'Hold', 0.15))
        c.exits.append((a, recover, 0.03))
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
    c.param('Cancel', 'Trigger', note='stop charging without firing')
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
    c.param('Cancel', 'Trigger', note='stop an attack or a charge'); c.param('Attack', 'Trigger', note='melee attack')

def fodder(out):
    """Same states, order and timings as the team's "Enemy Fodder" controller (so EnemyAnimation drives it unchanged), plus sword attacks."""
    P = 'Fodder_'
    c = Controller(out, 'ENEMY_Fodder', 'Fodder enemy. Behaves like the old "Enemy Fodder" controller; AttackType is new. Needs the NEW ENEMY_Fodder.glb (19 clips).')
    fodder_params(c)
    c.param('AttackType', 'Integer', 0, 'which melee clip Attack plays: 0 slash (as before), 1 sword slash left, 2 sword slash right, 3 sword slam')
    idle = c.state('Idle', P + 'Idle')
    move = [c.state('Walk', P + 'Walk'), c.state('Jog', P + 'Jog'), c.state('StrafeWalkLeft', P + 'StrafeWalk_L'),
            c.state('StrafeWalkRight', P + 'StrafeWalk_R'), c.state('StrafeJogLeft', P + 'StrafeJog_L'), c.state('StrafeJogRight', P + 'StrafeJog_R')]
    hits = [c.state(n, P + 'HitReact_' + k, loop=False) for n, k in (('HitFront', 'Front'), ('HitBack', 'Back'), ('HitLeft', 'Left'), ('HitRight', 'Right'))]
    cs = c.state('CannonChargeStart', P + 'CannonChargeStart', loop=False); cl = c.state('CannonChargeLoop', P + 'CannonChargeLoop')
    cf = c.state('CannonFire', P + 'CannonFire', loop=False); ms = c.state('MeleeSlash', P + 'MeleeSlash', speed=1.19, loop=False)
    swords = [c.state(n, P + n, speed=1.19, loop=False) for n in ('SwordSlash_L', 'SwordSlash_R', 'SwordSlam')]   # same speed-up as MeleeSlash, so the hit lands when the enemy's attack does
    for i, s in enumerate(swords):
        c.go(ANY, s, [('Attack',), ('AttackType', '==', i + 1)], fade=0.05)
        c.go(s, idle, [('Cancel',)], fade=0.25); c.go(s, idle, fade=0.25, exit=0.9)
    c.go(ANY, ms, [('Attack',)], fade=0.05)
    c.go(ms, idle, [('Cancel',)], fade=0.25); c.go(ms, idle, fade=0.25, exit=0.9)
    c.go(ANY, cf, [('Fire',)], fade=0.05); c.go(ANY, cs, [('Charge',)], fade=0.15)
    c.go(cs, idle, [('Cancel',)], fade=0.25); c.go(cl, idle, [('Cancel',)], fade=0.25)
    c.go(cs, cl, fade=0.1, exit=1.0); c.go(cf, idle, fade=0.3, exit=0.71)
    for i, h in enumerate(hits):
        c.go(ANY, h, [('Hit',), ('HitDirection', '==', i)], fade=0.05)
    for h in hits:
        c.go(h, idle, fade=0.2, exit=0.6)
    slow = [('Speed', '>', 0.3), ('Speed', '<', 2.9)]; fast = [('Speed', '>', 2.9)]
    mid = [('Strafe', '<', 0.6), ('Strafe', '>', -0.6)]; left = [('Strafe', '>', 0.6)]; right = [('Strafe', '<', -0.6)]
    want = {idle: [('Speed', '<', 0.3)], move[0]: slow + mid, move[1]: fast + mid, move[2]: slow + left, move[3]: slow + right, move[4]: fast + left, move[5]: fast + right}
    for src in [idle] + move:
        for dst in [idle] + move:
            if src != dst:
                c.go(src, dst, want[dst], fade=0.25)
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
    return [legs(o('LEGS_Biped'), 'LEGS_Biped', 'LegsBiped_'), legs(o('LEGS_Ball'), 'LEGS_Ball', 'LegsBall_'),
            torso_specialist(o('TORSO_Specialist')), head_specialist(o('HEAD_Specialist')), torso_spinner(o('TORSO_Spinner')),
            sword(o('ARM_CrystalSword')), blaster(o('ARM_Blaster')), mace(o('ARM_CrystalMace')), axe(o('ARM_ThrowingAxe')), axe_flying(o('ARM_ThrowingAxe_Flying')),
            shoulder(o('SHOULDER_Cannon'), 'SHOULDER_Cannon', 'Cannon_'), shoulder(o('SHOULDER_Sniper'), 'SHOULDER_Sniper', 'Sniper_', reload=True),
            fodder(o('ENEMY_Fodder')), elite(o('ENEMY_Elite'))]

# ------------------------------------------------------------------------------------------------ files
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
           'Do not edit these in the Animator window: the next run overwrites them. Change the script instead, and run it again after every model re-export '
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
           '5. The same goes for `ShoulderFire`, a blaster\'s `Fire` and `Spin`: they only start from idle, so one fired mid-attack waits and '
           'plays when the part is idle again. Call `ResetTrigger` if that is not wanted.', '',
           'Mace on the Specialist: Combo 1 = slam 1, 2 = slam 2, 3 = slam 1 again straight after slam 2 (so loop 2, 3, 2, 3...). '
           'Mace on the Spinner: fire `Attack` once and hold `AttackHeld` true; it hits once a second until `AttackHeld` goes false.', '']
    for c, path, clips in done:
        out += [f'## {os.path.basename(path)[:-len(".animcontroller")]}', '', f'Model: `{c.model}.glb`. {c.about}', '',
                '| Parameter | Type | Default | What it does |', '|---|---|---|---|']
        out += [f'| `{p["name"]}` | {p["type"]} | {"" if p["type"] == "Trigger" else p["default"]} | {n} |' for p, n in zip(c.params, c.notes)]
        out += ['', 'States: ' + ', '.join(f'{s["name"]}' for s in c.states) + '.', '']
    return '\n'.join(out) + '\n'

def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args:
        print(__doc__); return 1
    assets = os.path.join(args[0], 'Assets'); apply = '--apply' in sys.argv
    if not os.path.isdir(assets):
        print('No Assets folder in', args[0]); return 1
    done, failed = [], 0
    for c in controllers():
        found = sorted(glob.glob(os.path.join(assets, 'Models', '**', c.model + '.glb'), recursive=True))
        need = sorted({s['clip'] for s in c.states if s['clip'] is not None})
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
        text = c.encode(clips)
        try:
            same = json.load(open(target, encoding='utf-8')) == json.loads(text)
        except (OSError, ValueError):
            same = False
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
    if failed:
        print(f'{failed} controller(s) skipped: see above')
    if not apply:
        print('Nothing was written. Run again with --apply.')
    return 0

if __name__ == '__main__':
    sys.exit(main())
