/*************************************************************************
  \file       SeeThroughOrder.h
  \brief
    The order see-through meshes are drawn in: the materials that are
    Additive or Transparent (MaterialData). They write no depth, so which
    is drawn first is all that decides which lies over which.
  \details
    Header-only and needing nothing but the standard library, so the scene
    pass and the tests (Tools/ScreenEffectsTests) use the very same code.

    A see-through material has an ORDER (MaterialData::order, -kLimit to
    kLimit, 0 unless it is set). The scene pass draws, after everything
    solid and the sky:

        for each order, from the lowest up:
            the Transparent materials of that order, farthest object first
            the Additive materials of that order

    With every order 0 that is "the transparent ones, then the additive
    ones", which is all there was before the number: nothing that exists
    changes. The number is for the pieces of one effect, which sit on the
    same spot and so cannot be told apart by distance: a dark core that
    must lie over its own glow gets a higher order than the glow.

    The order comes before the distance. A far object of a higher order is
    drawn over a near one of a lower order where the two overlap on screen,
    so the number is meant for effects, not for sorting the level.

    THE TWO HALVES. When something in view reads the scene's depth (the
    Depth Fade and Scene Depth graph nodes) the scene pass is drawn in two
    halves with a copy of the depth between them (ScenePass.h), and a
    material that reads the copy can only be drawn in the second. Late()
    says which half a material belongs to: the second if it reads the
    depth, and also if its order is above 0, so that "a higher order is
    drawn later" holds against the depth readers too. The one thing the
    number cannot do: draw a depth reader before a material of order 0 or
    below that is not one.

    PROJECTED. A see-through material can also be ticked Projected
    (MaterialData::projected): its mesh is then not a surface but a VOLUME,
    and what is drawn is the solid scene inside it - a warning laid over
    uneven ground, a mark on whatever is there. Projects() says whether a
    material is one, and FacesOf() which of a mesh's faces a material
    draws: a projected one is drawn from its far faces, kept where the
    scene is in front of them, so it is there with the camera outside the
    volume and inside it alike. Where it comes among the others is the
    order above, as for any see-through material; its shader reads the
    scene's depth (the Projection graph node), so it is in the second half.
*************************************************************************/
#pragma once

#include <cstdint>

namespace Crucible::SeeThroughOrder {

    // A material's order runs from -kLimit to kLimit; a number beyond is taken as the nearest end.
    inline constexpr int kLimit = 8;

    constexpr int Clamp(int order) { return order < -kLimit ? -kLimit : order > kLimit ? kLimit : order; }

    // The scene pass's rounds: everything solid or cut-out; then, order by order, the transparent
    // materials and the additive ones. Additive wins when a material is marked as both.
    inline constexpr int kSolidRound       = 0;
    inline constexpr int kTransparentRound = 1;
    inline constexpr int kAdditiveRound    = 2;

    constexpr int RoundOf(bool additive, bool transparent) { return additive ? kAdditiveRound : transparent ? kTransparentRound : kSolidRound; }

    // The order that counts for a material of this round: a solid one has none.
    constexpr int OrderOf(int round, int order) { return round == kSolidRound ? 0 : Clamp(order); }

    // Which half of a scene pass drawn in two halves the material belongs to (see the top of this
    // file): true = the second, after the depth has been copied.
    constexpr bool Late(int round, bool readsSceneDepth, int order) {
        return round != kSolidRound && (readsSceneDepth || Clamp(order) > 0);
    }

    // What one call to draw the meshes covers. All: the pass is not in two halves.
    enum class Part { All, BeforeCopy, AfterCopy };

    constexpr bool InPart(Part part, bool late) { return part == Part::All || late == (part == Part::AfterCopy); }

    // A Projected material (see the top of this file): only a see-through one can be.
    constexpr bool Projects(bool additive, bool transparent, bool projected) { return projected && (additive || transparent); }

    // Which of a mesh's faces a material draws. Near: those turned to the camera, as usual. Both: a
    // double-sided material. Far: those turned away - a projected material, whatever else it says.
    enum class Faces { Near, Both, Far };

    constexpr Faces FacesOf(bool doubleSided, bool projects) { return projects ? Faces::Far : doubleSided ? Faces::Both : Faces::Near; }

    // The (order, kind) pairs that have something to draw: one bit an order for each kind.
    struct Seen {
        std::uint32_t transparent = 0;
        std::uint32_t additive    = 0;

        constexpr void Note(int round, int order) {
            const std::uint32_t bit = std::uint32_t{ 1 } << (Clamp(order) + kLimit);
            if (round == kTransparentRound) { transparent |= bit; }
            else if (round == kAdditiveRound) { additive |= bit; }
        }
        constexpr bool Any() const { return (transparent | additive) != 0; }
    };

    // Calls draw(round, order) once for each pair noted: the orders from the lowest up, and within
    // one order the transparent materials before the additive ones.
    template <typename Draw>
    void ForEach(const Seen& seen, Draw&& draw) {
        for (int order = -kLimit; order <= kLimit; ++order) {
            const std::uint32_t bit = std::uint32_t{ 1 } << (order + kLimit);
            if ((seen.transparent & bit) != 0) { draw(kTransparentRound, order); }
            if ((seen.additive & bit) != 0)    { draw(kAdditiveRound, order); }
        }
    }

}   // namespace Crucible::SeeThroughOrder
