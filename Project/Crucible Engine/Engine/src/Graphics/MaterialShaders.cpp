/*************************************************************************
  \file       MaterialShaders.cpp
  \brief
    See MaterialShaders.h.
*************************************************************************/
#include "Graphics/MaterialShaders.h"

#include "Graphics/Vulkan/DeferredDestroy.h"
#include "Graphics/Vulkan/VulkanShader.h"
#include "Diagnostics/Logger.h"

#include <algorithm>
#include <exception>
#include <stdexcept>
#include <utility>

namespace Crucible {

    namespace {

        // SPIR-V, as far as CheckCode needs it (see the SPIR-V specification, "Binary Form").
        constexpr uint32_t kSpirvMagic       = 0x07230203u;
        constexpr size_t   kSpirvHeaderWords = 5;
        constexpr uint32_t kOpEntryPoint     = 15;   // execution model, entry point id, name, interface ids...
        constexpr uint32_t kOpFunction       = 54;   // entry points are all declared before the first function
        constexpr uint32_t kOpDecorate       = 71;   // target id, decoration, its numbers...; also before the first function
        constexpr uint32_t kDecorationBinding       = 33;
        constexpr uint32_t kDecorationDescriptorSet = 34;
        constexpr uint32_t kSpirv14          = 0x00010400u;   // from this version an entry point lists every global it uses
        constexpr uint32_t kModelVertex      = 0;
        constexpr uint32_t kModelFragment    = 4;

        // A SPIR-V literal string: UTF-8, nul-terminated, packed four bytes to a word (low byte first).
        std::string LiteralString(std::span<const uint32_t> words) {
            std::string text;
            for (const uint32_t word : words) {
                for (uint32_t shift = 0; shift < 32; shift += 8) {
                    const char c = static_cast<char>((word >> shift) & 0xFFu);
                    if (c == '\0') { return text; }
                    text.push_back(c);
                }
            }
            return text;
        }

        constexpr uint32_t kSampleCounts[MaterialShaders::kLevels] = { 1, 2, 4 };

    }   // anonymous namespace

    // ------------------------------------------------------------------------------------------------------------- //
    //  CHECKING CODE
    // ------------------------------------------------------------------------------------------------------------- //

