# AnimationTests (see main.cpp): tests for the animator - Engine/src/Animation/AnimatorController,
# ModelPose and the clips' events, AnimationEvents - for the controller file,
# Engine/src/Resources/AnimatorControllerIO, for the Animator panel preview's sums,
# Editor/src/Animation/AnimatorPreviewSetup.h (header only), and for the panel's document's layers,
# Editor/src/Animation/AnimatorDocument (step 6). A program
# of its own, like ShaderGraphTests: it builds those few sources itself, because they need neither
# the engine nor a window - only glm and rapidjson. ENGINE_EXPORTS makes their ENGINE_API mean
# "defined here" instead of "imported from Engine.dll".
#
# Run it after changing anything in the animator or the controller file:
#     Build/Tools/AnimationTests/Release/AnimationTests.exe
#     Build/Tools/AnimationTests/Release/AnimationTests.exe Assets     (also every controller and clip events file in the project)
# It prints what failed and returns 1 if anything did.
add_executable(AnimationTests
    main.cpp
    ../../Engine/src/Animation/AnimatorController.cpp
    ../../Engine/src/Animation/AnimatorController.h
    ../../Engine/src/Animation/AnimationEvents.cpp
    ../../Engine/src/Animation/AnimationEvents.h
    ../../Engine/src/Animation/ModelPose.cpp
    ../../Engine/src/Animation/ModelPose.h
    ../../Engine/src/Resources/AnimatorControllerIO.cpp
    ../../Engine/src/Resources/AnimatorControllerIO.h
    ../../Editor/src/Animation/AnimatorPreviewSetup.h
    ../../Editor/src/Animation/AnimatorDocument.cpp
    ../../Editor/src/Animation/AnimatorDocument.h
)
target_include_directories(AnimationTests PRIVATE ../../Engine/src ../../Editor/src)
target_link_libraries(AnimationTests PRIVATE glm rapidjson)
target_compile_definitions(AnimationTests PRIVATE NOMINMAX ENGINE_EXPORTS)
target_compile_features(AnimationTests PRIVATE cxx_std_20)
if(MSVC)
    target_compile_options(AnimationTests PRIVATE /W4 /permissive-)
    target_link_options(AnimationTests PRIVATE /SUBSYSTEM:CONSOLE /ENTRY:mainCRTStartup)
endif()
set_target_properties(AnimationTests PROPERTIES FOLDER "Tools")
