"""split_menu_models.py - workaround for the golem turning white when a mission is entered from the main menu.

Seen 29 Nov: models that are in BOTH the menu scene and the mission (LEGS_Biped, HEAD_Specialist, TORSO_Specialist)
lose their textures on the play-time scene change; models that only the mission uses (the sword) are fine. Until that is
fixed in the engine's ResourceManager, the menu golem gets its own copies of those three models, so nothing is shared.

    python split_menu_models.py "<repo>/Project/Crucible Engine" [--apply]
Copies go to Assets/Models/UI/MainMenu/Golem/MENU_<name>.glb. Re-run after re-exporting those three models."""
import glob, os, shutil, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pf
from migrate_weapons import Repo
from add_spinner import fnv
NAMES = ('LEGS_Biped', 'HEAD_Specialist', 'TORSO_Specialist')
def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if not args: print(__doc__); return 1
    repo = Repo(args[0]); apply = '--apply' in sys.argv; A = repo.assets; swap = {}
    for n in NAMES:
        src = 'Models/Golem model/%s.glb' % n; dst = 'Models/UI/MainMenu/Golem/MENU_%s.glb' % n
        s = os.path.join(A, *src.split('/')); d = os.path.join(A, *dst.split('/'))
        guid = (repo.ids.get(dst) or fnv(('crucible-set1:' + dst).encode())) | 1        # model ids must be odd
        fresh = os.path.exists(d) and open(d, 'rb').read() == open(s, 'rb').read()
        print(('same   ' if fresh else 'COPY   ' if apply else 'would copy ') + dst)
        if apply and not fresh:
            os.makedirs(os.path.dirname(d), exist_ok=True); shutil.copyfile(s, d)
        if apply and repo.ids.get(dst) != guid:
            open(d + '.meta', 'w', encoding='utf-8', newline='\n').write('guid=%016X\nhash=%016X\npath=%s\n' % (guid, fnv(open(s, 'rb').read()), dst))
        swap[repo.id(src)] = guid
    files = [os.path.join(A, 'Scenes', 'Game', 'Main Menu Scene V2.scene')] + sorted(glob.glob(os.path.join(A, 'Prefabs', 'Torsos', 'Torso *.cprefab')))
    for path in files:
        if os.path.basename(path).startswith('Torso Spinner'): continue
        doc = pf.Doc(path); n = 0
        def walk(o):
            nonlocal n
            if isinstance(o, dict):
                for k, v in o.items():
                    if k == 'modelAsset' and v in swap: o[k] = swap[v]; n += 1
                    else: walk(v)
            elif isinstance(o, list):
                for v in o: walk(v)
        walk(doc.data)
        print('%s: %d model reference(s) -> menu copies' % (os.path.relpath(path, A).replace(os.sep, '/'), n))
        if apply and n: doc.ok = True; doc.save()
    if not apply: print('Nothing was written. Run again with --apply.')
if __name__ == '__main__': sys.exit(main())
