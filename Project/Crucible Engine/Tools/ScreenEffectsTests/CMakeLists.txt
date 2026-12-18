# ScreenEffectsTests (see main.cpp): tests for the player's own screen effects
# (Engine/src/Graphics/ScreenEffects) - layers, flashes, fades and how they combine.
# A program of its own, like ShaderGraphTests: it builds that one source itself, because it
# needs neither the renderer nor a window - only glm.
#
# Run it after changing Engine/src/Graphics/ScreenEffects.h or .cpp:
#     Build/Tools/ScreenEffectsTests/Debug/ScreenEffectsTests.exe
# It prints what failed and returns 1 if anything did.
add_executable(ScreenEffectsTests
    main.cpp
    ../../Engine/src/Graphics/ScreenEffects.cpp
    ../../Engine/src/Graphics/ScreenEffects.h
)
target_include_directories(ScreenEffectsTests PRIVATE ../../Engine/src)
target_link_libraries(ScreenEffectsTests PRIVATE glm)
# ENGINE_EXPORTS: the source is compiled into this program, not imported from Engine.dll, so its
# ENGINE_API functions must be declared the way the DLL itself declares them (EngineExport.h).
target_compile_definitions(ScreenEffectsTests PRIVATE NOMINMAX ENGINE_EXPORTS)
if(MSVC)
    target_compile_options(ScreenEffectsTests PRIVATE /W4 /permissive-)
    target_link_options(ScreenEffectsTests PRIVATE /SUBSYSTEM:CONSOLE /ENTRY:mainCRTStartup)
endif()
set_target_properties(ScreenEffectsTests PROPERTIES FOLDER "Tools")
