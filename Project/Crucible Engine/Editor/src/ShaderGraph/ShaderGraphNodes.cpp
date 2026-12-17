/*!
* @file			ShaderGraphNodes.cpp
* @author		Chewn Thing Kwan
* @par			kwan.c@digipen.edu
* @date			16 November 2026
*
* @brief		The node table - see ShaderGraphNodes.h.
*
* HOW A ROW READS
*
*     { "Lerp", "Math", "Blends from A to B as T goes from 0 to 1.",
*       { { "a", Any, { 0.0f } }, { "b", Any, { 1.0f } }, { "t", Any, { 0.5f } } },
*       { { "out", Any, "lerp({a}, {b}, {t})" } } },
*
*   name, menu, tooltip,
*   the input pins:  { name, type, default }  (or { name, type, {}, "slang expression" } for a
*                    pin that is something of the pixel when nothing is plugged in),
*   the output pins: { name, type, "slang expression" }.
*
* In an expression, {a} is replaced by the value going into pin "a" - a variable, a constant
* or a parameter, never a longer expression, so no extra brackets are needed around it - and
* {T} by the type an "any" node works in. An output may use an output listed before it.
* Functions too long for one line live in Assets/Shaders/GraphNodes.slang (names start with
* "Graph"), which every generated shader includes.
*
* A node's name and its pins' names are what .shadergraph files store. Add rows and pins
* freely; do not rename or remove ones that files already use.
*
* All Content copyrighted 2026 DigiPen Institute of Technology Singapore.
* All Rights Reserved
*/
#include "ShaderGraph/ShaderGraphNodes.h"

#include <set>

namespace Crucible::ShaderGraph {

	namespace {

		constexpr ValueType Float   = ValueType::Float;
		constexpr ValueType Float2  = ValueType::Float2;
		constexpr ValueType Float3  = ValueType::Float3;
		constexpr ValueType Float4  = ValueType::Float4;
		constexpr ValueType Texture = ValueType::Texture;
		constexpr ValueType Any     = ValueType::Any;

		// One input, one output, both "any": out = function(in).
		NodeType Function(const char* name, const char* summary, const char* code) {
			return { name, "Math", summary, { { "in", Any, { 0.0f } } }, { { "out", Any, code } } };
		}

