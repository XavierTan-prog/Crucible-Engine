/*************************************************************************
* \file:         BeamBindings.cpp
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          15 December 2026
* \version       1.0
* \brief         Internal calls behind the C# Beam class
*                (ManagedScripts/Runtime/Beam.cs).
*
* \details
*    Everything goes through the Beam component (Components.h). BeamSystem
*    (Graphics/BeamSystem.h) reads every beam each frame in PreRender, after
*    scripts, so a change applies the same frame.
*
*    On      = the component's tick box: draw the beam or not.
*    SetEnd  = where the far end is (Beam::endMode): the component's own
*              `end` point, a point of the world, or another entity (with an
*              offset in that entity's own space).
*    Restart = raises Beam::restartCount; BeamSystem starts the beam's
*              Effect Age again when it sees the number change.
*
*    Shoot   = one shot's streak between two points of the world, with no
*              entity and no component: handed to BeamSystem::Shoot, which
*              draws it from the next frame's PreRender and lets it fade.
*
*    The colour crosses as ScriptColor (r, g, b, a = Crucible.Color); its
*    alpha is not used.
*
**************************************************************************/
#include "Scripting/ScriptBindings.h"
#include "Scripting/ScriptInterop.h"
#include "Scripting/Bindings/EntityContext.h"
#include "ECS/World.h"
#include "ECS/Components/Components.h"
#include "Graphics/BeamSystem.h"

#if CRUCIBLE_WITH_MONO

#include <algorithm>
#include <cmath>
#include <mono/metadata/loader.h>

namespace Crucible::ScriptBindings
{
	namespace
	{
		using namespace ScriptingDetail;

		const Beam* ReadBeam(int32_t index, int32_t generation)
		{
			Entity entity;
			if (!EntityContext::ResolveEntity(index, generation, entity))
				return nullptr;
			return EntityContext::GetWorld()->Read<Beam>(entity);
		}

		Beam* WriteBeam(int32_t index, int32_t generation)
		{
			Entity entity;
			if (!EntityContext::ResolveEntity(index, generation, entity))
				return nullptr;
			return EntityContext::GetWorld()->Write<Beam>(entity);
		}

		bool Finite(const ScriptVec3& v)
		{
			return std::isfinite(v.x) && std::isfinite(v.y) && std::isfinite(v.z);
		}

