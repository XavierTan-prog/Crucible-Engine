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
#include <algorithm>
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
		frame.controls.clear();
		frame.hasFocus = false;
	}

	std::unordered_map<std::string, float>& PreviewControlValues()
	{
		static std::unordered_map<std::string, float> values;
		return values;
	}

	std::unordered_set<std::string>& PreviewButtonPresses()
	{
		static std::unordered_set<std::string> presses;
		return presses;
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

		// ---- controls (the Editor's column left of the view) -----------------------------------

		constexpr std::size_t MaxPreviewControls = 64;

		bool Text(MonoString* value, std::string& text)
		{
			text.clear();
			if (!value) return true;
			GcRoot root(reinterpret_cast<MonoObject*>(value));
			return FromManagedString(reinterpret_cast<MonoString*>(root.Get()), text);
		}

		// Adds the control (once per label a frame); false = no room or no label.
		bool AddControl(PreviewControl control)
		{
			PreviewFrame& frame = CurrentPreviewFrame();
			if (control.label.empty() || frame.controls.size() >= MaxPreviewControls) return false;
			for (PreviewControl const& seen : frame.controls)
				if (seen.label == control.label) return true;
			frame.controls.push_back(std::move(control));
			return true;
		}

		int32_t ManagedPreviewChoice(MonoString* label, MonoString* options, int32_t fallback, MonoString* tooltip) noexcept
		{
			try
			{
				PreviewControl control;
				control.kind = PreviewControl::Kind::Choice;
				std::string joined;
				if (!Text(label, control.label) || !Text(options, joined) || !Text(tooltip, control.tooltip) || control.label.empty())
					return fallback;
				std::size_t start = 0;
				while (start <= joined.size())
				{
					std::size_t const end = joined.find('\n', start);
					control.options.push_back(joined.substr(start, end == std::string::npos ? std::string::npos : end - start));
					if (end == std::string::npos) break;
					start = end + 1;
				}
				int32_t const count = static_cast<int32_t>(control.options.size());
				float& value = PreviewControlValues().try_emplace(control.label, static_cast<float>(fallback)).first->second;
				int32_t index = static_cast<int32_t>(value);
				if (index < 0 || index >= count) index = std::clamp(fallback, 0, std::max(0, count - 1));
				value = static_cast<float>(index);
				AddControl(std::move(control));
				return index;
			}
			catch (...) { return fallback; }
		}

		float ManagedPreviewNumber(MonoString* label, float fallback, float min, float max, MonoString* tooltip) noexcept
		{
			try
			{
				PreviewControl control;
				control.kind = PreviewControl::Kind::Number;
				if (!Text(label, control.label) || !Text(tooltip, control.tooltip) || control.label.empty() || !std::isfinite(fallback))
					return fallback;
				control.min = std::isfinite(min) ? min : -1e9f;
				control.max = std::isfinite(max) ? std::max(control.min, max) : 1e9f;
				float& value = PreviewControlValues().try_emplace(control.label, fallback).first->second;
				if (!std::isfinite(value)) value = fallback;
				value = std::clamp(value, control.min, control.max);
				float const result = value;
				AddControl(std::move(control));
				return result;
			}
			catch (...) { return fallback; }
		}

		int32_t ManagedPreviewButton(MonoString* label, MonoString* tooltip) noexcept
		{
			try
			{
				PreviewControl control;
				control.kind = PreviewControl::Kind::Button;
				if (!Text(label, control.label) || !Text(tooltip, control.tooltip) || control.label.empty())
					return 0;
				bool const pressed = PreviewButtonPresses().erase(control.label) > 0;
				AddControl(std::move(control));
				return pressed ? 1 : 0;
			}
			catch (...) { return 0; }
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
		mono_add_internal_call("Crucible.Preview::ChoiceInternal", reinterpret_cast<const void*>(ManagedPreviewChoice));
		mono_add_internal_call("Crucible.Preview::NumberInternal", reinterpret_cast<const void*>(ManagedPreviewNumber));
		mono_add_internal_call("Crucible.Preview::ButtonInternal", reinterpret_cast<const void*>(ManagedPreviewButton));
	}
}
#endif
