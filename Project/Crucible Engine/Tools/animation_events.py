"""animation_events.py - writes the clips' events (<MODEL>.animevents beside each model) for the Set 1 models.

Animation plan step 3 (20 Dec 2026). An event belongs to a clip; the engine reads a model's events from the file beside
it (Engine/src/Animation/AnimationEvents.h) and the scripts hear them as EntityScript.OnAnimationEvent. This script makes
those files from two sources, each tagged with "auto", so that running it again replaces only its own events:

  markers  the Blender markers in Assets/Animation/**/<MODEL>.clips.json: fire, cancel, impact, land, release,
           charge_start, boost, brake, takeoff ... become Fire, Cancel, Impact, Land, Release, ChargeStart, Boost, Brake,
           TakeOff (a trailing side, as in look_L or plant_BR, goes to the event's text). Skipped for a clip whose
           length changed since the markers were written (the markers may no longer be on the right frames).
  feet     a Footstep at each foot's touchdown in the locomotion clips (the walk / jog / run / strafe / back motions of
           the controllers that measure their feet in make_controllers.py: the biped legs and the golem), measured from
           the legs, with the foot in its text ("L", "R"; the golem "FL", "FR", "BL", "BR"). These replace the clips'
           step_ markers, which predate most of the clips; the two are compared in the report.
  timing   the gameplay moments of the attack clips (animation plan step 5, 21 Dec 2026): Hit (the damage lands),
           Cancel (the next attack may start), Trail (a window: the weapon's trail is lit), Active (a window: a hit area
           stays live: the Spinner's sword hit 3, and Spin from when the blade moves), Release (the throwing axe leaves
           the hand), on the torsos' and the golems' attack clips. They are put on the frames the scripts used before
           (MechBodyAnimation.MoveTiming, MechMaceCombo, swordSpinHitSeconds, SpinContactDelay, axeReleaseSeconds, the
           golems' 0.7 s / 0.6 Release At), so nothing plays differently when the scripts start to follow the clips.
           TIMINGS below lists them; a clip whose length changed is skipped (its frames may no longer fit).

Events added by hand (no "auto", e.g. in the Animator panel's Timeline, where moving a tool's event makes it yours) are
kept as they are, and no tool event is added to a clip that has one of the same name by hand.

    python animation_events.py "<repo>/Project/Crucible Engine"             report only, changes nothing
    python animation_events.py "<repo>/Project/Crucible Engine" --apply     write the files (and a .meta for a new one)

A model can have several copies in Assets/Models; each gets its own file, from its own clips. Plain Python 3, nothing to
install (it uses make_controllers.py, next to it, to read the models).
"""
import glob, json, os, struct, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_controllers as mc   # noqa: E402  (the .glb reader and the controllers' legs)

MARKERS, FEET, TIMING = 'markers', 'feet', 'timing'
TOOLS = (MARKERS, FEET, TIMING)   # the "auto" tags this script owns (running it again replaces them)
SIDES = ('FL', 'FR', 'BL', 'BR', 'L', 'R')
RENAMED = {'step': 'Footstep', 'plant': 'Footstep', 'tap': 'FootTap', 'takeoff': 'TakeOff'}
FPS = 30.0            # the Set 1 clips' rate, when a clips.json does not say
MIN_SWING = 0.08      # a foot must be up for this much of the cycle before its touchdown counts (not noise)


# ---------------------------------------------------------------------------------------------------- timing (step 5)
# The attack clips' gameplay moments, by model and clip: (frames the clip has, [(name, frame), (name, frame, to frame)]),
# frames at 30 fps. A window's frames may be fractional (the trails were timed in seconds).
LEAD, TAIL = 0.22, 0.12   # s of play the trails were lit before the hit and after it (MechBodyAnimation.trailLead/TailSeconds)


def strike(hit, cancel, speed=1.0, active_until=None):
    """A melee swing: Hit and Cancel on their frames, the Trail lit from LEAD s of play before the hit to TAIL s after it
    (or after its Active window, which keeps the hit area live from the hit to active_until). A state played faster
    than 1 (the chained mace slams, 1.2) shows its clip faster, so its trail's clip frames are that much further out."""
    end = active_until if active_until is not None else hit
    events = [('Hit', hit), ('Cancel', cancel), ('Trail', max(0.0, hit - LEAD * speed * FPS), end + TAIL * speed * FPS)]
    if active_until is not None:
        events.append(('Active', hit, active_until))
    return events


