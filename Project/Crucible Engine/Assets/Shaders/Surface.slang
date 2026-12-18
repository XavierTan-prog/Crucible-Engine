// The contract between a material's surface function and the engine's mesh shader.
//
// A mesh shader is two parts. The SURFACE part answers one question per pixel - "what is this
// surface like here?" (albedo, normal, metallic, roughness, emissive, occlusion, alpha) - in one
// function:
//
//     SurfaceData EvaluateSurface(SurfaceInput s)
//
// The TEMPLATE part (SurfaceTemplate.slang) is everything else, written once by hand: the entry
// points, skinning, the tangent frame, cut-out discard, toon and PBR lighting, shadows, fog and
// the outline line data. It calls EvaluateSurface and nothing else material-specific.
//
// DefaultSurface.slang is the built-in surface (five textures times the material's factors).
// A shader graph generates another one. Either way a complete shader is two includes, the surface
// first:
//
//     #include "DefaultSurface.slang"
//     #include "SurfaceTemplate.slang"
//
// A surface of its own (MagicOrb.slang, a shader graph) can have PARAMETERS of its own, set per
// material: numbers and colours read with MaterialParam(slot), textures declared with
// MATERIAL_TEXTURE(slot, name). Which slot is what is listed in <ShaderName>.params.json beside
// the shader - see the end of this file.
//
// A surface can also MOVE the mesh's vertices - grass that sways, a flag, a wobbling blob - by
// defining SURFACE_MOVES_VERTICES and a second function before it includes the template:
//
//     #define SURFACE_MOVES_VERTICES
//     float3 EvaluateVertexOffset(SurfaceInput s)     // metres, in the world; added to the vertex
//
// It is given the vertex the way EvaluateSurface is given a pixel (uv, worldPos, normalWS ...),
// and the template runs it in EVERY pass that draws the mesh - the scene, the sun's shadow, the
// ambient-occlusion pre-pass and the editor's selection outline - so all of them move together.
// Such a shader has eleven more entry points (the end of SurfaceTemplate.slang); the engine
// sees them in the compiled module and builds the extra pipelines (MaterialShaders). What the
// function may not do, because those passes do not have it: read `pc` (the material's factors),
// or sample a texture with Sample() - use SampleLevel(uv, 0.0) in a vertex stage.
// A hand-written shader that does this needs those entry points on its line in
// CompileShaders.cmake as well. The engine still decides what is in view by the mesh's own
// box, so an offset that is large against the object can make it vanish at the screen's edge.
// Lighting uses the mesh's own normals: the offset moves the surface, it does not turn it.
//
// (Any .slang that CompileShaders.cmake doesn't list is a shared include: editing it rebuilds
// every shader.)

#ifndef CRUCIBLE_SURFACE_SLANG
#define CRUCIBLE_SURFACE_SLANG

// What the template hands a surface function about the pixel being shaded.
struct SurfaceInput {
    float2 uv;
    float3 worldPos;
    float3 normalWS;       // the mesh's own normal (unit; already flipped on a double-sided back face)
    float3 tangentWS;      // unit, perpendicular to normalWS: the direction u grows in
    float3 bitangentWS;    // unit, perpendicular to both: the direction v grows in
    float3 vertexColour;
    float3 viewDir;        // unit, from the surface towards the camera
    float  time;           // seconds since the Renderer started (frame.time.x)
    float3 custom;         // MaterialParams::custom (InstanceData::params.yzw): per object, all zero by default
    float3 cameraPos;      // where the camera of this view is, in the world
    float3 cameraForward;  // the way the camera of this view looks, in the world (length 1)
    float2 screenUV;       // where the pixel is on the screen: (0, 0) top left, (1, 1) bottom right.
                           // For a vertex offset: where the vertex would be drawn before it is moved.
    float3 objectPos;      // the object's own origin, in the world (worldPos - objectPos = the pixel's
                           // place relative to its object, which moves with the object)
    float3 objectScale;    // how long the object's three own axes are: its scale, (1, 1, 1) = as modelled
    float3 objectAxisX;    // the way the object's own +X, +Y and +Z point in the world, each of length 1:
    float3 objectAxisY;    // its rotation, without its scale. With objectPos they say where a point of
    float3 objectAxisZ;    // the world is in the object's own space (ObjectSpacePoint, below).
    float  effectAge;      // seconds since the object appeared on this machine (was spawned, or the level
                           // started), counting Playing time only: 0 in the Editor until Play, held in Pause.
                           // Every object has its own, with no component or script (RenderExtractSystem).
    float  effectSeed;     // a number between 0 and 1 drawn when the object appeared: the same for its whole
                           // life, different for the next object
    float  vertexAlpha;    // the alpha painted on the mesh's vertices with vertexColour (glTF COLOR_0's
                           // fourth number): 1 on a mesh that has none. The template does nothing with
                           // it: a surface multiplies its alpha by it to fade where the mesh says.
    float  viewDepth;      // how far in front of the camera the pixel is, in metres, measured along the
                           // way the camera looks (not along the line to the pixel, as CameraDistance is):
                           // the same measure SceneViewDepth gives for the scene behind it.
    float3 depthParams;    // for SceneViewDepth: what turns a stored depth into metres (from the
                           // view's projection: proj[2][2], proj[2][3], proj[3][3]). The third is 2
                           // where there is nothing behind to ask about: a solid material, a vertex.
    // ---- When the surface is drawn on a PARTICLE (a Particle Emitter with a Material: the end of
    // SurfaceTemplate.slang, ParticleStage.slang). The square is the mesh: uv runs (0, 0) top left
    // to (1, 1) bottom right across it, normalWS faces the camera, objectPos is the particle's
    // middle and objectScale its width; vertexColour and vertexAlpha are the particle's own colour
    // and opacity (the emitter's colour and alpha over its life, times its brightness); effectAge
    // is ITS age in seconds and effectSeed a random number of ITS own; custom is zero.
    float  particleLife;      // how far the particle is through its life: 0 just born .. 1 about to die.
                              // On a mesh: the fraction of each second of effectAge (0 .. 1 once a
                              // second), so that a surface made for particles can be looked at on one.
    float3 particleVelocity;  // the way the particle is going, in the world, metres a second. On a mesh: zero.
};

