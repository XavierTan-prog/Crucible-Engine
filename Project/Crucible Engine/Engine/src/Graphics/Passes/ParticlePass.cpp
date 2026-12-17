/*************************************************************************
  \file       ParticlePass.cpp
  \brief
    See ParticlePass.h.
*************************************************************************/
#include "Graphics/Passes/ParticlePass.h"

#include "Graphics/RenderResources.h"
#include "Graphics/MaterialShaders.h"
#include "Graphics/Camera.h"
#include "Graphics/Vulkan/RenderLayouts.h"
#include "Graphics/Vulkan/VulkanCommands.h"
#include "Graphics/Vulkan/VulkanShader.h"
#include "Spatial/Bounds.h"
#include "Diagnostics/Logger.h"

#include <algorithm>
#include <cstring>

namespace Crucible {

    static_assert(RenderLayouts::kMsaaLevels == 3, "ParticlePass keeps one pipeline per MSAA level");

    namespace {
        // The stages the push block of a particle drawn with a material's surface is pushed for.
        constexpr vk::ShaderStageFlags kSurfacePushStages = vk::ShaderStageFlagBits::eVertex | vk::ShaderStageFlagBits::eFragment;
    }

    vk::raii::Pipeline ParticlePass::MakePipeline(VulkanContext& context, vk::ShaderModule shader, const char* vertexEntry, const char* fragmentEntry,
                                                  vk::PipelineLayout layout, vk::SampleCountFlagBits samples, Shape shape) const {

        vk::PipelineShaderStageCreateInfo stages[] = {
            { .stage = vk::ShaderStageFlagBits::eVertex,   .module = shader, .pName = vertexEntry },
            { .stage = vk::ShaderStageFlagBits::eFragment, .module = shader, .pName = fragmentEntry }
        };

        // Squares: no vertex buffers, six vertices per particle are generated from the vertex index.
        // Meshes: the mesh's own vertices (the layout every mesh has), one instance per particle.
        const bool meshes = shape != Shape::Squares;
        const auto meshBinding    = Vertex::GetBindingDescription();
        const auto meshAttributes = Vertex::GetAttributeDescriptions();
        vk::PipelineVertexInputStateCreateInfo   vertexInputInfo{};
        if (meshes) {
            vertexInputInfo.vertexBindingDescriptionCount   = 1;
            vertexInputInfo.pVertexBindingDescriptions      = &meshBinding;
            vertexInputInfo.vertexAttributeDescriptionCount = static_cast<uint32_t>(meshAttributes.size());
            vertexInputInfo.pVertexAttributeDescriptions    = meshAttributes.data();
        }
        vk::PipelineInputAssemblyStateCreateInfo inputAssembly{ .topology = vk::PrimitiveTopology::eTriangleList };

        std::vector<vk::DynamicState> dynamicStates = { vk::DynamicState::eViewport, vk::DynamicState::eScissor };
        vk::PipelineDynamicStateCreateInfo dynamicState{
            .dynamicStateCount = static_cast<uint32_t>(dynamicStates.size()),
            .pDynamicStates    = dynamicStates.data()
        };
        vk::PipelineViewportStateCreateInfo viewportState{ .viewportCount = 1, .scissorCount = 1 };
        vk::PipelineRasterizationStateCreateInfo rasterizer{
            .depthClampEnable        = vk::False,
            .rasterizerDiscardEnable = vk::False,
            .polygonMode             = vk::PolygonMode::eFill,
            .cullMode                = meshes ? vk::CullModeFlagBits::eBack : vk::CullModeFlagBits::eNone,   // a mesh: as the scene pass draws one
            .frontFace               = vk::FrontFace::eCounterClockwise,
            .depthBiasEnable         = vk::False,
            .lineWidth               = 1.0f
        };
        // The sample count is baked into a pipeline and must match the target it draws into.
        vk::PipelineMultisampleStateCreateInfo multisampling{ .rasterizationSamples = samples, .sampleShadingEnable = vk::False };

        // Premultiplied blending: result = src + dst * (1 - src.a). The shader writes alpha 0 for
        // additive particles (pure add) and the real alpha for alpha-blended ones.
        vk::PipelineColorBlendAttachmentState blend{
            .blendEnable         = vk::True,
            .srcColorBlendFactor = vk::BlendFactor::eOne,
            .dstColorBlendFactor = vk::BlendFactor::eOneMinusSrcAlpha,
            .colorBlendOp        = vk::BlendOp::eAdd,
            .srcAlphaBlendFactor = vk::BlendFactor::eZero,
            .dstAlphaBlendFactor = vk::BlendFactor::eOne,
            .alphaBlendOp        = vk::BlendOp::eAdd,
            .colorWriteMask      = vk::ColorComponentFlagBits::eR | vk::ColorComponentFlagBits::eG | vk::ColorComponentFlagBits::eB | vk::ColorComponentFlagBits::eA
        };
        // Drawn inside the scene pass, which has a second output (the toon outline pass's line
        // data). Same blend state there (independentBlend is not enabled); the particle shaders
        // write zero with zero alpha to it, which this blend keeps unchanged.
        const vk::PipelineColorBlendAttachmentState blends[2] = { blend, blend };
        vk::PipelineColorBlendStateCreateInfo colorBlending{ .logicOpEnable = vk::False, .attachmentCount = 2, .pAttachments = blends };

        // Hidden behind meshes, but never hiding anything themselves (no depth write) - otherwise
        // a transparent quad would cut holes in the particles behind it.
        vk::PipelineDepthStencilStateCreateInfo depthStencil{
            .depthTestEnable       = vk::True,
            .depthWriteEnable      = shape == Shape::MeshSolid ? vk::True : vk::False,   // solid pieces hide each other, and what is drawn after them
            .depthCompareOp        = vk::CompareOp::eLessOrEqual,
            .depthBoundsTestEnable = vk::False,
            .stencilTestEnable     = vk::False
        };

        const vk::Format colourFormats[2] = { m_colourFormat, RenderLayouts::kLineDataFormat };
        vk::StructureChain<vk::GraphicsPipelineCreateInfo, vk::PipelineRenderingCreateInfo> chain = {
            {
                .stageCount          = 2,
                .pStages             = stages,
                .pVertexInputState   = &vertexInputInfo,
                .pInputAssemblyState = &inputAssembly,
                .pViewportState      = &viewportState,
                .pRasterizationState = &rasterizer,
                .pMultisampleState   = &multisampling,
                .pDepthStencilState  = &depthStencil,
                .pColorBlendState    = &colorBlending,
                .pDynamicState       = &dynamicState,
                .layout              = layout,
                .renderPass          = nullptr
            },
            {.colorAttachmentCount = 2, .pColorAttachmentFormats = colourFormats, .depthAttachmentFormat = m_depthFormat }
        };
        return vk::raii::Pipeline(context.GetDevice(), context.GetPipelineCache(), chain.get<vk::GraphicsPipelineCreateInfo>());

    }   // ParticlePass::MakePipeline()

