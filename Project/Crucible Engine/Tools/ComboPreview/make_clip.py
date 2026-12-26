#!/usr/bin/env python3
# Begin Header *************************************************************************
"""
    \\file make_clip.py
    \\author Hugo Low Ren Hao (low.h@digipen.edu)
    \\brief
            A preview clip in one step. Needs Blender 5.1 (BLENDER = its program, or --blender), nothing else.

                python make_clip.py ThrustGame thrust.mp4                                  one show (names: SHOWS in shows.py)
                python make_clip.py ThrustGame both.mp4 --old old_pictures --labels Before Now    the old one on the left
                python make_clip.py ThrustGame look --stills 0.5,0.9,1.4                   only these moments, as pictures in look/

            The pictures of a render stay in <out>_pictures: that folder is the --old of the next version. A render that was
            stopped goes on where it was. It runs at low priority on two threads, so the computer can be used meanwhile.
"""
# End Header ***************************************************************************
import argparse, os, shutil, subprocess, sys
HERE = os.path.dirname(os.path.abspath(__file__))
a = argparse.ArgumentParser(); a.add_argument('show'); a.add_argument('out'); a.add_argument('--stills'); a.add_argument('--old'); a.add_argument('--labels', nargs=2, default=('Before', 'Now'))
a.add_argument('--blender', default=os.environ.get('BLENDER') or shutil.which('blender')); a.add_argument('--models', default=os.path.join(HERE, '..', '..', 'Assets', 'Models')); a.add_argument('--width', type=int, default=960); a = a.parse_args()
if not a.blender: sys.exit('Blender was not found: pass --blender <path>, or set BLENDER')
def blender(script, *args):
    quiet = {'creationflags': subprocess.IDLE_PRIORITY_CLASS} if os.name == 'nt' else {'preexec_fn': lambda: os.nice(19)}
    r = subprocess.run([a.blender, '--background', '--factory-startup', '-noaudio', '-t', '2', '--python-exit-code', '1', '--python', os.path.join(HERE, script), '--', *map(str, args)], capture_output=True, text=True, **quiet)
    if r.returncode or 'DONE' not in r.stdout: sys.exit('%s failed:\n%s' % (script, (r.stdout+r.stderr)[-3000:]))
out = os.path.abspath(a.out); base = os.path.splitext(out)[0]; models = os.path.abspath(a.models)
if a.stills: blender('preview.py', models, out, a.show, a.stills, 50, a.width); print('pictures in', out); sys.exit()
frames = base+'_pictures'; blender('preview.py', models, frames, a.show, 'all', 50, a.width)
if a.old: both = base+'_beside'; blender('side_by_side.py', both, os.path.abspath(a.old)+'='+a.labels[0], frames+'='+a.labels[1]); frames = both
blender('film.py', frames, base); print(base+'.mp4')
