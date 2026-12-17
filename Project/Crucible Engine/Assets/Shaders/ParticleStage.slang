// A particle drawn by a SURFACE instead of a texture: the last part of SurfaceTemplate.slang, so
// every mesh shader's source has it - a hand-written surface and every shader graph alike.
//
// A Particle Emitter with a Material (ParticleEmitter::materialAsset) draws each of its particles
// as the same camera-facing square as ever (ParticleQuad.slang: stretched, turned the way it
// travels, or plain), and asks the material's surface what the square looks like at each pixel:
//
//     the surface's albedo, emissive and alpha  stand in for  the particle's texture
//
// Everything else stays the emitter's: the particle's own colour and opacity multiply the result
// (Colour and Alpha Over Life, Brightness), its Soft Distance fades it into the scene, its Blend
// says how it is laid over what is behind it, and the fog dims it. Particles are not lit: the
// surface's normal, metallic, roughness and occlusion are not used, and neither are the material's
// own Additive / Transparent / Double Sided ticks.
//
//   - Blend Additive (as an Additive material on a mesh):   albedo x alpha + emissive   is added
//   - Blend Alpha (as a Transparent, Unlit one):            albedo + emissive   covers by   alpha
//
// What the surface is told about the particle is in Surface.slang (SurfaceInput, "When the surface
// is drawn on a PARTICLE"). The shader graph has nodes for it: Particle Life, Particle Colour,
// Particle Random, Particle Velocity - and Effect Age, Effect Progress and Effect Seed count for
// each particle by itself. A surface's vertex offset is not used on a particle.
//
// Only a shader compiled with the entry points particleVert and particleFrag has this in its code.
// ParticlePass draws such a batch with the mesh pipeline's push block (Surface.slang's `pc`), filled
// for a particle: the material's factors and paramOffset as they are, and
//     pc.flags       = kParticleFlagAdditive or 0   (never a mesh's bits: not projected, not toon)
//     pc.alphaCutoff = the emitter's Soft Distance in metres (0 = off)
// with the material's own textures as set 1, as on a mesh.

#ifndef CRUCIBLE_PARTICLE_STAGE_SLANG
#define CRUCIBLE_PARTICLE_STAGE_SLANG

#include "ParticleQuad.slang"

// pc.flags of a particle batch: the emitter's Blend is Additive (Crucible::kParticleFlagAdditive).
static const uint kParticleFlagAdditive = 1;

struct ParticleStageVertex {
    float4 pos : SV_Position;
    float4 colour;                      // the particle's colour (may exceed 1) and opacity
    float2 uv;                          // (0, 0) the square's top left .. (1, 1) its bottom right
    float3 worldPos;
    float4 fog;                         // fog in front of the particle's middle: rgb = light it adds, a = how much shows
    float  viewDepth;                   // metres in front of the camera, along the way it looks
    nointerpolation float4 centreSize;  // xyz = the particle's middle, w = its width
    nointerpolation float3 axisU;       // the way u grows across the square, in the world (length 1)
    nointerpolation float3 axisUp;      // the way from the square's bottom to its top (length 1): v grows the other way
    nointerpolation float4 velocity;    // GpuParticle::velocity
    nointerpolation float4 life;        // GpuParticle::life
};

// A direction of length 1, or `fallback` for one too short to have a direction.
float3 ParticleUnit(float3 v, float3 fallback) {
    float sq = dot(v, v);
    return sq > 1e-12 ? v * rsqrt(sq) : fallback;
}

[shader("vertex")]
ParticleStageVertex particleVert(uint vertexID : SV_VulkanVertexID) {
    ParticleStageVertex output;

    GpuParticle p = particles[vertexID / 6];
    float2 c      = kParticleCorners[vertexID % 6];

    // The corner, and the square's two own directions: a corner's place is the middle plus so much
    // of each, so the two are where the corners (1, 0) and (0, 1) would be.
    float3 world  = ParticleCornerWorld(p, c);
    float3 across = ParticleCornerWorld(p, float2(1.0, 0.0)) - p.posSize.xyz;
    float3 upward = ParticleCornerWorld(p, float2(0.0, 1.0)) - p.posSize.xyz;

    float4 viewPos = mul(frame.view, float4(world, 1.0));
    output.pos        = mul(frame.proj, viewPos);
    output.viewDepth  = -viewPos.z;
    output.worldPos   = world;
    output.colour     = p.color;
    output.uv         = float2(c.x * 0.5 + 0.5, 0.5 - c.y * 0.5);
    output.centreSize = p.posSize;
    output.axisU      = ParticleUnit(across, frame.view[0].xyz);
    output.axisUp     = ParticleUnit(upward, frame.view[1].xyz);
    output.velocity   = p.velocity;
    output.life       = p.life;
    // Fog is looked up once, at the particle's middle, as for the built-in particle.
    float4 centreClip = mul(frame.proj, mul(frame.view, float4(p.posSize.xyz, 1.0)));
    float2 centreNdc  = centreClip.xy / max(centreClip.w, 1e-4);
    output.fog        = FogForPoint(p.posSize.xyz, float2(centreNdc.x * 0.5 + 0.5, 0.5 - centreNdc.y * 0.5));
    return output;
}

