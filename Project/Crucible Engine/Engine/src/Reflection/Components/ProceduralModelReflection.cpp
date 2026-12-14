/*!************************************************************************
  \file     ProceduralModelReflection.cpp
  \author   Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
  \date     8 December 2026
  \version  1.0
  \brief
    RTTR registration of ProceduralModel (ProcGen/ProcGenComponents.h):
    what the Inspector shows and what scene files save.
  \details
    The registered names are a file format: renaming one breaks every
    scene saved with the old name. One RTTR_REGISTRATION block per .cpp,
    never in a header (see CameraOrbitReflection.cpp for why).
  \par AI assistance
    Drafted with Claude (Anthropic) to the author's design; reviewed and
    tested by the author.
  \history
    - 1.0 (8 December 2026): First version.
  \copyright
    Copyright (C) 2026 DigiPen Institute of Technology.
*************************************************************************/

#include "Reflection/ReflectionRegistration.h"
#include "ProcGen/ProcGenComponents.h"
#include "Resources/ResourceManager.h"   // ResourceKind::TreeRecipe

RTTR_REGISTRATION
{
    using namespace Crucible;

    rttr::registration::class_<ProceduralModel>("ProceduralModel")
        .constructor<>()
        .property("recipe",      &ProceduralModel::recipeAsset)
            (rttr::metadata(MetaDataTypes::ASSET_REF, ResourceKind::TreeRecipe))
        .property("seed",        &ProceduralModel::seed)
        .property("fitCollider", &ProceduralModel::fitCollider)
    ;
}
