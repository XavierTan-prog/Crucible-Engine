// Functions for shader graph nodes that are too long to be one line of the node table
// (Editor/src/ShaderGraph/ShaderGraphNodes.cpp). Every shader a graph generates includes this
// file after Surface.slang; nothing else does. Names start with "Graph" so they cannot meet a
// name in the engine's mesh shader.
//
// (A .slang that CompileShaders.cmake doesn't list is a shared include: editing it recompiles the
// shaders that include it.)

#ifndef CRUCIBLE_GRAPH_NODES_SLANG
#define CRUCIBLE_GRAPH_NODES_SLANG

// A number in 0..1 that looks random but is always the same for the same p.
float GraphHash(float2 p) {
    float3 q = frac(float3(p.xyx) * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

// Noise node: soft blotches in 0..1, one per unit of p (value noise, smoothed between the
// corners of each unit square).
float GraphNoise(float2 p) {
    float2 cell = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = GraphHash(cell);
    float b = GraphHash(cell + float2(1.0, 0.0));
    float c = GraphHash(cell + float2(0.0, 1.0));
    float d = GraphHash(cell + float2(1.0, 1.0));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// Fresnel node: 0 where the surface faces the camera, 1 where it turns away at its edges.
float GraphFresnel(float3 normal, float3 viewDir, float power) {
    float facing = saturate(dot(normalize(normal), viewDir));
    return pow(1.0 - facing, max(power, 0.0001));
}

// NormalMap node: a normal map's x and y (0..1) as a tangent-space normal. z is rebuilt from x
// and y, as the built-in surface does (BC5 normal maps store only those two). Strength 0 gives
// the mesh's own normal, 1 the map's, above 1 exaggerates it.
float3 GraphUnpackNormal(float2 xy, float strength) {
    float2 n = xy * 2.0 - 1.0;
    float z = sqrt(saturate(1.0 - dot(n, n)));
    return normalize(float3(n * strength, max(z, 0.0001)));
}

// Two numbers in 0..1 that look random but are always the same for the same p.
float2 GraphHash2(float2 p) {
    float3 q = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.xx + q.yz) * q.zy);
}

// GradientNoise node: Perlin's noise, brought into 0..1. Smoother than GraphNoise: it blends
// slopes at the corners of each unit square, not values.
float GraphGradientNoise(float2 p) {
    float2 cell = floor(p);
    float2 f = frac(p);
    float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float a = dot(GraphHash2(cell) * 2.0 - 1.0, f);
    float b = dot(GraphHash2(cell + float2(1.0, 0.0)) * 2.0 - 1.0, f - float2(1.0, 0.0));
    float c = dot(GraphHash2(cell + float2(0.0, 1.0)) * 2.0 - 1.0, f - float2(0.0, 1.0));
    float d = dot(GraphHash2(cell + float2(1.0, 1.0)) * 2.0 - 1.0, f - float2(1.0, 1.0));
    return saturate(lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y) * 0.7071 + 0.5);
}

// Clouds node: four layers of GraphNoise, each twice as fine and half as strong. 0..1.
float GraphClouds(float2 p) {
    float sum = 0.0;
    float strength = 0.5;
    for (int layer = 0; layer < 4; ++layer) {
        sum += strength * GraphNoise(p);
        p = p * 2.03 + float2(17.0, 31.0);
        strength *= 0.5;
    }
    return sum / 0.9375;
}

// Where a Voronoi cell's centre is inside its unit square: a random place. `turns` carries it
// round the middle of the square (each cell at its own speed, half to one and a half times the
// turns asked for), so the cells shift and re-form; it is kept inside the square. With no turns
// the place is exactly the random one.
float2 GraphVoronoiCentre(float2 cell, float turns) {
    float2 place = GraphHash2(cell);
    float angle = turns * 6.2831853 * (0.5 + GraphHash(cell + float2(7.31, 3.17)));
    float sine = sin(angle);
    float cosine = cos(angle);
    float2 fromMiddle = place - 0.5;
    float2 turned = float2(fromMiddle.x * cosine - fromMiddle.y * sine, fromMiddle.x * sine + fromMiddle.y * cosine);
    return saturate(place + (turned - fromMiddle));
}

