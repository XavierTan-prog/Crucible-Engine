/*!
 * \file    TreeRecipe.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.2
 *
 * \brief   A tree species as data: the numbers the tree generator builds
 *          every variant from, read from and written to a recipe file
 *          (Assets/Generators/Trees/<Name>.json).
 *
 * \details
 *   One recipe per species (Pine, Broadleaf, Dead, Burnt, ...): a new
 *   species is a new file, not a new class (the Type Object pattern).
 *   The sections follow the generator's stages: trunk -> branches ->
 *   crown, then colour; plus the far (low-detail) version, the collider,
 *   the triangle budget and which seeds the game uses (variants).
 *
 *   Ranges: a FloatRange / IntRange is written as one number (fixed) or
 *   as [min, max]; each variant picks its own value in between.
 *
 *   Colours: written as sRGB hex ("#659B7C", as a colour picker shows
 *   them), kept here as linear RGB (what the vertex colours need).
 *
 *   Loading never throws. Missing fields keep their defaults, values out
 *   of range are clamped (a reversed range is swapped), unknown keys (a
 *   typo) are reported - each with a warning naming the field. Only a
 *   missing or broken file, or a file for another generator, fails.
 *   Saving writes every field, so a saved recipe documents itself.
 *
 *   The format is described in the project doc
 *   claude/env-asset-generator-tree-recipe.md.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version: format v1
 *   - v1.1  TreeRecipe::far renamed farDetail (<windows.h> defines `far`); the file
 *           key stays "far"
 *   - v1.2  exported from Engine.dll (ENGINE_API) for the editor's generator panel
 */
#pragma once

#include <cstdint>
#include <filesystem>
#include <string>
#include <vector>

#include <glm/glm.hpp>

#include "EngineExport.h"
#include "ProcGen/GenRandom.h"

namespace Crucible::ProcGen {

    /// A float that is fixed (min == max) or picked per variant in [min, max].
    struct FloatRange {
        float min = 0.0f;   //!< low end (the value, when fixed)
        float max = 0.0f;   //!< high end
        /// This variant's value.
        float Pick(GenRandom& random) const { return random.Range(min, max); }
        bool operator==(FloatRange const&) const = default;
    };

    /// An integer that is fixed (min == max) or picked per variant in [min, max] (inclusive).
    struct IntRange {
        int min = 0;   //!< low end (the value, when fixed)
        int max = 0;   //!< high end, inclusive
        /// This variant's value.
        int Pick(GenRandom& random) const { return random.RangeInt(min, max); }
        bool operator==(IntRange const&) const = default;
    };

    /// The crown stage that grows the leaves.
    enum class CrownShape {
        Cones,   //!< stacked ragged cones (pine)
        Blobs,   //!< lumpy leaf blobs (broadleaf)
        None,    //!< no leaves (dead, burnt)
    };

    /// Where the crown grows.
    enum class CrownAttach {
        TrunkTop,     //!< on top of the trunk (TreeGen's trees)
        BranchTips,   //!< at the ends of the branches
    };

    /// Whether the generator makes a collider.
    enum class ColliderMode {
        Auto,   //!< a capsule round the trunk, sized from it
        None,   //!< no collider (e.g. small decor)
    };

    /// Part 1: the trunk (metres).
    struct TrunkParams {
        FloatRange height{ 4.5f, 6.5f };   //!< the whole tree's height
        float visible  = 1.0f;             //!< share of the height that is trunk (the crown covers the rest)
        FloatRange radius{ 0.35f, 0.5f };  //!< at the base
        float taper    = 0.45f;            //!< top radius = base x (1 - taper)
        float bend     = 0.18f;            //!< 0 = straight, about 0.2 = crooked
        int   segments = 3;                //!< pieces it bends at
        int   sides    = 6;                //!< sides of its cross-section
        float sink     = 0.3f;             //!< reaches this far below the ground, so it never floats on a slope
        bool operator==(TrunkParams const&) const = default;
    };

    /// Part 2: the branches off the trunk (metres, degrees).
    struct BranchParams {
        IntRange   count{ 0, 0 };          //!< 0 = none
        FloatRange from{ 0.25f, 0.75f };   //!< where they leave the trunk: 0 = ground, 1 = top
        FloatRange length{ 2.2f, 3.6f };
        float shorterUp = 0.12f;           //!< higher branches are shorter by this share per trunk segment
        FloatRange angle{ 27.0f, 50.0f };  //!< above horizontal
        float radius = 0.55f;              //!< x the trunk's radius where it leaves
        float bend   = 0.35f;
        int   sides  = 4;
        bool operator==(BranchParams const&) const = default;
    };

