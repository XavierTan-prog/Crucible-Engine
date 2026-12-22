#pragma once
/*************************************************************************
* \file:         AnimatorPreviewSetup.h
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          20 December 2026
* \brief         The Animator panel's preview (animation plan step 4b): its
*                sums, with no renderer and no ImGui, so they can be tested
*                on their own (Tools/AnimationTests).
*
* \details
*    The preview draws one model parked far from the scene (kPlace), seen by
*    a camera that turns round it. Here: where that camera is and what it
*    sees (its near and far planes), how the mouse turns, moves and zooms it,
*    the floor and the grid under the model, and which of the clip's events
*    are named at the playhead.
**************************************************************************/
#include "Animation/AnimationEvents.h"
#include <glm/glm.hpp>
#include <algorithm>
#include <cmath>
#include <vector>

namespace Crucible::AnimatorPreviewSetup {
    // Where the model is drawn: 5 km above the scene, and 1 km from the Shader Graph preview's
    // place (0, 5000, 0). No preview camera sees farther than kMaxFar, so neither preview shows
    // the other, nor the scene.
    inline constexpr glm::vec3 kPlace{ 1000.0f, 5000.0f, 0.0f };
    inline constexpr float kMaxFar = 600.0f;
    inline constexpr float kFovY = 35.0f;          // degrees
    inline constexpr float kFloorRadii = 3.0f;     // the floor reaches this many model radii from the model's middle

    // How the camera is turned round the model: Camera's yaw and pitch (degrees), a zoom (1 = the
    // whole model fills the view; smaller is closer), and how far the point looked at was moved.
    struct Orbit {
        float yaw = -62.0f;      // -90 looks down -Z, at the front of a model that faces +Z
        float pitch = -12.0f;    // a little from above
        float zoom = 1.0f;
        glm::vec3 pan{ 0.0f };
    };

    struct View {
        glm::vec3 position{ 0.0f };
        glm::vec3 forward{ 0.0f, 0.0f, -1.0f }, right{ 1.0f, 0.0f, 0.0f }, up{ 0.0f, 1.0f, 0.0f };
        float distance = 1.0f;   // from the camera to the point looked at
        float nearZ = 0.05f, farZ = 200.0f;
    };

    // The direction a camera with this yaw and pitch looks in (as Camera::Forward).
    inline glm::vec3 Forward(float yaw, float pitch) {
        const float y = glm::radians(yaw), p = glm::radians(pitch);
        return glm::normalize(glm::vec3(std::cos(y) * std::cos(p), std::sin(p), std::sin(y) * std::cos(p)));
    }

    inline float SafeRadius(float radius) { return std::isfinite(radius) && radius > 1e-4f ? radius : 1.0f; }

    // The camera round a model of this radius whose middle is `target`, for an image `aspect` wide
    // (width / height): the whole model in view at zoom 1, across and up, the floor within the far plane.
    inline View OrbitView(const glm::vec3& target, float radius, const Orbit& orbit, float aspect = 1.0f) {
        View view;
        radius = SafeRadius(radius);
        aspect = std::isfinite(aspect) && aspect > 0.0f ? std::clamp(aspect, 0.05f, 20.0f) : 1.0f;
        const float zoom = std::isfinite(orbit.zoom) ? std::clamp(orbit.zoom, 0.1f, 8.0f) : 1.0f;
        const float yaw = std::isfinite(orbit.yaw) ? orbit.yaw : -62.0f;
        const float pitch = std::isfinite(orbit.pitch) ? std::clamp(orbit.pitch, -89.0f, 89.0f) : -12.0f;
        const glm::vec3 pan = std::isfinite(orbit.pan.x) && std::isfinite(orbit.pan.y) && std::isfinite(orbit.pan.z) ? orbit.pan : glm::vec3(0.0f);
        view.forward = Forward(yaw, pitch);
        view.right = glm::normalize(glm::cross(view.forward, glm::vec3(0.0f, 1.0f, 0.0f)));
        view.up = glm::normalize(glm::cross(view.right, view.forward));
        // The narrower of the two angles of view decides: a tall, thin preview still shows all of the model.
        const float halfUp = glm::radians(kFovY * 0.5f);
        const float half = std::min(halfUp, std::atan(std::tan(halfUp) * aspect));
        view.distance = radius / std::sin(half) * 1.05f * zoom;
        view.position = target + pan - view.forward * view.distance;
        view.nearZ = std::clamp(view.distance * 0.02f, 0.0005f, 1.0f);
        view.farZ = std::clamp((view.distance + glm::length(pan) + radius * (kFloorRadii * 1.5f)) * 1.5f, 20.0f, kMaxFar);
        return view;
    }

