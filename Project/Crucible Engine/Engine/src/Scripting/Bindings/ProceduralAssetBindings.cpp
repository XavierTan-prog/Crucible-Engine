/*!
 * \file    ProceduralAssetBindings.cpp
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    28 December 2026
 * \version 1.0
 *
 * \brief   Internal calls behind the C# ProceduralAssets class
 *          (ManagedScripts/Runtime/ProceduralAssets.cs): the level's seed
 *          and variant limit, and what the generated assets cost.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version
 */
#include "Scripting/ScriptBindings.h"
#include "Scripting/ScriptingConfig.h"
#include "ProcGen/LevelVariation.h"

#if CRUCIBLE_WITH_MONO

#include <cstdint>
#include <mono/metadata/loader.h>

namespace Crucible::ScriptBindings
{
	namespace
	{
		int32_t ManagedGetLevelSeed() noexcept { return static_cast<int32_t>(ProcGen::CurrentVariation().levelSeed); }
		void ManagedSetLevelSeed(int32_t seed) noexcept { ProcGen::CurrentVariation().levelSeed = static_cast<std::uint32_t>(seed); }

		int32_t ManagedGetMaxVariants() noexcept { return ProcGen::CurrentVariation().maxVariants; }
		void ManagedSetMaxVariants(int32_t count) noexcept { ProcGen::CurrentVariation().maxVariants = count > 0 ? count : 0; }

		void ManagedGetStats(int32_t* variants, int32_t* entities, float* megabytes, float* generateMs, float* uploadMs) noexcept
		{
			if (!variants || !entities || !megabytes || !generateMs || !uploadMs)
				return;
			const ProcGen::GenerationStats& stats = ProcGen::CurrentStats();
			*variants   = static_cast<int32_t>(stats.variants);
			*entities   = static_cast<int32_t>(stats.entities);
			*megabytes  = static_cast<float>(static_cast<double>(stats.meshBytes) / (1024.0 * 1024.0));
			*generateMs = static_cast<float>(stats.generateMs);
			*uploadMs   = static_cast<float>(stats.uploadMs);
		}

		template <typename Fn>
		void Add(const char* name, Fn* function)
		{
			mono_add_internal_call(name, reinterpret_cast<const void*>(function));
		}
	}

	void RegisterProceduralAssetBindings()
	{
		Add("Crucible.ProceduralAssets::GetLevelSeedInternal", &ManagedGetLevelSeed);
		Add("Crucible.ProceduralAssets::SetLevelSeedInternal", &ManagedSetLevelSeed);
		Add("Crucible.ProceduralAssets::GetMaxVariantsInternal", &ManagedGetMaxVariants);
		Add("Crucible.ProceduralAssets::SetMaxVariantsInternal", &ManagedSetMaxVariants);
		Add("Crucible.ProceduralAssets::GetStatsInternal", &ManagedGetStats);
	}
}

#endif
