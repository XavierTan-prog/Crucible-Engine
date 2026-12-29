/*************************************************************************
* \file:         SystemContext.cpp
* \author:       Abhishek Akilandeswari Patchamuthu
* \par:          Email: a.patchamuthu@digipen.edu
* \date          29 December 2026
* \version       1.0
* \brief
*                SystemContext::ParallelFor's grouping. See SystemContext.h.
*
* \history
*    -v1.0       groups over the WorkerPool, with the calling system's
*                declared access carried into the workers
*
**************************************************************************/
#include "SystemContext.h"

#include <algorithm>
#include <optional>

#include "SystemAccessScope.h"
#include "Threading/WorkerPool.h"

namespace Crucible
{
	void Detail::RunParallelGroups(WorkerPool* workers, std::uint32_t count, std::uint32_t groupSize,
		void (*invoke)(void* fn, std::uint32_t begin, std::uint32_t end), void* fn)
	{
		if (count == 0) return;
		groupSize = std::max(groupSize, 1u);
		const std::uint32_t groups = count / groupSize + (count % groupSize != 0 ? 1u : 0u);   // rounds up without overflow

		// The running system is thread-local, so each worker is told which one it works for.
		const ActiveSystemAccess* const system = CurrentSystemAccess();
		const auto runGroup = [&](std::uint32_t group)
			{
				std::optional<SystemAccessScope> scope;
				if (system) scope.emplace(*system);
				const std::uint32_t begin = group * groupSize;
				invoke(fn, begin, begin + std::min(groupSize, count - begin));
			};

		if (workers) workers->ParallelFor(groups, runGroup);
		else WorkerPool::SerialFor(groups, runGroup);
	}
}
