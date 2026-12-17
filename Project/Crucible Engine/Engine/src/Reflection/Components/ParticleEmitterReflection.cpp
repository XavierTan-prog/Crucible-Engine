/*************************************************************************
  \file       ParticleEmitterReflection.cpp
  \brief
    RTTR registration for ParticleEmitter and its three enums.
  \details
    One RTTR_REGISTRATION block per .cpp - see SkyboxReflection.cpp for the
    rules. Property names are scene-file JSON keys: treat them as a file
    format, not as code. Enums are registered by name so the scene file
    stores "Additive", not 0.
  \dependencies
    Reflection/ReflectionRegistration.h, ECS/Components/Components.h, Resources/ResourceManager.h
*************************************************************************/

#include "Reflection/ReflectionRegistration.h"
#include "ECS/Components/Components.h"
#include "Resources/ResourceManager.h"   // ResourceKind, for ASSET_REF metadata

#include <string>
#include <vector>

RTTR_REGISTRATION
{
    using namespace Crucible;

    rttr::registration::enumeration<ParticleShape>("ParticleShape")
    (
        rttr::value("Point",  ParticleShape::Point),
        rttr::value("Sphere", ParticleShape::Sphere),
        rttr::value("Box",    ParticleShape::Box),
        rttr::value("Circle", ParticleShape::Circle),
        rttr::value("Cone",   ParticleShape::Cone)
    );

    rttr::registration::enumeration<ParticleBlend>("ParticleBlend")
    (
        rttr::value("Additive", ParticleBlend::Additive),
        rttr::value("Alpha",    ParticleBlend::Alpha)
    );

    rttr::registration::enumeration<ParticleSubEmitter>("ParticleSubEmitter")
    (
        rttr::value("Off",   ParticleSubEmitter::Off),
        rttr::value("Trail", ParticleSubEmitter::Trail),
        rttr::value("Death", ParticleSubEmitter::Death)
    );

    rttr::registration::class_<ParticleEmitter>("ParticleEmitter")
        .constructor<>()
        .property("playing",        &ParticleEmitter::playing)
        .property("loop",           &ParticleEmitter::loop)
        .property("duration",       &ParticleEmitter::duration)
        .property("rate",           &ParticleEmitter::rate)
        .property("burstCount",     &ParticleEmitter::burstCount)
        .property("maxParticles",   &ParticleEmitter::maxParticles)
        .property("subEmitter",     &ParticleEmitter::subEmitter)
        .property("shape",          &ParticleEmitter::shape)
        .property("shapeRadius",    &ParticleEmitter::shapeRadius)
        .property("boxExtents",     &ParticleEmitter::boxExtents)
        .property("spreadDeg",      &ParticleEmitter::spreadDeg)
        .property("coneAngleDeg",   &ParticleEmitter::coneAngleDeg)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ -90.0f, 90.0f }))
        .property("coneLength",     &ParticleEmitter::coneLength)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ 0.05f, 10.0f }))
        .property("worldSpace",     &ParticleEmitter::worldSpace)
        .property("lifetimeMin",    &ParticleEmitter::lifetimeMin)
        .property("lifetimeMax",    &ParticleEmitter::lifetimeMax)
        .property("speedMin",       &ParticleEmitter::speedMin)
        .property("speedMax",       &ParticleEmitter::speedMax)
        .property("sizeMin",        &ParticleEmitter::sizeMin)
        .property("sizeMax",        &ParticleEmitter::sizeMax)
        .property("endSizeScale",   &ParticleEmitter::endSizeScale)
        .property("sizeOverLife",   &ParticleEmitter::sizeOverLife)
            (rttr::metadata(MetaDataTypes::CURVE, Math::vec4{ 0.0f, 2.0f, 1.0f, 1.0f }),
             rttr::metadata(MetaDataTypes::TOOLTIP, std::string("Size over the particle's life, in times its starting size.\nWhile it has keys, endSizeScale is not used.")))
        .property("gravityScale",   &ParticleEmitter::gravityScale)
        .property("drag",           &ParticleEmitter::drag)
        .property("spinDeg",        &ParticleEmitter::spinDeg)
        .property("alignToVelocity", &ParticleEmitter::alignToVelocity)
        .property("stretch",        &ParticleEmitter::stretch)
        .property("turbulence",      &ParticleEmitter::turbulence)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ 0.0f, 10.0f }))
        .property("turbulenceScale", &ParticleEmitter::turbulenceScale)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ 0.1f, 10.0f }))
        .property("turbulenceSpeed", &ParticleEmitter::turbulenceSpeed)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ 0.0f, 3.0f }))
        .property("inheritVelocity", &ParticleEmitter::inheritVelocity)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ 0.0f, 1.0f }))
        .property("colourStart",    &ParticleEmitter::colourStart)
            (rttr::metadata(MetaDataTypes::COLOUR, true))
        .property("colourEnd",      &ParticleEmitter::colourEnd)
            (rttr::metadata(MetaDataTypes::COLOUR, true))
        .property("colourOverLife", &ParticleEmitter::colourOverLife)
            (rttr::metadata(MetaDataTypes::GRADIENT, true),
             rttr::metadata(MetaDataTypes::TOOLTIP, std::string("Colour over the particle's life.\nWhile it has keys, colourStart and colourEnd are not used.")))
        .property("alphaStart",     &ParticleEmitter::alphaStart)
        .property("alphaEnd",       &ParticleEmitter::alphaEnd)
        .property("alphaOverLife",  &ParticleEmitter::alphaOverLife)
            (rttr::metadata(MetaDataTypes::CURVE, Math::vec4{ 0.0f, 1.0f, 1.0f, 0.0f }),
             rttr::metadata(MetaDataTypes::TOOLTIP, std::string("Opacity over the particle's life.\nWhile it has keys, alphaStart and alphaEnd are not used.")))
        .property("brightness",     &ParticleEmitter::brightness)
        .property("blend",          &ParticleEmitter::blend)
        .property("textureAsset",   &ParticleEmitter::textureAsset)
            (rttr::metadata(MetaDataTypes::ASSET_REF, ResourceKind::Texture))
        .property("materialAsset",  &ParticleEmitter::materialAsset)
            (rttr::metadata(MetaDataTypes::ASSET_REF, ResourceKind::Material),
             rttr::metadata(MetaDataTypes::TOOLTIP, std::string("A material made from a shader graph: each particle is drawn with its surface instead of the texture.\nThe graph's Particle nodes tell it about the particle. Colour, alpha, brightness, blend and soft distance still apply;\nthe texture and the flipbook are not used. None = the texture, or a soft round dot.")))
        .property("meshAsset",      &ParticleEmitter::meshAsset)
            (rttr::metadata(MetaDataTypes::ASSET_REF, ResourceKind::Mesh),
             rttr::metadata(MetaDataTypes::TOOLTIP, std::string("A mesh: each particle is that mesh (rubble, a shard, a spike) instead of a square. Drawn by the particle pass: not lit, no shadow,\nin the particle's colour. It tumbles by Spin Deg, or with Align To Velocity flies with its own +Y first. Blend Alpha = solid pieces, Additive = glowing.\nThe texture, the Material, Soft Distance and Stretch are not used with a mesh.")))
        .property("meshScale",      &ParticleEmitter::meshScale)
        .property("flipbookCols",   &ParticleEmitter::flipbookCols)
        .property("flipbookRows",   &ParticleEmitter::flipbookRows)
        .property("softDistance",   &ParticleEmitter::softDistance)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ 0.0f, 5.0f }))
        .property("emitLight",      &ParticleEmitter::emitLight)
        .property("lightColour",    &ParticleEmitter::lightColour)
            (rttr::metadata(MetaDataTypes::COLOUR, true))
        .property("lightIntensity", &ParticleEmitter::lightIntensity)
        .property("lightRange",     &ParticleEmitter::lightRange)
        .property("seed",           &ParticleEmitter::seed)
    ;
}
