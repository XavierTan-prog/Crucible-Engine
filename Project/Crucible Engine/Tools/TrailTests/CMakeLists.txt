# TrailTests (see main.cpp): tests for the ribbon a Trail leaves behind a moving entity
# (Engine/src/Graphics/Trails/TrailRibbon) and for a Beam's strip
# (Engine/src/Graphics/Beams/BeamStrip). A program of its own, like ScreenEffectsTests:
# that code needs neither the engine nor a window - only glm.
#
# Run it after changing TrailRibbon or BeamStrip:
#     Build/Tools/TrailTests/Release/TrailTests.exe
# It prints what failed and returns 1 if anything did.
add_executable(TrailTests
    main.cpp
    ../../Engine/src/Graphics/Trails/TrailRibbon.cpp
    ../../Engine/src/Graphics/Trails/TrailRibbon.h
    ../../Engine/src/Graphics/Beams/BeamStrip.cpp
    ../../Engine/src/Graphics/Beams/BeamStrip.h
)
target_include_directories(TrailTests PRIVATE ../../Engine/src)
target_link_libraries(TrailTests PRIVATE glm)
target_compile_definitions(TrailTests PRIVATE NOMINMAX)
if(MSVC)
    target_compile_options(TrailTests PRIVATE /W4 /permissive-)
    target_link_options(TrailTests PRIVATE /SUBSYSTEM:CONSOLE /ENTRY:mainCRTStartup)
endif()
set_target_properties(TrailTests PROPERTIES FOLDER "Tools")