    void ParticlePass::Create(VulkanContext& context, vk::DescriptorSetLayout frameSetLayout, vk::DescriptorSetLayout textureSetLayout,
                              vk::DescriptorSetLayout materialSetLayout, vk::Format colourFormat, vk::Format depthFormat) {

        m_colourFormat = colourFormat;
        m_depthFormat  = depthFormat;

        // The built-in particle: set 0 + one texture + ParticlePush.
        {
            vk::PushConstantRange push{
                .stageFlags = vk::ShaderStageFlagBits::eVertex | vk::ShaderStageFlagBits::eFragment,
                .offset = 0, .size = sizeof(ParticlePush) };
            std::array<vk::DescriptorSetLayout, 2> setLayouts{ frameSetLayout, textureSetLayout };
            vk::PipelineLayoutCreateInfo layoutInfo{
                .setLayoutCount = static_cast<uint32_t>(setLayouts.size()), .pSetLayouts = setLayouts.data(),
                .pushConstantRangeCount = 1, .pPushConstantRanges = &push };
            m_particleLayout = vk::raii::PipelineLayout(context.GetDevice(), layoutInfo);
        }
        // A particle drawn with a material's surface: set 0 + the material's textures + the mesh
        // pipeline's push block (the surface reads the material's factors and parameters from it).
        {
            vk::PushConstantRange push{ .stageFlags = kSurfacePushStages, .offset = 0, .size = sizeof(PushConstants) };
            std::array<vk::DescriptorSetLayout, 2> setLayouts{ frameSetLayout, materialSetLayout };
            vk::PipelineLayoutCreateInfo layoutInfo{
                .setLayoutCount = static_cast<uint32_t>(setLayouts.size()), .pSetLayouts = setLayouts.data(),
                .pushConstantRangeCount = 1, .pPushConstantRanges = &push };
            m_surfaceLayout = vk::raii::PipelineLayout(context.GetDevice(), layoutInfo);
        }

        // One pipeline per MSAA level (1, 2, 4 samples per pixel).
        vk::raii::ShaderModule shaderModule = LoadShaderModule(context, "Particle.spv");
        for (uint32_t i = 0; i < RenderLayouts::kMsaaLevels; ++i) {
            m_particlePipelines[i] = MakePipeline(context, *shaderModule, "particleVert", "particleFrag", *m_particleLayout,
                                                  static_cast<vk::SampleCountFlagBits>(1u << i));
            m_meshPipelines[0][i]  = MakePipeline(context, *shaderModule, "particleMeshVert", "particleMeshFrag", *m_particleLayout,
                                                  static_cast<vk::SampleCountFlagBits>(1u << i), Shape::MeshGlowing);
            m_meshPipelines[1][i]  = MakePipeline(context, *shaderModule, "particleMeshVert", "particleMeshFrag", *m_particleLayout,
                                                  static_cast<vk::SampleCountFlagBits>(1u << i), Shape::MeshSolid);
        }

    }   // ParticlePass::Create()

