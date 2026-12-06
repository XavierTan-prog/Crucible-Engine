/*!
 * \file    TreeMesher.cpp
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.0
 *
 * \brief   Skeleton to triangles (see TreeMesher.h).
 *
 * \details
 *   Winding: every triangle is counter-clockwise seen from outside, so
 *   its face normal (GenMesh::AddTriangle) points out of the tree. The
 *   offline checks verify this for every face of every recipe.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version (TreeGen's frustum_chain, blob, ragged_cone)
 */
#include "ProcGen/TreeMesher.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <numeric>
#include <unordered_map>

namespace Crucible::ProcGen {

    namespace {

        constexpr float kPi = 3.14159265358979f;

        constexpr float kRingWobble       = 0.08f;   // ring points pushed in or out by up to this share
        constexpr float kColourOffset     = 0.015f;  // plus or minus this, added to each channel
        constexpr float kBlobFlatten      = 0.55f;   // a blob's underside is cut flat at this share of its height below the centre
        constexpr float kDownFacing       = -0.3f;   // a face whose normal's y is below this counts as turned down
        constexpr float kConeRadiusNoise  = 0.1f;    // cone rim points' radius varies by this share
        constexpr float kConeDipMin       = 0.6f;    // alternate rim points dip by rimDip x height x [min, 1]
        constexpr float kConeUnderRise    = 0.12f;   // the cone's underside rises into it by this share of its height
        constexpr float kEmberSpread      = 0.15f;   // ember faces vary more than bark

        // A palette colour nudged by up to `variation` (and a little offset), kept in [0, 1].
        glm::vec3 Shade(GenRandom& random, glm::vec3 const& base, float variation) {
            glm::vec3 c;
            for (int i = 0; i < 3; ++i) {
                float const scale = 1.0f + random.Range(-variation, variation);
                c[i] = std::clamp(base[i] * scale + random.Range(-kColourOffset, kColourOffset), 0.0f, 1.0f);
            }
            return c;
        }

        glm::vec3 PickShade(GenRandom& random, std::vector<glm::vec3> const& palette, float variation) {
            glm::vec3 const& base = palette[static_cast<std::size_t>(random.RangeInt(0, static_cast<int>(palette.size()) - 1))];
            return Shade(random, base, variation);
        }

        // ------------------------------------------------------------------------------------ //
        //  Tubes (trunk and branches)

        // A tapered tube along `points`: `sides`-gon rings, capped at the last point.
        void AddTube(GenMesh& mesh, std::vector<glm::vec3> const& points, std::vector<float> const& radii, int sides,
                     std::uint64_t noiseSeed, ColourParams const& colour, GenRandom& colours) {
            GenRandom noise(noiseSeed);
            float const turn = noise.Range(0.0f, 2.0f * kPi);
            std::size_t const n = points.size();
            auto const count = static_cast<std::size_t>(sides);
            std::vector<std::vector<glm::vec3>> rings(n);

            for (std::size_t i = 0; i < n; ++i) {
                // The ring's plane is square to the tube's local direction.
                glm::vec3 d = points[std::min(i + 1u, n - 1u)] - points[i > 0u ? i - 1u : 0u];
                float const length = glm::length(d);
                d = length > 1e-9f ? d / length : glm::vec3(0.0f, 1.0f, 0.0f);
                glm::vec3 side = std::abs(d.z) < 0.9f ? glm::cross(d, glm::vec3(0.0f, 0.0f, 1.0f))
                                                      : glm::cross(d, glm::vec3(1.0f, 0.0f, 0.0f));
                side = glm::normalize(side);
                glm::vec3 const up = glm::cross(side, d);
                rings[i].reserve(count);
                for (std::size_t s = 0; s < count; ++s) {
                    float const a = turn + 2.0f * kPi * static_cast<float>(s) / static_cast<float>(sides);
                    float const wobble = 1.0f + noise.Range(-kRingWobble, kRingWobble);
                    rings[i].push_back(points[i] + (side * std::cos(a) + up * std::sin(a)) * radii[i] * wobble);
                }
            }

            for (std::size_t i = 0; i + 1u < n; ++i) {
                std::vector<glm::vec3> const& lo = rings[i];
                std::vector<glm::vec3> const& hi = rings[i + 1u];
                for (std::size_t s = 0; s < count; ++s) {
                    std::size_t const t = (s + 1u) % count;
                    glm::vec3 const c = PickShade(colours, colour.bark, colour.variation);
                    mesh.AddTriangle(lo[s], hi[s], hi[t], c);
                    mesh.AddTriangle(lo[s], hi[t], lo[t], c);
                }
            }

            std::vector<glm::vec3> const& top = rings.back();
            glm::vec3 centre(0.0f);
            for (glm::vec3 const& p : top) centre += p;
            centre /= static_cast<float>(count);
            glm::vec3 const cap = Shade(colours, colour.bark.front(), colour.variation);
            for (std::size_t s = 0; s < count; ++s) mesh.AddTriangle(top[(s + 1u) % count], top[s], centre, cap);
        }

