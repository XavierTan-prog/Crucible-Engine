#include "Reflection/ReflectionRegistration.h"
#include "ECS/Components/Components.h"
#include "Resources/ResourceManager.h"

RTTR_REGISTRATION {
    using namespace Crucible;
    rttr::registration::class_<AnimatedModel>("AnimatedModel")
        .constructor<>()
        .property("controllerAsset", &AnimatedModel::controllerAsset)(rttr::metadata(MetaDataTypes::NOT_ON_IMGUI, true))
        .property("clip", &AnimatedModel::clip)(rttr::metadata(MetaDataTypes::NOT_ON_IMGUI, true))
        .property("speed", &AnimatedModel::speed)
        .property("loop", &AnimatedModel::loop)(rttr::metadata(MetaDataTypes::NOT_ON_IMGUI, true))
        .property("previewInEditor", &AnimatedModel::previewInEditor)
        .property("playOnStart", &AnimatedModel::playOnStart)
        // Foot planting (animation plan step 7d)
        .property("footPlanting", &AnimatedModel::footPlanting)
            (rttr::metadata(MetaDataTypes::TOOLTIP, std::string("Hold the feet on the ground while the animation has them down, so they do not slide,\nand lengthen the stride when the body moves faster than the clip's feet.")))
        .property("footLegs", &AnimatedModel::footLegs)
            (rttr::metadata(MetaDataTypes::TOOLTIP, std::string("Each leg's upper and lower bone, as Upper/Lower, legs separated by commas:\nLegUpper.L/LegLower.L, LegUpper.R/LegLower.R. The foot is found from the lower bone's mesh.")))
        .property("footPelvis", &AnimatedModel::footPelvis)
            (rttr::metadata(MetaDataTypes::TOOLTIP, std::string("Optional: the bone that sinks so held feet stay in reach (e.g. Hips). Empty = none.")))
        .property("footGroundProbe", &AnimatedModel::footGroundProbe)
            (rttr::metadata(MetaDataTypes::TOOLTIP, std::string("In Play, look for the ground under each foot so feet sit on steps and slopes.")))
        .property("footPlantHeight", &AnimatedModel::footPlantHeight)
            (rttr::metadata(MetaDataTypes::TOOLTIP, std::string("Model units above the model's ground below which an animated foot counts as down.")))
        .property("footMaxStride", &AnimatedModel::footMaxStride)
            (rttr::metadata(MetaDataTypes::TOOLTIP, std::string("The stride may lengthen up to this many times the clip's. Faster than about 1.6 x this, planting stops (a dash).")))
        .property("footMaxPelvisDrop", &AnimatedModel::footMaxPelvisDrop)
            (rttr::metadata(MetaDataTypes::TOOLTIP, std::string("Model units the pelvis may sink to keep held feet in reach. 0 = never.")))
        .property("strideMaxCadence", &AnimatedModel::strideMaxCadence)
            (rttr::metadata(MetaDataTypes::TOOLTIP, std::string("Stride matching: this character's steps play at most this many times their clip's own rate,\nwhatever the controller allows (0 = the controller's range). Faster than that, the feet glide.")))
        .property("strideBeforeCadence", &AnimatedModel::strideBeforeCadence)
            (rttr::metadata(MetaDataTypes::TOOLTIP, std::string("Stride matching: the steps widen up to this many times the clip's (foot planting makes the\nwider step) before the pace rises. 1 = the pace follows the speed straight away. Keep it at or below footMaxStride.")));
}
