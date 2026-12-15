/*************************************************************************
  \file       TrailRibbon.h
  \brief
    The ribbon a Trail leaves behind a moving entity: a weapon's slash line,
    a projectile's streak. One edge follows a point at the blade's base, the
    other a point at its tip; the ribbon is the surface they sweep out.
  \details
    Kept apart from the renderer and the ECS (it needs only glm), so it can
    be tested by itself (Tools/TrailTests). TrailSystem gives it the two
    points every frame and draws what Build() makes.

    HOW IT IS KEPT. A list of points, oldest first. Each is where the two
    edges were at one moment, and how old that moment is. While the trail is
    emitting, the newest point (the head) is held on the entity, so the
    ribbon never lags behind the blade; when the head has moved far enough
    from the last point laid (Trail::minStep) it is laid down too and a new
    head carries on. Points age, and go when they are older than the
    lifetime - but the oldest is kept until the one after it has gone as
    well, and meanwhile slid along to where the ribbon is exactly one
    lifetime old: the ribbon's end draws back smoothly and always runs out
    to nothing. A head that is not moving ages too, so a blade at rest
    leaves nothing once what it laid has faded.

    STRIPS. Switching emitting off and on again, or a jump too far to be a
    movement (kBreakStep in one frame, or twice the ribbon's width if that
    is more: a teleport, a respawn), starts a new strip: the old ribbon
    fades where it was and is not joined to the new.

    WHAT A GRAPH IS GIVEN (through the mesh's vertices):
      - UV: v across the ribbon, 0 on the base edge and 1 on the tip edge.
        u along it: 1 at the head and 0 at the oldest end (uvLength 0); or
        the metres the trail had travelled when that part was laid, divided
        by uvLength, so a pattern stays where it was laid.
      - Vertex colour: the trail's colour. Vertex alpha: 1 at the head,
        falling to 0 at the oldest end. The built-in shader fades by it.

    SMOOTHING. A fast swing covers many degrees a frame, and straight pieces
    between the frames' points would show as corners. Build() puts extra
    rows between neighbouring points on a curve through them (centripetal
    Catmull-Rom, which stays well-behaved when the points are unevenly
    spaced), so the ribbon follows the arc the blade made.
*************************************************************************/
#pragma once

#include <cstddef>
#include <cstdint>
#include <vector>

#include <glm/glm.hpp>

namespace Crucible {

    /// One corner of the ribbon, in world space. TrailSystem copies these into the renderer's vertices.
    struct TrailVertex {
        glm::vec3 position{ 0.0f };
        glm::vec3 normal{ 0.0f, 1.0f, 0.0f };
        glm::vec2 uv{ 0.0f };          // u along the ribbon, v across it (0 = base edge, 1 = tip edge)
        glm::vec4 colour{ 1.0f };      // rgb linear; a = 1 where the ribbon was just laid, 0 where it is about to go
        glm::vec3 tangent{ 1.0f, 0.0f, 0.0f };   // along the ribbon, towards its newer end
    };

    /// What shapes the ribbon (the Trail component's numbers, the colour already linear).
    struct TrailRibbonSettings {
        float     lifetime  = 0.25f;   // seconds a part of the ribbon lasts
        float     minStep   = 0.02f;   // metres an edge must move before another point is laid
        int       smoothing = 3;       // extra rows between two points (0 = straight pieces)
        float     uvLength  = 0.0f;    // 0 = u runs 0..1 over the ribbon; above 0 = metres per repeat of u
        float     tailWidth = 1.0f;    // the ribbon's width at its oldest end, as a share of its width at the head
        glm::vec3 colour{ 1.0f };      // linear
    };

    /*************************************************************************
     \brief
        Where a trail's tip should be so that the ribbon shows how far an
        attack really reaches, not only where the blade is.
     \param[in] tip      The blade's own tip, in world space.
     \param[in] pivot    Where the attack's hit area is measured from (the
                         attacker's position).
     \param[in] forward  The way the hit area points (only its direction on
                         the ground plane is used).
     \param[in] ahead    How far ahead of the pivot the area goes, in metres.
     \param[in] side     How far to each side: a box, starting at the pivot.
                         0 = a circle of radius `ahead` instead.
     \return
        The tip pushed out, along the line on the ground plane from the pivot
        through it, to the edge of that area; its height is kept. Never
        closer to the pivot than the blade's own tip, so a blade pointing
        behind a box (where the box has nothing) is left as it is.
     *************************************************************************/
    glm::vec3 TrailReachTip(const glm::vec3& tip, const glm::vec3& pivot, const glm::vec3& forward, float ahead, float side);

    class TrailRibbon {
    public:
        static constexpr std::size_t kMaxPoints = 256;    // the oldest go first beyond this
        static constexpr float       kBreakStep = 4.0f;   // metres in one frame that count as a jump, not a movement (twice the width for a ribbon wider than 2 m)
        static constexpr int         kMaxSmoothing = 8;

        /// Forgets the whole ribbon.
        void Clear();

        /*********************************************************************
         \brief  One frame: ages the ribbon, drops what has faded out, and
                 moves the head to where the edges are now.
         \param[in] base, tip  The two edges, in world space.
         \param[in] emitting   Lay new ribbon. False: the head is let go and
                               the ribbon fades where it is.
         \param[in] dt         Seconds since the last call (0 = hold still).
         *********************************************************************/
        void Update(const glm::vec3& base, const glm::vec3& tip, bool emitting, float dt, const TrailRibbonSettings& settings);

        /*********************************************************************
         \brief  The ribbon as triangles, in world space. Both lists are
                 cleared first; they stay empty when there is nothing to
                 draw. Two vertices a row (base edge, tip edge).
         *********************************************************************/
        void Build(const TrailRibbonSettings& settings, std::vector<TrailVertex>& vertices, std::vector<std::uint32_t>& indices) const;

        /// Nothing left: no points at all.
        bool        Empty() const { return m_points.empty(); }
        std::size_t PointCount() const { return m_points.size(); }
        /// The head is being held on the entity (the last Update was emitting).
        bool        Following() const { return m_following; }

    private:
        struct Point {
            glm::vec3 base{ 0.0f };
            glm::vec3 tip{ 0.0f };
            float     age = 0.0f;        // seconds since it was laid
            float     distance = 0.0f;   // metres the trail had travelled when it was laid
            bool      starts = false;    // the first point of a strip: not joined to the one before
        };
        struct Row { glm::vec3 base, tip; float age, distance; };

        void BuildStrip(std::size_t first, std::size_t end, const TrailRibbonSettings& settings,
                        std::vector<TrailVertex>& vertices, std::vector<std::uint32_t>& indices) const;

        std::vector<Point>       m_points;              // oldest first
        bool                     m_following = false;   // the last point is the head, held on the entity
        float                    m_travelled = 0.0f;    // metres laid so far (the middle of the ribbon)
        mutable std::vector<Row> m_rows;                // Build's scratch, kept for its memory
        mutable std::vector<Point> m_curve;             // the same: one strip's points, those on the same spot left out
        mutable std::vector<glm::vec3> m_along;         // the same: which way the ribbon runs at each row
    };

}   // NAMESPACE CRUCIBLE