    bool MaterialShaders::CheckCode(std::span<const uint32_t> spirv, std::string& error, bool* movesVertices, bool* readsSceneDepth,
                                    bool* drawsParticles, bool* readsSceneColour) {

        if (spirv.size() < kSpirvHeaderWords || spirv.front() != kSpirvMagic) {
            error = "not a SPIR-V module (" + std::to_string(spirv.size()) + " words)";
            return false;
        }

        // Walk the instructions (word count in the high half of the first word, opcode in the
        // low half) as far as the first function, noting the entry points on the way.
        bool hasVertex = false, hasFragment = false;
        bool hasParticleVertex = false, hasParticleFragment = false;
        uint32_t movedFound = 0;   // bit i: it has kMovedEntries[i]
        // For readsSceneDepth: the globals the fragment entry point uses, and the variables
        // decorated as set 0 / the scene depth binding.
        std::vector<uint32_t> fragmentGlobals, inSetZero, atDepthBinding, atColourBinding;
        for (size_t i = kSpirvHeaderWords; i < spirv.size();) {
            const uint32_t wordCount = spirv[i] >> 16;
            const uint32_t opcode    = spirv[i] & 0xFFFFu;
            if (wordCount == 0 || i + wordCount > spirv.size()) {
                error = "the SPIR-V module is damaged (an instruction runs past its end)";
                return false;
            }
            if (opcode == kOpFunction) { break; }
            if (opcode == kOpEntryPoint && wordCount >= 4) {
                const uint32_t    model = spirv[i + 1];
                const std::string name  = LiteralString(spirv.subspan(i + 3, wordCount - 3));
                if (model == kModelVertex   && name == kVertexEntry)   { hasVertex = true; }
                if (model == kModelVertex   && name == kParticleVertexEntry)   { hasParticleVertex = true; }
                if (model == kModelFragment && name == kParticleFragmentEntry) { hasParticleFragment = true; }
                if (model == kModelFragment && name == kFragmentEntry) {
                    hasFragment = true;
                    const size_t nameWords = name.size() / 4 + 1;   // the string with its terminator, in words
                    if (3 + nameWords <= wordCount) {
                        fragmentGlobals.assign(spirv.begin() + static_cast<std::ptrdiff_t>(i + 3 + nameWords),
                                               spirv.begin() + static_cast<std::ptrdiff_t>(i + wordCount));
                    }
                }
                for (size_t m = 0; m < kMovedEntries.size(); ++m) {
                    if (name == kMovedEntries[m]) { movedFound |= 1u << m; }
                }
            }
            if (opcode == kOpDecorate && wordCount >= 4) {
                if (spirv[i + 2] == kDecorationDescriptorSet && spirv[i + 3] == 0)                  { inSetZero.push_back(spirv[i + 1]); }
                if (spirv[i + 2] == kDecorationBinding       && spirv[i + 3] == kSceneDepthBinding) { atDepthBinding.push_back(spirv[i + 1]); }
                if (spirv[i + 2] == kDecorationBinding       && spirv[i + 3] == kSceneColourBinding) { atColourBinding.push_back(spirv[i + 1]); }
            }
            i += wordCount;
        }

        if (!hasVertex || !hasFragment) {
            error = std::string("it has no ") + (!hasVertex ? kVertexEntry : kFragmentEntry) +
                    " entry point - a mesh shader is a surface function followed by #include \"SurfaceTemplate.slang\"";
            return false;
        }

        // A surface that moves vertices: every one of its extra entry points, or none of them.
        const uint32_t movedAll = (1u << kMovedEntries.size()) - 1u;
        if (movedFound != 0 && movedFound != movedAll) {
            size_t missing = 0;
            while ((movedFound & (1u << missing)) != 0) { ++missing; }
            error = std::string("it moves vertices but has no ") + kMovedEntries[missing] +
                    " entry point - a shader that defines SURFACE_MOVES_VERTICES is compiled with every entry point at the end of SurfaceTemplate.slang";
            return false;
        }
        if (movesVertices) { *movesVertices = movedFound == movedAll; }

        // A surface that can be drawn on particles: both of its particle entry points, or neither.
        if (hasParticleVertex != hasParticleFragment) {
            error = std::string("it has ") + (hasParticleVertex ? kParticleVertexEntry : kParticleFragmentEntry) + " but no " +
                    (hasParticleVertex ? kParticleFragmentEntry : kParticleVertexEntry) +
                    " entry point - a shader that is drawn on particles is compiled with both (the end of SurfaceTemplate.slang)";
            return false;
        }
        if (drawsParticles) { *drawsParticles = hasParticleVertex && hasParticleFragment; }
        if (readsSceneDepth) {
            // The scene depth copy is the variable at set 0, kSceneDepthBinding. It is in the code
            // only when something reads it, and from SPIR-V 1.4 the fragment entry point lists it
            // among the globals it uses; in an older module its being there at all is the sign.
            bool reads = false;
            const bool listed = spirv[1] >= kSpirv14;
            for (const uint32_t id : atDepthBinding) {
                if (std::find(inSetZero.begin(), inSetZero.end(), id) == inSetZero.end()) { continue; }
                if (!listed || std::find(fragmentGlobals.begin(), fragmentGlobals.end(), id) != fragmentGlobals.end()) { reads = true; break; }
            }
            *readsSceneDepth = reads;
        }
        if (readsSceneColour) {
            // The scene colour copy, found the same way: set 0, kSceneColourBinding.
            bool reads = false;
            const bool listed = spirv[1] >= kSpirv14;
            for (const uint32_t id : atColourBinding) {
                if (std::find(inSetZero.begin(), inSetZero.end(), id) == inSetZero.end()) { continue; }
                if (!listed || std::find(fragmentGlobals.begin(), fragmentGlobals.end(), id) != fragmentGlobals.end()) { reads = true; break; }
            }
            *readsSceneColour = reads;
        }
        return true;

    }   // MaterialShaders::CheckCode()

    // ------------------------------------------------------------------------------------------------------------- //
    //  SHADERS
    // ------------------------------------------------------------------------------------------------------------- //