// What a surface function answers. The template clamps metallic and roughness to what the
// lighting can take and normalizes the normal, so a surface cannot break the lighting.
struct SurfaceData {
    float3 albedo;         // linear
    float3 normalTS;       // tangent space: x along tangentWS, y along bitangentWS, z out of the
                           // surface. (0, 0, 1) = the mesh's own normal.
    float  metallic;       // 0..1
    float  roughness;      // 0..1
    float3 emissive;       // linear radiance, before the object's own glow multiplier
    float  occlusion;      // 1 = open, lower = ambient light blocked
    float  alpha;          // only compared against the material's alpha cutoff (cut-out materials)
};

// Per-draw data: the current material's scalar settings (constant across a batch, since batches
// never cross materials). Must match Crucible::PushConstants (RenderTypes.h) byte for byte - the
// first five fields are Crucible::MaterialFactors. Written out flat (not as a nested struct) so
// the offsets are the C++ ones under every packing rule.
struct PushConstants {
    float4 albedoTint;
    float3 emissiveFactor;
    float  metallicFactor;
    float  roughnessFactor;
    float  alphaCutoff;   // 0 = solid
    uint   flags;         // bits 0-1: shading (0 = the scene's, 1 = toon, 2 = realistic),
                          // bit 2: toonEdge applies, bit 3: toonShade applies,
                          // bit 4: unlit (transparent materials only),
                          // bit 5: projected (see-through materials only; kFlagProjected, below)
    float  outline;       // toon outlines on this material (0..1)
    float4 toonEdge;      // x = edge position, y = softness (the material's own, flag bit 2)
    float4 toonShade;     // rgb = shade tint, linear (the material's own, flag bit 3)
    float4 toonLit;       // rgb = tint of the lit side, linear (white = none)
    uint   paramOffset;   // where this material's own parameters start in materialParams (below)
};

[[vk::push_constant]]
ConstantBuffer<PushConstants> pc;

// pc.flags: the material is PROJECTED (Crucible::kMaterialFlagProjected; MaterialData::projected on
// an Additive or Transparent material). Its mesh is a volume, drawn from its far faces, and what
// its surface function is asked for is the colour of the solid scene inside that volume: it finds
// where the scene is with SceneViewPosition, below. A surface function may read this bit (the
// Projection graph node does); the scene pass's entry points are the only ones that have `pc`.
static const uint kFlagProjected = 32;

// ---- A shader's own parameters -------------------------------------------------------------------
// Every material's values for its shader's parameters, one float4 per parameter, all materials one
// after another (set 0, binding 11; one buffer per frame in flight, filled by RenderResources).
// The built-in surface has none: its settings are the factors in the push constant above.
[[vk::binding(11, 0)]] StructuredBuffer<float4> materialParams;