		std::vector<NodeType> MakeTable() {
			return {
				// ---- Output --------------------------------------------------------------------
				{ kOutputNode, "Output", "The surface: what the mesh looks like at this pixel. Lighting, shadows and fog are added by the engine. "
				  "The last pin, vertexOffset, is different: it moves the mesh's vertices (metres, in the world), and its shadow with them.",
				  { { "albedo",    Float3, { 0.8f, 0.8f, 0.8f }, nullptr, true },
				    { "normal",    Float3, { 0.0f, 0.0f, 1.0f } },   // tangent space; (0, 0, 1) = the mesh's own normal
				    { "metallic",  Float,  { 0.0f } },
				    { "roughness", Float,  { 0.5f } },
				    { "emissive",  Float3, { 0.0f, 0.0f, 0.0f }, nullptr, true },
				    { "occlusion", Float,  { 1.0f } },
				    { "alpha",     Float,  { 1.0f } },
				    // Not part of the surface, and no constant to type: it only does something
				    // when a node is plugged in (ShaderGraphGenerator.h, Generated::movesVertices).
				    { kVertexOffsetPin, Float3, { 0.0f, 0.0f, 0.0f }, "float3(0.0, 0.0, 0.0)" } },
				  {} },

				// ---- Input: what the engine knows about the pixel ------------------------------
				{ "UV", "Input", "The mesh's texture coordinates.",
				  {}, { { "out", Float2, "s.uv" } } },
				{ "WorldPosition", "Input", "Where the pixel is in the world.",
				  {}, { { "out", Float3, "s.worldPos" } } },
				{ "WorldNormal", "Input", "The mesh's own normal, in the world (length 1).",
				  {}, { { "out", Float3, "s.normalWS" } } },
				{ "ViewDirection", "Input", "From the pixel towards the camera (length 1).",
				  {}, { { "out", Float3, "s.viewDir" } } },
				{ "VertexColour", "Input", "The colour painted on the mesh's vertices (white if it has none), and the alpha painted with it (1 if it has none). "
				  "Alpha is how a mesh carries its own fade - a slash arc that thins out at its ends: multiply the Output's alpha (or the emissive) by it.",
				  {}, { { "out", Float3, "s.vertexColour" }, { "alpha", Float, "s.vertexAlpha" } } },
				{ "Time", "Input", "Seconds since the renderer started.",
				  {}, { { "out", Float, "s.time" } } },
				{ "ObjectCustom", "Input", "The object's own three numbers (its MaterialParams component); all zero by default.",
				  {}, { { "out", Float3, "s.custom" } } },
				{ "WorldTangent", "Input", "The direction along the surface in which the texture's U grows, in the world (length 1).",
				  {}, { { "out", Float3, "s.tangentWS" } } },
				{ "WorldBitangent", "Input", "The direction along the surface in which the texture's V grows, in the world (length 1).",
				  {}, { { "out", Float3, "s.bitangentWS" } } },
				{ "CameraPosition", "Input", "Where the camera is, in the world.",
				  {}, { { "out", Float3, "s.cameraPos" } } },
				{ "CameraDistance", "Input", "How far the pixel is from the camera, in metres: for fading or changing an effect with distance.",
				  {}, { { "out", Float, "distance(s.cameraPos, s.worldPos)" } } },
				{ "ObjectPosition", "Input", "The object's own origin, in the world. World Position minus this is the pixel's place relative to its object: a pattern placed by it moves with the object.",
				  {}, { { "out", Float3, "s.objectPos" } } },
				{ "ObjectScale", "Input", "The object's scale along its three own axes: (1, 1, 1) is as modelled. Multiply texture coordinates by it to keep a pattern's size when the object is stretched.",
				  {}, { { "out", Float3, "s.objectScale" } } },
				{ "ScreenUV", "Input", "Where the pixel is on the screen: (0, 0) top left, (1, 1) bottom right. A pattern placed by it stays still on the screen while the object moves.",
				  {}, { { "out", Float2, "s.screenUV" } } },
				{ "EffectAge", "Input", "Seconds since this object appeared (was spawned, or the level started), counting Playing time only. Every object has its own, with no script: "
				  "drive a dissolve, a growth or a fade with it. In this window's preview it runs from 0 to 5 seconds, again and again.",
				  {}, { { "out", Float, "s.effectAge" } } },
				{ "EffectProgress", "Input", "How far the object is through a life of Seconds: 0 when it appears, 1 once Seconds have passed, and 1 from then on. "
				  "(Effect Age divided by Seconds, kept between 0 and 1.) Plug it into Erode's Amount, a Gradient's T or a Ring's Radius.",
				  { { "seconds", Float, { 1.0f } } }, { { "out", Float, "saturate(s.effectAge / max({seconds}, 0.0001))" } } },
				{ "EffectSeed", "Input", "A number between 0 and 1 picked when this object appeared: the same for its whole life, different for the next object. "
				  "Add it to a noise's coordinates so that two copies of an effect do not look alike.",
				  {}, { { "out", Float, "s.effectSeed" } } },
				{ "SceneDepth", "Input", "How far in front of the camera the solid scene behind this pixel is, in metres, measured along the way the camera looks "
				  "(very far where there is only sky). For Additive and Transparent materials: they are drawn after the solid scene, so they can ask what is behind them. "
				  "In a vertex offset it is always far away.",
				  {}, { { "out", Float, "SceneViewDepth(s, s.screenUV)", 0, "100000.0" } } },
				{ "SceneColour", "Input", "The colour of the solid scene BEHIND this pixel, read at the pixel's own place on the screen plus Offset (a small part of the screen: "
				  "0.02 is a fiftieth of its width). With an offset that changes over the surface the picture behind is bent: heat haze, a shock wave, glass. "
				  "Put it in the Output's albedo on a Transparent, Unlit material with alpha 1 where it should bend. For Additive and Transparent materials only "
				  "(black on a solid one, and in a vertex offset). It sees the solid scene: not water, particles or other see-through things.",
				  { { "uv", Float2, {}, "s.screenUV" }, { "offset", Float2, { 0.0f, 0.0f } } },
				  { { "out", Float3, "SceneColourAt(s, {uv} + {offset})", 0, "float3(0.0, 0.0, 0.0)" } } },
				{ "ViewDepth", "Input", "How far in front of the camera this pixel is, in metres, measured along the way the camera looks: the same measure Scene Depth gives "
				  "for the scene behind it, so Scene Depth minus this is how far behind the pixel the scene is.",
				  {}, { { "out", Float, "s.viewDepth" } } },
				{ "ScenePosition", "Input", "Where the solid scene behind this pixel is, in the world (on the far plane where there is only sky). "
				  "For Additive and Transparent materials, as Scene Depth is. In a vertex offset it is the vertex's own position.",
				  {}, { { "out", Float3, "SceneViewPosition(s)", 0, "s.worldPos" } } },
				// The material's built-in controls (IsMaterialFactorNode). The Inspector greys those
				// out on a graph material - unless the graph has one of these nodes to read them.
				{ "MaterialTint", "Input", "The material's Albedo Tint, set in the Inspector: its colour and its alpha.",
				  {}, { { "rgb", Float3, "pc.albedoTint.rgb" }, { "a", Float, "pc.albedoTint.a" } } },
				{ "MaterialMetallic", "Input", "The material's Metallic slider, set in the Inspector.",
				  {}, { { "out", Float, "pc.metallicFactor" } } },
				{ "MaterialRoughness", "Input", "The material's Roughness slider, set in the Inspector.",
				  {}, { { "out", Float, "pc.roughnessFactor" } } },
				{ "MaterialEmissive", "Input", "The material's Emissive Factor colour, set in the Inspector.",
				  {}, { { "out", Float3, "pc.emissiveFactor" } } },
				{ kParameterNode, "Input", "One of the graph's parameters: a value each material sets for itself.",
				  {}, { { "out", Any, "" } } },   // special: its type and code come from the parameter

				// ---- Particle: what a surface is told when it is drawn on a particle -----------
				// A Particle Emitter with a Material draws each particle with that material's surface
				// instead of a texture (ParticleStage.slang). On a mesh these have stand-ins, so that
				// such a graph can be looked at in the preview. Effect Age, Effect Progress and
				// Effect Seed count for each particle by itself there, too.
				{ "ParticleLife", "Particle", "For a material on a Particle Emitter: how far the particle is through its life - 0 as it is born, 1 as it dies. "
				  "Plug it into Erode's Amount, a Gradient's T or a Ring's Radius and every particle plays that through once. "
				  "On a mesh, and in this window's preview, it runs from 0 to 1 once a second.",
				  {}, { { "out", Float, "s.particleLife" } } },
				{ "ParticleColour", "Particle", "For a material on a Particle Emitter: the particle's own colour and opacity - the emitter's colour and alpha over its life, "
				  "times its brightness. The particle is tinted and faded by them anyway, whatever the graph does: use this node only to do something more with them. "
				  "On a mesh they are the colour and alpha painted on its vertices (white and 1 if it has none).",
				  {}, { { "rgb", Float3, "s.vertexColour" }, { "alpha", Float, "s.vertexAlpha" } } },
				{ "ParticleRandom", "Particle", "For a material on a Particle Emitter: a number between 0 and 1 that is the particle's own - the same for its whole life, "
				  "different for the next particle. Add it to a noise's coordinates, a rotation or a flicker's timing so that no two particles look alike. "
				  "On a mesh it is the object's Effect Seed.",
				  {}, { { "out", Float, "s.effectSeed" } } },
				{ "ParticleVelocity", "Particle", "For a material on a Particle Emitter: the way the particle is going, in the world, in metres a second, and how fast (Speed). "
				  "On a mesh both are zero.",
				  {}, { { "out", Float3, "s.particleVelocity" }, { "speed", Float, "length(s.particleVelocity)" } } },

				// ---- Constant ------------------------------------------------------------------
				{ "Float", "Constant", "A number.",
				  { { "value", Float, { 0.0f } } }, { { "out", Float, "{value}" } } },
				{ "Vector2", "Constant", "Two numbers as a float2. Also joins two floats into one.",
				  { { "x", Float, { 0.0f } }, { "y", Float, { 0.0f } } },
				  { { "out", Float2, "float2({x}, {y})" } } },
				{ "Vector3", "Constant", "Three numbers as a float3. Also joins three floats into one.",
				  { { "x", Float, { 0.0f } }, { "y", Float, { 0.0f } }, { "z", Float, { 0.0f } } },
				  { { "out", Float3, "float3({x}, {y}, {z})" } } },
				{ "Vector4", "Constant", "Four numbers as a float4. Also joins four floats into one.",
				  { { "x", Float, { 0.0f } }, { "y", Float, { 0.0f } }, { "z", Float, { 0.0f } }, { "w", Float, { 0.0f } } },
				  { { "out", Float4, "float4({x}, {y}, {z}, {w})" } } },
				{ "Colour", "Constant", "A colour.",
				  { { "colour", Float3, { 1.0f, 1.0f, 1.0f }, nullptr, true } }, { { "out", Float3, "{colour}" } } },

				// ---- Math: these work on whatever is plugged in ---------------------------------
				{ "Add", "Math", "A + B.",
				  { { "a", Any, { 0.0f } }, { "b", Any, { 0.0f } } }, { { "out", Any, "{a} + {b}" } } },
				{ "Subtract", "Math", "A - B.",
				  { { "a", Any, { 0.0f } }, { "b", Any, { 0.0f } } }, { { "out", Any, "{a} - {b}" } } },
				{ "Multiply", "Math", "A x B.",
				  { { "a", Any, { 1.0f } }, { "b", Any, { 1.0f } } }, { { "out", Any, "{a} * {b}" } } },
				{ "Divide", "Math", "A / B.",
				  { { "a", Any, { 1.0f } }, { "b", Any, { 1.0f } } }, { { "out", Any, "{a} / {b}" } } },
				{ "Power", "Math", "Base to the power of Exponent. A base below 0 counts as 0.",
				  { { "base", Any, { 0.0f } }, { "exponent", Any, { 2.0f } } },
				  { { "out", Any, "pow(max({base}, {T}(0.0)), {exponent})" } } },
				Function("SquareRoot", "The square root. A value below 0 counts as 0.", "sqrt(max({in}, {T}(0.0)))"),
				Function("Abs", "Drops the sign: -2 becomes 2.", "abs({in})"),
				Function("Negate", "Flips the sign.", "-{in}"),
				Function("OneMinus", "1 - the value: turns a 0..1 mask inside out.", "1.0 - {in}"),
				{ "Min", "Math", "The smaller of A and B.",
				  { { "a", Any, { 0.0f } }, { "b", Any, { 0.0f } } }, { { "out", Any, "min({a}, {b})" } } },
				{ "Max", "Math", "The larger of A and B.",
				  { { "a", Any, { 0.0f } }, { "b", Any, { 0.0f } } }, { { "out", Any, "max({a}, {b})" } } },
				{ "Clamp", "Math", "Keeps the value between Min and Max.",
				  { { "in", Any, { 0.0f } }, { "min", Any, { 0.0f } }, { "max", Any, { 1.0f } } },
				  { { "out", Any, "clamp({in}, {min}, {max})" } } },
				Function("Saturate", "Keeps the value between 0 and 1.", "saturate({in})"),
				{ "Lerp", "Math", "Blends from A to B as T goes from 0 to 1.",
				  { { "a", Any, { 0.0f } }, { "b", Any, { 1.0f } }, { "t", Any, { 0.5f } } },
				  { { "out", Any, "lerp({a}, {b}, {t})" } } },
				{ "Step", "Math", "0 below Edge, 1 from Edge up: a hard cut.",
				  { { "edge", Any, { 0.5f } }, { "in", Any, { 0.0f } } }, { { "out", Any, "step({edge}, {in})" } } },
				{ "Smoothstep", "Math", "0 below Min, 1 above Max, a smooth ramp between: a soft cut.",
				  { { "min", Any, { 0.0f } }, { "max", Any, { 1.0f } }, { "in", Any, { 0.0f } } },
				  { { "out", Any, "smoothstep({min}, {max}, {in})" } } },
				{ "Remap", "Math", "Moves the value from the range In Min..In Max to the range Out Min..Out Max.",
				  { { "in", Any, { 0.0f } }, { "inMin", Any, { 0.0f } }, { "inMax", Any, { 1.0f } },
				    { "outMin", Any, { 0.0f } }, { "outMax", Any, { 1.0f } } },
				  { { "out", Any, "{outMin} + ({in} - {inMin}) * ({outMax} - {outMin}) / ({inMax} - {inMin})" } } },
				Function("Floor", "Rounds down to a whole number.", "floor({in})"),
				Function("Fraction", "What is left after the whole number: 2.7 gives 0.7. Makes a value repeat.", "frac({in})"),
				Function("Sine", "The sine (the value is in radians): swings between -1 and 1.", "sin({in})"),
				Function("Cosine", "The cosine (the value is in radians): swings between -1 and 1.", "cos({in})"),
				Function("Ceiling", "Rounds up to a whole number.", "ceil({in})"),
				Function("Round", "Rounds to the nearest whole number.", "round({in})"),
				Function("Sign", "-1 below zero, 1 above zero, 0 at zero.", "sign({in})"),
				Function("Exp", "e to the power of the value.", "exp({in})"),
				Function("Log", "The natural logarithm. A value at or below 0 counts as a very small one.", "log(max({in}, {T}(0.000001)))"),
				{ "Modulo", "Math", "What is left of A after taking out whole Bs: makes a value repeat every B.",
				  { { "a", Any, { 0.0f } }, { "b", Any, { 1.0f } } }, { { "out", Any, "{a} - {b} * floor({a} / {b})" } } },
				{ "InverseLerp", "Math", "Where the value sits between A and B: 0 at A, 1 at B. The opposite of Lerp.",
				  { { "a", Any, { 0.0f } }, { "b", Any, { 1.0f } }, { "in", Any, { 0.0f } } },
				  { { "out", Any, "({in} - {a}) / ({b} - {a})" } } },
				{ "Compare", "Math", "A switch: gives If Greater where A is above B, and If Not everywhere else. (For a 0 or 1 answer, Step is the same and simpler.)",
				  { { "a", Float, { 0.0f } }, { "b", Float, { 0.5f } }, { "ifGreater", Any, { 1.0f } }, { "ifNot", Any, { 0.0f } } },
				  { { "out", Any, "({a} > {b} ? {ifGreater} : {ifNot})" } } },

				// ---- Colour --------------------------------------------------------------------
				{ "Luminance", "Colour", "How bright a colour looks, as one number.",
				  { { "in", Float3, { 1.0f, 1.0f, 1.0f }, nullptr, true } }, { { "out", Float, "GraphLuminance({in})" } } },
				{ "Saturation", "Colour", "0 makes the colour grey, 1 leaves it as it is, above 1 makes it more vivid.",
				  { { "in", Float3, { 1.0f, 1.0f, 1.0f }, nullptr, true }, { "saturation", Float, { 1.0f } } },
				  { { "out", Float3, "lerp(float3(GraphLuminance({in})), {in}, float3({saturation}))" } } },
				{ "HueShift", "Colour", "Turns the colour round the colour wheel: 0.5 is the opposite colour, 1 is back where it started.",
				  { { "in", Float3, { 1.0f, 1.0f, 1.0f }, nullptr, true }, { "shift", Float, { 0.0f } } },
				  { { "out", Float3, "GraphHueShift({in}, {shift})" } } },
				{ "Contrast", "Colour", "Pushes values away from the middle (above 1) or towards it (below 1).",
				  { { "in", Any, { 0.5f } }, { "contrast", Any, { 1.0f } } }, { { "out", Any, "({in} - 0.5) * {contrast} + 0.5" } } },
				{ "Posterize", "Colour", "Rounds the value down to a number of even steps: bands instead of a smooth ramp.",
				  { { "in", Any, { 0.0f } }, { "steps", Any, { 4.0f } } }, { { "out", Any, "floor({in} * {steps}) / {steps}" } } },
				{ "Gradient", "Colour", "Four colours in a row: A where T is 0, B at B At, C at C At, D where T is 1, blended between. For fewer colours, give two of them the same. "
				  "Feed T from a noise, a distance or a mask to colour it: fire, energy, a heat ramp.",
				  { { "t", Float, { 0.5f } },
				    { "a", Float3, { 0.0f, 0.0f, 0.0f }, nullptr, true },
				    { "b", Float3, { 1.0f, 0.2f, 0.0f }, nullptr, true },
				    { "c", Float3, { 1.0f, 0.8f, 0.2f }, nullptr, true },
				    { "d", Float3, { 1.0f, 1.0f, 1.0f }, nullptr, true },
				    { "bAt", Float, { 0.33f } }, { "cAt", Float, { 0.66f } } },
				  { { "out", Float3, "GraphGradient({t}, {a}, {b}, {c}, {d}, {bAt}, {cAt})" } } },

				// ---- Vector --------------------------------------------------------------------
				{ "Split", "Vector", "Takes a vector apart: single numbers, or its first two or three.",
				  { { "in", Any, { 0.0f } } },
				  { { "x",   Float,  "({in}).x",   1 },
				    { "y",   Float,  "({in}).y",   2 },
				    { "z",   Float,  "({in}).z",   3 },
				    { "w",   Float,  "({in}).w",   4 },
				    { "xy",  Float2, "({in}).xy",  2 },
				    { "xyz", Float3, "({in}).xyz", 3 } } },
				{ "Dot", "Vector", "The dot product: how much two directions agree (1 = the same, 0 = at right angles, for directions of length 1).",
				  { { "a", Any, { 0.0f } }, { "b", Any, { 0.0f } } }, { { "out", Float, "dot({a}, {b})" } }, 2 },
				{ "Cross", "Vector", "The cross product: a direction at right angles to both.",
				  { { "a", Float3, { 1.0f, 0.0f, 0.0f } }, { "b", Float3, { 0.0f, 1.0f, 0.0f } } },
				  { { "out", Float3, "cross({a}, {b})" } } },
				{ "Normalize", "Vector", "The same direction with length 1.",
				  { { "in", Any, { 0.0f } } }, { { "out", Any, "normalize({in})" } }, 2 },
				{ "Length", "Vector", "How long a vector is.",
				  { { "in", Any, { 0.0f } } }, { { "out", Float, "length({in})" } }, 2 },
				{ "Distance", "Vector", "How far apart two points are.",
				  { { "a", Any, { 0.0f } }, { "b", Any, { 0.0f } } }, { { "out", Float, "distance({a}, {b})" } }, 2 },
				{ "AppendZ", "Vector", "A float2 and one more number make a float3.",
				  { { "xy", Float2, { 0.0f, 0.0f } }, { "z", Float, { 0.0f } } }, { { "out", Float3, "float3({xy}, {z})" } } },
				{ "AppendW", "Vector", "A float3 and one more number make a float4.",
				  { { "xyz", Float3, { 0.0f, 0.0f, 0.0f } }, { "w", Float, { 1.0f } } }, { { "out", Float4, "float4({xyz}, {w})" } } },
				{ "Reflect", "Vector", "A direction bounced off a surface with the given normal.",
				  { { "in", Float3, { 0.0f, -1.0f, 0.0f } }, { "normal", Float3, {}, "s.normalWS" } },
				  { { "out", Float3, "reflect({in}, {normal})" } } },
				{ "NormalBlend", "Vector", "Lays one tangent-space normal over another (detail over base), for the Output's normal.",
				  { { "base", Float3, { 0.0f, 0.0f, 1.0f } }, { "detail", Float3, { 0.0f, 0.0f, 1.0f } } },
				  { { "out", Float3, "GraphBlendNormals({base}, {detail})" } } },

				// ---- Texture -------------------------------------------------------------------
				{ "SampleTexture", "Texture", "Reads a texture parameter at UV.",
				  { { "texture", Texture }, { "uv", Float2, {}, "s.uv" } },
				  { { "rgba", Float4, "{texture}.Sample({uv})", 0, "{texture}.SampleLevel({uv}, 0.0)" },
				    { "rgb",  Float3, "{rgba}.rgb" },
				    { "r",    Float,  "{rgba}.r" },
				    { "g",    Float,  "{rgba}.g" },
				    { "b",    Float,  "{rgba}.b" },
				    { "a",    Float,  "{rgba}.a" } } },
				{ "NormalMap", "Texture", "Reads a normal map (a texture parameter that is not a colour) for the Output's normal.",
				  { { "texture", Texture }, { "uv", Float2, {}, "s.uv" }, { "strength", Float, { 1.0f } } },
				  { { "out", Float3, "GraphUnpackNormal({texture}.Sample({uv}).xy, {strength})", 0,
				      "GraphUnpackNormal({texture}.SampleLevel({uv}, 0.0).xy, {strength})" } } },
				{ "TriplanarTexture", "Texture", "Reads a texture by world position from three sides, blended by the normal: needs no UVs and does not stretch.",
				  { { "texture", Texture }, { "scale", Float, { 1.0f } }, { "sharpness", Float, { 4.0f } } },
				  { { "rgba", Float4, "GraphTriplanar({texture}, s.worldPos, s.normalWS, {scale}, {sharpness})", 0,
				      "GraphTriplanarVertex({texture}, s.worldPos, s.normalWS, {scale}, {sharpness})" },
				    { "rgb",  Float3, "{rgba}.rgb" },
				    { "a",    Float,  "{rgba}.a" } } },

				// ---- UV ------------------------------------------------------------------------
				{ "TilingOffset", "UV", "Repeats (Tiling) and shifts (Offset) texture coordinates.",
				  { { "uv", Float2, {}, "s.uv" }, { "tiling", Float2, { 1.0f, 1.0f } }, { "offset", Float2, { 0.0f, 0.0f } } },
				  { { "out", Float2, "{uv} * {tiling} + {offset}" } } },
				{ "Panner", "UV", "Slides texture coordinates over time: Speed is in repeats per second.",
				  { { "uv", Float2, {}, "s.uv" }, { "speed", Float2, { 0.1f, 0.0f } }, { "time", Float, {}, "s.time" } },
				  { { "out", Float2, "{uv} + {speed} * {time}" } } },
				{ "RotateUV", "UV", "Turns texture coordinates round a centre. The angle is in turns: 0.25 is a quarter turn.",
				  { { "uv", Float2, {}, "s.uv" }, { "centre", Float2, { 0.5f, 0.5f } }, { "turns", Float, { 0.0f } } },
				  { { "out", Float2, "GraphRotate({uv}, {centre}, {turns})" } } },
				{ "PolarUV", "UV", "Texture coordinates as an angle (0..1 round the centre) and a distance from it: rings, swirls, radial sweeps.",
				  { { "uv", Float2, {}, "s.uv" }, { "centre", Float2, { 0.5f, 0.5f } } },
				  { { "angle",    Float, "GraphPolar({uv}, {centre}).x" },
				    { "distance", Float, "GraphPolar({uv}, {centre}).y" } } },
				{ "Flipbook", "UV", "Texture coordinates of one frame of a sheet of Columns x Rows frames, read left to right, top to bottom. "
				  "Feed Frame from Time x frames per second: it is rounded down, and starts again after the last frame.",
				  { { "uv", Float2, {}, "s.uv" }, { "columns", Float, { 4.0f } }, { "rows", Float, { 4.0f } }, { "frame", Float, { 0.0f } } },
				  { { "out", Float2, "GraphFlipbook({uv}, {columns}, {rows}, {frame})" } } },
				{ "Twirl", "UV", "Turns texture coordinates round a centre, further the further out: a whirlpool. Strength is in turns per unit of distance.",
				  { { "uv", Float2, {}, "s.uv" }, { "centre", Float2, { 0.5f, 0.5f } }, { "strength", Float, { 1.0f } } },
				  { { "out", Float2, "GraphTwirl({uv}, {centre}, {strength})" } } },
				{ "RadialShear", "UV", "Slides texture coordinates sideways round a centre, more the further out: spiral arms that bend.",
				  { { "uv", Float2, {}, "s.uv" }, { "centre", Float2, { 0.5f, 0.5f } }, { "strength", Float2, { 5.0f, 5.0f } } },
				  { { "out", Float2, "GraphRadialShear({uv}, {centre}, {strength})" } } },
				{ "Spherize", "UV", "Pushes texture coordinates away from a centre (toward it, below 0), far more at the rim than near the middle: a bulge, a lens.",
				  { { "uv", Float2, {}, "s.uv" }, { "centre", Float2, { 0.5f, 0.5f } }, { "strength", Float, { 5.0f } } },
				  { { "out", Float2, "GraphSpherize({uv}, {centre}, {strength})" } } },
				{ "Distort", "UV", "Shifts texture coordinates by a noise or a texture, for wavy, molten and heat-haze looks. By at 0.5 shifts nothing; below and above shift one way and the other.",
				  { { "uv", Float2, {}, "s.uv" }, { "by", Float2, { 0.5f, 0.5f } }, { "strength", Float, { 0.1f } } },
				  { { "out", Float2, "{uv} + ({by} - 0.5) * {strength}" } } },

				// ---- Effect --------------------------------------------------------------------
				{ "Fresnel", "Effect", "0 where the surface faces the camera, 1 at its edges: rim glow. A higher Power keeps it nearer the edge.",
				  { { "normal", Float3, {}, "s.normalWS" }, { "power", Float, { 5.0f } } },
				  { { "out", Float, "GraphFresnel({normal}, s.viewDir, {power})" } } },
				{ "Noise", "Effect", "Soft random blotches between 0 and 1. A higher Scale makes them smaller.",
				  { { "uv", Float2, {}, "s.uv" }, { "scale", Float, { 8.0f } } },
				  { { "out", Float, "GraphNoise({uv} * {scale})" } } },
				{ "GradientNoise", "Effect", "Smooth noise between 0 and 1 without the Noise node's blocky look. A higher Scale makes it finer.",
				  { { "uv", Float2, {}, "s.uv" }, { "scale", Float, { 8.0f } } },
				  { { "out", Float, "GraphGradientNoise({uv} * {scale})" } } },
				{ "Clouds", "Effect", "Four layers of noise, each finer and fainter than the last: clouds, smoke, marble. Between 0 and 1.",
				  { { "uv", Float2, {}, "s.uv" }, { "scale", Float, { 4.0f } } },
				  { { "out", Float, "GraphClouds({uv} * {scale})" } } },
				{ "Voronoi", "Effect", "Cells: the distance to the nearest cell's centre, a random number (0..1) for each cell, and the distance to the cell's border "
				  "(Edge: 0 on the border - cracks, cell walls, lightning). Angle carries the centres round inside their cells, in turns: feed it Time x a speed and the cells shift.",
				  { { "uv", Float2, {}, "s.uv" }, { "scale", Float, { 6.0f } }, { "angle", Float, { 0.0f } } },
				  { { "distance", Float, "GraphVoronoi({uv} * {scale}, {angle}).x" },
				    { "cell",     Float, "GraphVoronoi({uv} * {scale}, {angle}).y" },
				    { "edge",     Float, "GraphVoronoi({uv} * {scale}, {angle}).z" } } },
				{ "Checker", "Effect", "A checkerboard of 0 and 1.",
				  { { "uv", Float2, {}, "s.uv" }, { "scale", Float, { 8.0f } } },
				  { { "out", Float, "GraphChecker({uv} * {scale})" } } },
				{ "Pulse", "Effect", "Swings smoothly between 0 and 1 over time, Speed times a second.",
				  { { "speed", Float, { 1.0f } }, { "time", Float, {}, "s.time" } },
				  { { "out", Float, "0.5 + 0.5 * sin({time} * {speed} * 6.2831853)" } } },
				{ "Noise3D", "Effect", "Soft random blotches between 0 and 1, placed by a position in space - the pixel's place in the world unless something is linked. "
				  "Needs no UVs and has no seams: for shields, dissolves and energy on any mesh. A higher Scale makes them smaller.",
				  { { "position", Float3, {}, "s.worldPos" }, { "scale", Float, { 2.0f } } },
				  { { "out", Float, "GraphNoise3D({position} * {scale})" } } },
				{ "Clouds3D", "Effect", "Four layers of Noise 3D, each finer and fainter than the last: smoke and energy with no UVs and no seams. Between 0 and 1.",
				  { { "position", Float3, {}, "s.worldPos" }, { "scale", Float, { 1.0f } } },
				  { { "out", Float, "GraphClouds3D({position} * {scale})" } } },
				{ "DepthFade", "Effect", "0 where this surface meets the solid scene behind it, rising to 1 once it is Distance metres in front of it. "
				  "Multiply the Output's alpha by it and a glow, a puff or a beam no longer ends in a hard line where it cuts into the ground or a wall; "
				  "One Minus of it is a glow along the line where a shield meets the world. For Additive and Transparent materials. In a vertex offset it is always 1.",
				  { { "distance", Float, { 0.5f } } },
				  { { "out", Float, "saturate((SceneViewDepth(s, s.screenUV) - s.viewDepth) / max({distance}, 0.0001))", 0, "1.0" } } },
				{ "Projection", "Effect", "For a material ticked Projected, on a Cube: the cube is a volume, and the graph draws on the solid scene INSIDE it - "
				  "uneven ground, whatever is there - instead of on the cube. Position: where the scene is in the cube's own space, in metres from its middle along "
				  "its own X, Y and Z. UV: the same across the cube's floor, 0..1 (use it where a flat mesh would use UV). Height: 0 at the middle, -0.5 at the bottom, "
				  "0.5 at the top. Inside: 1 inside the cube, 0 outside, fading out over Fade metres below its top and above its bottom - multiply the alpha by it. "
				  "Facing Up: 1 on level ground, 0 on a wall - multiply the alpha by it to colour the ground only. On a material that is not Projected, and in this "
				  "window's preview, it gives the mesh's own UV instead, so the same graph works on a flat mesh lying on the ground.",
				  { { "fade", Float, { 0.25f } } },
				  { { "position", Float3, "GraphProjectedPoint(s)", 0, "float3((s.uv.x - 0.5) * s.objectScale.x, 0.0, (s.uv.y - 0.5) * s.objectScale.z)" },
				    { "uv",       Float2, "({position}.xz / max(s.objectScale.xz, 0.0001) + 0.5)" },
				    { "height",   Float,  "({position}.y / max(s.objectScale.y, 0.0001))" },
				    { "inside",   Float,  "GraphProjectedInside(s, {position}, {fade})", 0, "1.0" },
				    { "facingUp", Float,  "GraphProjectedFacingUp(s)", 0, "1.0" } } },
				{ "Erode", "Effect", "Eats a pattern away: Mask (a noise or a texture, 0..1) is cut lowest first as Amount goes from 0 (all there) to 1 (all gone). "
				  "Alpha is what is left; Edge is a band along the cut, to colour and add to the emissive - the glowing rim of a burn or a dissolve.",
				  { { "mask", Float, { 0.5f } }, { "amount", Float, { 0.5f } }, { "softness", Float, { 0.02f } }, { "edgeWidth", Float, { 0.08f } } },
				  { { "alpha", Float, "GraphErode({mask}, {amount}, {softness}, {edgeWidth}).x" },
				    { "edge",  Float, "GraphErode({mask}, {amount}, {softness}, {edgeWidth}).y" } } },

				// ---- Shape: masks, 1 inside and 0 outside --------------------------------------
				{ "Circle", "Shape", "1 inside a circle, 0 outside. Softness blurs the edge, inward from the Radius.",
				  { { "uv", Float2, {}, "s.uv" }, { "centre", Float2, { 0.5f, 0.5f } }, { "radius", Float, { 0.4f } }, { "softness", Float, { 0.02f } } },
				  { { "out", Float, "GraphCircle({uv}, {centre}, {radius}, {softness})" } } },
				{ "Ring", "Shape", "1 on a ring of the given Radius and Width, 0 elsewhere: a shockwave, a target. Softness fades it out beyond both edges, for a glow. Feed Radius from time to make it grow.",
				  { { "uv", Float2, {}, "s.uv" }, { "centre", Float2, { 0.5f, 0.5f } }, { "radius", Float, { 0.3f } }, { "width", Float, { 0.08f } }, { "softness", Float, { 0.02f } } },
				  { { "out", Float, "GraphRing({uv}, {centre}, {radius}, {width}, {softness})" } } },
				{ "Rectangle", "Shape", "1 inside a rectangle of the given Size (width, height), 0 outside. Softness blurs the edge, inward.",
				  { { "uv", Float2, {}, "s.uv" }, { "centre", Float2, { 0.5f, 0.5f } }, { "size", Float2, { 0.6f, 0.4f } }, { "softness", Float, { 0.02f } } },
				  { { "out", Float, "GraphRectangle({uv}, {centre}, {size}, {softness})" } } },

				// ---- Utility ----
				// A point a link passes through, to route it tidily: what goes in comes out. Drawn as a
				// dot (ShaderGraphView). Numbers and vectors only - not a texture.
				{ kRerouteNode, "Utility", "A point to route a link through. What goes in comes out (numbers and vectors).",
				  { { "in", Any, { 0.0f } } }, { { "out", Any, "{in}" } } },
			};
		}

	}   // anonymous namespace