    MaterialShaders::~MaterialShaders() {

        {
            const std::lock_guard lock(m_mutex);
            m_stop = true;
            m_jobs.clear();
        }
        m_wake.notify_all();
        if (m_worker.joinable()) { m_worker.join(); }   // before the pipelines, and the pass the builder belongs to, go

    }   // MaterialShaders::~MaterialShaders()

    void MaterialShaders::Build(std::span<const uint32_t> spirv, uint32_t level, vk::raii::Pipeline& solid, vk::raii::Pipeline& cutout,
                                vk::raii::Pipeline& additive, vk::raii::Pipeline& transparent, vk::raii::Pipeline& particle,
                                Moved& moved, bool& hasMoved) const {

        // The module is only needed while the pipelines are being made.
        const vk::raii::ShaderModule shaderModule = CreateShaderModule(*m_context, spirv);
        m_builder(*shaderModule, level, solid, cutout, additive, transparent);

        // A shader that moves vertices: its own pipelines for the depth-only passes as well, so
        // its shadow, its occlusion and its selection outline are where the scene pass draws it.
        hasMoved = false;
        std::string unused;
        bool        moves = false, particles = false;
        const bool  checked = CheckCode(spirv, unused, &moves, nullptr, &particles);
        if (m_depthBuilder && checked && moves) {
            for (uint32_t pass = 0; pass < kDepthPassCount; ++pass) {
                m_depthBuilder(*shaderModule, static_cast<DepthPass>(pass), moved[pass].solid, moved[pass].cutout);
            }
            hasMoved = true;
        }

        // A shader that can be drawn on particles: the pipeline a Particle Emitter with one of its
        // materials is drawn with. Left null for any other.
        particle = nullptr;
        if (m_particleBuilder && checked && particles) { m_particleBuilder(*shaderModule, level, particle); }

    }   // MaterialShaders::Build()

    void MaterialShaders::Init(VulkanContext& context, Builder builder, DepthBuilder depthBuilder, std::string defaultName, std::vector<uint32_t> defaultSpirv,
                               std::vector<uint32_t> errorSpirv) {

        m_context = &context;
        m_builder = std::move(builder);

        std::string error;
        if (!CheckCode(defaultSpirv, error)) {
            throw std::runtime_error("[Renderer | Shaders] " + defaultName + ".spv cannot be used: " + error +
                                     " - try rebuilding to recompile the shaders");
        }

        // Every level, now: whatever else is missing or still being built is drawn with these.
        Entry entry;
        entry.name    = std::move(defaultName);
        entry.code    = std::make_shared<const std::vector<uint32_t>>(std::move(defaultSpirv));
        entry.version = 1;
        for (uint32_t level = 0; level < kLevels; ++level) {
            // m_depthBuilder is not set yet: the built-in shader does not move vertices.
            Build(*entry.code, level, entry.levels[level].solid, entry.levels[level].cutout, entry.levels[level].additive, entry.levels[level].transparent, entry.levels[level].particle, entry.levels[level].moved, entry.levels[level].hasMoved);
            entry.levels[level].built = entry.levels[level].requested = entry.version;
        }
        m_entries.clear();
        m_entries.push_back(std::move(entry));

        // The error shader, every level too: what a shader that cannot be drawn is drawn with. Not
        // having it is no reason to stop - the built-in shader stands in for it.
        m_hasError = false;
        if (errorSpirv.empty()) {
            CRU_WARN("[Renderer | Shaders] No error shader (ErrorShader.spv) - a missing or broken shader draws with the default shader instead.");
        } else if (!CheckCode(errorSpirv, error)) {
            CRU_ERROR("[Renderer | Shaders] The error shader cannot be used: {} - a missing or broken shader draws with the default shader instead.", error);
        } else {
            try {
                for (uint32_t level = 0; level < kLevels; ++level) {
                    Build(errorSpirv, level, m_error[level].solid, m_error[level].cutout, m_error[level].additive, m_error[level].transparent, m_error[level].particle, m_error[level].moved, m_error[level].hasMoved);
                    m_error[level].built = 1;
                }
                m_hasError = true;
            } catch (const std::exception& e) {
                m_error = {};
                CRU_ERROR("[Renderer | Shaders] The error shader's pipelines could not be built: {} - a missing or broken shader draws with the default shader instead.", e.what());
            }
        }
        m_depthBuilder = std::move(depthBuilder);   // for every shader built from here on (Update)

    }   // MaterialShaders::Init()

