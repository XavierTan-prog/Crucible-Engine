// What the built-in particle (Particle.slang) and a particle drawn by a shader graph
// (ParticleStage.slang, the end of SurfaceTemplate.slang) share: one particle as the engine hands it
// over, the buffer every live particle of the frame is in, and where the six corners of a
// particle's square are in the world. Include it AFTER Common.slang: it reads `frame`.

#ifndef CRUCIBLE_PARTICLE_QUAD_SLANG
#define CRUCIBLE_PARTICLE_QUAD_SLANG

// One particle. Must match Crucible::GpuParticle (RenderTypes.h), 96 bytes.
struct GpuParticle {
    float4 posSize;    // xyz = world position, w = width in metres
    float4 color;      // rgb = linear colour (may exceed 1), a = opacity
    float4 axisRot;    // xyz = stretch vector (velocity * stretch; zero = plain billboard), w = rotation (radians)
    float4 misc;       // x = flipbook frame index, yzw = the way it travels (world, length 1; zero = not turned that way)
    float4 velocity;   // xyz = its velocity in the world, metres a second; w = its speed
    float4 life;       // x = how far through its life (0 just born .. 1 about to die), y = its age in seconds,
                       // z = a random number of its own (0..1, the same for its whole life), w = its whole life in seconds
};

[[vk::binding(5, 0)]] StructuredBuffer<GpuParticle> particles;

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

static const float2 kParticleCorners[6] = {
    float2(-1, -1), float2( 1, -1), float2( 1,  1),
    float2(-1, -1), float2( 1,  1), float2(-1,  1)
};

// Where in the world corner `c` (one of kParticleCorners) of particle `p` is: stretched along its
// motion, turned the way it travels, or a plain square facing the camera with its own rotation.
float3 ParticleCornerWorld(GpuParticle p, float2 c) {
    float3 world;
    float  half   = p.posSize.w * 0.5;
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
    return world;
}

#endif // CRUCIBLE_PARTICLE_QUAD_SLANG
