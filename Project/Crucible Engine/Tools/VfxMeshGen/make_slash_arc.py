"""
VfxMeshGen: a slash arc for effects, as a .glb, for the Crucible engine.

AI-generated placeholder tool: written with Claude (Anthropic), December 2026, for step 3c of the
VFX plan (vertex alpha). Meant to be replaced by the team's own effect meshes; nothing in the
engine depends on it. The same mesh always comes out the same.

VFX_SlashArc: a flat crescent in the XZ plane, 1.5 m at its outer edge, sweeping 150 degrees
across +Z from the left (-X) to the right (+X), normals +Y, double-sided, metres.
  UV      u runs along the slash (0 at the tail, 1 at the head), v across it (0 at the inner
          edge, 1 at the outer edge - the path of the blade's tip). Scroll a noise along u.
  COLOR_0 white, with the fade in its alpha: it builds up from the tail, is cut short at the
          head, and falls away towards the inner edge. A shader graph reads it with the
          VertexColour node's Alpha; the built-in shader ignores it.

Run:  python make_slash_arc.py            (writes ../../Assets/Models/VFX/VFX_SlashArc.glb)
      python make_slash_arc.py out.glb
The next build compiles it with the other models (CompiledModels).
"""
import json, math, os, struct, sys

SEG, ROWS = 48, 6                 # quads along and across
R = 1.5                           # outer radius, metres
SWEEP = math.radians(150.0)       # how far round the slash goes
W_MID, W_END = 0.62, 0.02         # the crescent's width at its middle and at its two ends

def smoothstep(a, b, x):
    t = min(max((x - a) / (b - a), 0.0), 1.0)
    return t * t * (3.0 - 2.0 * t)

pos, nrm, uv, col = [], [], [], []
for i in range(SEG + 1):
    u = i / SEG
    theta = (u - 0.5) * SWEEP                          # from the left, across the front (+Z), to the right
    width = W_END + (W_MID - W_END) * math.sin(math.pi * u) ** 0.7
    along = smoothstep(0.0, 0.55, u) * (1.0 - smoothstep(0.90, 1.0, u))   # builds up from the tail, cut short at the head
    for j in range(ROWS + 1):
        v = j / ROWS
        r = R - width * (1.0 - v)
        pos.append((r * math.sin(theta), 0.0, r * math.cos(theta)))
        nrm.append((0.0, 1.0, 0.0))
        uv.append((u, v))
        across = smoothstep(0.0, 0.9, v)               # nothing at the inner edge, full at the outer
        col.append((1.0, 1.0, 1.0, along * across))

idx = []
for i in range(SEG):
    for j in range(ROWS):
        a = i * (ROWS + 1) + j; b = a + 1; c = a + (ROWS + 1); d = c + 1
        idx += [a, b, d, a, d, c]

# Counter-clockwise seen from the side the normal points to (+Y): fix the winding if it is not.
def tri_normal_y(t):
    (ax, _, az), (bx, _, bz), (cx, _, cz) = pos[t[0]], pos[t[1]], pos[t[2]]
    return (bz - az) * (cx - ax) - (bx - ax) * (cz - az)
if tri_normal_y(idx[0:3]) < 0:
    idx = [k for t in range(0, len(idx), 3) for k in (idx[t], idx[t + 2], idx[t + 1])]
assert all(tri_normal_y(idx[t:t + 3]) > 0 for t in range(0, len(idx), 3))

def pack(rows, fmt): return b"".join(struct.pack("<" + fmt, *r) for r in rows)
chunks = [pack(pos, "3f"), pack(nrm, "3f"), pack(uv, "2f"), pack(col, "4f"), struct.pack("<%dI" % len(idx), *idx)]
views, offset = [], 0
for n, c in enumerate(chunks):
    views.append({"buffer": 0, "byteOffset": offset, "byteLength": len(c), "target": 34963 if n == 4 else 34962})
    offset += len(c)
binary = b"".join(chunks)
count = len(pos)
f32 = lambda x: struct.unpack("<f", struct.pack("<f", x))[0]
doc = {
    "asset": {"version": "2.0", "generator": "Crucible VFX test mesh (AI-generated, Claude)"},
    "scene": 0, "scenes": [{"nodes": [0]}],
    "nodes": [{"mesh": 0, "name": "VFX_SlashArc"}],
    "meshes": [{"name": "VFX_SlashArc", "primitives": [{"attributes": {"POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2, "COLOR_0": 3}, "indices": 4, "material": 0}]}],
    "materials": [{"name": "VFX_SlashArc_mat", "doubleSided": True,
                   "pbrMetallicRoughness": {"baseColorFactor": [1, 1, 1, 1], "metallicFactor": 0.0, "roughnessFactor": 1.0}}],
    "buffers": [{"byteLength": len(binary)}],
    "bufferViews": views,
    "accessors": [
        {"bufferView": 0, "componentType": 5126, "count": count, "type": "VEC3",
         "min": [f32(min(p[k] for p in pos)) for k in range(3)], "max": [f32(max(p[k] for p in pos)) for k in range(3)]},
        {"bufferView": 1, "componentType": 5126, "count": count, "type": "VEC3"},
        {"bufferView": 2, "componentType": 5126, "count": count, "type": "VEC2"},
        {"bufferView": 3, "componentType": 5126, "count": count, "type": "VEC4"},
        {"bufferView": 4, "componentType": 5125, "count": len(idx), "type": "SCALAR"},
    ],
}
text = json.dumps(doc).encode("utf-8"); text += b" " * (-len(text) % 4)
binary += b"\0" * (-len(binary) % 4)
total = 12 + 8 + len(text) + 8 + len(binary)
out = struct.pack("<4sII", b"glTF", 2, total) + struct.pack("<II", len(text), 0x4E4F534A) + text + struct.pack("<II", len(binary), 0x004E4942) + binary
default = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Assets", "Models", "VFX", "VFX_SlashArc.glb")
target = sys.argv[1] if len(sys.argv) > 1 else default
os.makedirs(os.path.dirname(os.path.abspath(target)), exist_ok=True)
open(target, "wb").write(out)
alphas = [c[3] for c in col]
print(os.path.normpath(target) + ":", "vertices", count, "triangles", len(idx) // 3, "bytes", len(out), "alpha", min(alphas), "..", max(alphas))