    MaterialShaderHandle MaterialShaders::Find(std::string_view name) const {

        for (uint32_t i = 0; i < Count(); ++i) {
            if (m_entries[i].name == name) { return MaterialShaderHandle{ i }; }
        }
        return {};

    }   // MaterialShaders::Find()

    MaterialShaderHandle MaterialShaders::Add(std::string name, std::vector<uint32_t> spirv) {

        Entry entry;
        entry.name = std::move(name);
        if (!spirv.empty()) {
            std::string error;
            if (CheckCode(spirv, error, &entry.movesVertices, &entry.readsSceneDepth, &entry.drawsParticles, &entry.readsSceneColour)) {
                entry.code    = std::make_shared<const std::vector<uint32_t>>(std::move(spirv));
                entry.version = 1;
            } else {
                CRU_ERROR("[Renderer | Shaders] {} cannot be used: {}. Its materials draw with the default shader.", entry.name, error);
            }
        }
        m_entries.push_back(std::move(entry));
        return MaterialShaderHandle{ Count() - 1 };

    }   // MaterialShaders::Add()

    bool MaterialShaders::SetCode(MaterialShaderHandle shader, std::vector<uint32_t> spirv, std::string& error) {

        if (shader.id >= Count()) {
            error = "that is not a loaded material shader";
            return false;
        }
        bool moves = false, readsDepth = false, particles = false;
        bool readsColour = false;
        if (!CheckCode(spirv, error, &moves, &readsDepth, &particles, &readsColour)) { return false; }

        // The next Update() sees a version nothing has been built for and queues it. The
        // pipelines already there keep drawing until then.
        Entry& entry = m_entries[shader.id];
        entry.movesVertices = moves;
        entry.readsSceneDepth = readsDepth;
        entry.readsSceneColour = readsColour;
        entry.drawsParticles = particles;
        entry.code = std::make_shared<const std::vector<uint32_t>>(std::move(spirv));
        ++entry.version;
        return true;

    }   // MaterialShaders::SetCode()

    void MaterialShaders::SetMissing(MaterialShaderHandle shader) {

        if (shader.id == 0 || shader.id >= Count()) { return; }
        Entry& entry = m_entries[shader.id];
        if (!entry.code) { return; }
        // No code: Pipeline() draws it with the error shader, Update() builds nothing for it. The
        // version stays, so the code SetCode() brings back is newer than any pipelines kept.
        entry.code = nullptr;
        entry.movesVertices = false;
        entry.readsSceneDepth = false;
        entry.readsSceneColour = false;
        entry.drawsParticles = false;
        CRU_INFO("[Renderer | Shaders] {} has no source any more - its materials draw with the error shader.", entry.name);

    }   // MaterialShaders::SetMissing()

    bool MaterialShaders::IsBroken(MaterialShaderHandle shader) const {

        if (shader.id >= Count()) { return false; }   // drawn with the built-in shader, as an Invalid handle is
        const Entry& entry = m_entries[shader.id];
        return !entry.code || (Broken(entry) && entry.levels[m_levelInUse].built == 0);

    }   // MaterialShaders::IsBroken()

    uint32_t MaterialShaders::PendingBuilds() const {

        uint32_t pending = 0;
        for (const Entry& entry : m_entries) {
            if (!Broken(entry) && entry.levels[m_levelInUse].built != entry.version) { ++pending; }
        }
        return pending;

    }   // MaterialShaders::PendingBuilds()

    const std::string& MaterialShaders::Name(MaterialShaderHandle shader) const {

        static const std::string none;
        return shader.id < Count() ? m_entries[shader.id].name : none;

    }   // MaterialShaders::Name()

    const MaterialShaderParams& MaterialShaders::Params(MaterialShaderHandle shader) const {

        static const MaterialShaderParams none;
        return shader.id < Count() ? m_entries[shader.id].params : none;

    }   // MaterialShaders::Params()

    void MaterialShaders::SetParams(MaterialShaderHandle shader, MaterialShaderParams params) {

        if (shader.id < Count()) { m_entries[shader.id].params = std::move(params); }

    }   // MaterialShaders::SetParams()