// Voronoi node: x = the distance to the nearest cell centre (one centre per unit square),
// y = that cell's own random number, z = how far it is to the cell's border, 0 on the border
// (the distance to the second nearest centre less the distance to the nearest).
float3 GraphVoronoi(float2 p, float turns) {
    float2 cell = floor(p);
    float2 f = frac(p);
    float nearest = 8.0;   // both are distances squared
    float second = 8.0;
    float id = 0.0;
    for (int y = -1; y <= 1; ++y) {
        for (int x = -1; x <= 1; ++x) {
            float2 neighbour = float2(float(x), float(y));
            float2 toCentre = neighbour + GraphVoronoiCentre(cell + neighbour, turns) - f;
            float distanceSq = dot(toCentre, toCentre);
            if (distanceSq < nearest) {
                second = nearest;
                nearest = distanceSq;
                id = GraphHash(cell + neighbour);
            } else if (distanceSq < second) {
                second = distanceSq;
            }
        }
    }
    return float3(sqrt(nearest), id, sqrt(second) - sqrt(nearest));
}

// The Voronoi node as it was before it had an Angle input. Kept so that a shader an older Editor
// generates (which calls it with one argument) still compiles against this file.
float2 GraphVoronoi(float2 p) {
    return GraphVoronoi(p, 0.0).xy;
}

// Checker node: 0 and 1 on alternate unit squares.
float GraphChecker(float2 p) {
    float2 cell = floor(p);
    return frac((cell.x + cell.y) * 0.5) * 2.0;
}

// RotateUV node: uv turned round centre by a number of whole turns.
float2 GraphRotate(float2 uv, float2 centre, float turns) {
    float angle = turns * 6.2831853;
    float sine = sin(angle);
    float cosine = cos(angle);
    float2 p = uv - centre;
    return float2(p.x * cosine - p.y * sine, p.x * sine + p.y * cosine) + centre;
}

// PolarUV node: x = the angle round centre as 0..1, y = the distance from it.
float2 GraphPolar(float2 uv, float2 centre) {
    float2 p = uv - centre;
    return float2(atan2(p.y, p.x) / 6.2831853 + 0.5, length(p));
}

// TriplanarTexture node: the texture laid along each world axis by world position, and the
// three blended by how much the surface faces each axis. Sharpness narrows the blend.
float4 GraphTriplanar(Sampler2D tex, float3 worldPos, float3 normal, float scale, float sharpness) {
    float3 weight = pow(abs(normal), float3(max(sharpness, 0.0001)));
    weight /= max(weight.x + weight.y + weight.z, 0.0001);
    float3 p = worldPos * scale;
    return tex.Sample(p.zy) * weight.x + tex.Sample(p.xz) * weight.y + tex.Sample(p.xy) * weight.z;
}

// The same for a graph's Vertex Offset. A vertex has no neighbouring pixels to choose a smaller
// copy of the texture by (its mip level), so it reads the full-size image.
float4 GraphTriplanarVertex(Sampler2D tex, float3 worldPos, float3 normal, float scale, float sharpness) {
    float3 weight = pow(abs(normal), float3(max(sharpness, 0.0001)));
    weight /= max(weight.x + weight.y + weight.z, 0.0001);
    float3 p = worldPos * scale;
    return tex.SampleLevel(p.zy, 0.0) * weight.x + tex.SampleLevel(p.xz, 0.0) * weight.y + tex.SampleLevel(p.xy, 0.0) * weight.z;
}

// Luminance node (and Saturation): how bright a linear colour looks.
float GraphLuminance(float3 colour) {
    return dot(colour, float3(0.2126, 0.7152, 0.0722));
}

// HueShift node: the colour turned about the grey axis by a number of whole turns.
float3 GraphHueShift(float3 colour, float turns) {
    float angle = turns * 6.2831853;
    float3 axis = float3(0.57735027, 0.57735027, 0.57735027);
    return colour * cos(angle) + cross(axis, colour) * sin(angle) + axis * dot(axis, colour) * (1.0 - cos(angle));
}

// NormalBlend node: a detail normal laid over a base normal (both tangent space).
float3 GraphBlendNormals(float3 base, float3 detail) {
    return normalize(float3(base.xy + detail.xy, base.z * detail.z));
}

// ---- Nodes for effects (VFX plan, step 2) ----------------------------------------------------------
// None of these reads a texture or needs the neighbouring pixels, so all of them also work in a
// graph's Vertex Offset.

