/*************************************************************************
  \file       BeamStrip.h
  \brief
    The geometry of a beam: a flat strip from one point towards another,
    built so that the vertex shaders can turn it to face whoever is looking
    (Renderer::SubmitFacingCamera). The Beam component's shape
    (Components.h); BeamSystem draws it.
  \details
    Only glm: no engine, no renderer, so Tools/TrailTests can test it.

    THE STRIP is built in a space of its own: along +Z from 0 to the beam's
    length in metres, its width along X (half to each side of the Z axis),
    its normals along +Y. BeamPlacement gives the matrix that puts that
    space on the beam: Z from the start towards the end. The shaders then
    turn it about Z until Y points at the camera, so what is seen is always
    the strip's full width.

    WHAT A GRAPH IS GIVEN (through the mesh's vertices):
      - UV: u along the beam, 0 at the start and 1 at the end (uvLength 0);
        or with uvLength above 0 the metres from the start divided by it,
        so a pattern keeps its size however long the beam is.
        v across it: 0 on one edge, 1 on the other, 0.5 down the middle.
      - Vertex colour: the beam's colour. Vertex alpha: 1.
      - Normal: towards the camera. Tangent: along the beam, towards its end.

    SOFT EDGES (BeamStripSettings::softEdges). The strip gets a third row of
    vertices down its middle, and its vertex alpha is 0 along both edges and
    `alpha` down the middle: with the built-in material that is a line with
    a bright core and nothing at its edges, with no material to make. A
    shot's streak (C# Beam.Shoot) is drawn this way; BeamShotLook says how
    wide and how bright it is at each moment of its short life.

    THE LAST TWO VERTICES belong to no triangle. They stand off the strip
    along Y by its half width, so that the mesh's bounds are as deep as
    they are wide: culling uses the strip as it was given, before it is
    turned.
*************************************************************************/
#pragma once

#include <glm/glm.hpp>

#include <cstdint>
#include <vector>

namespace Crucible {

    /// One corner of the strip, as the engine's Vertex wants it (BeamSystem copies them across).
    struct BeamVertex {
        glm::vec3 position{ 0.0f };
        glm::vec3 normal{ 0.0f, 1.0f, 0.0f };
        glm::vec2 uv{ 0.0f };
        glm::vec4 colour{ 1.0f };
        glm::vec3 tangent{ 0.0f, 0.0f, 1.0f };
    };

    /// The Beam component's shape and look (Components.h says what each is for).
    struct BeamStripSettings {
        float     width    = 0.3f;    // metres across, at the start
        float     endWidth = 1.0f;    // the far end's width as a share of `width`: 0 = it closes to a point
        int       segments = 8;       // pieces along the beam
        float     uvLength = 0.0f;    // 0 = u runs 0..1 along the beam; above 0 = metres for one repeat
        glm::vec3 colour{ 1.0f };     // linear; may be brighter than 1 (it then blooms)
        bool      softEdges = false;  // a row down the middle: vertex alpha 0 on both edges, `alpha` down the middle
        float     alpha    = 1.0f;    // the vertex alpha (down the middle, with softEdges; everywhere without)
    };

    inline constexpr int kBeamMaxSegments = 64;

    /*************************************************************************
     \brief
        Builds the strip of a beam `length` metres long (see the file's
        notes for the space it is built in).
     \param[out] vertices  Replaced. Two to a row (three with softEdges:
                           edge, middle, edge), then the two that only
                           widen the bounds.
     \param[out] indices   Replaced. Triangles that face +Y.
     \details
        Nothing is built (both come back empty) for a beam with no length
        or no width, or when either is not a number.
     *************************************************************************/
    void BuildBeamStrip(float length, const BeamStripSettings& settings, std::vector<BeamVertex>& vertices, std::vector<std::uint32_t>& indices);

    /*************************************************************************
     \brief
        Where the strip goes: the matrix that puts BuildBeamStrip's space on
        the line from `start` to `end`, and that line's length.
     \return  false (and nothing written) when the two points are the same
              or either is not a number.
     \details
        The matrix has unit axes: Z runs from start towards end, and X and Y
        are square to it (Y as near to straight up as it can be). It is the
        Z axis and the position that matter; the shaders choose X and Y
        again for each camera.
     *************************************************************************/
    bool BeamPlacement(const glm::vec3& start, const glm::vec3& end, glm::mat4& model, float& length);

    /*************************************************************************
     \brief
        How a shot's streak looks `age` seconds after it was fired: widest
        and brightest at the shot, then thinning and dying away over
        `seconds`, fast at first (C# Beam.Shoot; BeamSystem draws it).
     \param[in]  colour      The shot's colour, linear.
     \param[in]  brightness  How many times brighter than the colour it is
                             at the moment of the shot (above 1 it blooms).
     \param[out] settings    The strip to build for this moment: soft
                             edges, its width and its colour.
     \return  false when the streak has gone (age at or past `seconds`, or
              a number that is not one): draw nothing.
     *************************************************************************/
    bool BeamShotLook(float age, float seconds, float width, float endWidth, const glm::vec3& colour, float brightness, BeamStripSettings& settings);

}   // NAMESPACE CRUCIBLE