	const char* ValueTypeName(ValueType type) {
		switch (type) {
		case ValueType::Float:   return "float";
		case ValueType::Float2:  return "float2";
		case ValueType::Float3:  return "float3";
		case ValueType::Float4:  return "float4";
		case ValueType::Texture: return "texture";
		default:                 return "any";
		}
	}

	uint32_t ComponentCount(ValueType type) {
		switch (type) {
		case ValueType::Float:  return 1;
		case ValueType::Float2: return 2;
		case ValueType::Float3: return 3;
		case ValueType::Float4: return 4;
		default:                return 0;
		}
	}

	ValueType NumericType(uint32_t components) {
		switch (components) {
		case 2:  return ValueType::Float2;
		case 3:  return ValueType::Float3;
		case 4:  return ValueType::Float4;
		default: return ValueType::Float;
		}
	}

	int NodeType::FindInput(std::string_view pin) const {
		for (size_t i = 0; i < inputs.size(); ++i) {
			if (pin == inputs[i].name) { return static_cast<int>(i); }
		}
		return -1;
	}

	int NodeType::FindOutput(std::string_view pin) const {
		for (size_t i = 0; i < outputs.size(); ++i) {
			if (pin == outputs[i].name) { return static_cast<int>(i); }
		}
		return -1;
	}