    // Mouse: a drag of (dx, dy) pixels turns the camera (as the Shader Graph preview does); the
    // wheel zooms; a right or middle drag moves the point looked at with the mouse.
    inline void Turn(Orbit& orbit, float dx, float dy) {
        if (!std::isfinite(dx) || !std::isfinite(dy)) return;
        orbit.yaw = std::fmod(orbit.yaw + dx * 0.5f, 360.0f);
        orbit.pitch = std::clamp(orbit.pitch - dy * 0.5f, -85.0f, 85.0f);
    }
    inline void ZoomBy(Orbit& orbit, float wheel) {
        if (!std::isfinite(wheel)) return;
        orbit.zoom = std::clamp(orbit.zoom * std::pow(0.88f, wheel), 0.15f, 6.0f);
    }
    inline glm::vec3 PanBy(const View& view, float dx, float dy, float imageHeight) {
        if (!(imageHeight > 0.0f) || !std::isfinite(dx) || !std::isfinite(dy)) return glm::vec3(0.0f);
        const float perPixel = 2.0f * view.distance * std::tan(glm::radians(kFovY * 0.5f)) / imageHeight;
        return (view.up * dy - view.right * dx) * perPixel;
    }

    // What is drawn, as the middle of its box and the radius of the sphere round that box.
    struct Framing {
        glm::vec3 target{ 0.0f };
        float radius = 1.0f;
        bool valid = false;
    };
    inline Framing FrameBox(const glm::vec3& low, const glm::vec3& high) {
        Framing framing;
        for (int i = 0; i < 3; ++i)
            if (!std::isfinite(low[i]) || !std::isfinite(high[i]) || low[i] > high[i]) return framing;
        framing.target = (low + high) * 0.5f;
        framing.radius = std::max(glm::length(high - low) * 0.5f, 0.01f);
        framing.valid = std::isfinite(framing.radius);
        return framing;
    }

    // The floor: the renderer's built-in Plane (1 x 1 on XZ, facing +Y) under the model's middle, at
    // the model's ground (its y = 0), kFloorRadii radii each way.
    inline glm::mat4 FloorPlacement(const glm::vec3& target, float groundY, float radius) {
        const float side = SafeRadius(radius) * kFloorRadii * 2.0f;
        glm::mat4 m(1.0f);
        m[0][0] = side;
        m[2][2] = side;
        m[3] = glm::vec4(target.x, groundY, target.z, 1.0f);
        return m;
    }
    // The grid's cells: a round size (1, 2 or 5 times a power of ten) of at least a quarter of the
    // model's radius, and enough of them to cover the floor.
    inline float GridSpacing(float radius) {
        const float want = SafeRadius(radius) * 0.25f;
        const float power = std::pow(10.0f, std::floor(std::log10(want)));
        for (const float step : { 1.0f, 2.0f, 5.0f })
            if (power * step >= want * 0.999f) return power * step;
        return power * 10.0f;
    }
    inline int GridHalfCells(float radius, float spacing) {
        if (!(spacing > 0.0f)) return 1;
        return std::clamp(static_cast<int>(std::ceil(SafeRadius(radius) * kFloorRadii / spacing)), 1, 200);
    }

    // The clip's events named at the playhead `time` (seconds into the clip): a moment from when the
    // playhead reaches it for `hold` seconds (fading), a window while the playhead is in it. The
    // playhead and the events both snap to frames, so a frame's events are named on that frame.
    struct ShownEvent {
        size_t index = 0;   // into the clip's events
        float alpha = 1.0f;
    };
    inline std::vector<ShownEvent> EventsAtPlayhead(const std::vector<AnimationClipEvent>& events, float time, float hold = 0.4f) {
        std::vector<ShownEvent> shown;
        if (!std::isfinite(time) || !(hold > 0.0f)) return shown;
        constexpr float slack = 1e-4f;   // a time written as frame / fps, against the playhead's frame / fps
        for (size_t i = 0; i < events.size(); ++i) {
            const AnimationClipEvent& e = events[i];
            if (!std::isfinite(e.time)) continue;
            if (e.IsWindow()) {
                if (time >= e.time - slack && time <= e.time + e.duration + slack) shown.push_back({ i, 1.0f });
            } else if (time >= e.time - slack && time - e.time <= hold) {
                shown.push_back({ i, 1.0f - std::max(0.0f, time - e.time) / hold * 0.75f });
            }
        }
        return shown;
    }
}