    void ParticlePass::BuildSurfacePipeline(VulkanContext& context, vk::ShaderModule shader, uint32_t msaaIndex, vk::raii::Pipeline& pipeline) const {

        pipeline = MakePipeline(context, shader, MaterialShaders::kParticleVertexEntry, MaterialShaders::kParticleFragmentEntry, *m_surfaceLayout,
                                static_cast<vk::SampleCountFlagBits>(1u << std::min(msaaIndex, RenderLayouts::kMsaaLevels - 1)));

    }   // ParticlePass::BuildSurfacePipeline()

    // ------------------------------------------------------------------------------------------------------------- //
    //  THIS FRAME'S PARTICLES: SUBMIT, SORT PER VIEW, UPLOAD
    // ------------------------------------------------------------------------------------------------------------- //

    void ParticlePass::InitResources(uint32_t framesInFlight, vk::DescriptorSetLayout textureSetLayout, vk::Sampler clampSampler) {

        m_textureSetLayout = textureSetLayout;
        m_clampSampler     = clampSampler;

        const uint32_t frames = framesInFlight;
        for (uint32_t i = 0; i < frames; ++i) {
            m_particleBuffers.emplace_back();
            m_particleBuffers.back().Create(m_context, vk::DeviceSize{ kInitialParticleCapacity } * sizeof(GpuParticle),
                vk::BufferUsageFlagBits::eStorageBuffer,
                vk::MemoryPropertyFlagBits::eHostVisible | vk::MemoryPropertyFlagBits::eHostCoherent);
            m_particleBuffersMapped.push_back(m_particleBuffers.back().Map());
            m_particleCapacity.push_back(kInitialParticleCapacity);
        }

        // One set per texture that particles use (binding 0 = the texture).
        vk::DescriptorPoolSize size{ .type = vk::DescriptorType::eCombinedImageSampler, .descriptorCount = kMaxParticleTextures };
        vk::DescriptorPoolCreateInfo poolInfo{
            .flags = vk::DescriptorPoolCreateFlagBits::eFreeDescriptorSet,
            .maxSets = kMaxParticleTextures,
            .poolSizeCount = 1, .pPoolSizes = &size };
        m_particleTexturePool = vk::raii::DescriptorPool(m_context.GetDevice(), poolInfo);

    }   // ParticlePass::InitResources()

    void ParticlePass::Submit(const ParticleDrawDesc& desc, const GpuParticle* particles, uint32_t count) {

        if (count == 0 || particles == nullptr) { return; }
        const uint32_t first = static_cast<uint32_t>(m_particleQueue.size());
        m_particleQueue.insert(m_particleQueue.end(), particles, particles + count);
        m_particleSubmits.push_back(ParticleSubmit{ desc, first, count });

    }   // ParticlePass::Submit()

