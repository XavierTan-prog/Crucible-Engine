/*************************************************************************
  \file       TrailReflection.cpp
  \brief
    RTTR registration for Trail.
  \details
    One RTTR_REGISTRATION block per .cpp - see SkyboxReflection.cpp for the
    rules. Property names are scene-file JSON keys: treat them as a file
    format, not as code. Registered in the order the Inspector shows them.
  \dependencies
    Reflection/ReflectionRegistration.h, ECS/Components/Components.h, Resources/ResourceManager.h
*************************************************************************/
#include "Reflection/ReflectionRegistration.h"
#include "ECS/Components/Components.h"
#include "Resources/ResourceManager.h"   // ResourceKind, for ASSET_REF metadata

RTTR_REGISTRATION
{
    using namespace Crucible;

    rttr::registration::class_<Trail>("Trail")
        .constructor<>()
        .property("emitting",      &Trail::emitting)
        // Shape
        .property("base",          &Trail::base)
        .property("tip",           &Trail::tip)
        .property("lifetime",      &Trail::lifetime)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ 0.05f, 3.0f }))
        .property("minStep",       &Trail::minStep)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ 0.005f, 0.5f }))
        .property("smoothing",     &Trail::smoothing)
        .property("tailWidth",     &Trail::tailWidth)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ 0.0f, 1.0f }))
        // Look
        .property("uvLength",      &Trail::uvLength)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ 0.0f, 10.0f }))
        .property("colour",        &Trail::colour)
            (rttr::metadata(MetaDataTypes::COLOUR, true))
        .property("materialAsset", &Trail::materialAsset)
            (rttr::metadata(MetaDataTypes::ASSET_REF, ResourceKind::Material));
}
