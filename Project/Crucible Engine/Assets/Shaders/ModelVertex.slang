// Shared vertex deformation for scene, shadows, selection and depth/normals.
// Palette matrices occupy entries in the SAME frame-owned buffer as instances.
// They are appended once per render part before any view is built.
struct InstanceData {
    float4x4 model;
    float4 params;
    uint2 skin;       // first palette entry, joint count
    float effectAge;  // seconds the object has been there, counting Playing time: SurfaceInput::effectAge
    float effectSeed; // two numbers in one (96-byte stride): read it with InstanceSeed and InstanceFade
};
// The seed (0..1, drawn when the object first appeared: SurfaceInput::effectSeed) is the fraction,
// and how see-through the object is right now (0 = solid, 1 = gone) the whole part, in steps of
// 1 / 63. Must match Crucible::PackEffectSeed (RenderTypes.h).
float InstanceSeed(float packed) { return frac(packed); }
float InstanceFade(float packed) { return saturate(floor(packed) / 63.0); }
[[vk::binding(2, 0)]] StructuredBuffer<InstanceData> instances;

// A rigid instance that turns about its own Z axis to face whichever camera is looking (a beam:
// Renderer::SubmitFacingCamera, BeamSystem). InstanceData::skin = (this, 0): no joints, so nothing
// reads it as a palette. Must match Crucible::kInstanceFacesCamera (RenderTypes.h).
static const uint kInstanceFacesCamera = 0xFFFFFFFFu;

// Such an instance's model matrix for a camera at cameraPos. Its Z axis (the beam's direction) and
// its position are kept; it is turned about that axis until its Y (the strip's normal) points at
// the camera as nearly as it can, so its X (the strip's width) is seen full on. Each axis keeps its
// length. The same for every point of the strip, however long: the turn only depends on where the
// camera is off the axis. A camera on the axis itself leaves the matrix as it was given.
// model[r][c]: column c is where the object's axis c points; column 3 is where it is.
float4x4 ModelFacingCamera(float4x4 model, float3 cameraPos) {
    float3 x = float3(model[0][0], model[1][0], model[2][0]);
    float3 y = float3(model[0][1], model[1][1], model[2][1]);
    float3 z = float3(model[0][2], model[1][2], model[2][2]);
    float  zLength = length(z);
    if (!(zLength > 1e-12) || !isfinite(zLength)) return model;
    float3 axis     = z / zLength;
    float3 toCamera = cameraPos - float3(model[0][3], model[1][3], model[2][3]);
    float3 side     = cross(toCamera, axis);
    float  sideLength = length(side);
    if (!(sideLength > 1e-5 * max(length(toCamera), 1e-5)) || !isfinite(sideLength)) return model;
    side /= sideLength;
    float3 facing = cross(axis, side);      // unit: the part of toCamera that is square to the axis
    float3 newX = side * length(x);
    float3 newY = facing * length(y);
    model[0][0] = newX.x; model[1][0] = newX.y; model[2][0] = newX.z;
    model[0][1] = newY.x; model[1][1] = newY.y; model[2][1] = newY.z;
    return model;
}

float4x4 ModelVertexTransform(uint instanceID, uint4 joints, float4 weights) {
    InstanceData instance = instances[instanceID];
    if (instance.skin.y == 0 || dot(weights, float4(1.0)) <= 0.0) return instance.model;
    float4x4 deformation = float4x4(0.0);
    for (uint i = 0; i < 4; ++i) {
        if (weights[i] > 0.0 && joints[i] < instance.skin.y)
            deformation += instances[instance.skin.x + joints[i]].model * weights[i];
    }
    return mul(instance.model, deformation);
}

// The same, for a pass that draws from a camera: an instance marked kInstanceFacesCamera is turned
// to face it. Every pass that draws such an instance must use this one with its view's camera, so
// that they all put it in the same place.
float4x4 ModelVertexTransform(uint instanceID, uint4 joints, float4 weights, float3 cameraPos) {
    InstanceData instance = instances[instanceID];
    if (instance.skin.y == 0 && instance.skin.x == kInstanceFacesCamera) return ModelFacingCamera(instance.model, cameraPos);
    return ModelVertexTransform(instanceID, joints, weights);
}

float3 ModelUnit(float3 value, float3 fallback) {
    float largest = max(max(abs(value.x), abs(value.y)), abs(value.z));
    if (!(largest > 0.0) || !isfinite(largest)) return fallback;
    float3 scaled = value / largest;
    return scaled * rsqrt(dot(scaled, scaled));
}

float3x3 ModelDirectionTransform(float3x3 transform) {
    float largest = max(max(max(abs(transform[0].x), abs(transform[0].y)), abs(transform[0].z)),
                        max(max(max(abs(transform[1].x), abs(transform[1].y)), abs(transform[1].z)),
                            max(max(abs(transform[2].x), abs(transform[2].y)), abs(transform[2].z))));
    return largest > 0.0 && isfinite(largest) ? transform / largest : float3x3(0.0);
}

float3 ModelNormal(float3x3 transform, float3 normal) {
    // Scaling by a positive common factor preserves direction and orientation,
    // but prevents tiny/large model scales from under/overflowing the cofactors.
    float3x3 direction = ModelDirectionTransform(transform);
    float3x3 cofactors = float3x3(cross(direction[1], direction[2]),
                                cross(direction[2], direction[0]),
                                cross(direction[0], direction[1]));
    float determinant = dot(direction[0], cofactors[0]);
    float3 result = mul(cofactors, normal) * (determinant < 0.0 ? -1.0 : 1.0);
    return ModelUnit(result, float3(0.0, 1.0, 0.0));
}

float3 ModelTangent(float3x3 transform, float3 normal, float3 tangent) {
    float3 direction = ModelUnit(mul(ModelDirectionTransform(transform), tangent), float3(0.0));
    float3 seed = abs(normal.y) < 0.999 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
    float3 fallback = ModelUnit(cross(seed, normal), float3(1.0, 0.0, 0.0));
    float3 projected = direction - normal * dot(normal, direction);
    // Near-parallel inputs leave only rounding noise after Gram-Schmidt.
    // Normalizing that noise can produce a tangent parallel to the normal.
    return dot(projected, projected) > 1e-8 ? ModelUnit(projected, fallback) : fallback;
}