SWORD = 1.2        # make_controllers.SWORD_SPEED: the Specialist's three sword attacks
MACE_CHAIN = 1.2   # make_controllers.MACE_CHAIN_SPEED: the Specialist's slam 2 and chained slam 1


def _sides(name, frames, events):
    return {name.format(side): (frames, events) for side in 'LR'}


TIMINGS = {
    # MoveTiming's Specialist rows: sword 22/27, 20/25, 23/28; every slam 25/31 (slam 2 and the chained 1 at 1.2 x).
    'TORSO_Specialist': {
        **_sides('TorsoSpecialist_SwordSlash1_Attack_{}', 34, strike(22, 27, SWORD)),
        **_sides('TorsoSpecialist_SwordSlash2_Attack_{}', 32, strike(20, 25, SWORD)),
        **_sides('TorsoSpecialist_SwordThrust3_Attack_{}', 36, strike(23, 28, SWORD)),
        **_sides('TorsoSpecialist_MaceSlam1_Attack_{}', 34, strike(25, 31)),
        **_sides('TorsoSpecialist_MaceSlam2_Attack_{}', 34, strike(25, 31, MACE_CHAIN)),
        **_sides('TorsoSpecialist_MaceSlam1_AttackChain_{}', 34, strike(25, 31, MACE_CHAIN)),
        # The finisher "Crush and skewer": the mace lands at 0.52 s, the sword at 0.98 s of a movement whose second clip
        # starts at 0.6 s. MechPlayer.DualMelee.cs has the same two moments (Mace First) and decides when the next attack
        # is free, so these Cancels only matter to who plays the clips on their own.
        **_sides('TorsoSpecialist_MaceCrush_Attack_{}', 27, strike(15.6, 18)),
        **_sides('TorsoSpecialist_SwordSkewer_Attack_{}', 57, strike(11.4, 37)),
        # The finisher "Big bonk": pulled back and over the top, down at 0.86 s. The Cancel is Sword First's Recovery
        # (MechPlayer.DualMelee.cs), which the game uses instead.
        **_sides('TorsoSpecialist_MaceBonk_Attack_{}', 78, [('Hit', 25.8), ('Cancel', 61.8), ('Trail', 18.6, 26.4)]),
        # Two swords in four clicks (Twin Sword in MechPlayer.DualMelee.cs has the same moments). The first and the last
        # clip have a hit of each arm, so two Hits: the game gives the first Hit to the first arm. Their Trail is the
        # first arm's; the second arm's is timed by the script. The Cancels are that list's Recovery, which the game uses.
        **_sides('TorsoSpecialist_SwordJabs_Attack_{}', 38, [('Hit', 10.2), ('Hit', 18.6), ('Cancel', 23.4), ('Trail', 6, 13)]),
        **_sides('TorsoSpecialist_SwordHeavy_Attack_{}', 42, [('Hit', 21), ('Cancel', 25.8), ('Trail', 15.6, 24.6)]),
        **_sides('TorsoSpecialist_SwordWhirl_Attack_{}', 39, [('Hit', 17.4), ('Cancel', 22.2), ('Trail', 11.4, 22)]),
        **_sides('TorsoSpecialist_SwordTwinSpin_Attack_{}', 43, [('Hit', 14.1), ('Hit', 17.1), ('Cancel', 30), ('Trail', 8, 20)]),
        **_sides('TorsoSpecialist_AxeThrow_{}', 56, [('Release', 25)]),    # MechAxeBoomerang.axeReleaseSeconds
    },
    # The Spinner: sword 21/28, 17/26, and hit 3 on 12 (cancel 40) live until 24 (swordSpinHitSeconds 0.4 s); the mace
    # combo's hits (MechMaceCombo: Start's frame 30, each loop's 20); Spin's blade moves from frame 14 (SpinContactDelay).
    'TORSO_Spinner': {
        **_sides('TorsoSpinner_SwordSlash1_Attack_{}', 34, strike(21, 28)),
        **_sides('TorsoSpinner_SwordSlash2_Attack_{}', 32, strike(17, 26)),
        **_sides('TorsoSpinner_SwordSpin3_Attack_{}', 44, strike(12, 40, active_until=24)),
        **_sides('TorsoSpinner_AxeThrow_{}', 56, [('Release', 25)]),
        # A melee weapon on both arms (Spinner in MechPlayer.DualMelee.cs has the same moments, and its Recovery is where
        # the Cancels are). As on the Specialist: a clip with several hits has a Hit for each, in the order they land, and
        # its Trail is that of the arm that hits first. Two maces: one hit a clip, the arms taking turns.
        **_sides('TorsoSpinner_SwordJabs_Attack_{}', 45, [('Hit', 20.4), ('Hit', 25.8), ('Cancel', 31.5), ('Trail', 14.4, 24.6)]),
        **_sides('TorsoSpinner_SwordHeavy_Attack_{}', 40, [('Hit', 16.8), ('Cancel', 26.1), ('Trail', 10.5, 20.7)]),
        **_sides('TorsoSpinner_SwordWhirl_Attack_{}', 42, [('Hit', 10.8), ('Hit', 18), ('Cancel', 28.5), ('Trail', 7.8, 21)]),
        **_sides('TorsoSpinner_SwordTwinSpin_Attack_{}', 74, [('Hit', 12), ('Hit', 16.8), ('Hit', 21), ('Hit', 27.6), ('Cancel', 44.1), ('Trail', 5.4, 31.2)]),
        **_sides('TorsoSpinner_MaceBonk_Attack_{}', 89, [('Hit', 28.2), ('Cancel', 64.2), ('Trail', 13.2, 28.8)]),
        **_sides('TorsoSpinner_MaceCrush_Attack_{}', 67, [('Hit', 18), ('Hit', 25.2), ('Cancel', 50.7), ('Trail', 10.2, 21)]),
        **_sides('TorsoSpinner_MaceTwin_Attack_{}', 57, [('Hit', 17.4), ('Cancel', 22.8), ('Trail', 8.4, 18.6)]),
        **_sides('TorsoSpinner_MaceSpin_Start_{}', 42, [('Hit', 30)]),
        **_sides('TorsoSpinner_MaceSpin_Hit_{}', 30, [('Hit', 20)]),
        'TorsoSpinner_SpinStart': (30, [('Active', 14, 30)]),
    },
    # The golems' swings: AC_ENEMY_Fodder plays them at 1.19 x so that frame 15 lands at 0.42 s, the 0.7 s / 0.6
    # Release At of their moves; the slam (no enemy plays it yet) comes down on 21, as its weapon socket stops there.
    'ENEMY_Fodder': {
        'Fodder_MeleeSlash': (40, [('Hit', 15)]),
        'Fodder_SwordSlash_L': (40, [('Hit', 15)]),
        'Fodder_SwordSlash_R': (40, [('Hit', 15)]),
        'Fodder_SwordSlam': (46, [('Hit', 21)]),
    },
    # The elite's slash, at speed 1: its Golem Elite Melee move lands at 1.3 s x 0.44 = 0.572 s, frame 17.
    'ENEMY_Elite': {
        'Elite_MeleeSlash': (44, [('Hit', 17)]),
    },
}