	bool IsMaterialFactorNode(std::string_view type) {
		return type == "MaterialTint" || type == "MaterialMetallic" || type == "MaterialRoughness" || type == "MaterialEmissive";
	}

	const std::vector<NodeType>& NodeTypes() {
		static const std::vector<NodeType> table = MakeTable();
		return table;
	}

	const NodeType* FindNodeType(std::string_view name) {
		for (const NodeType& type : NodeTypes()) {
			if (name == type.name) { return &type; }
		}
		return nullptr;
	}

	bool CheckNodeTable(std::string& error) {
		std::set<std::string> names;
		for (const NodeType& type : NodeTypes()) {
			const std::string name = type.name;
			if (!names.insert(name).second) {
				error = "two rows are called " + name;
				return false;
			}

			std::set<std::string> pins;
			bool anyInput = false;
			for (const InputPin& pin : type.inputs) {
				if (!pins.insert(pin.name).second || std::string_view(pin.name) == "T") {
					error = name + ": the pin name \"" + pin.name + "\" is used twice, or is T";
					return false;
				}
				anyInput = anyInput || pin.type == ValueType::Any;
				if (pin.type == ValueType::Texture && pin.defaultCode) {
					error = name + "." + pin.name + ": a texture pin cannot have a default";
					return false;
				}
			}

			for (size_t i = 0; i < type.outputs.size(); ++i) {
				const OutputPin& pin = type.outputs[i];
				if (!pins.insert(pin.name).second || std::string_view(pin.name) == "T") {
					error = name + ": the pin name \"" + pin.name + "\" is used twice, or is T";
					return false;
				}
				if (name == kParameterNode) { continue; }   // its type and code come from the parameter
				if ((pin.type == ValueType::Any || pin.needs != 0) && !anyInput) {
					error = name + "." + pin.name + ": its type depends on \"any\" inputs, and the row has none";
					return false;
				}

				// The code for the vertex offset names nothing its usual code does not: what a
				// node reads is worked out from the usual code.
				if (pin.vertexCode) {
					const std::string_view usual = pin.code, other = pin.vertexCode;
					for (size_t open = other.find('{'); open != std::string_view::npos; open = other.find('{', open + 1)) {
						const size_t close = other.find('}', open);
						if (close == std::string_view::npos || usual.find(other.substr(open, close - open + 1)) == std::string_view::npos) {
							error = name + "." + pin.name + ": its vertex code uses a {placeholder} its code does not";
							return false;
						}
					}
				}

				// Every {placeholder} is an input, an earlier output, or T.
				const std::string_view code = pin.code;
				if (code.empty()) {
					error = name + "." + pin.name + " has no code";
					return false;
				}
				for (size_t open = code.find('{'); open != std::string_view::npos; open = code.find('{', open + 1)) {
					const size_t close = code.find('}', open);
					if (close == std::string_view::npos) {
						error = name + "." + pin.name + ": a { is never closed";
						return false;
					}
					const std::string_view word = code.substr(open + 1, close - open - 1);
					if (word == "T") {
						if (!anyInput) {
							error = name + "." + pin.name + " uses {T}, and the row has no \"any\" input";
							return false;
						}
						continue;
					}
					const int output = type.FindOutput(word);
					if (type.FindInput(word) < 0 && (output < 0 || static_cast<size_t>(output) >= i)) {
						error = name + "." + pin.name + ": {" + std::string(word) + "} is not an input or an earlier output of the row";
						return false;
					}
				}
			}
		}
		if (!FindNodeType(kOutputNode) || !FindNodeType(kParameterNode)) {
			error = "the Output or the Parameter row is missing";
			return false;
		}
		return true;
	}

}
