// Crucible Engine particles: every live particle of every visible emitter, drawn as camera-facing
// quads after the meshes and the sky (Renderer::DrawParticles). No vertex buffer: six vertices per
// particle are generated from the vertex index, and the particle itself is read from the per-frame
// particle buffer. Unlit - a particle's colour IS its brightness (values above 1 glow through
// bloom); the light that sparks or fire cast on the scene comes from ordinary point lights that
// ParticleSystem submits for the emitter.

// Per-frame data (FrameUniforms, `frame`) and the fog functions.
#include "Common.slang"
// One particle as the engine hands it over, the buffer they are all in, and where the corners of a
// particle's square are (shared with ParticleStage.slang: a particle drawn by a shader graph).
#include "ParticleQuad.slang"

// Per draw (one emitter's batch). Must match Crucible::ParticlePush.
struct ParticlePush {
    float4 params;     // x = flipbook columns, y = rows, z = 1 additive / 0 alpha blend, w = 1 textured / 0 soft disc
    float4 soft;       // x = soft distance in metres (the emitter's Soft Distance; 0 = off). yzw unused
};

[[vk::binding(0, 1)]] Sampler2D                      particleTex;
[[vk::push_constant]] ConstantBuffer<ParticlePush>   pc;

// ---- Soft particles ---------------------------------------------------------------------------
// This view's depth as the solid scene left it (set 0, binding 12: the copy see-through materials
// read too - Surface.slang's sceneDepthCopy, RenderTypes.h's kSceneDepthBinding). 0 = at the near
// plane, 1 = nothing there. ScenePass makes the copy before the particles are drawn whenever a
// batch in view has a soft distance; a batch without one never reads it.
[[vk::binding(12, 0)]] Sampler2D<float> sceneDepthCopy;
// (What turns the stored depth into metres, and the fade itself, are in ParticleQuad.slang:
// StoredDepthToMetres, SoftParticleFade.)
// ---- end of soft particles --------------------------------------------------------------------

struct VSOutput {
    float4 pos : SV_Position;
    float4 color;
    float2 uv;       // into the texture (flipbook cell already applied)
    float2 local;    // -1..1 across the quad, for the procedural soft disc
    float4 fog;      // fog in front of the particle's centre: rgb = light it adds, a = how much of the particle shows (FogForPoint)
    float  viewDepth;   // metres in front of the camera, along the way it looks (for the soft distance)
};

[shader("vertex")]
VSOutput particleVert(uint vertexID : SV_VulkanVertexID) {
    VSOutput output;

    GpuParticle p = particles[vertexID / 6];
    float2 c      = kParticleCorners[vertexID % 6];

    float3 world  = ParticleCornerWorld(p, c);

    float4 viewPos = mul(frame.view, float4(world, 1.0));
    output.pos       = mul(frame.proj, viewPos);
    output.viewDepth = -viewPos.z;
    output.color = p.color;
    // Fog is looked up once, at the particle's centre (its screen position comes from the centre's
    // own projection, not this corner's).
    float4 centreClip = mul(frame.proj, mul(frame.view, float4(p.posSize.xyz, 1.0)));
    float2 centreNdc  = centreClip.xy / max(centreClip.w, 1e-4);
    output.fog   = FogForPoint(p.posSize.xyz, float2(centreNdc.x * 0.5 + 0.5, 0.5 - centreNdc.y * 0.5));
    output.local = c;

    // Flipbook: frame f of a cols x rows atlas, read left to right, top to bottom.
    float2 uv   = float2(c.x * 0.5 + 0.5, 0.5 - c.y * 0.5);
    float  cols = max(pc.params.x, 1.0), rows = max(pc.params.y, 1.0);
    float  f    = clamp(floor(p.misc.x), 0.0, cols * rows - 1.0);
    float  row  = floor(f / cols);
    float  col  = f - row * cols;
    output.uv   = (float2(col, row) + uv) / float2(cols, rows);

    return output;
}

// The scene pass has a second output, the toon outline pass's line data. Particles leave it as
// it is: they write zero there with zero alpha, which the shared blend state (ONE,
// ONE_MINUS_SRC_ALPHA) turns into "keep what is there" - one blend state for both outputs, so no
// independentBlend device feature is needed.
struct ParticleOutput {
    float4 colour : SV_Target0;
    float4 lines  : SV_Target1;
};

