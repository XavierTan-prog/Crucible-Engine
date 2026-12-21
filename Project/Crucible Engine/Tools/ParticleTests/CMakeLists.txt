# ParticleTests (see main.cpp): tests for what changes over a particle's life - the curves and
# colour gradients of Engine/src/Graphics/Particles/ParticleCurves.h - and for what moves it:
# the turbulence and inherited velocity of Engine/src/Graphics/Particles/ParticleMotion.h. A
# program of its own, like TrailTests: that code is two headers and needs neither the engine nor
# a window - only glm.
#
# Run it after changing ParticleCurves.h or ParticleMotion.h:
#     Build/Tools/ParticleTests/Release/ParticleTests.exe
# It prints what failed and returns 1 if anything did.
add_executable(ParticleTests
    main.cpp
    ../../Engine/src/Graphics/Particles/ParticleCurves.h
    ../../Engine/src/Graphics/Particles/ParticleMotion.h
)
target_include_directories(ParticleTests PRIVATE ../../Engine/src)
target_link_libraries(ParticleTests PRIVATE glm)
target_compile_definitions(ParticleTests PRIVATE NOMINMAX)
if(MSVC)
    target_compile_options(ParticleTests PRIVATE /W4 /permissive-)
    target_link_options(ParticleTests PRIVATE /SUBSYSTEM:CONSOLE /ENTRY:mainCRTStartup)
endif()
set_target_properties(ParticleTests PROPERTIES FOLDER "Tools")