    void ParticlePass::Prepare(const Camera& camera, std::vector<ParticleBatch>& out, RenderCullStats& stats, bool hideSceneHidden) {

        if (m_particleSubmits.empty()) { return; }

        const Frustum   frustum = Frustum::FromViewProjection(camera.GetProjection() * camera.GetView());
        const glm::vec3 eye     = camera.position;

        // Visible batches, far to near: blending is only right when what is behind is drawn first.
        m_particleOrder.clear();
        for (uint32_t i = 0; i < m_particleSubmits.size(); ++i) {
            const ParticleDrawDesc& desc = m_particleSubmits[i].desc;
            if (hideSceneHidden && desc.sceneHidden) { continue; }   // hidden in the editor's Scene view
            if (!frustum.Intersects(AABB(desc.boundsMin, desc.boundsMax))) { continue; }
            const glm::vec3 d = (desc.boundsMin + desc.boundsMax) * 0.5f - eye;
            m_particleOrder.emplace_back(glm::dot(d, d), i);
        }
        std::sort(m_particleOrder.begin(), m_particleOrder.end(), [](const auto& a, const auto& b) { return a.first > b.first; });

        for (const auto& entry : m_particleOrder) {

            const ParticleSubmit& submit = m_particleSubmits[entry.second];
            if (m_particleScratch.size() + submit.count > kMaxParticlesPerFrame) {
                if (!m_warnedParticleOverflow) {
                    CRU_WARN("[Renderer] More than {} particles drawn in one frame; the rest are dropped.", kMaxParticlesPerFrame);
                    m_warnedParticleOverflow = true;
                }
                break;
            }

            const uint32_t first = static_cast<uint32_t>(m_particleScratch.size());
            m_particleScratch.insert(m_particleScratch.end(),
                m_particleQueue.begin() + submit.first, m_particleQueue.begin() + submit.first + submit.count);

            // Additive particles sum to the same result in any order. Alpha-blended ones don't, so
            // this view gets its own copy sorted back to front.
            if (!submit.desc.additive && submit.count > 1) {
                std::sort(m_particleScratch.begin() + first, m_particleScratch.end(), [&](const GpuParticle& a, const GpuParticle& b) {
                    const glm::vec3 da = glm::vec3(a.posSize) - eye, db = glm::vec3(b.posSize) - eye;
                    return glm::dot(da, da) > glm::dot(db, db);
                });
            }

            const bool textured = m_resources.IsTextureUsable(submit.desc.texture);
            ParticleBatch batch;
            batch.texture = textured ? submit.desc.texture : m_resources.DefaultWhiteTexture();
            batch.first   = first;
            batch.count   = submit.count;
            batch.push.params = glm::vec4(
                static_cast<float>(std::max(submit.desc.flipbookCols, 1u)), static_cast<float>(std::max(submit.desc.flipbookRows, 1u)),
                submit.desc.additive ? 1.0f : 0.0f, textured ? 1.0f : 0.0f);
            batch.push.soft = glm::vec4(std::max(submit.desc.softDistance, 0.0f), 0.0f, 0.0f, 0.0f);   // above 0: ScenePass copies the depth for it
            // A mesh emitter: the mesh once for each particle. (A mesh still uploading is not drawable
            // yet: squares until it is.) It takes no material.
            const MeshHandle mesh = submit.desc.mesh;
            if (mesh.IsValid() && mesh.id < m_resources.Meshes().size() && m_resources.Meshes()[mesh.id].indexCount != 0) {
                batch.mesh = mesh;
                batch.push.soft = glm::vec4(0.0f);   // not used with a mesh: the scene's depth is not copied for it
            }
            // A material whose shader can be drawn on particles: its surface instead of the texture.
            // (Whether that shader's pipeline is built is Record()'s question, frame by frame.)
            if (!batch.mesh.IsValid() && m_shaders && m_resources.IsMaterialUsable(submit.desc.material) && m_shaders->DrawsParticles(m_resources.MaterialShaderOf(submit.desc.material))) {
                batch.material = submit.desc.material;
            }
            EnsureTextureSet(batch.texture);   // made here, so Record() only has to look it up
            out.push_back(batch);

            stats.particles += submit.count;
            ++stats.particleDrawCalls;
        }

    }   // ParticlePass::Prepare()

