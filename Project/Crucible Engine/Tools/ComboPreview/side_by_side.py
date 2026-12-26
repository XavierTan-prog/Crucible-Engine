#!/usr/bin/env python3
# Begin Header *************************************************************************
"""
    \\file side_by_side.py
    \\author Hugo Low Ren Hao (low.h@digipen.edu)
    \\brief
            Two or more rendered shows beside each other, each with its name, in Blender:

                blender --background --python side_by_side.py -- <out folder> <folder>=<label> <folder>=<label> ...
"""
# End Header ***************************************************************************
import bpy,sys,json,os,numpy as np
a=sys.argv[sys.argv.index('--')+1:]; out=a[0]; os.makedirs(out,exist_ok=True); P=[x.split('=') for x in a[1:]]
N=[json.load(open(d+'/info.json'))['frames'] for d,_ in P]; n=max(N)
def load(p):
    im=bpy.data.images.load(p); w,h=im.size; b=np.empty(w*h*4,'f'); im.pixels.foreach_get(b); bpy.data.images.remove(im); return b.reshape(h,w,4)
sc=bpy.context.scene; [bpy.data.objects.remove(o) for o in list(bpy.data.objects)]; W=960; H=40; L=[]
cam=bpy.data.cameras.new('c'); cam.type='ORTHO'; cam.ortho_scale=W/H; co=bpy.data.objects.new('c',cam); sc.collection.objects.link(co); co.location=(0,0,5); sc.camera=co
r=sc.render; r.engine='BLENDER_EEVEE'; r.resolution_x,r.resolution_y=W,H; r.film_transparent=False; sc.view_settings.view_transform='Standard'; sc.world=bpy.data.worlds.new('w'); sc.world.use_nodes=True; sc.world.node_tree.nodes['Background'].inputs[0].default_value=(.01,.02,.01,1)
for i,(_,t) in enumerate(P):
    c=bpy.data.curves.new('t','FONT'); c.body=t; c.size=.62; c.align_x='CENTER'; c.align_y='CENTER'; o=bpy.data.objects.new('t',c); sc.collection.objects.link(o); m=bpy.data.materials.new('m'); m.use_nodes=True; nt=m.node_tree; nt.nodes.clear(); e=nt.nodes.new('ShaderNodeEmission'); u=nt.nodes.new('ShaderNodeOutputMaterial'); nt.links.new(e.outputs[0],u.inputs[0]); e.inputs[0].default_value=(1,.9,.7,1); c.materials.append(m)
    r.filepath=f'{out}/label{i}.png'; r.image_settings.file_format='PNG'; bpy.ops.render.render(write_still=True); L.append(load(r.filepath)); bpy.data.objects.remove(o)
for k in range(n):
    if os.path.exists(f'{out}/f{k:04d}.png'): continue
    cols=[]
    for (d,_),m,l in zip(P,N,L):
        p=load(f'{d}/f{min(k,m-1):04d}.png')[:,0:W]; p=np.concatenate([p,l],0); p[:,-2:]=(0,0,0,1); cols.append(p)
    s=np.concatenate(cols,1); im=bpy.data.images.new('o',s.shape[1],s.shape[0]); im.pixels.foreach_set(s.ravel()); im.filepath_raw=f'{out}/f{k:04d}.png'; im.file_format='PNG'; im.save(); bpy.data.images.remove(im)
json.dump({'frames':n,'fps':50},open(out+'/info.json','w')); print('DONE',n)
