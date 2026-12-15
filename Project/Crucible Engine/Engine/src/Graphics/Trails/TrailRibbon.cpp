/*************************************************************************
  \file       TrailRibbon.cpp
  \brief
    See TrailRibbon.h.
*************************************************************************/
#include "Graphics/Trails/TrailRibbon.h"

#include <algorithm>
#include <cmath>

namespace Crucible {

    namespace {

        constexpr float kShortestLife = 0.01f;    // seconds: a lifetime of 0 would divide by it
        constexpr float kShortestStep = 0.0005f;  // metres: a minStep of 0 would lay a point every frame
        constexpr float kSameSpot     = 1e-5f;    // metres: two points closer than this are one point

        // The curve through p1 (at t1) and p2 (at t2) that also heads towards p0 before and p3 after
        // (Catmull-Rom, by Barry and Goldman's steps). The t's say how far apart the four points
        // are; with those taken from the points' own spacing the curve neither overshoots nor
        // loops when the points are unevenly spaced - and they are: the head is anywhere from on
        // top of the last point laid to a whole frame's travel beyond it.
        glm::vec3 CurvePoint(const glm::vec3& p0, const glm::vec3& p1, const glm::vec3& p2, const glm::vec3& p3,
                             float t0, float t1, float t2, float t3, float t) {
            const glm::vec3 a1 = ((t1 - t) * p0 + (t - t0) * p1) / (t1 - t0);
            const glm::vec3 a2 = ((t2 - t) * p1 + (t - t1) * p2) / (t2 - t1);
            const glm::vec3 a3 = ((t3 - t) * p2 + (t - t2) * p3) / (t3 - t2);
            const glm::vec3 b1 = ((t2 - t) * a1 + (t - t0) * a2) / (t2 - t0);
            const glm::vec3 b2 = ((t3 - t) * a2 + (t - t1) * a3) / (t3 - t1);
            return ((t2 - t) * b1 + (t - t1) * b2) / (t2 - t1);
        }

        glm::vec3 SafeNormalize(const glm::vec3& v, const glm::vec3& fallback) {
            const float length = glm::length(v);
            return length > 1e-6f ? v / length : fallback;
        }

    }   // anonymous namespace

    glm::vec3 TrailReachTip(const glm::vec3& tip, const glm::vec3& pivot, const glm::vec3& forward, float ahead, float side) {

        if (!(ahead > 0.0f)) { return tip; }
        const glm::vec3 offset = tip - pivot;
        const glm::vec3 flat(offset.x, 0.0f, offset.z);
        const float     length = glm::length(flat);
        if (length < 1e-4f) { return tip; }   // straight above or below the pivot: no direction to push it in
        const glm::vec3 direction = flat / length;

        float reach = ahead;   // a circle
        if (side > 0.0f) {
            // A box from the pivot: `ahead` deep, `side` to each side. How far along `direction`
            // until its far face or one of its side faces is met.
            const glm::vec3 flatForward(forward.x, 0.0f, forward.z);
            if (glm::dot(flatForward, flatForward) < 1e-8f) { return tip; }
            const glm::vec3 front   = glm::normalize(flatForward);
            const glm::vec3 right   = glm::cross(front, glm::vec3(0.0f, 1.0f, 0.0f));
            const float     along   = glm::dot(direction, front);
            const float     across  = std::fabs(glm::dot(direction, right));
            if (along <= 1e-4f) { return tip; }   // pointing along the box's back edge, or behind it
            reach = ahead / along;
            if (across > 1e-4f) { reach = (std::min)(reach, side / across); }
        }
        if (reach <= length) { return tip; }
        return pivot + direction * reach + glm::vec3(0.0f, offset.y, 0.0f);

    }   // TrailReachTip()

    void TrailRibbon::Clear() {
        m_points.clear();
        m_following = false;
        m_travelled = 0.0f;
    }   // TrailRibbon::Clear()