    bool ParticlePass::Upload(uint32_t frameIndex) {

        bool grew = false;
        const size_t count = m_particleScratch.size();

        // Same growth rule and safety argument as UploadInstances().
        if (count > m_particleCapacity[frameIndex]) {
            uint32_t capacity = m_particleCapacity[frameIndex];
            while (capacity < count) { capacity *= 2; }
            m_particleBuffers[frameIndex].Create(m_context, vk::DeviceSize{ capacity } * sizeof(GpuParticle),
                vk::BufferUsageFlagBits::eStorageBuffer,
                vk::MemoryPropertyFlagBits::eHostVisible | vk::MemoryPropertyFlagBits::eHostCoherent);
            m_particleBuffersMapped[frameIndex] = m_particleBuffers[frameIndex].Map();
            m_particleCapacity[frameIndex]      = capacity;

            grew = true;
        }

        if (count > 0) { memcpy(m_particleBuffersMapped[frameIndex], m_particleScratch.data(), count * sizeof(GpuParticle)); }
        return grew;

    }   // ParticlePass::Upload()

    vk::DescriptorSet ParticlePass::EnsureTextureSet(TextureHandle texture) {

        if (!m_resources.IsTextureUsable(texture)) { texture = m_resources.DefaultWhiteTexture(); }   // also destroyed ones

        if (auto it = m_particleTextureSets.find(texture.id); it != m_particleTextureSets.end()) { return *it->second; }

        // Pool full (more than kMaxParticleTextures different particle textures): fall back to the
        // white texture's set, which is created first and so always exists.
        if (m_particleTextureSets.size() >= kMaxParticleTextures) {
            return *m_particleTextureSets.at(m_resources.DefaultWhiteTexture().id);
        }

        vk::DescriptorSetLayout layout = m_textureSetLayout;
        vk::DescriptorSetAllocateInfo allocInfo{ .descriptorPool = m_particleTexturePool, .descriptorSetCount = 1, .pSetLayouts = &layout };
        vk::raii::DescriptorSet set = std::move(m_context.GetDevice().allocateDescriptorSets(allocInfo).front());

        // Clamped sampling (the viewport sampler), so a flipbook frame never bleeds in from the
        // opposite edge of the atlas.
        vk::DescriptorImageInfo imageInfo{
            .sampler = m_clampSampler, .imageView = *m_resources.Textures()[texture.id].view,
            .imageLayout = vk::ImageLayout::eShaderReadOnlyOptimal };
        vk::WriteDescriptorSet write{
            .dstSet = *set, .dstBinding = 0, .dstArrayElement = 0, .descriptorCount = 1,
            .descriptorType = vk::DescriptorType::eCombinedImageSampler, .pImageInfo = &imageInfo };
        m_context.GetDevice().updateDescriptorSets(write, {});

        return *m_particleTextureSets.emplace(texture.id, std::move(set)).first->second;

    }   // ParticlePass::EnsureTextureSet()

    // ------------------------------------------------------------------------------------------------------------- //
    //  DRAWING
    // ------------------------------------------------------------------------------------------------------------- //

