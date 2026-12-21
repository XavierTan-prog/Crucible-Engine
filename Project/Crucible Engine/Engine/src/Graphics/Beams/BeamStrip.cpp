/*************************************************************************
  \file       BeamStrip.cpp
  \brief
    See BeamStrip.h.
*************************************************************************/
#include "Graphics/Beams/BeamStrip.h"

#include <algorithm>
#include <cmath>

namespace Crucible {

    namespace {
        constexpr float kShortest = 1e-4f;   // metres: a beam shorter, or narrower, than this is not drawn
    }

    void BuildBeamStrip(float length, const BeamStripSettings& settings, std::vector<BeamVertex>& vertices, std::vector<std::uint32_t>& indices) {

        vertices.clear();
        indices.clear();
        if (!std::isfinite(length) || !std::isfinite(settings.width) || !(length > kShortest) || !(settings.width > kShortest)) { return; }

        const int   segments  = std::clamp(settings.segments, 1, kBeamMaxSegments);
        const float endShare  = std::isfinite(settings.endWidth) ? (std::max)(settings.endWidth, 0.0f) : 1.0f;
        const float halfStart = settings.width * 0.5f;
        const float halfEnd   = halfStart * endShare;
        const float perMetre  = (std::isfinite(settings.uvLength) && settings.uvLength > kShortest) ? 1.0f / settings.uvLength : 1.0f / length;
        const glm::vec4 colour(glm::max(settings.colour, glm::vec3(0.0f)), 1.0f);

        const bool  soft      = settings.softEdges;
        const float alpha     = std::isfinite(settings.alpha) ? std::clamp(settings.alpha, 0.0f, 1.0f) : 1.0f;
        const std::uint32_t across = soft ? 3u : 2u;   // vertices to a row

        vertices.reserve(static_cast<size_t>(segments + 1) * across + 2);
        for (int row = 0; row <= segments; ++row) {
            const float along = static_cast<float>(row) / static_cast<float>(segments);   // 0 at the start, 1 at the end
            const float z     = length * along;
            const float half  = halfStart + (halfEnd - halfStart) * along;
            const float u     = z * perMetre;
            BeamVertex vertex;
            vertex.colour   = glm::vec4(glm::vec3(colour), soft ? 0.0f : alpha);   // soft: nothing at the edges
            vertex.position = glm::vec3(-half, 0.0f, z);
            vertex.uv       = glm::vec2(u, 0.0f);
            vertices.push_back(vertex);
            if (soft) {
                BeamVertex middle;
                middle.colour   = glm::vec4(glm::vec3(colour), alpha);
                middle.position = glm::vec3(0.0f, 0.0f, z);
                middle.uv       = glm::vec2(u, 0.5f);
                vertices.push_back(middle);
            }
            vertex.position = glm::vec3(half, 0.0f, z);
            vertex.uv       = glm::vec2(u, 1.0f);
            vertices.push_back(vertex);
        }

        // Two triangles for each piece between two columns, counter-clockwise seen from +Y (the side the camera is on).
        indices.reserve(static_cast<size_t>(segments) * 6 * (across - 1));
        for (int row = 0; row < segments; ++row) {
            for (std::uint32_t column = 0; column + 1 < across; ++column) {
                const std::uint32_t a = static_cast<std::uint32_t>(row) * across + column;   // this row: a towards -X, a + 1 towards +X
                const std::uint32_t b = a + across;                                           // the next row, the same columns: b, b + 1
                indices.insert(indices.end(), { a, b, a + 1,  a + 1, b, b + 1 });
            }
        }

        // The two that widen the bounds (see the header): in no triangle, so never drawn.
        const float deep = (std::max)(halfStart, halfEnd);
        BeamVertex extent;
        extent.colour   = colour;
        extent.position = glm::vec3(0.0f, deep, 0.0f);
        vertices.push_back(extent);
        extent.position = glm::vec3(0.0f, -deep, length);
        extent.uv       = glm::vec2(length * perMetre, 0.5f);
        vertices.push_back(extent);

    }   // BuildBeamStrip()

    bool BeamShotLook(float age, float seconds, float width, float endWidth, const glm::vec3& colour, float brightness, BeamStripSettings& settings) {

        if (!std::isfinite(age) || !std::isfinite(seconds) || !(seconds > 0.0f) || age < 0.0f || age >= seconds) { return false; }
        if (!std::isfinite(width) || !std::isfinite(brightness)) { return false; }
        const float left = 1.0f - age / seconds;          // 1 at the shot, 0 when it has gone
        settings = BeamStripSettings{};
        settings.softEdges = true;
        settings.segments  = 1;
        settings.endWidth  = endWidth;
        settings.width     = width * (0.35f + 0.65f * left);                                   // thins to about a third
        settings.colour    = glm::max(colour, glm::vec3(0.0f)) * ((std::max)(brightness, 0.0f) * left * left);   // dies fast at first
        settings.alpha     = 1.0f;
        return true;

    }   // BeamShotLook()

    bool BeamPlacement(const glm::vec3& start, const glm::vec3& end, glm::mat4& model, float& length) {

        const glm::vec3 line = end - start;
        const float     distance = glm::length(line);
        if (!std::isfinite(distance) || !(distance > kShortest)
            || !std::isfinite(start.x) || !std::isfinite(start.y) || !std::isfinite(start.z)) { return false; }

        const glm::vec3 z = line / distance;
        // Y as near to straight up as it can be; for a beam that itself points up or down, towards world Z.
        const glm::vec3 up = std::fabs(z.y) < 0.999f ? glm::vec3(0.0f, 1.0f, 0.0f) : glm::vec3(0.0f, 0.0f, 1.0f);
        const glm::vec3 x  = glm::normalize(glm::cross(up, z));
        const glm::vec3 y  = glm::cross(z, x);
        model  = glm::mat4(glm::vec4(x, 0.0f), glm::vec4(y, 0.0f), glm::vec4(z, 0.0f), glm::vec4(start, 1.0f));
        length = distance;
        return true;

    }   // BeamPlacement()

}   // NAMESPACE CRUCIBLE
