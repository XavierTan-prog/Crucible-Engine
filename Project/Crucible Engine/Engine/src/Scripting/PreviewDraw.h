/*************************************************************************
* \file:         PreviewDraw.h
* \brief         What a script draws into an Editor preview (C# Crucible.Preview,
*                ManagedScripts/Runtime/Preview.cs): models, spheres and lines
*                in the preview's own space, and where its camera should look.
*
* \details
*    The Editor clears the frame (BeginPreviewFrame), calls the script's
*    preview method (e.g. a data asset's DrawPreview), then draws what it
*    collected in its preview view (the Data Asset window). Nothing here
*    knows what is being previewed: bullets, an enemy's range rings...
*    are the script's business. Main thread only.
*
*    Controls: a script can also ask for a few settings of its own
*    (Preview.Choice / Number / Button), which the Editor shows in a column
*    left of the view. Their values are kept here by label for the whole
*    Editor session (Restart and other assets keep them), so the script
*    holds no UI state.
*
**************************************************************************/
#pragma once
#include "EngineExport.h"
#include <glm/glm.hpp>
#include <cstdint>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <vector>

namespace Crucible
{
	struct PreviewCommand
	{
		enum class Kind
		{
			Model,   // a model asset (modelId) at a, turned yaw degrees about up, uniform scale
			Sphere,  // a sphere of radius at a, in colour
			Line     // a line from a to b, in colour
		};
		Kind kind = Kind::Sphere;
		uint64_t modelId = 0;
		glm::vec3 a{0.0f}, b{0.0f};
		glm::vec4 colour{1.0f};
		float radius = 0.5f, yaw = 0.0f, scale = 1.0f;
	};

	/// A setting the script asked for this frame (Preview.Choice / Number / Button).
	struct PreviewControl
	{
		enum class Kind { Choice, Number, Button };
		Kind kind = Kind::Number;
		std::string label;                 // also the key of its value (PreviewControlValues)
		std::string tooltip;
		std::vector<std::string> options;  // Choice: its entries
		float min = 0.0f, max = 0.0f;      // Number: its limits
	};

	struct PreviewFrame
	{
		std::vector<PreviewCommand> commands;
		std::vector<PreviewControl> controls;
		glm::vec3 focus{0.0f};       // Preview.Focus: what the camera looks at...
		float focusRadius = 10.0f;   // ...and how much of the space round it to fit
		bool hasFocus = false;
	};

	/// The frame being collected (filled by the C# Preview calls).
	ENGINE_API PreviewFrame& CurrentPreviewFrame();
	/// Clears it before a preview call.
	ENGINE_API void BeginPreviewFrame();
	/// The controls' values by label (a Choice's index, a Number), kept for the Editor session.
	ENGINE_API std::unordered_map<std::string, float>& PreviewControlValues();
	/// Buttons pressed and not yet seen by the script (Preview.Button is true once per press).
	ENGINE_API std::unordered_set<std::string>& PreviewButtonPresses();
}
