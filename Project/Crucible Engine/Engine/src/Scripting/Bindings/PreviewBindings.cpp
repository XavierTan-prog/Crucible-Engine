/*************************************************************************
* \file:         PreviewBindings.cpp
* \brief         C# Crucible.Preview (ManagedScripts/Runtime/Preview.cs): what
*                a script draws into an Editor preview, collected for the
*                Editor to render (Scripting/PreviewDraw.h).
*
**************************************************************************/
#include "Scripting/PreviewDraw.h"
#include "Scripting/ScriptBindings.h"
#include "Scripting/ScriptInterop.h"
#include <cmath>
#if CRUCIBLE_WITH_MONO
#include <mono/metadata/loader.h>
#endif

namespace Crucible
{
	PreviewFrame& CurrentPreviewFrame()
	{
		static PreviewFrame frame;
		return frame;
	}

	void BeginPreviewFrame()
	{
		PreviewFrame& frame = CurrentPreviewFrame();
		frame.commands.clear();
		frame.hasFocus = false;
	}
}

#if CRUCIBLE_WITH_MONO
namespace Crucible::ScriptBindings
{
	namespace
	{
		using namespace ScriptingDetail;

		// A preview can draw a lot (a pattern's trails), but not without bound.
		constexpr std::size_t MaxPreviewCommands = 200000;

		bool Finite(const ScriptVec3* v) { return v && std::isfinite(v->x) && std::isfinite(v->y) && std::isfinite(v->z); }
		glm::vec3 ToVec(const ScriptVec3* v) { return {v->x, v->y, v->z}; }
		glm::vec4 ToColour(const ScriptColor* c) { return c ? glm::vec4(c->r, c->g, c->b, c->a) : glm::vec4(1.0f); }

		bool Room() { return CurrentPreviewFrame().commands.size() < MaxPreviewCommands; }

		void ManagedPreviewModel(int32_t idLow, int32_t idHigh, const ScriptVec3* position, float yaw, float scale) noexcept
		{
			const uint64_t id = (static_cast<uint64_t>(static_cast<uint32_t>(idHigh)) << 32) | static_cast<uint32_t>(idLow);
			if (!id || !Finite(position) || !std::isfinite(yaw) || !std::isfinite(scale) || !Room())
				return;
			PreviewCommand command;
			command.kind = PreviewCommand::Kind::Model;
			command.modelId = id;
			command.a = ToVec(position);
			command.yaw = yaw;
			command.scale = scale;
			CurrentPreviewFrame().commands.push_back(command);
		}

		void ManagedPreviewSphere(const ScriptVec3* centre, float radius, const ScriptColor* colour) noexcept
		{
			if (!Finite(centre) || !std::isfinite(radius) || radius <= 0.0f || !Room())
				return;
			PreviewCommand command;
			command.kind = PreviewCommand::Kind::Sphere;
			command.a = ToVec(centre);
			command.radius = radius;
			command.colour = ToColour(colour);
			CurrentPreviewFrame().commands.push_back(command);
		}

		void ManagedPreviewLine(const ScriptVec3* from, const ScriptVec3* to, const ScriptColor* colour) noexcept
		{
			if (!Finite(from) || !Finite(to) || !Room())
				return;
			PreviewCommand command;
			command.kind = PreviewCommand::Kind::Line;
			command.a = ToVec(from);
			command.b = ToVec(to);
			command.colour = ToColour(colour);
			CurrentPreviewFrame().commands.push_back(command);
		}

		void ManagedPreviewFocus(const ScriptVec3* centre, float radius) noexcept
		{
			if (!Finite(centre) || !std::isfinite(radius) || radius <= 0.0f)
				return;
			PreviewFrame& frame = CurrentPreviewFrame();
			frame.focus = ToVec(centre);
			frame.focusRadius = radius;
			frame.hasFocus = true;
		}
	}

	void RegisterPreviewBindings()
	{
		mono_add_internal_call("Crucible.Preview::ModelInternal", reinterpret_cast<const void*>(ManagedPreviewModel));
		mono_add_internal_call("Crucible.Preview::SphereInternal", reinterpret_cast<const void*>(ManagedPreviewSphere));
		mono_add_internal_call("Crucible.Preview::LineInternal", reinterpret_cast<const void*>(ManagedPreviewLine));
		mono_add_internal_call("Crucible.Preview::FocusInternal", reinterpret_cast<const void*>(ManagedPreviewFocus));
	}
}
#endif