        // The trunk's points for a detail level: all of them near; far keeps the root, the base and
        // `segments` evenly spread points above it (the top always among them).
        void PickRings(TreeStem const& stem, int segments, std::vector<glm::vec3>& points, std::vector<float>& radii) {
            std::size_t const first = stem.points.front().y < 0.0f ? 1u : 0u;
            std::size_t const above = stem.points.size() - 1u - first;
            auto const wanted = static_cast<std::size_t>(std::max(1, segments));
            if (wanted >= above) { points = stem.points; radii = stem.radii; return; }
            points.assign(stem.points.begin(), stem.points.begin() + static_cast<std::ptrdiff_t>(first + 1u));
            radii.assign(stem.radii.begin(), stem.radii.begin() + static_cast<std::ptrdiff_t>(first + 1u));
            for (std::size_t j = 1; j <= wanted; ++j) {
                std::size_t const i = first + (j * above + wanted / 2u) / wanted;
                points.push_back(stem.points[i]);
                radii.push_back(stem.radii[i]);
            }
        }

        // ------------------------------------------------------------------------------------ //
        //  Blobs

        struct Icosphere {
            std::vector<glm::vec3> vertices;
            std::vector<std::array<std::uint32_t, 3>> faces;   // counter-clockwise from outside
        };

        Icosphere MakeIcosphere(int subdivisions) {
            float const t = (1.0f + std::sqrt(5.0f)) / 2.0f;
            Icosphere sphere;
            for (glm::vec3 const& v : { glm::vec3(-1, t, 0), glm::vec3(1, t, 0), glm::vec3(-1, -t, 0), glm::vec3(1, -t, 0),
                                        glm::vec3(0, -1, t), glm::vec3(0, 1, t), glm::vec3(0, -1, -t), glm::vec3(0, 1, -t),
                                        glm::vec3(t, 0, -1), glm::vec3(t, 0, 1), glm::vec3(-t, 0, -1), glm::vec3(-t, 0, 1) })
                sphere.vertices.push_back(glm::normalize(v));
            sphere.faces = { { 0, 11, 5 }, { 0, 5, 1 }, { 0, 1, 7 }, { 0, 7, 10 }, { 0, 10, 11 }, { 1, 5, 9 }, { 5, 11, 4 },
                             { 11, 10, 2 }, { 10, 7, 6 }, { 7, 1, 8 }, { 3, 9, 4 }, { 3, 4, 2 }, { 3, 2, 6 }, { 3, 6, 8 },
                             { 3, 8, 9 }, { 4, 9, 5 }, { 2, 4, 11 }, { 6, 2, 10 }, { 8, 6, 7 }, { 9, 8, 1 } };
            for (int level = 0; level < subdivisions; ++level) {
                std::unordered_map<std::uint64_t, std::uint32_t> middles;
                auto middle = [&](std::uint32_t a, std::uint32_t b) {
                    std::uint64_t const key = (static_cast<std::uint64_t>(std::min(a, b)) << 32u) | std::max(a, b);
                    auto const found = middles.find(key);
                    if (found != middles.end()) return found->second;
                    sphere.vertices.push_back(glm::normalize(sphere.vertices[a] + sphere.vertices[b]));
                    auto const index = static_cast<std::uint32_t>(sphere.vertices.size() - 1u);
                    middles.emplace(key, index);
                    return index;
                };
                std::vector<std::array<std::uint32_t, 3>> finer;
                finer.reserve(sphere.faces.size() * 4u);
                for (auto const& [a, b, c] : sphere.faces) {
                    std::uint32_t const ab = middle(a, b), bc = middle(b, c), ca = middle(c, a);
                    finer.push_back({ a, ab, ca });
                    finer.push_back({ b, bc, ab });
                    finer.push_back({ c, ca, bc });
                    finer.push_back({ ab, bc, ca });
                }
                sphere.faces = std::move(finer);
            }
            return sphere;
        }

