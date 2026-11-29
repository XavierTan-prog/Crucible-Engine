"""set_carousel.py - the main menu's torso carousel: two torsos only (Specialist, Spinner), further apart.
    python set_carousel.py "<repo>/Project/Crucible Engine" [--apply]
With two slots they stand opposite each other on the ring, 2 x ringRadius apart."""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pf
from migrate_weapons import Repo
from add_spinner import field
RADIUS = 5.0
def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args: print(__doc__); return 1
    repo = Repo(args[0]); apply = '--apply' in sys.argv
    want = {'torso1': repo.id('Prefabs/Torsos/Torso Plain.cprefab'), 'torso2': repo.id('Prefabs/Torsos/Torso Spinner.cprefab'), 'torso3': 0, 'torso4': 0, 'torso5': 0, 'torso6': 0}
    doc = pf.Doc(os.path.join(repo.assets, 'Scenes', 'Game', 'Main Menu Scene V2.scene')); n = 0
    for e in doc.data['entities']:
        sc = e['components'].get('ScriptComponent') or {}
        for s in sc.get('scripts', [sc] if sc.get('class') else []):
            if s.get('class') != 'TorsoSelector': continue
            for f in s['fields']:
                if f['name'] in want and f.get('assetId', 0) != want[f['name']]: f['assetId'] = want[f['name']]; n += 1
            r = next((f for f in s['fields'] if f['name'] == 'ringRadius'), None)
            if r is None: r = field('TorsoSelector', 'ringRadius', 'Float'); s['fields'].append(r); r['single'] = None
            if pf.num(r['single']) != RADIUS: r['single'] = pf.F(RADIUS); n += 1
    print('%d change(s): two torsos (Torso Plain, Torso Spinner), ringRadius %g' % (n, RADIUS) if n else 'nothing to change')
    if apply and n: doc.save()
    if not apply: print('Nothing was written. Run again with --apply.')
if __name__ == '__main__': sys.exit(main())
