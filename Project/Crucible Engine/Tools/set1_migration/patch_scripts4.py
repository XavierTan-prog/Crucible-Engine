"""Fourth round: melee hits follow the animation, Spin becomes an area with damage per second."""
import sys, os
HERE = os.path.dirname(os.path.abspath(__file__)); root = sys.argv[1]; S = os.path.join(root, 'Assets', 'Scripts')
def patch(rel, pairs):
    p = os.path.join(S, rel); raw = open(p, encoding='utf-8', newline='').read()
    crlf = '\r\n' in raw; s = raw.replace('\r\n', '\n')
    for a, b in pairs:
        if b in s: continue
        assert s.count(a) == 1, (rel, s.count(a), a[:70])
        s = s.replace(a, b)
    out = s.replace('\n', '\r\n') if crlf else s
    print(('patched ' if out != raw else 'unchanged ') + rel)
    if out != raw: open(p, 'w', encoding='utf-8', newline='').write(out)
def install(name):
    dst = os.path.join(S, 'Player', name); new = open(os.path.join(HERE, 'scripts', name), encoding='utf-8').read().replace('\r\n', '\n').replace('\n', '\r\n')
    same = os.path.exists(dst) and open(dst, encoding='utf-8', newline='').read() == new
    print(('unchanged' if same else 'wrote') + ' Player/' + name)
    if not same: open(dst, 'w', encoding='utf-8', newline='').write(new)
patch('Player/MechLoadout.cs', [
 ('        /// <summary>R: refill a partly empty magazine',
  '        /// <summary>Replaces the wait after the attack just made (melee: the clip\'s cancel time instead of 1 / FireRate).</summary>\n'
  '        public void SetReadyIn(float now, float seconds) { readyStartedAt = now; readyAt = now + Math.Max(0f, seconds); }\n\n'
  '        /// <summary>R: refill a partly empty magazine'),
])
patch('Player/MechPlayer.cs', [
 ('            if (weapon.IsMelee) { StartMelee(weapon, origin); return; }', '            if (weapon.IsMelee) { QueueMelee(weapon); return; }   // lands on the clip\'s hit frame: MechBodyAnimation.cs'),
])
install('MechBodyAnimation.cs'); install('MechAbilityVfx.cs')