[shader("fragment")]
ParticleOutput particleFrag(VSOutput input) {
    float4 texel;
    if (pc.params.w > 0.5) {
        texel = particleTex.Sample(input.uv);
    } else {
        // No texture: a soft round dot, bright in the middle.
        float a = saturate(1.0 - length(input.local));
        texel = float4(1.0, 1.0, 1.0, a * a);
    }

    float4 color = texel * input.color;
    // Soft distance: fade out towards the solid scene behind, instead of being cut by it. The
    // pixel's own place on the screen (input.pos.xy is in pixels; clusterZ.zw = the picture's
    // width and height) is where the copy is read.
    if (pc.soft.x > 0.0) {
        float sceneDepth = StoredDepthToMetres(sceneDepthCopy.SampleLevel(input.pos.xy / frame.clusterZ.zw, 0.0),
                                               float3(frame.proj[2][2], frame.proj[2][3], frame.proj[3][3]));
        color.a *= SoftParticleFade(sceneDepth, input.viewDepth, pc.soft.x);
    }
    // The pipeline blends (ONE, ONE_MINUS_SRC_ALPHA). Writing alpha 0 makes that purely additive;
    // writing the real alpha makes it ordinary (premultiplied) alpha blending.
    // Fog: a glowing (additive) particle just dims; an ordinary one is covered like a surface.
    bool   additive = pc.params.z > 0.5;
    float3 rgb      = additive ? color.rgb * input.fog.a : color.rgb * input.fog.a + input.fog.rgb;
    ParticleOutput output;
    output.colour = float4(rgb * color.a, additive ? 0.0 : color.a);
    output.lines  = float4(0.0, 0.0, 0.0, 0.0);
    return output;
}

// ---- Mesh particles ---------------------------------------------------------------------------
// An emitter with a Mesh (ParticleEmitter::meshAsset): the mesh is drawn once for each particle,
// instanced, with its own vertex buffer. The instance index is the particle's place in the buffer
// (ParticlePass::Record). For such a batch a particle carries (ParticleSystem::Submit,
// Graphics/Particles/ParticleMesh.h):
//   posSize.xyz  its place          posSize.w  its size (a mesh one metre across is this wide)
//   axisRot      its turn, a quaternion (x, y, z, w)
//   misc.yzw     the emitter's Mesh Scale (the mesh's own x, y, z, before the size)
//   color        its colour x the emitter's brightness, and its opacity
// Not lit and no shadow, like every particle: the colour is the particle's x the colour painted on
// the mesh, a little darker on the faces turned away from a fixed light above, so that a block
// reads as a block. Blend Additive adds it; Blend Alpha covers with it (and writes depth: a
// separate pipeline). The texture, the flipbook and the soft distance are not used.
struct MeshVSInput {
    [[vk::location(0)]] float3 position;
    [[vk::location(1)]] float3 normal;
    [[vk::location(3)]] float4 colour;
};

struct MeshVSOutput {
    float4 pos : SV_Position;
    float4 color;     // rgb = the particle's colour x the mesh's painted colour, a = its opacity x the painted alpha
    float3 normal;    // in the world (not of length 1)
    float4 fog;       // as for a square: looked up once, at the particle's place
};

// v turned by the quaternion q (x, y, z, w; length 1).
float3 TurnedByQuaternion(float4 q, float3 v) {
    float3 t = 2.0 * cross(q.xyz, v);
    return v + q.w * t + cross(q.xyz, t);
}

// How bright a face is by the way it points: 1 facing the fixed light, kMeshParticleShade away from it.
static const float3 kMeshParticleLight = float3(0.3665, 0.8376, 0.4050);   // up, a little to one side; length 1
static const float  kMeshParticleShade = 0.45;
float MeshParticleFaceLight(float3 normal) {
    return lerp(kMeshParticleShade, 1.0, saturate(dot(normalize(normal), kMeshParticleLight) * 0.5 + 0.5));
}

[shader("vertex")]
MeshVSOutput particleMeshVert(MeshVSInput input, uint instanceID : SV_VulkanInstanceID) {
    MeshVSOutput output;
    GpuParticle p = particles[instanceID];

    float3 shape = p.misc.yzw;
    float3 world = p.posSize.xyz + TurnedByQuaternion(p.axisRot, input.position * shape * p.posSize.w);
    output.pos    = mul(frame.proj, mul(frame.view, float4(world, 1.0)));
    // A normal under a stretch along the axes: divided by the stretch, then turned.
    output.normal = TurnedByQuaternion(p.axisRot, input.normal / max(shape, float3(1e-4, 1e-4, 1e-4)));
    output.color  = p.color * input.colour;

    float4 centreClip = mul(frame.proj, mul(frame.view, float4(p.posSize.xyz, 1.0)));
    float2 centreNdc  = centreClip.xy / max(centreClip.w, 1e-4);
    output.fog = FogForPoint(p.posSize.xyz, float2(centreNdc.x * 0.5 + 0.5, 0.5 - centreNdc.y * 0.5));
    return output;
}

[shader("fragment")]
ParticleOutput particleMeshFrag(MeshVSOutput input) {
    float4 color = input.color;
    color.rgb *= MeshParticleFaceLight(input.normal);

    // The same ending as a square's (particleFrag).
    bool   additive = pc.params.z > 0.5;
    float3 rgb      = additive ? color.rgb * input.fog.a : color.rgb * input.fog.a + input.fog.rgb;

    ParticleOutput output;
    output.colour = float4(rgb * color.a, additive ? 0.0 : color.a);
    output.lines  = float4(0.0, 0.0, 0.0, 0.0);
    return output;
}
// ---- end of mesh particles --------------------------------------------------------------------
