// Crucible Engine particles: every live particle of every visible emitter, drawn as camera-facing
// quads after the meshes and the sky (Renderer::DrawParticles). No vertex buffer: six vertices per
// particle are generated from the vertex index, and the particle itself is read from the per-frame
// particle buffer. Unlit - a particle's colour IS its brightness (values above 1 glow through
// bloom); the light that sparks or fire cast on the scene comes from ordinary point lights that
// ParticleSystem submits for the emitter.

// Per-frame data (FrameUniforms, `frame`) and the fog functions.
#include "Common.slang"

// One particle. Must match Crucible::GpuParticle (RenderTypes.h), 64 bytes.
struct GpuParticle {
    float4 posSize;    // xyz = world position, w = width in metres
    float4 color;      // rgb = linear colour (may exceed 1), a = opacity
    float4 axisRot;    // xyz = stretch vector (velocity * stretch; zero = plain billboard), w = rotation (radians)
    float4 misc;       // x = flipbook frame index, yzw = the way it travels (world, length 1; zero = not turned that way)
};

// Per draw (one emitter's batch). Must match Crucible::ParticlePush.
struct ParticlePush {
    float4 params;     // x = flipbook columns, y = rows, z = 1 additive / 0 alpha blend, w = 1 textured / 0 soft disc
    float4 soft;       // x = soft distance in metres (the emitter's Soft Distance; 0 = off). yzw unused
};

[[vk::binding(5, 0)]] StructuredBuffer<GpuParticle>  particles;
[[vk::binding(0, 1)]] Sampler2D                      particleTex;
[[vk::push_constant]] ConstantBuffer<ParticlePush>   pc;

// ---- Soft particles ---------------------------------------------------------------------------
// This view's depth as the solid scene left it (set 0, binding 12: the copy see-through materials
// read too - Surface.slang's sceneDepthCopy, RenderTypes.h's kSceneDepthBinding). 0 = at the near
// plane, 1 = nothing there. ScenePass makes the copy before the particles are drawn whenever a
// batch in view has a soft distance; a batch without one never reads it.
[[vk::binding(12, 0)]] Sampler2D<float> sceneDepthCopy;

// A stored depth as metres in front of the camera, measured along the way it looks. k is what the
// view's projection gives: (proj[2][2], proj[2][3], proj[3][3]); proj[r][c] is row r, column c, so
// proj[2][3] is glm's proj[3][2]. The same sum as Water.slang's ViewDepthOf and Surface.slang's
// SceneViewDepth.
float StoredDepthToMetres(float d, float3 k) {
    if (k.z > 0.5) { return -(d - k.y) / k.x; }   // an orthographic view
    return k.y / (d + k.x);
}

// How much of a particle shows: 0 where it meets the solid scene behind it, rising evenly to 1
// once it is `distance` metres in front of it (the graph's Depth Fade node, for particles).
float SoftParticleFade(float sceneDepth, float ownDepth, float distance) {
    return saturate((sceneDepth - ownDepth) / max(distance, 0.0001));
}
// ---- end of soft particles --------------------------------------------------------------------

// ---- Turned the way it travels ----------------------------------------------------------------
// The emitter's Align To Velocity: a particle stays a square that faces the camera, but is turned
// so that the top of its texture points the way it is travelling, as this view sees it.

// The way a particle moves across the picture, as a direction of length 1: x = to the camera's
// right, y = up. `place` is where the particle is and `travel` the way it is going, both as the
// camera sees them (view space: x right, y up, the camera looks down -z). With perspective the
// place counts too: a particle coming towards the camera off to one side slides outwards across
// the picture although it is not moving sideways at all. An orthographic view sees only the
// sideways part. One coming straight at the camera, or going straight away, moves nowhere across
// the picture: it is left upright, (0, 1).
float2 TravelAcrossPicture(float3 place, float3 travel, bool orthographic) {
    float2 across = orthographic ? travel.xy : travel.xy * -place.z + place.xy * travel.z;
    float  whole  = orthographic ? dot(travel, travel) : dot(travel, travel) * dot(place, place);
    float  sq     = dot(across, across);
    if (!(sq > 1e-8 * whole)) { return float2(0.0, 1.0); }
    return across * rsqrt(sq);
}