        // The unit icosphere for a subdivision level, built once (0..3, see the recipe's limits).
        Icosphere const& UnitIcosphere(int subdivisions) {
            static std::array<Icosphere, 4> const spheres = { MakeIcosphere(0), MakeIcosphere(1), MakeIcosphere(2), MakeIcosphere(3) };
            return spheres[static_cast<std::size_t>(std::clamp(subdivisions, 0, 3))];
        }

        void AddBlob(GenMesh& mesh, CrownPiece const& piece, int subdivisions, float lumpiness, ColourParams const& colour,
                     GenRandom& colours) {
            Icosphere const& sphere = UnitIcosphere(subdivisions);
            GenRandom noise(piece.noiseSeed);
            float const floor = piece.centre.y - piece.size.y * kBlobFlatten;
            std::vector<glm::vec3> points;
            points.reserve(sphere.vertices.size());
            for (glm::vec3 const& v : sphere.vertices) {
                glm::vec3 p = piece.centre + v * (1.0f + noise.Range(-lumpiness, lumpiness)) * piece.size;
                p.y = std::max(p.y, floor);                      // a flatter underside, like a crown
                points.push_back(p);
            }
            for (auto const& [a, b, c] : sphere.faces) {
                glm::vec3 const n = glm::cross(points[b] - points[a], points[c] - points[a]);
                float const length = glm::length(n);
                glm::vec3 col = PickShade(colours, colour.leaf, colour.variation);
                if (length > 1e-12f && n.y / length < kDownFacing) col *= colour.underside;
                mesh.AddTriangle(points[a], points[b], points[c], col);
            }
        }

        // ------------------------------------------------------------------------------------ //
        //  Cones

        void AddCone(GenMesh& mesh, CrownPiece const& piece, int sides, float rimDip, ColourParams const& colour,
                     GenRandom& colours) {
            GenRandom noise(piece.noiseSeed);
            float const radius = piece.size.x, height = piece.size.y;
            glm::vec3 const apex = piece.centre + glm::vec3(piece.tipOffset.x, height, piece.tipOffset.y);
            glm::vec3 const under = piece.centre + glm::vec3(0.0f, height * kConeUnderRise, 0.0f);
            float const turn = noise.Range(0.0f, 2.0f * kPi);
            auto const count = static_cast<std::size_t>(sides);
            std::vector<glm::vec3> rim;
            rim.reserve(count);
            for (std::size_t s = 0; s < count; ++s) {
                float const a = turn + 2.0f * kPi * static_cast<float>(s) / static_cast<float>(sides);
                float const r = radius * (1.0f + noise.Range(-kConeRadiusNoise, kConeRadiusNoise));
                float const dip = (s % 2u == 1u ? rimDip : 0.0f) * height * noise.Range(kConeDipMin, 1.0f);
                rim.push_back(piece.centre + glm::vec3(std::cos(a) * r, -dip, std::sin(a) * r));
            }
            for (std::size_t s = 0; s < count; ++s) {
                std::size_t const t = (s + 1u) % count;
                mesh.AddTriangle(rim[t], rim[s], apex, PickShade(colours, colour.leaf, colour.variation));
                glm::vec3 const shadow = Shade(colours, colour.leaf.front(), colour.variation) * colour.underside;
                mesh.AddTriangle(rim[s], rim[t], under, shadow);
            }
        }

