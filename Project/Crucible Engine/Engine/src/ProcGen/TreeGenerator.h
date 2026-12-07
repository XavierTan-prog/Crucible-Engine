/*!
 * \file    TreeGenerator.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.1
 *
 * \brief   The tree generator: one tree recipe in, seeded tree variants
 *          out (near and far meshes, a trunk collider, bounds).
 *
 * \details
 *   Generate(seed) runs the stages in order, each on its own stream of
 *   the variant's random numbers (seeded by MakeSeed(recipe name, seed)):
 *     Fork(1) trunk  ->  Fork(2) branches  ->  Fork(3) crown,
 *   then meshes the skeleton twice: near colours on Fork(4), far on
 *   Fork(5). Changing one stage's numbers in the recipe (say, more
 *   branches) leaves the other stages' parts of every seed as they were.
 *
 *   Collider: one upright capsule round the visible trunk, sized from it
 *   (radius = the trunk's radius at the ground). The crown has none, as
 *   in TreeGen's prefabs (the trunk is what blocks).
 *
 *   Not built yet: crown.attach "branchTips" (leaves at the branch
 *   ends) - such recipes grow their crown on the trunk's top, with a
 *   warning. It is the first feature after phase 1.
 *
 *   A value type (it holds its recipe): copy, move and keep as many as
 *   needed; Generate is const and touches no shared state.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version
 *   - v1.1  exported from Engine.dll (ENGINE_API) for the editor
 */
#pragma once

#include "EngineExport.h"
#include "ProcGen/IAssetGenerator.h"
#include "ProcGen/TreeRecipe.h"
#include "ProcGen/TreeSkeleton.h"

namespace Crucible::ProcGen {

    /// Builds tree variants from a TreeRecipe (see the file comment).
    class ENGINE_API TreeGenerator final : public IAssetGenerator {
    public:
        explicit TreeGenerator(TreeRecipe recipe) : m_recipe(std::move(recipe)) {}

        GenResult Generate(std::uint32_t seed) const override;
        std::string_view Kind() const override { return "Tree"; }
        std::string_view RecipeName() const override { return m_recipe.name; }

        /// Just the skeleton of variant `seed` (what Generate meshes): for tests and debug drawing.
        TreeSkeleton BuildSkeleton(std::uint32_t seed) const;

        /// The recipe this generator builds from.
        TreeRecipe const& Recipe() const { return m_recipe; }

    private:
        TreeRecipe m_recipe;
    };

}   // namespace Crucible::ProcGen
