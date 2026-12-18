/*!
* @file			ShaderGraphGenerator.h
* @author		Chewn Thing Kwan
* @par			kwan.c@digipen.edu
* @date			16 November 2026
*
* @brief		Turns a shader graph into Slang source, after checking that it makes sense.
*
* Generate() does three things:
*
*   1. CHECKS the graph and lists every problem it finds, each with the node (and pin) it is
*      on, so the editor can show it there: a node type that does not exist, a link to a pin
*      that is not there, two links into one pin, a loop, types that do not fit (see
*      ShaderGraphNodes.h for the rules), a texture pin with nothing plugged in, a Parameter
*      node whose parameter is gone, no Output node or more than one.
*      A problem on a node the Output does not use is still listed, but does not stop the
*      shader being made (Problem::stops is false): half-built side branches are normal while
*      a graph is being worked on.
*
*   2. WRITES THE SHADER, if nothing stops it. Only nodes the Output uses are written, each
*      after the nodes it needs, one local variable per output pin that is used:
*
*          // node 3: Panner
*          float2 n3_out = s.uv + P.scrollSpeed * s.time;
*          // node 5: SampleTexture
*          float4 n5_rgba = gTex_pattern.Sample(n3_out);
*          float3 n5_rgb = n5_rgba.rgb;
*          // node 1: Output
*          o.albedo = n5_rgb;
*
*      The result is a whole mesh shader: the surface function above, between
*      #include "Surface.slang" and #include "SurfaceTemplate.slang" (Assets/Shaders), to be
*      compiled with the entry points vertMain and fragMain like any other.
*
*   3. WRITES THE PARAMETER LIST: the graph's parameters as the text of a .params.json file
*      (the engine's Graphics/MaterialShaderParams.h), in the graph's order. Numbers, vectors
*      and colours take the list's "params" slots, textures its "textures" slots.
*
* No Vulkan, no engine, no files: text in, text out.
*
* All Content copyrighted 2026 DigiPen Institute of Technology Singapore.
* All Rights Reserved
*/
#pragma once

#include "ShaderGraph/ShaderGraph.h"
#include "ShaderGraph/ShaderGraphNodes.h"

#include <cstdint>
#include <string>
#include <vector>

namespace Crucible::ShaderGraph {

	/// The most parameters of each kind a graph can have (the engine's limits:
	/// MaterialShaderParams::kMaxParams and kMaxTextures).
	inline constexpr size_t kMaxNumberParameters  = 256;
	inline constexpr size_t kMaxTextureParameters = 8;

	struct Problem {
		uint32_t    node = 0;       ///< the node it is on; 0 = the graph as a whole
		std::string pin;            ///< the pin it is on, if it is about one
		std::string message;
		bool        stops = true;   ///< false: on a node the Output does not use - shown, but the shader is still made
	};

	struct Generated {
		bool                  ok = false;    ///< no problem stops it: `source` and `paramsJson` are filled
		std::string           source;        ///< the whole shader, Slang
		std::string           paramsJson;    ///< its parameter list, the text of a .params.json
		std::vector<Problem>  problems;      ///< everything found, stopping or not
		/// For each line of `source` (first line = index 0) the node it was written for, or 0.
		/// A compiler error on a line can be shown on that node.
		std::vector<uint32_t> lineNodes;

		/// What the check worked out about one node - for an editor to colour its pins by.
		struct NodeResult {
			uint32_t               node = 0;
			bool                   valid = false;                ///< its inputs are fine: `outputs` are its pins' types
			bool                   used = false;                 ///< the Output uses it
			ValueType              working = ValueType::Float;   ///< the type a node with "any" pins works in
			std::vector<ValueType> outputs;                      ///< per output pin, in the node table's order
		};
		std::vector<NodeResult> nodes;   ///< one per node of a known kind; filled whether `ok` or not

