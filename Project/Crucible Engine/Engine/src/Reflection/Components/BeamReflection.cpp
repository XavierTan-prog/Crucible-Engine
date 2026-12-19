/*************************************************************************
  \file       BeamReflection.cpp
  \brief
    RTTR registration for Beam.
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

    rttr::registration::class_<Beam>("Beam")
        .constructor<>()
        .property("on",            &Beam::on)
        // Shape
        .property("start",         &Beam::start)
        .property("end",           &Beam::end)
        .property("width",         &Beam::width)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ 0.01f, 5.0f }))
        .property("endWidth",      &Beam::endWidth)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ 0.0f, 4.0f }))
        .property("segments",      &Beam::segments)
        // Look
        .property("uvLength",      &Beam::uvLength)
            (rttr::metadata(MetaDataTypes::SLIDER, Math::vec2{ 0.0f, 10.0f }))
        .property("colour",        &Beam::colour)
            (rttr::metadata(MetaDataTypes::COLOUR, true))
        .property("materialAsset", &Beam::materialAsset)
            (rttr::metadata(MetaDataTypes::ASSET_REF, ResourceKind::Material));
}