    bool MaterialShaders::IsBuilt(MaterialShaderHandle shader, uint32_t level) const {

        return shader.id < Count() && level < kLevels && m_entries[shader.id].levels[level].built != 0;

    }   // MaterialShaders::IsBuilt()

    bool MaterialShaders::MovesVertices(MaterialShaderHandle shader) const {

        if (shader.id >= Count()) { return false; }
        const Entry& entry = m_entries[shader.id];
        if (!entry.code) { return false; }   // SetMissing: drawn with the error shader, which does not
        return entry.movesVertices || entry.levels[m_levelInUse].hasMoved;

    }   // MaterialShaders::MovesVertices()

    bool MaterialShaders::ReadsSceneDepth(MaterialShaderHandle shader) const {

        if (shader.id >= Count()) { return false; }
        const Entry& entry = m_entries[shader.id];
        // A shader that reads the scene's colour is late in the same way: drawn after the copy.
        return entry.code && (entry.readsSceneDepth || entry.readsSceneColour);   // SetMissing: drawn with the error shader, which does not

    }   // MaterialShaders::ReadsSceneDepth()

    bool MaterialShaders::ReadsSceneColour(MaterialShaderHandle shader) const {

        if (shader.id >= Count()) { return false; }
        const Entry& entry = m_entries[shader.id];
        return entry.code && entry.readsSceneColour;

    }   // MaterialShaders::ReadsSceneColour()

    bool MaterialShaders::DrawsParticles(MaterialShaderHandle shader) const {

        if (shader.id >= Count()) { return false; }
        const Entry& entry = m_entries[shader.id];
        return entry.code && entry.drawsParticles;   // SetMissing: it has no code to draw anything with

    }   // MaterialShaders::DrawsParticles()

    vk::Pipeline MaterialShaders::ParticlePipeline(MaterialShaderHandle shader, uint32_t level) const {

        if (shader.id >= Count() || level >= kLevels || !m_entries[shader.id].code) { return vk::Pipeline{}; }
        // What is built for this level now: null while its first build is on its way, and for
        // code without the particle entry points.
        const Level& own = m_entries[shader.id].levels[level];
        return own.built != 0 ? *own.particle : vk::Pipeline{};

    }   // MaterialShaders::ParticlePipeline()

    vk::Pipeline MaterialShaders::MovedPipeline(MaterialShaderHandle shader, DepthPass pass, bool cutout) const {

        if (shader.id >= Count() || !m_entries[shader.id].code) { return vk::Pipeline{}; }
        // The level the scene is drawn at: these pipelines came with that level's scene pair, so
        // the scene pass and the depth-only passes change over to new code in the same frame.
        const Level& level = m_entries[shader.id].levels[m_levelInUse];
        if (level.built == 0 || !level.hasMoved) { return vk::Pipeline{}; }
        const MovedPair& pair = level.moved[static_cast<uint32_t>(pass) < kDepthPassCount ? static_cast<uint32_t>(pass) : 0];
        return cutout ? *pair.cutout : *pair.solid;

    }   // MaterialShaders::MovedPipeline()

    vk::Pipeline MaterialShaders::Pipeline(MaterialShaderHandle shader, uint32_t level, bool cutout, bool additive, bool transparent) const {

        level = std::min(level, kLevels - 1);
        const Entry& entry = m_entries[shader.id < Count() ? shader.id : 0];
        const Level& own   = entry.levels[level];
        // Its own pipelines while it has code; the error shader's when it cannot be drawn (no code,
        // or its only build failed); the built-in shader's while its first build is on its way.
        const Level& use = own.built != 0 && entry.code ? own
                         : Broken(entry) && m_hasError    ? m_error[level]
                         : m_entries[0].levels[level];   // the built-in shader always is built
        return additive ? *use.additive : transparent ? *use.transparent : cutout ? *use.cutout : *use.solid;

    }   // MaterialShaders::Pipeline()

    // ------------------------------------------------------------------------------------------------------------- //
    //  BUILDING
    // ------------------------------------------------------------------------------------------------------------- //