    void TrailRibbon::Update(const glm::vec3& base, const glm::vec3& tip, bool emitting, float dt, const TrailRibbonSettings& settings) {

        const float lifetime = (std::max)(settings.lifetime, kShortestLife);
        dt = (std::max)(dt, 0.0f);

        // 1. Everything laid gets older (the head too; it is put back to 0 below while it is held).
        for (Point& point : m_points) { point.age += dt; }

        // 2. Drop what has faded out. The oldest point goes once the one joined to it has gone
        //    too (so the ribbon's last piece always runs from a faded point to one that is not),
        //    or when nothing is joined to it. Whatever is now the oldest starts its strip.
        while (!m_points.empty() && m_points.front().age >= lifetime) {
            const bool alone = m_points.size() < 2 || m_points[1].starts;
            if (!alone && m_points[1].age < lifetime) { break; }
            m_points.erase(m_points.begin());
            if (!m_points.empty()) { m_points.front().starts = true; }
        }
        if (m_points.empty()) { m_following = false; }

        //    The ribbon's end. A point past the lifetime that is still joined to a younger one is
        //    slid along towards it, to where the ribbon is exactly one lifetime old. The end then
        //    draws back smoothly behind the blade instead of a point at a time - and a blade that
        //    slows to a creep, or stops, is not left joined to wherever its last point happened
        //    to be laid (which showed as a thin line along the blade for as long as it rested).
        if (m_points.size() >= 2 && !m_points[1].starts) {
            Point&       oldest = m_points.front();
            const Point& next   = m_points[1];
            if (oldest.age > lifetime && next.age < lifetime) {
                const float keep = (lifetime - next.age) / (oldest.age - next.age);   // 1 = where it is, 0 = on the next point
                oldest.base     = glm::mix(next.base, oldest.base, keep);
                oldest.tip      = glm::mix(next.tip, oldest.tip, keep);
                oldest.distance = glm::mix(next.distance, oldest.distance, keep);
                oldest.age      = lifetime;
            }
        }

        // 3. The head.
        if (emitting) {
            const auto begin = [&]() {
                // A strip starts as two points on the same spot: one laid here, one the head.
                m_points.push_back(Point{ base, tip, 0.0f, m_travelled, true });
                m_points.push_back(Point{ base, tip, 0.0f, m_travelled, false });
                m_following = true;
            };
            if (!m_following || m_points.size() < 2) {
                begin();
            } else {
                Point& head = m_points.back();
                const float moved = (std::max)(glm::distance(base, head.base), glm::distance(tip, head.tip));
                // What counts as a jump grows with the ribbon's width: the far edge of a wide ribbon
                // (a tip pushed out to an attack's reach) covers metres in one frame of a fast swing.
                const float jump  = (std::max)(kBreakStep, 2.0f * glm::distance(base, tip));
                if (moved > jump) {
                    // A jump (a teleport, a respawn): the old ribbon stays where it was.
                    begin();
                } else if (moved > kSameSpot) {
                    // (A head that has not moved keeps ageing: a blade at rest is then no younger
                    // than the moment it stopped, and what it laid fades right up to it.)
                    m_travelled += glm::length((base + tip) - (head.base + head.tip)) * 0.5f;
                    head.base = base;
                    head.tip  = tip;
                    head.age  = 0.0f;
                    head.distance = m_travelled;
                    const Point& laid = m_points[m_points.size() - 2];
                    const float fromLaid = (std::max)(glm::distance(base, laid.base), glm::distance(tip, laid.tip));
                    if (fromLaid >= (std::max)(settings.minStep, kShortestStep)) {
                        m_points.push_back(Point{ base, tip, 0.0f, m_travelled, false });   // the head is laid; this one carries on
                    }
                }
            }
        } else {
            m_following = false;   // the head stays where it is, as the ribbon's newest point, and ages with the rest
        }

        // 4. Never more than kMaxPoints: the oldest go.
        if (m_points.size() > kMaxPoints) {
            m_points.erase(m_points.begin(), m_points.begin() + static_cast<std::ptrdiff_t>(m_points.size() - kMaxPoints));
            m_points.front().starts = true;
        }

    }   // TrailRibbon::Update()

    void TrailRibbon::Build(const TrailRibbonSettings& settings, std::vector<TrailVertex>& vertices, std::vector<std::uint32_t>& indices) const {

        vertices.clear();
        indices.clear();
        std::size_t first = 0;
        while (first < m_points.size()) {
            std::size_t end = first + 1;
            while (end < m_points.size() && !m_points[end].starts) { ++end; }
            if (end - first >= 2) { BuildStrip(first, end, settings, vertices, indices); }
            first = end;
        }

    }   // TrailRibbon::Build()