		/*********************************************************************
		 \brief  C# Beam.Of: does this entity have a Beam? (1 / 0)
		 *********************************************************************/
		int32_t ManagedBeamHas(int32_t index, int32_t generation) noexcept
		{
			try
			{
				return ReadBeam(index, generation) ? 1 : 0;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedBeamGetOn(int32_t index, int32_t generation, int32_t* out) noexcept
		{
			try
			{
				const Beam* beam = out ? ReadBeam(index, generation) : nullptr;
				if (!beam)
					return 0;
				*out = beam->on ? 1 : 0;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedBeamSetOn(int32_t index, int32_t generation, int32_t value) noexcept
		{
			try
			{
				Beam* beam = WriteBeam(index, generation);
				if (!beam)
					return 0;
				beam->on = value != 0;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# Beam.Restart: the beam's Effect Age starts again from 0.
		 *********************************************************************/
		int32_t ManagedBeamRestart(int32_t index, int32_t generation) noexcept
		{
			try
			{
				Beam* beam = WriteBeam(index, generation);
				if (!beam)
					return 0;
				++beam->restartCount;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedBeamGetWidth(int32_t index, int32_t generation, float* out) noexcept
		{
			try
			{
				const Beam* beam = out ? ReadBeam(index, generation) : nullptr;
				if (!beam)
					return 0;
				*out = beam->width;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedBeamSetWidth(int32_t index, int32_t generation, const float* value) noexcept
		{
			try
			{
				if (!value || !std::isfinite(*value) || *value < 0.0f)
					return 0;
				Beam* beam = WriteBeam(index, generation);
				if (!beam)
					return 0;
				beam->width = *value;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedBeamGetColor(int32_t index, int32_t generation, ScriptColor* out) noexcept
		{
			try
			{
				const Beam* beam = out ? ReadBeam(index, generation) : nullptr;
				if (!beam)
					return 0;
				*out = {beam->colour.r, beam->colour.g, beam->colour.b, 1.0f};
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedBeamSetColor(int32_t index, int32_t generation, const ScriptColor* value) noexcept
		{
			try
			{
				if (!value || !std::isfinite(value->r) || !std::isfinite(value->g) || !std::isfinite(value->b))
					return 0;
				Beam* beam = WriteBeam(index, generation);
				if (!beam)
					return 0;
				beam->colour = {std::max(value->r, 0.0f), std::max(value->g, 0.0f), std::max(value->b, 0.0f)};
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# Beam.Start / Beam.LocalEnd: the component's own two points,
		         in the entity's space. which: 0 = start, 1 = end.
		 *********************************************************************/
		int32_t ManagedBeamGetPoint(int32_t index, int32_t generation, int32_t which, ScriptVec3* out) noexcept
		{
			try
			{
				const Beam* beam = out ? ReadBeam(index, generation) : nullptr;
				if (!beam)
					return 0;
				const Math::vec3& point = which == 0 ? beam->start : beam->end;
				*out = {point.x, point.y, point.z};
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedBeamSetPoint(int32_t index, int32_t generation, int32_t which, const ScriptVec3* value) noexcept
		{
			try
			{
				if (!value || !Finite(*value))
					return 0;
				Beam* beam = WriteBeam(index, generation);
				if (!beam)
					return 0;
				(which == 0 ? beam->start : beam->end) = {value->x, value->y, value->z};
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# Beam.SetEnd / SetTarget / UseLocalEnd: where the far end is.
		 \param[in] mode   Beam::kEndLocal (the component's own `end`),
		                   kEndWorld (`point` is a point of the world) or
		                   kEndTarget (the target entity; `point` is an
		                   offset in that entity's own space).
		 *********************************************************************/
		int32_t ManagedBeamSetEnd(int32_t index, int32_t generation, int32_t mode, const ScriptVec3* point,
		                          int32_t targetIndex, int32_t targetGeneration) noexcept
		{
			try
			{
				if (mode < Beam::kEndLocal || mode > Beam::kEndTarget || !point || !Finite(*point))
					return 0;
				Beam* beam = WriteBeam(index, generation);
				if (!beam)
					return 0;
				beam->endMode          = static_cast<std::uint8_t>(mode);
				beam->worldEnd         = {point->x, point->y, point->z};
				beam->targetIndex      = static_cast<std::uint32_t>(targetIndex);
				beam->targetGeneration = static_cast<std::uint32_t>(targetGeneration);
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# Beam.Shoot: one shot's streak from one point of the world
		         to another, fading by itself (BeamSystem::Shoot).
		 *********************************************************************/
		int32_t ManagedBeamShoot(const ScriptVec3* from, const ScriptVec3* to, const ScriptColor* colour,
		                         float width, float endWidth, float seconds, float brightness) noexcept
		{
			try
			{
				if (!from || !to || !colour || !Finite(*from) || !Finite(*to) ||
				    !std::isfinite(colour->r) || !std::isfinite(colour->g) || !std::isfinite(colour->b) ||
				    !std::isfinite(width) || !std::isfinite(endWidth) || !std::isfinite(seconds) || !std::isfinite(brightness) ||
				    width <= 0.0f || seconds <= 0.0f)
					return 0;
				BeamShot shot;
				shot.from       = {from->x, from->y, from->z};
				shot.to         = {to->x, to->y, to->z};
				shot.colour     = {colour->r, colour->g, colour->b};
				shot.width      = width;
				shot.endWidth   = std::max(endWidth, 0.0f);
				shot.seconds    = std::min(seconds, 10.0f);
				shot.brightness = std::max(brightness, 0.0f);
				BeamSystem::Shoot(shot);
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		template <typename Fn>
		void Add(const char* name, Fn* function)
		{
			mono_add_internal_call(name, reinterpret_cast<const void*>(function));
		}
	}

	void RegisterBeamBindings()
	{
		Add("Crucible.Beam::HasInternal", &ManagedBeamHas);
		Add("Crucible.Beam::GetOnInternal", &ManagedBeamGetOn);
		Add("Crucible.Beam::SetOnInternal", &ManagedBeamSetOn);
		Add("Crucible.Beam::RestartInternal", &ManagedBeamRestart);
		Add("Crucible.Beam::GetWidthInternal", &ManagedBeamGetWidth);
		Add("Crucible.Beam::SetWidthInternal", &ManagedBeamSetWidth);
		Add("Crucible.Beam::GetColorInternal", &ManagedBeamGetColor);
		Add("Crucible.Beam::SetColorInternal", &ManagedBeamSetColor);
		Add("Crucible.Beam::GetPointInternal", &ManagedBeamGetPoint);
		Add("Crucible.Beam::SetPointInternal", &ManagedBeamSetPoint);
		Add("Crucible.Beam::SetEndInternal", &ManagedBeamSetEnd);
		Add("Crucible.Beam::ShootInternal", &ManagedBeamShoot);
	}
}
#endif