// Gradient node: four colours in a row. a where t is 0, b at bAt, c at cAt, d where t is 1, and
// a straight blend between neighbours. bAt and cAt are kept in order and apart.
float3 GraphGradient(float t, float3 a, float3 b, float3 c, float3 d, float bAt, float cAt) {
    t = saturate(t);
    bAt = clamp(bAt, 0.0001, 0.9998);
    cAt = clamp(cAt, bAt + 0.0001, 0.9999);
    float3 colour = lerp(a, b, saturate(t / bAt));
    colour = lerp(colour, c, saturate((t - bAt) / (cAt - bAt)));
    return lerp(colour, d, saturate((t - cAt) / (1.0 - cAt)));
}

// Flipbook node: the texture coordinates of one frame of a sheet of columns x rows frames, read
// left to right, top to bottom (as a particle's flipbook is). uv is 0..1 across the frame. The
// frame number is rounded down; past the last frame it starts again, and so do numbers below 0.
float2 GraphFlipbook(float2 uv, float columns, float rows, float frame) {
    float2 count = max(floor(float2(columns, rows)), float2(1.0, 1.0));
    float total = count.x * count.y;
    float index = floor(frame);
    index -= total * floor(index / total);
    float row = floor(index / count.x);
    float column = index - row * count.x;
    return (float2(column, row) + uv) / count;
}

// Twirl node: uv turned round centre, further the further out: strength is in turns per unit
// of distance from the centre.
float2 GraphTwirl(float2 uv, float2 centre, float strength) {
    float2 p = uv - centre;
    float angle = strength * 6.2831853 * length(p);
    float sine = sin(angle);
    float cosine = cos(angle);
    return float2(p.x * cosine - p.y * sine, p.x * sine + p.y * cosine) + centre;
}

// RadialShear node: uv slid sideways round centre, by the square of the distance from it.
float2 GraphRadialShear(float2 uv, float2 centre, float2 strength) {
    float2 p = uv - centre;
    return uv + float2(p.y, -p.x) * dot(p, p) * strength;
}

// Spherize node: uv pushed away from centre (toward it for a strength below 0), by the fourth
// power of the distance: almost nothing near the centre, a strong pull at the rim.
float2 GraphSpherize(float2 uv, float2 centre, float strength) {
    float2 p = uv - centre;
    float distanceSq = dot(p, p);
    return uv + p * distanceSq * distanceSq * strength;
}

// One number in 0..1 for a place in space; always the same for the same p.
float GraphHash3(float3 p) {
    float3 q = frac(p * 0.1031);
    q += dot(q, q.zyx + 31.32);
    return frac((q.x + q.y) * q.z);
}

// Noise3D node: soft blotches in 0..1, one per unit of p, placed in space rather than by uv
// (value noise, smoothed between the eight corners of each unit cube).
float GraphNoise3D(float3 p) {
    float3 cell = floor(p);
    float3 f = frac(p);
    float3 u = f * f * (3.0 - 2.0 * f);
    float front = lerp(lerp(GraphHash3(cell),                         GraphHash3(cell + float3(1.0, 0.0, 0.0)), u.x),
                       lerp(GraphHash3(cell + float3(0.0, 1.0, 0.0)), GraphHash3(cell + float3(1.0, 1.0, 0.0)), u.x), u.y);
    float back  = lerp(lerp(GraphHash3(cell + float3(0.0, 0.0, 1.0)), GraphHash3(cell + float3(1.0, 0.0, 1.0)), u.x),
                       lerp(GraphHash3(cell + float3(0.0, 1.0, 1.0)), GraphHash3(cell + float3(1.0, 1.0, 1.0)), u.x), u.y);
    return lerp(front, back, u.z);
}

// Clouds3D node: four layers of GraphNoise3D, each twice as fine and half as strong. 0..1.
float GraphClouds3D(float3 p) {
    float sum = 0.0;
    float strength = 0.5;
    for (int layer = 0; layer < 4; ++layer) {
        sum += strength * GraphNoise3D(p);
        p = p * 2.03 + float3(17.0, 31.0, 23.0);
        strength *= 0.5;
    }
    return sum / 0.9375;
}

// Erode node: a pattern eaten away. mask (0..1: a noise, a texture) is cut lowest first as
// amount goes from 0 to 1. x = what is left (1 = there, 0 = eaten; the cut is `softness` wide),
// y = a band along the cut, the next `edgeWidth` of the mask above it - the glowing rim of a
// burn. The cut starts below the lowest mask value and ends above the highest, so at amount 0
// everything is there with no band, and at 1 everything is gone.
float2 GraphErode(float mask, float amount, float softness, float edgeWidth) {
    softness = max(softness, 0.0001);
    edgeWidth = max(edgeWidth, 0.0001);
    float cut = lerp(-(softness + edgeWidth), 1.0, saturate(amount));
    float left = smoothstep(cut, cut + softness, mask);
    float band = 1.0 - smoothstep(cut + softness, cut + softness + edgeWidth, mask);
    return float2(left, left * band);
}

