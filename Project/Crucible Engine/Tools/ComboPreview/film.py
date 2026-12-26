#!/usr/bin/env python3
# Begin Header *************************************************************************
"""
    \\file film.py
    \\author Hugo Low Ren Hao (low.h@digipen.edu)
    \\brief
            Numbered pictures to an .mp4 at full quality, in Blender:  blender --background --python film.py -- <folder> <out>
"""
# End Header ***************************************************************************
import bpy, sys, json, struct, numpy as np, os
a = sys.argv[sys.argv.index('--')+1:]; D, OUT = a; info = json.load(open(D+'/info.json')); n, fps = info['frames'], info['fps']
sc = bpy.context.scene; f0 = bpy.data.images.load(D+'/f0000.png'); W, H = f0.size
ed = sc.sequence_editor_create(); st = ed.strips.new_image('v', D+'/f0000.png', 1, 1)
for i in range(1, n): st.elements.append('f%04d.png' % i)
st.frame_final_duration = n; sc.frame_start, sc.frame_end = 1, n; r = sc.render; r.fps = fps; r.resolution_x, r.resolution_y, r.resolution_percentage = W, H, 100
sc.view_settings.view_transform = 'Standard'; r.image_settings.media_type = 'VIDEO'; r.image_settings.file_format = 'FFMPEG'; g = r.ffmpeg; g.format = 'MPEG4'; g.codec = 'H264'; g.constant_rate_factor = 'PERC_LOSSLESS'; g.gopsize = 25; g.audio_codec = 'NONE'
r.use_file_extension = False; r.filepath = OUT+'.mp4'; bpy.ops.render.render(animation=True)
print('DONE', n, 'frames')
