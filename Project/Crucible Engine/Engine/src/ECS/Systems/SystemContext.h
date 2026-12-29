/*************************************************************************
* \file:         SystemContext.h
* \author:       Abhishek Akilandeswari Patchamuthu
* \par:          Email: a.patchamuthu@digipen.edu
* \date          26 September 2026
* \version       1.3
* \brief
*                Declares SystemContext: everything a system may write to
*                during Update() - its CommandBuffer and its EventWriter -
*                and how it spreads work over the engine's threads.
*
* \details
*                Passed to IECSSystem::Update(World&, SystemContext&). Both
*                members refer to storage owned by the system's own slot in
*                the ECSSystemManager, so nothing here is shared with another
*                system. Commands are applied and events delivered at the end
*                of the system's stage, on the main thread (see
*                EventBus/EventWriter.h for the exact order and the failure
*                rules).
*
*                The context is created for one Update() call only: don't
*                keep references to it, its CommandBuffer or its EventWriter.
*
*                Migrating a system that used the previous per-bus outbox
*                fields:
*                \code
*                // before: ctx.engineEvents.Send(WindowResized{ w, h });
*                ctx.events.EmitEngine(WindowResized{ w, h });
*                // before: ctx.networkEvents.Send(Connected{ peer });
*                ctx.events.EmitNetwork(Connected{ peer });
*                // before: ctx.gameplayEvents.Send(DamageDealt{ ... });
*                ctx.events.EmitGameplay(DamageDealt{ ... });   // only with
*                //   desc.EmitsGameplayEvents() in Describe() - gameplay
*                //   decisions belong to scripting, not native systems
*                \endcode
*
* \history
*    -v1.0       initial context (commands + engine/gameplay/network outboxes)
*    -v1.1       outbox fields replaced by one EventWriter (explicit
*                engine/network routing, no native gameplay emission)
*    -v1.2       the writer also has the gameplay route, restricted to
*                systems that declare EmitsGameplayEvents()
*    -v1.3       ParallelFor: a system's loop over the shared worker pool
*
**************************************************************************/
#pragma once

#include <cstdint>
#include <type_traits>

#include "EngineExport.h"

namespace Crucible
{
	class CommandBuffer;
	class EventWriter;
	class WorkerPool;

	namespace Detail
	{
		// SystemContext::ParallelFor behind its template: workers may be null (serial).
		ENGINE_API void RunParallelGroups(WorkerPool* workers, std::uint32_t count, std::uint32_t groupSize,
			void (*invoke)(void* fn, std::uint32_t begin, std::uint32_t end), void* fn);
	}

	/*************************************************************************
	 \brief  Everything a system may write during Update().
	 \note   Only references and pointers, valid for one Update() call.
	 *************************************************************************/
	struct SystemContext
	{
		CommandBuffer& commands;   // structural changes, applied at the stage flush
		EventWriter&   events;     // engine/gameplay/network events (routes per ownership), delivered after the stage's commands
		WorkerPool*    workers = nullptr;   // for ParallelFor only; null = serial. Systems never use it directly.

		/*********************************************************************
		 \brief  Splits [0, count) into groups of groupSize items and calls
				 fn(begin, end) once per group, spread over the worker threads
				 and this one. Returns when every group is done.
		 \param[in] count     Number of items; 0 calls nothing.
		 \param[in] groupSize Items per group (the last may be smaller); 0
							  counts as 1. Bigger groups cost less to hand
							  out, smaller ones share uneven work better.
		 \param[in] fn        Callable as fn(std::uint32_t begin, std::uint32_t end).
		 \note   Groups run at the same time, in any order: each may only write
				 what belongs to its own items. The World's structure must not
				 change. Commands, events, the Renderer, the ResourceManager,
				 scripts and the profiler stay on the main thread: collect
				 results per group, then use them after the loop.
		 \note   The system's declared access is checked inside fn as well. If fn
				 throws, the other groups still run, then the exception from the
				 lowest group is rethrown here.
		 \note   Called inside another ParallelFor, it runs on that thread alone.
		 *********************************************************************/
		template <typename Fn>
		void ParallelFor(std::uint32_t count, std::uint32_t groupSize, Fn&& fn)
		{
			using F = std::remove_reference_t<Fn>;
			Detail::RunParallelGroups(workers, count, groupSize,
				[](void* f, std::uint32_t begin, std::uint32_t end) { (*static_cast<F*>(f))(begin, end); },
				const_cast<void*>(static_cast<const void*>(&fn)));
		}
	};
}