// What the surface is told about this pixel of the particle's square (Surface.slang).
SurfaceInput ParticleSurfaceInput(ParticleStageVertex input) {
    float3 toCamera = frame.cameraPosWS.xyz - input.worldPos;
    float3 facing   = cross(input.axisU, input.axisUp);            // out of the square, one way or the other
    if (dot(facing, toCamera) < 0.0) { facing = -facing; }

    SurfaceInput s;
    s.uv            = input.uv;
    s.worldPos      = input.worldPos;
    s.normalWS      = ParticleUnit(facing, ParticleUnit(toCamera, float3(0.0, 0.0, 1.0)));
    s.tangentWS     = input.axisU;
    s.bitangentWS   = -input.axisUp;                                // v grows from the top down
    s.vertexColour  = input.colour.rgb;
    s.vertexAlpha   = input.colour.a;
    s.viewDir       = ParticleUnit(toCamera, float3(0.0, 0.0, 1.0));
    s.time          = frame.time.x;
    s.custom        = float3(0.0, 0.0, 0.0);
    s.cameraPos     = frame.cameraPosWS.xyz;
    s.cameraForward = CameraForward();
    s.screenUV      = input.pos.xy / frame.clusterZ.zw;             // clusterZ.zw = the picture's width and height
    s.objectPos     = input.centreSize.xyz;
    s.objectScale   = float3(input.centreSize.w, input.centreSize.w, input.centreSize.w);
    s.objectAxisX   = input.axisU;
    s.objectAxisY   = input.axisUp;
    s.objectAxisZ   = s.normalWS;
    s.effectAge     = input.life.y;
    s.effectSeed    = input.life.z;
    s.viewDepth     = input.viewDepth;
    // Particles are drawn after the scene's depth was copied: there is a scene behind to ask about.
    s.depthParams   = float3(frame.proj[2][2], frame.proj[2][3], frame.proj[3][3]);
    s.particleLife     = input.life.x;
    s.particleVelocity = input.velocity.xyz;
    return s;
}

// The scene pass has a second output, the toon outline pass's line data: particles leave it as it
// is (zero with zero alpha, which the shared blend state keeps), as the built-in particle does.
struct ParticleStageOutput {
    float4 colour : SV_Target0;
    float4 lines  : SV_Target1;
};

[shader("fragment")]
ParticleStageOutput particleFrag(ParticleStageVertex input) {

    gMaterialParamOffset = pc.paramOffset;   // for MaterialParam (Surface.slang)

    SurfaceInput s       = ParticleSurfaceInput(input);
    SurfaceData  surface = EvaluateSurface(s);

    // The emitter's Soft Distance: fade out towards the solid scene behind, as the built-in particle
    // does (SoftParticleFade; SceneViewDepth reads the same copy of the depth).
    float shows = input.colour.a;
    if (pc.alphaCutoff > 0.0) { shows *= SoftParticleFade(SceneViewDepth(s, s.screenUV), s.viewDepth, pc.alphaCutoff); }

    // The pipeline blends (ONE, ONE_MINUS_SRC_ALPHA): alpha 0 written makes that purely additive,
    // the real alpha ordinary (premultiplied) alpha blending. Fog: a glow just dims, an ordinary
    // particle is covered like a surface.
    ParticleStageOutput output;
    float alpha = saturate(surface.alpha);
    if ((pc.flags & kParticleFlagAdditive) != 0) {
        float3 glow = (surface.albedo * alpha + surface.emissive) * input.colour.rgb * input.fog.a;
        output.colour = float4(glow * shows, 0.0);
    } else {
        float  opacity = alpha * shows;
        float3 lit     = (surface.albedo + surface.emissive) * input.colour.rgb * input.fog.a + input.fog.rgb;
        output.colour = float4(lit * opacity, opacity);
    }
    output.lines = float4(0.0, 0.0, 0.0, 0.0);
    return output;
}

#endif // CRUCIBLE_PARTICLE_STAGE_SLANG