    void ParticlePass::Record(vk::CommandBuffer cmd, uint32_t samples, vk::DescriptorSet frameSet, const std::vector<ParticleBatch>& batches) const {

        if (batches.empty()) { return; }

        const uint32_t level = RenderLayouts::MsaaIndex(samples);

        // Two kinds of batch, each with its own pipeline layout: the built-in particle, and one
        // drawn with a material's surface. `bound` is what the last batch left bound.
        enum class Kind { None, BuiltIn, Surface, Mesh };
        Kind          bound = Kind::None;
        vk::Pipeline  boundSurface{};
        vk::Pipeline  boundMesh{};
        TextureHandle boundTexture;
        for (const ParticleBatch& batch : batches) {

            // A mesh emitter: its mesh, one instance for each particle.
            if (batch.mesh.IsValid()) {
                const vk::Pipeline pipeline = *m_meshPipelines[batch.push.params.z > 0.5f ? 0 : 1][level];
                if (bound != Kind::Mesh) {
                    // Set 0 again: the layout is the built-in particle's, which the last batch may not have used.
                    cmd.bindDescriptorSets(vk::PipelineBindPoint::eGraphics, *m_particleLayout, 0, frameSet, nullptr);
                    bound     = Kind::Mesh;
                    boundMesh = vk::Pipeline{};
                }
                if (pipeline != boundMesh) {
                    cmd.bindPipeline(vk::PipelineBindPoint::eGraphics, pipeline);
                    boundMesh = pipeline;
                }
                cmd.pushConstants<ParticlePush>(*m_particleLayout,
                    vk::ShaderStageFlagBits::eVertex | vk::ShaderStageFlagBits::eFragment, 0, batch.push);
                // SV_VulkanInstanceID = firstInstance + i, which indexes the particle buffer directly.
                const uint32_t indexCount = m_resources.BindMesh(cmd, batch.mesh);
                if (indexCount != 0) { cmd.drawIndexed(indexCount, batch.count, 0, 0, batch.first); }
                continue;
            }

            // The material's own pipeline, if its shader has one built for this level.
            const GpuMaterial* material = nullptr;
            vk::Pipeline       surface{};
            if (batch.material.IsValid() && m_shaders && m_resources.IsMaterialUsable(batch.material)) {
                material = &m_resources.Materials()[batch.material.id];
                surface  = m_shaders->ParticlePipeline(material->data.shader, level);
            }

            if (surface) {
                if (bound != Kind::Surface) {
                    // Set 0 again: this layout's sets and push-constant range differ from the
                    // built-in particle's, so an earlier binding doesn't carry over.
                    cmd.bindDescriptorSets(vk::PipelineBindPoint::eGraphics, *m_surfaceLayout, 0, frameSet, nullptr);
                    bound        = Kind::Surface;
                    boundSurface = vk::Pipeline{};
                }
                if (surface != boundSurface) {
                    cmd.bindPipeline(vk::PipelineBindPoint::eGraphics, surface);
                    boundSurface = surface;
                }
                cmd.bindDescriptorSets(vk::PipelineBindPoint::eGraphics, *m_surfaceLayout, 1, *material->descriptorSet, nullptr);
                // The mesh pipeline's block, filled for a particle (RenderTypes.h, kParticleFlagAdditive).
                PushConstants push = material->push;
                push.flags       = batch.push.params.z > 0.5f ? kParticleFlagAdditive : 0u;
                push.alphaCutoff = batch.push.soft.x;
                cmd.pushConstants<PushConstants>(*m_surfaceLayout, kSurfacePushStages, 0, push);
                cmd.draw(batch.count * 6, 1, batch.first * 6, 0);
                continue;
            }

            if (bound != Kind::BuiltIn) {
                cmd.bindPipeline(vk::PipelineBindPoint::eGraphics, *m_particlePipelines[level]);
                // Set 0 again: this layout's push-constant range differs from the previous pipeline's, so
                // the earlier binding doesn't carry over.
                cmd.bindDescriptorSets(vk::PipelineBindPoint::eGraphics, *m_particleLayout, 0, frameSet, nullptr);
                bound        = Kind::BuiltIn;
                boundTexture = TextureHandle{};
            }
            if (!(batch.texture == boundTexture) || !boundTexture.IsValid()) {
                // Prepare() made this texture's set; the white texture's is the fallback when the pool is full.
                auto it = m_particleTextureSets.find(batch.texture.id);
                if (it == m_particleTextureSets.end()) { it = m_particleTextureSets.find(m_resources.DefaultWhiteTexture().id); }
                if (it == m_particleTextureSets.end()) { continue; }
                cmd.bindDescriptorSets(vk::PipelineBindPoint::eGraphics, *m_particleLayout, 1, *it->second, nullptr);
                boundTexture = batch.texture;
            }
            cmd.pushConstants<ParticlePush>(*m_particleLayout,
                vk::ShaderStageFlagBits::eVertex | vk::ShaderStageFlagBits::eFragment, 0, batch.push);
            // Six vertices per particle, no vertex buffer; the vertex index (which includes
            // firstVertex) tells the shader which particle and which corner.
            cmd.draw(batch.count * 6, 1, batch.first * 6, 0);
        }

    }   // ParticlePass::Record()

}   // NAMESPACE CRUCIBLE
