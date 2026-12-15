/*************************************************************************
* \file:         TrailBindings.cpp
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          15 December 2026
* \version       1.0
* \brief         Internal calls behind the C# Trail class
*                (ManagedScripts/Runtime/Trail.cs).
*
* \details
*    Everything goes through the Trail component (Components.h). TrailSystem
*    (Graphics/TrailSystem.h) reads every trail each frame in PreRender,
*    after scripts, so a change applies the same frame.
*
*    Emitting = the component's tick box: lay new ribbon, or let what is
*               laid fade where it is.
*    Clear    = raises Trail::clearCount; TrailSystem forgets the ribbon at
*               once when it sees the number change (a teleport, a weapon
*               put away mid-swing).
*
*    SetReach = the tip is pushed out to the edge of an attack's hit area
*               (Trail's reach fields; TrailReachTip in Trails/TrailRibbon.h),
*               so the ribbon shows how far the attack reaches.
*
*    The colour crosses as ScriptColor (r, g, b, a = Crucible.Color); its
*    alpha is not used (the ribbon's alpha is its age).
*
**************************************************************************/
#include "Scripting/ScriptBindings.h"
#include "Scripting/ScriptInterop.h"
#include "Scripting/Bindings/EntityContext.h"
#include "ECS/World.h"
#include "ECS/Components/Components.h"

#if CRUCIBLE_WITH_MONO

#include <algorithm>
#include <cmath>
#include <mono/metadata/loader.h>

namespace Crucible::ScriptBindings
{
	namespace
	{
		using namespace ScriptingDetail;

		const Trail* ReadTrail(int32_t index, int32_t generation)
		{
			Entity entity;
			if (!EntityContext::ResolveEntity(index, generation, entity))
				return nullptr;
			return EntityContext::GetWorld()->Read<Trail>(entity);
		}

		Trail* WriteTrail(int32_t index, int32_t generation)
		{
			Entity entity;
			if (!EntityContext::ResolveEntity(index, generation, entity))
				return nullptr;
			return EntityContext::GetWorld()->Write<Trail>(entity);
		}

		/*********************************************************************
		 \brief  C# Trail.Of: does this entity have a Trail? (1 / 0)
		 *********************************************************************/
		int32_t ManagedTrailHas(int32_t index, int32_t generation) noexcept
		{
			try
			{
				return ReadTrail(index, generation) ? 1 : 0;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedTrailGetEmitting(int32_t index, int32_t generation, int32_t* out) noexcept
		{
			try
			{
				const Trail* trail = out ? ReadTrail(index, generation) : nullptr;
				if (!trail)
					return 0;
				*out = trail->emitting ? 1 : 0;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedTrailSetEmitting(int32_t index, int32_t generation, int32_t value) noexcept
		{
			try
			{
				Trail* trail = WriteTrail(index, generation);
				if (!trail)
					return 0;
				trail->emitting = value != 0;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# Trail.Clear: the ribbon is forgotten the next time
		         TrailSystem runs (this frame).
		 *********************************************************************/
		int32_t ManagedTrailClear(int32_t index, int32_t generation) noexcept
		{
			try
			{
				Trail* trail = WriteTrail(index, generation);
				if (!trail)
					return 0;
				++trail->clearCount;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  Getter / setter for a float field. NaN and negative values
		         are rejected.
		 *********************************************************************/
		template <float Trail::*Member>
		int32_t GetFloat(int32_t index, int32_t generation, float* out) noexcept
		{
			try
			{
				const Trail* trail = out ? ReadTrail(index, generation) : nullptr;
				if (!trail)
					return 0;
				*out = trail->*Member;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		template <float Trail::*Member>
		int32_t SetFloat(int32_t index, int32_t generation, const float* value) noexcept
		{
			try
			{
				if (!value || !std::isfinite(*value) || *value < 0.0f)
					return 0;
				Trail* trail = WriteTrail(index, generation);
				if (!trail)
					return 0;
				trail->*Member = *value;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedTrailGetColor(int32_t index, int32_t generation, ScriptColor* out) noexcept
		{
			try
			{
				const Trail* trail = out ? ReadTrail(index, generation) : nullptr;
				if (!trail)
					return 0;
				*out = {trail->colour.r, trail->colour.g, trail->colour.b, 1.0f};
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedTrailSetColor(int32_t index, int32_t generation, const ScriptColor* value) noexcept
		{
			try
			{
				if (!value || !std::isfinite(value->r) || !std::isfinite(value->g) || !std::isfinite(value->b))
					return 0;
				Trail* trail = WriteTrail(index, generation);
				if (!trail)
					return 0;
				trail->colour = {std::max(value->r, 0.0f), std::max(value->g, 0.0f), std::max(value->b, 0.0f)};
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# Trail.SetReach / ClearReach: the hit area the tip is pushed
		         out to (Components.h, Trail's reach fields). ahead 0 = off.
		 *********************************************************************/
		int32_t ManagedTrailSetReach(int32_t index, int32_t generation, int32_t pivotIndex, int32_t pivotGeneration,
		                             const ScriptVec3* forward, float ahead, float side) noexcept
		{
			try
			{
				if (!forward || !std::isfinite(forward->x) || !std::isfinite(forward->y) || !std::isfinite(forward->z) ||
				    !std::isfinite(ahead) || !std::isfinite(side))
					return 0;
				Trail* trail = WriteTrail(index, generation);
				if (!trail)
					return 0;
				trail->reachPivotIndex      = static_cast<std::uint32_t>(pivotIndex);
				trail->reachPivotGeneration = static_cast<std::uint32_t>(pivotGeneration);
				trail->reachForward         = {forward->x, forward->y, forward->z};
				trail->reachAhead           = std::max(ahead, 0.0f);
				trail->reachSide            = std::max(side, 0.0f);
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

	void RegisterTrailBindings()
	{
		Add("Crucible.Trail::HasInternal", &ManagedTrailHas);
		Add("Crucible.Trail::GetEmittingInternal", &ManagedTrailGetEmitting);
		Add("Crucible.Trail::SetEmittingInternal", &ManagedTrailSetEmitting);
		Add("Crucible.Trail::ClearInternal", &ManagedTrailClear);
		Add("Crucible.Trail::GetLifetimeInternal", &GetFloat<&Trail::lifetime>);
		Add("Crucible.Trail::SetLifetimeInternal", &SetFloat<&Trail::lifetime>);
		Add("Crucible.Trail::GetTailWidthInternal", &GetFloat<&Trail::tailWidth>);
		Add("Crucible.Trail::SetTailWidthInternal", &SetFloat<&Trail::tailWidth>);
		Add("Crucible.Trail::GetColorInternal", &ManagedTrailGetColor);
		Add("Crucible.Trail::SetColorInternal", &ManagedTrailSetColor);
		Add("Crucible.Trail::SetReachInternal", &ManagedTrailSetReach);
	}
}
#endif