    /// The leaves.
    struct CrownParams {
        CrownShape  shape  = CrownShape::Blobs;
        CrownAttach attach = CrownAttach::TrunkTop;
        IntRange   count{ 3, 5 };            //!< blobs or cone tiers
        FloatRange start{ 0.18f, 0.26f };    //!< cones: the lowest tier, as a share of the height
        FloatRange radius{ 2.6f, 3.4f };     //!< the main blob / the lowest tier
        float shrink    = 0.22f;             //!< cones: each tier this much narrower than the last
        float rimDip    = 0.35f;             //!< cones: how far alternate rim points dip (share of the tier's height)
        FloatRange spread{ 0.9f, 1.6f };     //!< blobs: side blobs' distance from the main one
        FloatRange sideScale{ 0.6f, 0.85f }; //!< blobs: side blobs' size, x the main one
        FloatRange squash{ 0.75f, 0.95f };   //!< blobs: height x width
        float lumpiness = 0.18f;             //!< surface noise, share of the size
        int   sides        = 8;              //!< cones: rim points
        int   subdivisions = 1;              //!< blobs: icosphere subdivisions (0 = 20 faces, 1 = 80)
        bool operator==(CrownParams const&) const = default;
    };

    /// Colours, linear RGB (the file holds sRGB hex).
    struct ColourParams {
        std::vector<glm::vec3> bark;   //!< each face picks one
        std::vector<glm::vec3> leaf;   //!< each face picks one (none needed without a crown)
        float variation  = 0.06f;      //!< each face nudged by up to this share
        float underside  = 0.72f;      //!< faces turned down are darkened to this (fake self-shadow)
        glm::vec3 ember{ 0.55f, 0.20f, 0.08f };   //!< burnt trees: glowing faces
        float emberShare = 0.0f;       //!< share of bark faces that glow
        bool operator==(ColourParams const&) const = default;
    };

    /// The far (low-detail) version: fewer pieces of the same skeleton.
    struct FarParams {
        int sides         = 4;
        int trunkSegments = 2;
        int branchCount   = 2;
        int crownCount    = 2;
        int crownSides    = 6;
        int crownSubdivisions = 0;
        bool operator==(FarParams const&) const = default;
    };

    /// Which seeds the game builds at load.
    struct VariantParams {
        std::vector<std::uint32_t> approvedSeeds;   //!< picked in the preview
        bool useRandom   = false;                   //!< true: randomCount seeds from the level seed instead
        int  randomCount = 6;
        bool operator==(VariantParams const&) const = default;
    };

    /// A tree species: everything the tree generator needs (see the file comment).
    struct TreeRecipe {
        std::string   name = "Tree";
        int           version = 1;            //!< the file format's version
        TrunkParams   trunk;
        BranchParams  branches;
        CrownParams   crown;
        ColourParams  colour;
        FarParams     farDetail;  //!< the "far" section (named so: <windows.h> defines `far` as a macro)
        ColliderMode  collider = ColliderMode::Auto;
        int           maxTriangles = 600;     //!< the preview warns above this (0 = no limit)
        VariantParams variants;
        bool operator==(TreeRecipe const&) const = default;
    };

    /// The file format version this code reads and writes.
    inline constexpr int kTreeRecipeVersion = 1;

    /*!
     * \brief  Reads a recipe file into `out` (see the file comment for the rules).
     * \param  path      the .json file
     * \param  out       filled on success; starts from the defaults
     * \param  warnings  one line per field that was missing, clamped or unknown (appended)
     * \return false if the file is missing, is not valid JSON, or is not a "Tree" recipe
     *         (the reason is the last warning); true otherwise, even with warnings
     */
    ENGINE_API bool LoadTreeRecipe(std::filesystem::path const& path, TreeRecipe& out, std::vector<std::string>& warnings);

    /*!
     * \brief  Reads a recipe from JSON text (LoadTreeRecipe without the file).
     * \param  json      the file's text
     * \param  fallbackName  the name used if the text has none (e.g. the file's name)
     */
    ENGINE_API bool ParseTreeRecipe(std::string const& json, std::string const& fallbackName, TreeRecipe& out,
                         std::vector<std::string>& warnings);

    /// The recipe as JSON text, every field written (ranges as one number when fixed).
    ENGINE_API std::string WriteTreeRecipe(TreeRecipe const& recipe);

    /*!
     * \brief  Writes a recipe file: to a temporary file first, then replacing `path`,
     *         so a failed save leaves the old file as it was.
     * \return false if the file couldn't be written
     */
    ENGINE_API bool SaveTreeRecipe(std::filesystem::path const& path, TreeRecipe const& recipe);

    /// "#RRGGBB" (sRGB) to linear RGB; false if the text isn't that form.
    ENGINE_API bool HexToLinear(std::string const& hex, glm::vec3& linear);

    /// Linear RGB to "#RRGGBB" (sRGB), each channel clamped to [0, 1].
    ENGINE_API std::string LinearToHex(glm::vec3 const& linear);

}   // namespace Crucible::ProcGen