        // Indices of the `keep` largest pieces (all if keep covers them), in their original order.
        std::vector<std::size_t> Largest(std::vector<float> const& sizes, int keep) {
            std::vector<std::size_t> order(sizes.size());
            std::iota(order.begin(), order.end(), std::size_t{ 0 });
            auto const wanted = static_cast<std::size_t>(std::max(0, keep));
            if (wanted >= order.size()) return order;
            std::stable_sort(order.begin(), order.end(), [&](std::size_t a, std::size_t b) { return sizes[a] > sizes[b]; });
            order.resize(wanted);
            std::sort(order.begin(), order.end());
            return order;
        }

    }   // anonymous namespace

    GenMesh MeshTree(TreeSkeleton const& skeleton, TreeRecipe const& recipe, MeshDetail detail, GenRandom& colours) {
        GenMesh mesh;
        if (skeleton.stems.empty()) return mesh;
        bool const isFar = detail == MeshDetail::Far;
        ColourParams const& colour = recipe.colour;

        // Trunk.
        std::vector<glm::vec3> points;
        std::vector<float> radii;
        PickRings(skeleton.Trunk(), isFar ? recipe.farDetail.trunkSegments : recipe.trunk.segments, points, radii);
        int const trunkSides = isFar ? std::min(recipe.farDetail.sides, recipe.trunk.sides) : recipe.trunk.sides;
        AddTube(mesh, points, radii, trunkSides, skeleton.Trunk().noiseSeed, colour, colours);

        // Branches (far: the longest few).
        std::vector<float> lengths;
        for (std::size_t i = 1; i < skeleton.stems.size(); ++i) lengths.push_back(skeleton.stems[i].length);
        int const branchSides = isFar ? std::min(recipe.farDetail.sides, recipe.branches.sides) : recipe.branches.sides;
        for (std::size_t k : Largest(lengths, isFar ? recipe.farDetail.branchCount : static_cast<int>(lengths.size()))) {
            TreeStem const& stem = skeleton.stems[k + 1u];
            AddTube(mesh, stem.points, stem.radii, branchSides, stem.noiseSeed, colour, colours);
        }
        std::size_t const barkTriangles = mesh.TriangleCount();

        // Crown (far: the largest few, coarser).
        std::vector<float> volumes;
        for (CrownPiece const& piece : skeleton.crown) volumes.push_back(piece.Volume());
        for (std::size_t k : Largest(volumes, isFar ? recipe.farDetail.crownCount : static_cast<int>(volumes.size()))) {
            CrownPiece const& piece = skeleton.crown[k];
            if (colour.leaf.empty()) break;
            if (piece.kind == CrownPieceKind::Blob)
                AddBlob(mesh, piece, isFar ? std::min(recipe.farDetail.crownSubdivisions, recipe.crown.subdivisions) : recipe.crown.subdivisions,
                        recipe.crown.lumpiness, colour, colours);
            else
                AddCone(mesh, piece, isFar ? std::min(recipe.farDetail.crownSides, recipe.crown.sides) : recipe.crown.sides,
                        recipe.crown.rimDip, colour, colours);
        }

        // Burnt trees: a share of the bark faces glow.
        if (colour.emberShare > 0.0f && barkTriangles > 0u) {
            auto const embers = std::clamp<std::size_t>(
                static_cast<std::size_t>(std::lround(colour.emberShare * static_cast<float>(barkTriangles))), 1u, barkTriangles);
            std::vector<std::size_t> faces(barkTriangles);
            std::iota(faces.begin(), faces.end(), std::size_t{ 0 });
            for (std::size_t i = 0; i < embers; ++i) {   // the first `embers` of a partial shuffle
                auto const j = static_cast<std::size_t>(colours.RangeInt(static_cast<int>(i), static_cast<int>(barkTriangles) - 1));
                std::swap(faces[i], faces[j]);
                glm::vec3 const glow = Shade(colours, colour.ember, kEmberSpread);
                for (std::size_t v = 0; v < 3u; ++v) mesh.colours[faces[i] * 3u + v] = glow;
            }
        }
        return mesh;
    }

}   // namespace Crucible::ProcGen