def timing_events(rig, model, notes):
    """{clip: [events]} from TIMINGS for the clips this copy of the model has, at the length they were timed for."""
    out = {}
    for clip, (frames, moments) in TIMINGS.get(model, {}).items():
        if clip not in rig.clips:
            notes.append(f'{clip}: not in this model: no timing events')
            continue
        t0, t1 = rig.span(clip)
        if abs((t1 - t0) * FPS - frames) > 0.5:
            notes.append(f'{clip}: timing events not made: the clip is {(t1 - t0) * FPS:.1f} frames now, they were for {frames}')
            continue
        events = []
        for moment in moments:
            name, start = moment[0], moment[1] / FPS
            e = {'name': name, 'time': short(start)}
            if len(moment) > 2:
                e['duration'] = short(max(0.0, moment[2] / FPS - start))
            e['auto'] = TIMING
            events.append(e)
        out[clip] = events
    return out


def short(x):
    """x as the shortest decimal that is the same 32-bit float (as the engine writes its numbers)."""
    f = struct.unpack('<f', struct.pack('<f', x))[0]
    for digits in range(6, 10):
        text = '%.*g' % (digits, f)
        if struct.unpack('<f', struct.pack('<f', float(text)))[0] == f:
            return float(text)
    return f


def marker_event(marker, fps):
    """A clips.json marker as an event, or None."""
    parts = [p for p in marker.get('name', '').split('_') if p]
    if len(parts) > 1 and parts[-1].isdigit():   # tap_FL_2: a second one in the clip
        parts = parts[:-1]
    side = parts[-1] if len(parts) > 1 and parts[-1] in SIDES else ''
    if side:
        parts = parts[:-1]
    if not parts:
        return None
    base = '_'.join(parts).lower()
    name = RENAMED.get(base) or ''.join(p[:1].upper() + p[1:] for p in parts)
    seconds = marker['frame'] / fps if 'frame' in marker else marker.get('seconds', 0.0)   # the frame is exact; seconds are rounded
    event = {'name': name, 'time': short(max(0.0, seconds))}
    if side:
        event['text'] = side
    event['auto'] = MARKERS
    return event