// ---- The scene behind a see-through surface -------------------------------------------------------
// This view's depth as the solid scene left it: a copy made in the middle of the scene pass, after
// everything solid and the sky, before anything see-through that asks for it (set 0, binding 12;
// ScenePass, PostTargets::depthCopy). 0 = at the near plane, 1 = nothing there (the sky).
// Only a shader that calls SceneViewDepth has it in its code: the renderer looks for exactly that
// (MaterialShaders::ReadsSceneDepth) and draws such a see-through material after the copy is made.
[[vk::binding(12, 0)]] Sampler2D<float> sceneDepthCopy;

// How far in front of the camera the solid scene is at screen position uv (as SurfaceInput::screenUV
// counts it), in metres along the way the camera looks: the same measure as SurfaceInput::viewDepth,
// so (this - s.viewDepth) is how far behind the pixel the scene is. Where nothing solid was drawn
// it is the far plane's distance. For Additive and Transparent materials: a solid one is part of
// the scene itself and drawn before the copy, so it is told that nothing is behind it (very far).
float SceneViewDepth(SurfaceInput s, float2 uv) {
    if (s.depthParams.z > 1.5) { return 100000.0; }   // a solid material (SurfaceTemplate.slang says so)
    float d = sceneDepthCopy.SampleLevel(uv, 0.0);
    if (s.depthParams.z > 0.5) { return -(d - s.depthParams.y) / s.depthParams.x; }   // an orthographic view
    return s.depthParams.y / (d + s.depthParams.x);
}

// This view's copy of the solid scene's colour (set 0, binding 13: kSceneColourBinding), taken in
// the middle of the scene pass with the depth copy: what is BEHIND a see-through surface. In the
// shader's code only when it is read (the engine copies the colour only for shaders that do).
[[vk::binding(13, 0)]] Sampler2D sceneColourCopy;

// The solid scene's colour at screen position uv (as SurfaceInput::screenUV counts it), in the
// scene's own light (before tone mapping, so it can be above 1). Read it a little away from the
// pixel's own place and the picture behind the surface is bent: heat haze, a shock wave, glass.
// On a solid material there is nothing behind to read: black. The copy holds the solid scene
// only: not the water, not particles, not other see-through things.
float3 SceneColourAt(SurfaceInput s, float2 uv) {
    if (s.depthParams.z > 1.5) { return float3(0.0, 0.0, 0.0); }   // a solid material (SurfaceTemplate.slang says so)
    return sceneColourCopy.SampleLevel(saturate(uv), 0.0).rgb;
}

// WHERE the solid scene is behind this pixel, in the world: the point SceneViewDepth measures to,
// on the line of sight through the pixel. Where nothing solid was drawn it is on the far plane.
// For Additive and Transparent materials, as SceneViewDepth is: a solid one is given a point
// very far away. What a projected material (kFlagProjected) draws by.
float3 SceneViewPosition(SurfaceInput s) {
    float scene = SceneViewDepth(s, s.screenUV);
    if (s.depthParams.z > 0.5 && s.depthParams.z < 1.5) {   // an orthographic view: every line of sight runs the camera's way
        return s.worldPos + s.cameraForward * (scene - s.viewDepth);
    }
    return s.cameraPos + (s.worldPos - s.cameraPos) * (scene / max(s.viewDepth, 0.0001));
}

// A point of the world in the object's own space, in METRES: how far it is from the object's
// origin along each of the object's three own axes. The object's place and rotation are taken
// out and its scale is not, so a point inside a unit cube scaled to objectScale has every
// number between minus and plus half that scale.
float3 ObjectSpacePoint(SurfaceInput s, float3 worldPoint) {
    float3 offset = worldPoint - s.objectPos;
    return float3(dot(offset, s.objectAxisX), dot(offset, s.objectAxisY), dot(offset, s.objectAxisZ));
}

// Where the material being drawn has its parameters in materialParams. Every entry point of the
// template sets this first, from its own pass's push constant (the scene's is pc.paramOffset;
// the depth-only passes have one of their own), so MaterialParam reads the same in every pass.
static uint gMaterialParamOffset = 0;

// This material's value for parameter `slot` - its position in the shader's parameter list
// (<ShaderName>.params.json, first = 0). A float is in .x, a float2 in .xy, a colour in .rgb.
float4 MaterialParam(uint slot) {
    return materialParams[gMaterialParamOffset + slot];
}

// Declares this shader's texture `slot` (0-7: its position in the list's "textures") under the
// name `name`, to sample as usual: name.Sample(s.uv). Set 1 holds eight texture slots for every
// material; a slot the material leaves empty holds the default the list names (white, black or a
// flat normal).
//     MATERIAL_TEXTURE(0, patternTex);
#define MATERIAL_TEXTURE(slot, name) [[vk::binding(slot, 1)]] Sampler2D name

#endif // CRUCIBLE_SURFACE_SLANG
