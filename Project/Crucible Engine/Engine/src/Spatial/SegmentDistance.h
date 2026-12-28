/*************************************************************************
* \file:         SegmentDistance.h
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          23 December 2026
* \version       1.0
* \brief         Is a triangle, or a box, within some distance of a line
*                segment? For "is any part of this tree near the line from the
*                camera to the player" (RenderScene::IsProxyNear).
*
* \details
*    Only a yes or no is needed, so everything works on squared distances and
*    stops at the first yes. Real-Time Collision Detection (Ericson), chapter 5.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
#pragma once

// STL
#include <algorithm>
#include <cmath>

// Crucible engine
#include "Spatial/Bounds.h"

namespace Crucible {

    /*! \brief The squared distance between two segments, a + s * d1 and c + t * d2 with s and t from 0 to 1. */
    inline float SegmentSegmentDistance2(const glm::vec3& a, const glm::vec3& d1, const glm::vec3& c, const glm::vec3& d2) {

        const glm::vec3 r = a - c;
        const float aa = glm::dot(d1, d1), ee = glm::dot(d2, d2), f = glm::dot(d2, r);
        float s = 0.0f, t = 0.0f;
        if (aa <= 1e-12f && ee <= 1e-12f) { return glm::dot(r, r); }   // two points
        if (aa <= 1e-12f) {
            t = std::clamp(f / ee, 0.0f, 1.0f);
        } else {
            const float cc = glm::dot(d1, r);
            if (ee <= 1e-12f) {
                s = std::clamp(-cc / aa, 0.0f, 1.0f);
            } else {
                const float bb = glm::dot(d1, d2), denominator = aa * ee - bb * bb;
                // Parallel segments have no single closest pair: any s will do, t makes up for it.
                if (denominator > 1e-12f) { s = std::clamp((bb * f - cc * ee) / denominator, 0.0f, 1.0f); }
                t = (bb * s + f) / ee;
                if (t < 0.0f)      { t = 0.0f; s = std::clamp(-cc / aa, 0.0f, 1.0f); }
                else if (t > 1.0f) { t = 1.0f; s = std::clamp((bb - cc) / aa, 0.0f, 1.0f); }
            }
        }
        const glm::vec3 gap = r + d1 * s - d2 * t;
        return glm::dot(gap, gap);

    }   // SegmentSegmentDistance2()

    /*! \brief Whether triangle p0 p1 p2 comes within `distance` of the segment from a to b. */
    inline bool IsTriangleNearSegment(const glm::vec3& a, const glm::vec3& b, const glm::vec3& p0, const glm::vec3& p1, const glm::vec3& p2, float distance) {

        // Most of a mesh is nowhere near: their boxes tell, for a fraction of the work below.
        const glm::vec3 low  = glm::min(a, b) - glm::vec3(distance), high = glm::max(a, b) + glm::vec3(distance);
        const glm::vec3 triangleLow = glm::min(p0, glm::min(p1, p2)), triangleHigh = glm::max(p0, glm::max(p1, p2));
        if (glm::any(glm::greaterThan(triangleLow, high)) || glm::any(glm::lessThan(triangleHigh, low))) { return false; }

        const float limit = distance * distance;
        const glm::vec3 d = b - a, e0 = p1 - p0, e1 = p2 - p1, e2 = p0 - p2;
        if (SegmentSegmentDistance2(a, d, p0, e0) <= limit || SegmentSegmentDistance2(a, d, p1, e1) <= limit ||
            SegmentSegmentDistance2(a, d, p2, e2) <= limit) { return true; }

        // Far from every edge, it can still be near the middle of a big triangle: go through it, or end above it.
        const glm::vec3 normal = glm::cross(e0, p2 - p0);
        const float normal2 = glm::dot(normal, normal);
        if (normal2 <= 1e-12f) { return false; }   // no area: its edges were all there is
        const auto inside = [&](const glm::vec3& p) {
            return glm::dot(glm::cross(e0, p - p0), normal) >= 0.0f && glm::dot(glm::cross(e1, p - p1), normal) >= 0.0f &&
                   glm::dot(glm::cross(e2, p - p2), normal) >= 0.0f;
        };
        const float sideA = glm::dot(a - p0, normal), sideB = glm::dot(b - p0, normal);
        if ((sideA <= 0.0f) != (sideB <= 0.0f) && inside(a + d * (sideA / (sideA - sideB)))) { return true; }
        // The distance from the triangle's plane is side / length(normal).
        return (sideA * sideA <= limit * normal2 && inside(a)) || (sideB * sideB <= limit * normal2 && inside(b));

    }   // IsTriangleNearSegment()

    /*! \brief Whether the segment from a to b goes through the box made bigger by `distance` (a little generous at its corners). */
    inline bool IsBoxNearSegment(const glm::vec3& a, const glm::vec3& b, const AABB& box, float distance) {

        const glm::vec3 d = b - a;
        float enter = 0.0f, leave = 1.0f;
        for (int axis = 0; axis < 3; ++axis) {
            const float low = box.min[axis] - distance - a[axis], high = box.max[axis] + distance - a[axis];
            if (std::abs(d[axis]) < 1e-8f) {
                if (low > 0.0f || high < 0.0f) { return false; }
                continue;
            }
            const float t0 = low / d[axis], t1 = high / d[axis];
            enter = std::max(enter, std::min(t0, t1));
            leave = std::min(leave, std::max(t0, t1));
            if (enter > leave) { return false; }
        }
        return true;

    }   // IsBoxNearSegment()

}   // NAMESPACE CRUCIBLE
