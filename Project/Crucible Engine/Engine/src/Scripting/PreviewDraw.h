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
**************************************************************************/
#pragma once
#include "EngineExport.h"
#include <glm/glm.hpp>
#include <cstdint>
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

	struct PreviewFrame
	{
		std::vector<PreviewCommand> commands;
		glm::vec3 focus{0.0f};       // Preview.Focus: what the camera looks at...
		float focusRadius = 10.0f;   // ...and how much of the space round it to fit
		bool hasFocus = false;
	};

	/// The frame being collected (filled by the C# Preview calls).
	ENGINE_API PreviewFrame& CurrentPreviewFrame();
	/// Clears it before a preview call.
	ENGINE_API void BeginPreviewFrame();
}