		/// A node's constant that Options::liveConstants turned into a hidden parameter.
		struct LiveConstant {
			uint32_t             node = 0;
			std::string          pin;      ///< the input pin the constant is on
			std::string          name;     ///< its name in the parameter list: LiveConstantName(node, pin)
			size_t               slot = 0; ///< its place in the list's "params"
			ValueType            type = ValueType::Float;
			std::array<float, 4> value{};  ///< what it was when the shader was generated (the list's default)
		};
		std::vector<LiveConstant> liveConstants;   ///< empty unless Options::liveConstants

		/// Something is plugged into the Output's vertex offset: `source` also has the function
		/// EvaluateVertexOffset and defines SURFACE_MOVES_VERTICES (Surface.slang), so it has
		/// to be compiled with the extra entry points of a shader that moves vertices.
		bool movesVertices = false;
		/// Options::previewNode was asked for and `source` shows that node's pin (NodeAsSurface).
		/// False when nothing was asked, or when the node could not be shown and `source` is the
		/// whole graph's after all.
		bool showsNode = false;
	};

	struct Options {
		/// For a live preview. Every constant typed into a node (an input with nothing linked)
		/// is read from a HIDDEN PARAMETER instead of being a number in the code, so changing
		/// one changes a material's value and needs no recompile. The hidden parameters come
		/// after the graph's own in the parameter list (so those keep their slots) and are
		/// named LiveConstantName(node, pin). The shader looks the same; only use it for a
		/// preview material - a real material would show and save the hidden parameters.
		bool liveConstants = false;
		/// For a sub-graph (domain "subgraph"): which of its outputs a preview shows - it goes into
		/// the Output's albedo (ShaderGraphSubgraphs.h, SubgraphAsSurface).
		size_t previewOutput = 0;
		/// For a preview of ONE node: the shader shows this node's output pin, unlit, in place of
		/// the graph's surface (NodeAsSurface). 0 = the graph as it is. `previewPin` empty = the
		/// node's first pin that can be shown. A node that cannot be shown (the Output, a node
		/// with a problem, a texture pin) gives the graph as it is: see Generated::showsNode.
		/// A problem elsewhere in the graph does not stop it, only one on the way to the node.
		uint32_t    previewNode = 0;
		std::string previewPin;
	};

	/// Checks `graph` and writes its shader. See the file comment.
	Generated Generate(const Graph& graph, const Options& options = {});

	/// Whether a node's output pin can be shown by itself in a preview, and its type. `check` is
	/// what Generate(graph) said (its node results give the pins' types). `pin` empty asks for
	/// the node's first pin that can be shown and is filled with its name. False for a node that
	/// is not there, the Output, a node whose inputs have a problem, a pin that is not there and
	/// a texture pin.
	bool PreviewPinType(const Graph& graph, const Generated& check, uint32_t node, std::string& pin, ValueType& type);

	/// `graph` (a surface graph) changed to SHOW one node's pin: its Output is taken out and a
	/// new one put in, with the pin (widened or cut to a float3; `type` is the pin's type) as
	/// the emissive over a black, rough, non-metal surface with alpha 1 - so the preview shows
	/// the value itself, not a lit surface made of it. What was linked into the old Output's
	/// vertex offset is linked into the new one's, so the mesh keeps the graph's shape. The new
	/// nodes have ids of their own (from the graph's nextId up).
	Graph NodeAsSurface(const Graph& graph, uint32_t node, std::string_view pin, ValueType type);

	/// "_n7_b": the hidden parameter for node 7's constant on pin "b". Starts with '_', which a
	/// graph's own parameter can too - so tell them apart with ParseLiveConstantName.
	std::string LiveConstantName(uint32_t node, std::string_view pin);

	/// The node and pin a hidden parameter's name stands for. False if `name` is not one.
	bool ParseLiveConstantName(std::string_view name, uint32_t& node, std::string& pin);

	/// "node 7 (Lerp), pin t: a float3 cannot go into ..." - a problem as one line for a log.
	std::string Describe(const Graph& graph, const Problem& problem);

}