def side_of(bone):
    """'LegFront_Lower.L' -> 'FL', 'LegLower.R' -> 'R'."""
    where = 'F' if 'Front' in bone else 'B' if 'Back' in bone else ''
    hand = 'L' if bone.endswith('.L') else 'R' if bone.endswith('.R') else ''
    return where + hand


def touchdowns(rig, legs, clip, fps):
    """[(seconds, side)]: the frame each foot comes down in one cycle of a looping clip. A foot is down near its
    lowest (make_controllers.ground_speeds' rule); it comes down at the first frame of a stance where it has (all but)
    stopped dropping: it drops less than half a centimetre to the next frame, or under a quarter of what it dropped
    into this one (a foot that lands and then settles a little is down where it landed)."""
    t0, t1 = rig.span(clip)
    d = t1 - t0
    n = max(4, round(d * fps))
    if d <= 0:
        return []
    frames = [rig.world(clip, t0 + d * k / n) for k in range(n)]
    out = []
    for _, lower in legs:
        node = rig.joint(lower)
        if node is None:
            continue
        reach = rig.tip(node)
        ys = [mc._apply(f[node], [0.0, reach, 0.0])[1] for f in frames]
        low, lift = min(ys), max(ys) - min(ys)
        if lift < 0.02:
            continue   # never leaves the ground
        down = [y < low + max(0.03, 0.12 * lift) for y in ys]
        for k in range(n):
            if not down[k] or down[k - 1]:
                continue
            swing = 0
            while swing < n and not down[(k - 1 - swing) % n]:
                swing += 1
            if swing < MIN_SWING * n:
                continue   # a flicker, not a step
            j = k
            while j - k < n and down[(j + 1) % n]:
                dropping = ys[j % n] - ys[(j + 1) % n]
                if dropping < 0.005 or dropping <= 0.25 * (ys[(j - 1) % n] - ys[j % n]):
                    break
                j += 1
            out.append(((j % n) / fps, side_of(lower)))   # frame j
    return sorted(out)


def read_markers(assets):
    """{model: {clip: (frames, fps, [markers])}} from every <MODEL>.clips.json under Assets/Animation."""
    found = {}
    for path in sorted(glob.glob(os.path.join(assets, 'Animation', '**', '*.clips.json'), recursive=True)):
        try:
            data = json.load(open(path, encoding='utf-8-sig'))
        except (OSError, ValueError) as e:
            print(f'NOTE       {os.path.relpath(path, assets)}: unreadable ({e})')
            continue
        model = data.get('model') or os.path.basename(path)[:-len('.clips.json')]
        fps = float(data.get('fps') or FPS)
        for c in data.get('clips', []):
            found.setdefault(model, {})[c['name']] = (c.get('frames'), fps, c.get('markers', []))
    return found


def legs_and_clips():
    """{model: (legs, clips to measure)}: the locomotion trees' motions of each controller that measures its feet."""
    out = {}
    for c in mc.controllers():
        if not c.feet:
            continue
        clips = sorted({m[0] for s in c.states if 'blend' in s for m in s['blend']['motions']})
        legs, have = out.setdefault(c.model, (c.feet, set()))
        have.update(clips)
    return {m: (legs, sorted(clips)) for m, (legs, clips) in out.items()}


def clean(e):
    """An event with the keys the engine knows, in its order, optional ones only when set."""
    out = {'name': e['name'], 'time': e['time']}
    for key in ('duration', 'number', 'text', 'asset', 'auto'):
        if e.get(key):
            out[key] = e[key]
    return out