// A corner of the square (-1..1 each way; y = 1 is the top of the texture) turned so that its top
// leads along `heading` (length 1; x right, y up). Turned, never mirrored; (0, 1) changes nothing.
float2 TurnedToHeading(float2 corner, float2 heading) {
    return corner.x * float2(heading.y, -heading.x) + corner.y * heading;
}

// Where in the world a corner of such a particle is. `centre` is the particle, `half` half its
// width, `travel` the way it is going in the world (any length but zero), `view` the view matrix:
// its first two rows are the camera's right and up in the world.
float3 CornerTurnedToTravel(float3 centre, float half, float2 corner, float3 travel, float4x4 view, bool orthographic) {
    float3 place = mul(view, float4(centre, 1.0)).xyz;
    float3 seen  = mul(view, float4(travel, 0.0)).xyz;
    float2 r     = TurnedToHeading(corner, TravelAcrossPicture(place, seen, orthographic));
    return centre + (view[0].xyz * r.x + view[1].xyz * r.y) * half;
}
// ---- end of turned the way it travels ---------------------------------------------------------

struct VSOutput {
    float4 pos : SV_Position;
    float4 color;
    float2 uv;       // into the texture (flipbook cell already applied)
    float2 local;    // -1..1 across the quad, for the procedural soft disc
    float4 fog;      // fog in front of the particle's centre: rgb = light it adds, a = how much of the particle shows (FogForPoint)
    float  viewDepth;   // metres in front of the camera, along the way it looks (for the soft distance)
};

static const float2 kCorners[6] = {
    float2(-1, -1), float2( 1, -1), float2( 1,  1),
    float2(-1, -1), float2( 1,  1), float2(-1,  1)
};

[shader("vertex")]
VSOutput particleVert(uint vertexID : SV_VulkanVertexID) {
    VSOutput output;

    GpuParticle p = particles[vertexID / 6];
    float2 c      = kCorners[vertexID % 6];
    float  half   = p.posSize.w * 0.5;

    float3 world;
    float  stretchSq = dot(p.axisRot.xyz, p.axisRot.xyz);
    if (stretchSq > 1e-8) {
        // Stretched along its motion (sparks, rain): long axis = the stretch vector, short axis =
        // perpendicular to it and to the line of sight, so the streak always faces the camera.
        float  len   = sqrt(stretchSq);
        float3 along = p.axisRot.xyz / len;
        float3 toCam = normalize(frame.cameraPosWS.xyz - p.posSize.xyz);
        float3 side  = cross(along, toCam);
        float  sideSq = dot(side, side);
        side = sideSq > 1e-8 ? side * rsqrt(sideSq) : float3(1.0, 0.0, 0.0);
        world = p.posSize.xyz + side * (c.x * half) + along * (c.y * (half + len * 0.5));
    } else if (dot(p.misc.yzw, p.misc.yzw) > 0.25) {
        // Align To Velocity: a plain billboard, turned so that the top of its texture leads the
        // way the particle travels across this view's picture (its own rotation is not used).
        world = CornerTurnedToTravel(p.posSize.xyz, half, c, p.misc.yzw, frame.view, frame.proj[3][3] > 0.5);
    } else {
        // Plain billboard. The view matrix's first two rows are the camera's right and up axes in
        // world space.
        float3 right = frame.view[0].xyz;
        float3 up    = frame.view[1].xyz;
        float  s = sin(p.axisRot.w), co = cos(p.axisRot.w);
        float2 r = float2(c.x * co - c.y * s, c.x * s + c.y * co);
        world = p.posSize.xyz + (right * r.x + up * r.y) * half;
    }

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