    void MaterialShaders::Update(uint32_t levelInUse, DeferredDestroyQueue& retired) {

        if (levelInUse < kLevels) { m_levelInUse = levelInUse; }

        // 1. What the background thread finished since the last frame.
        std::vector<Built> finished;
        {
            const std::lock_guard lock(m_mutex);
            finished.swap(m_built);
        }
        for (Built& built : finished) {
            Entry& entry = m_entries[built.shader];
            Level& level = entry.levels[built.level];

            if (!built.error.empty()) {
                // Not tried again until the code changes. Whatever was drawing keeps drawing.
                entry.failed = std::max(entry.failed, built.version);
                CRU_ERROR("[Renderer | Shaders] The pipelines of {} could not be built: {}. {}", entry.name, built.error,
                          level.built != 0 ? "Still drawing with its previous version." : "Its materials draw with the default shader.");
                continue;
            }
            if (built.version <= level.built) { continue; }   // older than what is drawn already: dropped, never used

            // Frames already recorded still draw with the old pair: the queue destroys them
            // once the GPU has finished with those frames.
            if (level.built != 0) {
                retired.Retire(std::move(level.solid));
                retired.Retire(std::move(level.cutout));
                if (*level.additive) { retired.Retire(std::move(level.additive)); }
                if (*level.transparent) { retired.Retire(std::move(level.transparent)); }
                if (*level.particle) { retired.Retire(std::move(level.particle)); }
                for (MovedPair& pair : level.moved) {
                    if (*pair.solid)  { retired.Retire(std::move(pair.solid)); }
                    if (*pair.cutout) { retired.Retire(std::move(pair.cutout)); }
                }
            }
            level.solid    = std::move(built.solid);
            level.cutout   = std::move(built.cutout);
            level.additive = std::move(built.additive);
            level.transparent = std::move(built.transparent);
            level.particle = std::move(built.particle);   // null when the code has no particle entry points
            level.moved    = std::move(built.moved);   // null pipelines when the code does not move vertices
            level.hasMoved = built.hasMoved;
            level.built    = built.version;
            CRU_INFO("[Renderer | Shaders] {} is ready ({} sample{}).", entry.name, kSampleCounts[built.level], built.level == 0 ? "" : "s");
        }

        // 2. What the level in use is missing: a shader that was just added, new code for one,
        //    or the MSAA setting having changed.
        if (levelInUse >= kLevels) { return; }
        bool queued = false;
        for (uint32_t i = 0; i < Count(); ++i) {
            Entry& entry = m_entries[i];
            Level& level = entry.levels[levelInUse];
            if (!entry.code || entry.version == entry.failed || level.requested == entry.version) { continue; }
            level.requested = entry.version;

            const std::lock_guard lock(m_mutex);
            // Only the newest code is worth building: drop a waiting build of the same pipelines.
            std::erase_if(m_jobs, [&](const Job& job) { return job.shader == i && job.level == levelInUse; });
            m_jobs.push_back(Job{ i, entry.version, levelInUse, entry.code });
            if (!m_worker.joinable()) { m_worker = std::thread([this] { WorkerMain(); }); }
            queued = true;
        }
        if (queued) { m_wake.notify_one(); }

    }   // MaterialShaders::Update()

    void MaterialShaders::WorkerMain() {

        std::unique_lock lock(m_mutex);
        for (;;) {
            m_wake.wait(lock, [this] { return m_stop || !m_jobs.empty(); });
            if (m_stop) { return; }

            Job job = std::move(m_jobs.front());
            m_jobs.pop_front();
            lock.unlock();

            // The slow part - the driver compiling the shader for this GPU - with nothing locked.
            Built built;
            built.shader  = job.shader;
            built.version = job.version;
            built.level   = job.level;
            try {
                Build(*job.code, job.level, built.solid, built.cutout, built.additive, built.transparent, built.particle, built.moved, built.hasMoved);
            } catch (const std::exception& e) {
                built.solid    = nullptr;
                built.cutout   = nullptr;
                built.additive = nullptr;
                built.transparent = nullptr;
                built.particle = nullptr;
                built.moved    = Moved{};
                built.hasMoved = false;
                built.error  = e.what();
                if (built.error.empty()) { built.error = "unknown error"; }
            }

            lock.lock();
            m_built.push_back(std::move(built));
        }

    }   // MaterialShaders::WorkerMain()

}   // NAMESPACE CRUCIBLE