// Circle node: 1 inside a circle, 0 outside; the edge is blurred over `softness`, inward from
// the radius.
float GraphCircle(float2 uv, float2 centre, float radius, float softness) {
    return 1.0 - smoothstep(radius - max(softness, 0.0001), radius, length(uv - centre));
}

// Ring node: 1 on a ring `width` wide whose middle is `radius` from the centre, 0 elsewhere. It
// fades out over `softness` beyond both edges - outward, unlike the circle and the rectangle, so
// that a thin ring can have a wide glow and still reach 1.
float GraphRing(float2 uv, float2 centre, float radius, float width, float softness) {
    float fromMiddle = abs(length(uv - centre) - radius);
    return 1.0 - smoothstep(width * 0.5, width * 0.5 + max(softness, 0.0001), fromMiddle);
}

// Rectangle node: 1 inside a rectangle of `size` (width, height) round centre, 0 outside; the
// edge is blurred over `softness`, inward.
float GraphRectangle(float2 uv, float2 centre, float2 size, float softness) {
    float2 outside = abs(uv - centre) - size * 0.5;
    return 1.0 - smoothstep(-max(softness, 0.0001), 0.0, max(outside.x, outside.y));
}

// Projection node, Position: where what the graph draws ON is, in the object's own space, in
// metres along its three own axes (ObjectSpacePoint). On a PROJECTED material (kFlagProjected:
// the mesh is a volume and the solid scene inside it is what is drawn) that is where the scene
// is behind the pixel. On any other material - and in the graph window's preview, which has no
// scene behind it - it is the mesh's own UV laid over the object's X and Z, at height 0: what a
// flat mesh lying on the ground shows, so one graph does for both.
float3 GraphProjectedPoint(SurfaceInput s) {
    if ((pc.flags & kFlagProjected) == 0) {
        return float3((s.uv.x - 0.5) * s.objectScale.x, 0.0, (s.uv.y - 0.5) * s.objectScale.z);
    }
    return ObjectSpacePoint(s, SceneViewPosition(s));
}

// Projection node, Inside: 1 where that point is inside the object's volume (a unit cube at the
// object's scale: within half the scale of the origin along every axis), 0 outside it. Within
// `fade` metres of the volume's top and of its bottom it falls away to 0, so what is drawn does
// not end in a hard line where the ground rises out of the volume or drops below it. The sides
// are not faded: the picture's own edge is the graph's to draw. 1 everywhere on a material that
// is not projected: a flat mesh has no volume to be inside.
float GraphProjectedInside(SurfaceInput s, float3 ownPoint, float fade) {
    if ((pc.flags & kFlagProjected) == 0) { return 1.0; }
    float3 within = s.objectScale * 0.5 - abs(ownPoint);   // metres inside each pair of faces
    if (min(min(within.x, within.y), within.z) < 0.0) { return 0.0; }
    return fade > 0.0 ? saturate(within.y / fade) : 1.0;
}

// Projection node, Facing Up: how far the solid scene's surface behind the pixel faces up - 1 on
// level ground, about 0.7 on a slope of 45 degrees, 0 on a wall and under an overhang. The way
// the surface faces is worked out from where the scene is at this pixel and its neighbours (the
// scene's own normals are not kept). 1 on a material that is not projected.
float GraphProjectedFacingUp(SurfaceInput s) {
    if ((pc.flags & kFlagProjected) == 0) { return 1.0; }
    float3 scenePoint = SceneViewPosition(s);
    float3 facing = cross(ddx(scenePoint), ddy(scenePoint));
    float lengthSquared = dot(facing, facing);
    if (!(lengthSquared > 0.0)) { return 0.0; }
    facing *= rsqrt(lengthSquared);
    // Of the two ways the surface could face, the one towards the camera: that side is seen.
    bool orthographic = s.depthParams.z > 0.5 && s.depthParams.z < 1.5;
    float3 toCamera = orthographic ? -s.cameraForward : s.cameraPos - scenePoint;
    return saturate(dot(facing, toCamera) < 0.0 ? -facing.y : facing.y);
}

#endif // CRUCIBLE_GRAPH_NODES_SLANG