    void TrailRibbon::BuildStrip(std::size_t first, std::size_t end, const TrailRibbonSettings& settings,
                                 std::vector<TrailVertex>& vertices, std::vector<std::uint32_t>& indices) const {

        const float lifetime = (std::max)(settings.lifetime, kShortestLife);
        const int   extra    = std::clamp(settings.smoothing, 0, kMaxSmoothing);
        // The strip's points, without those that sit on the one before (the head, just laid, is
        // on the point laid; a blade at rest keeps its head on its first point).
        const auto moved = [](const Point& a, const Point& b) { return (std::max)(glm::distance(a.base, b.base), glm::distance(a.tip, b.tip)); };
        m_curve.clear();
        for (std::size_t i = first; i < end; ++i) {
            if (m_curve.empty() || moved(m_curve.back(), m_points[i]) > kSameSpot) { m_curve.push_back(m_points[i]); }
        }
        if (m_curve.size() < 2) { return; }

        // The rows: every point, and `extra` rows between it and the next on the curve through
        // the points. Past each end the curve is told to carry straight on (the end point's
        // neighbour, mirrored through it).
        const auto mirrored = [](const Point& through, const Point& other) {
            Point point = through;
            point.base = through.base * 2.0f - other.base;
            point.tip  = through.tip * 2.0f - other.tip;
            return point;
        };
        const auto spacing = [&](const Point& a, const Point& b) { return std::sqrt((std::max)(moved(a, b), kSameSpot)); };   // "centripetal"
        const std::size_t count = m_curve.size();
        m_rows.clear();
        for (std::size_t i = 0; i < count; ++i) {
            const Point& p1 = m_curve[i];
            m_rows.push_back(Row{ p1.base, p1.tip, p1.age, p1.distance });
            if (i + 1 >= count) { break; }
            if (extra == 0) { continue; }
            const Point& p2 = m_curve[i + 1];
            const Point  p0 = i > 0 ? m_curve[i - 1] : mirrored(p1, p2);
            const Point  p3 = i + 2 < count ? m_curve[i + 2] : mirrored(p2, p1);
            const float  t0 = 0.0f, t1 = t0 + spacing(p0, p1), t2 = t1 + spacing(p1, p2), t3 = t2 + spacing(p2, p3);
            for (int step = 1; step <= extra; ++step) {
                const float share = static_cast<float>(step) / static_cast<float>(extra + 1);
                const float t = glm::mix(t1, t2, share);
                m_rows.push_back(Row{ CurvePoint(p0.base, p1.base, p2.base, p3.base, t0, t1, t2, t3, t),
                                      CurvePoint(p0.tip, p1.tip, p2.tip, p3.tip, t0, t1, t2, t3, t),
                                      glm::mix(p1.age, p2.age, share), glm::mix(p1.distance, p2.distance, share) });
            }
        }
        if (m_rows.size() < 2) { return; }

        // A strip that has not gone anywhere (the blade at rest) has no surface: nothing to draw.
        float reach = 0.0f;
        for (const Row& row : m_rows) {
            reach = (std::max)(reach, (std::max)(glm::distance(row.base, m_rows.front().base), glm::distance(row.tip, m_rows.front().tip)));
        }
        if (reach < 1e-5f) { return; }

        // Which way the ribbon runs at each row: from the row before to the row after, by the
        // middle of the ribbon. Rows on the same spot (the head, just laid, sits on the point laid)
        // have no direction of their own and take their neighbour's.
        const std::size_t last = m_rows.size() - 1;
        m_along.assign(m_rows.size(), glm::vec3(0.0f));
        for (std::size_t r = 0; r <= last; ++r) {
            const Row& before = m_rows[r > 0 ? r - 1 : r];
            const Row& after  = m_rows[r < last ? r + 1 : r];
            const glm::vec3 along = (after.base + after.tip) - (before.base + before.tip);
            const float     length = glm::length(along);
            if (length > 1e-6f) { m_along[r] = along / length; }
        }
        const auto known = [](const glm::vec3& v) { return glm::dot(v, v) > 0.5f; };
        for (std::size_t r = 1; r <= last; ++r) { if (!known(m_along[r]) && known(m_along[r - 1])) { m_along[r] = m_along[r - 1]; } }
        for (std::size_t r = last; r-- > 0;)    { if (!known(m_along[r]) && known(m_along[r + 1])) { m_along[r] = m_along[r + 1]; } }

        const std::uint32_t firstVertex = static_cast<std::uint32_t>(vertices.size());
        for (std::size_t r = 0; r <= last; ++r) {
            const Row& row = m_rows[r];
            const float fade = std::clamp(1.0f - row.age / lifetime, 0.0f, 1.0f);   // 1 just laid, 0 about to go

            // The ribbon narrows towards the tip's path as it ages (tailWidth 1 = it does not).
            const float     width = glm::mix(std::clamp(settings.tailWidth, 0.0f, 1.0f), 1.0f, fade);
            const glm::vec3 base  = row.tip + (row.base - row.tip) * width;

            const glm::vec3 along   = known(m_along[r]) ? m_along[r] : glm::vec3(1.0f, 0.0f, 0.0f);
            const glm::vec3 normal  = SafeNormalize(glm::cross(along, row.tip - row.base), glm::vec3(0.0f, 1.0f, 0.0f));
            const float     u       = settings.uvLength > 0.0f ? row.distance / settings.uvLength : fade;
            const glm::vec4 colour  = glm::vec4(settings.colour, fade);

            vertices.push_back(TrailVertex{ base,    normal, glm::vec2(u, 0.0f), colour, along });
            vertices.push_back(TrailVertex{ row.tip, normal, glm::vec2(u, 1.0f), colour, along });
        }
        // Two triangles a piece, counter-clockwise seen from the side the normal points to.
        for (std::uint32_t r = 0; r < static_cast<std::uint32_t>(last); ++r) {
            const std::uint32_t a = firstVertex + r * 2, b = a + 1, c = a + 2, d = a + 3;
            indices.insert(indices.end(), { a, c, b, b, c, d });
        }

    }   // TrailRibbon::BuildStrip()

}   // NAMESPACE CRUCIBLE