def encode(model, clips):
    """The file as the engine writes it (EncodeAnimationEvents): clips by name, events by time, two-space indent."""
    doc = {'version': 1, 'model': model,
           'clips': {name: [clean(e) for e in sorted(events, key=lambda e: e['time'])]
                     for name, events in sorted(clips.items()) if events}}
    return json.dumps(doc, indent=2, ensure_ascii=False) + '\n'


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args:
        print(__doc__)
        return 1
    assets = os.path.join(args[0], 'Assets')
    apply = '--apply' in sys.argv
    if not os.path.isdir(assets):
        print('No Assets folder in', args[0])
        return 1
    markers = read_markers(assets)
    feet = legs_and_clips()
    written = 0
    for model in sorted(set(markers) | set(feet) | set(TIMINGS)):
        copies = sorted(glob.glob(os.path.join(assets, 'Models', '**', model + '.glb'), recursive=True))
        if not copies:
            print(f'SKIPPED    {model}: no {model}.glb in Assets/Models')
            continue
        for path in copies:
            rel = os.path.relpath(path, assets).replace(os.sep, '/')
            rig = mc._Rig(path)
            mine = {}       # clip -> [events]
            notes = []
            measured = set()
            if model in feet:
                legs, wanted = feet[model]
                fps = FPS
                for clip in wanted:
                    if clip not in rig.clips:
                        continue
                    steps = touchdowns(rig, legs, clip, fps)
                    measured.add(clip)
                    mine.setdefault(clip, []).extend({'name': 'Footstep', 'time': short(t), 'text': side, 'auto': FEET} for t, side in steps)
            for clip, (frames, fps, list_) in markers.get(model, {}).items():
                if clip not in rig.clips or not list_:
                    continue
                t0, t1 = rig.span(clip)
                if frames and abs((t1 - t0) - frames / fps) > 0.5 / fps:
                    notes.append(f'{clip}: {len(list_)} marker(s) not used: the clip is {t1 - t0:.3f} s now, {frames / fps:.3f} s when they were made')
                    continue
                events = [e for e in (marker_event(m, fps) for m in list_) if e]
                if clip in measured:
                    steps = [e for e in events if e['name'] == 'Footstep']
                    if steps:
                        have = ' '.join(f'{e.get("text", "")}@{round(e["time"] * fps)}' for e in steps)
                        got = ' '.join(f'{e["text"]}@{round(e["time"] * fps)}' for e in mine.get(clip, []))
                        notes.append(f'{clip}: feet {got or "none"} (frames); its old step markers said {have}')
                    events = [e for e in events if e['name'] != 'Footstep']
                mine.setdefault(clip, []).extend(events)
            for clip, events in timing_events(rig, model, notes).items():
                mine.setdefault(clip, []).extend(events)
            if not any(mine.values()):
                continue
            target = os.path.splitext(path)[0] + '.animevents'
            kept = {}
            try:
                old = json.load(open(target, encoding='utf-8-sig'))
                for clip, events in old.get('clips', {}).items():
                    kept[clip] = [e for e in events if e.get('auto') not in TOOLS]
            except OSError:
                old = None
            except ValueError as e:
                print(f'SKIPPED    {rel}: its {os.path.basename(target)} is not valid JSON ({e}); fix or delete it first')
                continue
            clips = {c: list(kept.get(c, [])) for c in kept}
            for clip, events in mine.items():
                by_hand = {e['name'] for e in kept.get(clip, [])}
                skipped = [e['name'] for e in events if e['name'] in by_hand]
                if skipped:
                    notes.append(f'{clip}: has {", ".join(sorted(set(skipped)))} by hand: kept, none added')
                clips.setdefault(clip, []).extend(e for e in events if e['name'] not in by_hand)
            text = encode(model, clips)
            same = old is not None and json.loads(text) == old
            count = sum(len(v) for v in clips.values())
            hand = sum(len(v) for v in kept.values())
            label = 'same       ' if same else 'WROTE      ' if apply else 'would write'
            print(f'{label} {os.path.relpath(target, assets).replace(os.sep, "/")}  ({count} events in {len([c for c in clips if clips[c]])} clips'
                  + (f', {hand} by hand kept' if hand else '') + ')')
            for n in notes:
                print('               ' + n)
            if apply and not same:
                open(target, 'w', encoding='utf-8', newline='\n').write(text)
                written += 1
                meta = mc.read_meta(target + '.meta')
                if 'guid' not in meta:
                    virtual = os.path.relpath(target, assets).replace(os.sep, '/')
                    guid = mc.fnv(('crucible-animevents:' + virtual).encode())
                    open(target + '.meta', 'w', encoding='utf-8', newline='\n').write(
                        f'guid={guid:016X}\nhash={mc.fnv(text.encode()):016X}\npath={virtual}\n')
    if not apply:
        print('Nothing was written. Run again with --apply.')
    return 0


if __name__ == '__main__':
    sys.exit(main())
