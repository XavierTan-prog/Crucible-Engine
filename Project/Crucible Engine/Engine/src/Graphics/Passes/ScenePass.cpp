/*************************************************************************
  \file       ScenePass.cpp
  \brief
    See ScenePass.h.
*************************************************************************/
#include "Graphics/Passes/ScenePass.h"

#include "Graphics/Passes/ParticlePass.h"
#include "Graphics/Passes/WaterPass.h"
#include "Graphics/Passes/WorldUIPass.h"
#include "Graphics/MaterialShaders.h"
#include "Graphics/RenderResources.h"
#include "Graphics/Vulkan/RenderLayouts.h"
#include "Graphics/Vulkan/VulkanCommands.h"
#include "Graphics/Vulkan/VulkanShader.h"


namespace Crucible {

    static_assert(RenderLayouts::kMsaaLevels == 3, "ScenePass keeps one pipeline per MSAA level");
    static_assert(MaterialShaders::kLevels == RenderLayouts::kMsaaLevels, "MaterialShaders builds one pair of mesh pipelines per MSAA level");

    namespace {
        // The stages the mesh push constant (PushConstants) is declared for and pushed to.
        constexpr vk::ShaderStageFlags kMeshPushStages = vk::ShaderStageFlagBits::eVertex | vk::ShaderStageFlagBits::eFragment;
    }

    void ScenePass::Create(VulkanContext& context, vk::DescriptorSetLayout frameSetLayout, vk::DescriptorSetLayout materialSetLayout,
                           vk::DescriptorSetLayout skySetLayout, vk::Format colourFormat, vk::Format depthFormat) {

        // The mesh pipelines are built later, per shader and more than once (BuildMeshPipelines).
        m_colourFormat = colourFormat;
        m_depthFormat  = depthFormat;

        // ---- Meshes ----
        {
            // Pipeline layout object. Set 0 = per-view frame data (camera, lights, instances, shadow
            // map). Set 1 = the current draw's material (five texture bindings - see
            // CreateMaterialDescriptorSetLayout). The push constant carries the material's scalar
            // factors (PushConstants, RenderTypes.h). Vertex as well as fragment: a surface that moves
            // vertices reads its parameters in vertMain too, through pc.paramOffset (Surface.slang).
            // Must match kMeshPushStages, which every push with this layout uses.
            vk::PushConstantRange pushConstantRange{
                .stageFlags = kMeshPushStages,
                .offset     = 0,
                .size       = sizeof(PushConstants)
            };
            std::array<vk::DescriptorSetLayout, 2> setLayouts{ frameSetLayout, materialSetLayout };
            vk::PipelineLayoutCreateInfo pipelineLayoutInfo{
                .setLayoutCount         = static_cast<uint32_t>(setLayouts.size()),
                .pSetLayouts            = setLayouts.data(),
                .pushConstantRangeCount = 1,
                .pPushConstantRanges    = &pushConstantRange
            };
            m_meshLayout = vk::raii::PipelineLayout(context.GetDevice(), pipelineLayoutInfo);
        }

        // ---- Sky ----
        {
            vk::raii::ShaderModule shaderModule = LoadShaderModule(context, "Skybox.spv");

            vk::PipelineShaderStageCreateInfo shaderStages[] = {
                { .stage = vk::ShaderStageFlagBits::eVertex,   .module = shaderModule, .pName = "skyVert" },
                { .stage = vk::ShaderStageFlagBits::eFragment, .module = shaderModule, .pName = "skyFrag" }
            };

            // No vertex buffers at all: the vertex shader builds the unit cube's 36 corners from
            // SV_VertexID (a hardcoded table), so the skybox needs no mesh upload of its own.
            vk::PipelineVertexInputStateCreateInfo   vertexInputInfo{};
            vk::PipelineInputAssemblyStateCreateInfo inputAssembly{ .topology = vk::PrimitiveTopology::eTriangleList };

            std::vector<vk::DynamicState> dynamicStates = { vk::DynamicState::eViewport, vk::DynamicState::eScissor };
            vk::PipelineDynamicStateCreateInfo dynamicState{
                .dynamicStateCount = static_cast<uint32_t>(dynamicStates.size()),
                .pDynamicStates    = dynamicStates.data()
            };
            vk::PipelineViewportStateCreateInfo viewportState{ .viewportCount = 1, .scissorCount = 1 };

            // The camera sits INSIDE the cube, so its faces are seen from the back; simplest to not
            // cull at all (36 vertices - the cost is nothing).
            vk::PipelineRasterizationStateCreateInfo rasterizer{
                .depthClampEnable        = vk::False,
                .rasterizerDiscardEnable = vk::False,
                .polygonMode             = vk::PolygonMode::eFill,
                .cullMode                = vk::CullModeFlagBits::eNone,
                .frontFace               = vk::FrontFace::eCounterClockwise,
                .depthBiasEnable         = vk::False,
                .lineWidth               = 1.0f
            };
            vk::PipelineMultisampleStateCreateInfo multisampling{ .rasterizationSamples = vk::SampleCountFlagBits::e1, .sampleShadingEnable = vk::False };
            // Both outputs written as they are; the sky writes the line data's clear value
            // ("nothing here"). The two states must be identical: the independentBlend device
            // feature (different states per attachment) is not enabled.
            const vk::PipelineColorBlendAttachmentState colorBlendAttachment{
                .blendEnable    = vk::False,
                .colorWriteMask = vk::ColorComponentFlagBits::eR | vk::ColorComponentFlagBits::eG | vk::ColorComponentFlagBits::eB | vk::ColorComponentFlagBits::eA };
            const vk::PipelineColorBlendAttachmentState colorBlendAttachments[2] = { colorBlendAttachment, colorBlendAttachment };
            vk::PipelineColorBlendStateCreateInfo colorBlending{
                .logicOpEnable   = vk::False,
                .logicOp         = vk::LogicOp::eCopy,
                .attachmentCount = 2,
                .pAttachments    = colorBlendAttachments
            };

            // Drawn AFTER the opaque meshes: the vertex shader pins every sky fragment to the far
            // plane (depth exactly 1.0, via clip.xyww), so LESS_OR_EQUAL against the 1.0 clear value
            // passes only where no mesh was drawn - no overdraw behind geometry, and nothing to
            // write back (the sky is by definition the farthest thing there is).
            vk::PipelineDepthStencilStateCreateInfo depthStencil{
                .depthTestEnable       = vk::True,
                .depthWriteEnable      = vk::False,
                .depthCompareOp        = vk::CompareOp::eLessOrEqual,
                .depthBoundsTestEnable = vk::False,
                .stencilTestEnable     = vk::False
            };

            // Set 0 = the SAME per-frame layout as the main pipeline (view/proj + exposure live in
            // FrameUniforms), set 1 = the cubemap. No push constants - which also makes this layout
            // NOT "compatible" with the main one for set 0 (compatibility requires identical push
            // constant ranges), so Renderer::DrawSkybox() rebinds set 0 itself.
            std::array<vk::DescriptorSetLayout, 2> setLayouts{ frameSetLayout, skySetLayout };
            vk::PipelineLayoutCreateInfo pipelineLayoutInfo{
                .setLayoutCount = static_cast<uint32_t>(setLayouts.size()),
                .pSetLayouts    = setLayouts.data()
            };
            m_skyLayout = vk::raii::PipelineLayout(context.GetDevice(), pipelineLayoutInfo);

            // The scene is drawn into the HDR image, not the swapchain (see kSceneColorFormat).
            const vk::Format colourFormats[2] = { colourFormat, RenderLayouts::kLineDataFormat };

            vk::StructureChain<vk::GraphicsPipelineCreateInfo, vk::PipelineRenderingCreateInfo> pipelineCreateInfoChain =
            {
                {
                    .stageCount          = 2,
                    .pStages             = shaderStages,
                    .pVertexInputState   = &vertexInputInfo,
                    .pInputAssemblyState = &inputAssembly,
                    .pViewportState      = &viewportState,
                    .pRasterizationState = &rasterizer,
                    .pMultisampleState   = &multisampling,
                    .pDepthStencilState  = &depthStencil,
                    .pColorBlendState    = &colorBlending,
                    .pDynamicState       = &dynamicState,
                    .layout              = m_skyLayout,
                    .renderPass          = nullptr
                },
                {.colorAttachmentCount = 2, .pColorAttachmentFormats = colourFormats, .depthAttachmentFormat = depthFormat }
            };
            // One pipeline per MSAA level (1, 2, 4 samples per pixel): the sample count is baked into a
            // pipeline and must match the target it draws into. `multisampling` is referenced by
            // pointer above, so changing it here changes what the next pipeline is built with.
            for (uint32_t i = 0; i < RenderLayouts::kMsaaLevels; ++i) {
                multisampling.rasterizationSamples = static_cast<vk::SampleCountFlagBits>(1u << i);
                m_skyPipelines[i] = vk::raii::Pipeline(context.GetDevice(), context.GetPipelineCache(), pipelineCreateInfoChain.get<vk::GraphicsPipelineCreateInfo>());
            }
        }
    }   // ScenePass::Create()

    void ScenePass::BuildMeshPipelines(VulkanContext& context, vk::ShaderModule shader, uint32_t msaaIndex,
                                       vk::raii::Pipeline& solid, vk::raii::Pipeline& cutout, vk::raii::Pipeline& additive,
                                       vk::raii::Pipeline& transparent) const {

        // Programmable stages (Vertex and Fragment shaders) ----------------------------------- //
        vk::PipelineShaderStageCreateInfo vertShaderStageInfo{
            .stage = vk::ShaderStageFlagBits::eVertex,
            .module = shader,
            .pName = "vertMain"
        };
        vk::PipelineShaderStageCreateInfo fragShaderStageInfo{
            .stage = vk::ShaderStageFlagBits::eFragment,
            .module = shader,
            .pName = "fragMain"
        };
        vk::PipelineShaderStageCreateInfo shaderStages[] = { vertShaderStageInfo, fragShaderStageInfo };

        // Fixed functions --------------------------------------------------------------------- //
        auto bindingDescription = Vertex::GetBindingDescription();
        auto attributeDescriptions = Vertex::GetAttributeDescriptions();
        vk::PipelineVertexInputStateCreateInfo vertexInputInfo{
            .vertexBindingDescriptionCount = 1,
            .pVertexBindingDescriptions = &bindingDescription,
            .vertexAttributeDescriptionCount = static_cast<uint32_t>(attributeDescriptions.size()),
            .pVertexAttributeDescriptions = attributeDescriptions.data()
        };
        vk::PipelineInputAssemblyStateCreateInfo inputAssembly{ .topology = vk::PrimitiveTopology::eTriangleList };

        // Set viewport to entire swapchain extent, make them dynamic for more flexibility in future.
        // Cull mode too (core in Vulkan 1.3): double-sided materials switch it off per draw.
        std::vector<vk::DynamicState> dynamicStates = { vk::DynamicState::eViewport, vk::DynamicState::eScissor,
            vk::DynamicState::eCullMode, vk::DynamicState::eFrontFace };
        vk::PipelineDynamicStateCreateInfo dynamicState = {
            .dynamicStateCount = static_cast<uint32_t>(dynamicStates.size()),
            .pDynamicStates = dynamicStates.data()
        };
        vk::PipelineViewportStateCreateInfo viewportState{ .viewportCount = 1, .scissorCount = 1 };

        vk::PipelineRasterizationStateCreateInfo rasterizer{
            .depthClampEnable = vk::False,
            .rasterizerDiscardEnable = vk::False,
            .polygonMode = vk::PolygonMode::eFill,
            .cullMode = vk::CullModeFlagBits::eBack,
            .frontFace = vk::FrontFace::eCounterClockwise,
            .depthBiasEnable = vk::False,
            .lineWidth = 1.0f
        };

        // Disable multisampling and color blending for now...
        vk::PipelineMultisampleStateCreateInfo multisampling{ .rasterizationSamples = vk::SampleCountFlagBits::e1, .sampleShadingEnable = vk::False };
        // Two outputs: the lit colour, and the line data the toon outline pass reads (both
        // written as they are; identical states, as independentBlend is not enabled).
        const vk::PipelineColorBlendAttachmentState colorBlendAttachment{
            .blendEnable = vk::False,
            .colorWriteMask = vk::ColorComponentFlagBits::eR | vk::ColorComponentFlagBits::eG | vk::ColorComponentFlagBits::eB | vk::ColorComponentFlagBits::eA };
        const vk::PipelineColorBlendAttachmentState colorBlendAttachments[2] = { colorBlendAttachment, colorBlendAttachment };
        vk::PipelineColorBlendStateCreateInfo colorBlending{
            .logicOpEnable = vk::False,
            .logicOp = vk::LogicOp::eCopy,
            .attachmentCount = 2,
            .pAttachments = colorBlendAttachments
        };

        // Depth testing so overlapping meshes sort correctly (a single hard-coded cube never
        // needed this; multiple/imported models will).
        vk::PipelineDepthStencilStateCreateInfo depthStencil{
            .depthTestEnable = vk::True,
            .depthWriteEnable = vk::True,
            .depthCompareOp = vk::CompareOp::eLess,
            .depthBoundsTestEnable = vk::False,
            .stencilTestEnable = vk::False
        };

        // The scene is drawn into the HDR image, not the swapchain (see kSceneColorFormat).
        const vk::Format colourFormats[2] = { m_colourFormat, RenderLayouts::kLineDataFormat };

        // Consolidate all information to create Graphics Pipeline.
        vk::StructureChain<vk::GraphicsPipelineCreateInfo, vk::PipelineRenderingCreateInfo> pipelineCreateInfoChain =
        {
            {
                .stageCount = 2,
                .pStages = shaderStages,
                .pVertexInputState = &vertexInputInfo,
                .pInputAssemblyState = &inputAssembly,
                .pViewportState = &viewportState,
                .pRasterizationState = &rasterizer,
                .pMultisampleState = &multisampling,
                .pDepthStencilState = &depthStencil,
                .pColorBlendState = &colorBlending,
                .pDynamicState = &dynamicState,
                .layout = m_meshLayout,
                .renderPass = nullptr
            },
            {.colorAttachmentCount = 2, .pColorAttachmentFormats = colourFormats, .depthAttachmentFormat = m_depthFormat }
        };
        // The sample count (1, 2 or 4 per pixel) is baked into a pipeline and must match the target
        // it draws into: this builds the pair for one level. `multisampling` is referenced by
        // pointer above, so setting it here sets what the pipelines are built with.
        // The pair: solid, and cut-out (the shader's kCutout specialization constant on, so only
        // cut-out materials pay for a shader that can discard).
        const vk::Bool32               cutoutOn = vk::True;
        const vk::SpecializationMapEntry cutoutEntry{ .constantID = 0, .offset = 0, .size = sizeof(vk::Bool32) };
        const vk::SpecializationInfo   cutoutInfo{ .mapEntryCount = 1, .pMapEntries = &cutoutEntry, .dataSize = sizeof(vk::Bool32), .pData = &cutoutOn };
        multisampling.rasterizationSamples = static_cast<vk::SampleCountFlagBits>(1u << msaaIndex);
        shaderStages[1].pSpecializationInfo = nullptr;
        solid = vk::raii::Pipeline(context.GetDevice(), context.GetPipelineCache(), pipelineCreateInfoChain.get<vk::GraphicsPipelineCreateInfo>());
        shaderStages[1].pSpecializationInfo = &cutoutInfo;
        cutout = vk::raii::Pipeline(context.GetDevice(), context.GetPipelineCache(), pipelineCreateInfoChain.get<vk::GraphicsPipelineCreateInfo>());

        // The third: additive ("glow") materials. The shader's kAdditive constant on (constant 1:
        // unlit colour out, zero line data), every output ADDED to what is there (the line data
        // adds zero, so the toon lines behind stay as they are - both attachments must share one
        // blend state, as for the particles), and the depth tested but not written, so glows do
        // not hide each other or what is drawn after them. colorBlending and depthStencil are
        // referenced by pointer above, as multisampling is.
        const vk::Bool32               additiveOn = vk::True;
        const vk::SpecializationMapEntry additiveEntry{ .constantID = 1, .offset = 0, .size = sizeof(vk::Bool32) };
        const vk::SpecializationInfo   additiveInfo{ .mapEntryCount = 1, .pMapEntries = &additiveEntry, .dataSize = sizeof(vk::Bool32), .pData = &additiveOn };
        const vk::PipelineColorBlendAttachmentState additiveAttachment{
            .blendEnable = vk::True,
            .srcColorBlendFactor = vk::BlendFactor::eOne,
            .dstColorBlendFactor = vk::BlendFactor::eOne,
            .colorBlendOp = vk::BlendOp::eAdd,
            .srcAlphaBlendFactor = vk::BlendFactor::eOne,
            .dstAlphaBlendFactor = vk::BlendFactor::eOne,
            .alphaBlendOp = vk::BlendOp::eAdd,
            .colorWriteMask = vk::ColorComponentFlagBits::eR | vk::ColorComponentFlagBits::eG | vk::ColorComponentFlagBits::eB | vk::ColorComponentFlagBits::eA };
        const vk::PipelineColorBlendAttachmentState additiveAttachments[2] = { additiveAttachment, additiveAttachment };
        colorBlending.pAttachments = additiveAttachments;
        depthStencil.depthWriteEnable = vk::False;
        // For this pipeline and the next the depth COMPARISON is dynamic state too (core in Vulkan
        // 1.3, as the cull mode is): a Projected material is drawn from its far faces where the scene
        // is in front of them, every other see-through one where it is behind, and one more pipeline
        // for every shader and MSAA level would be a lot to build for that. DrawQueue sets it.
        dynamicStates.push_back(vk::DynamicState::eDepthCompareOp);
        dynamicState.dynamicStateCount = static_cast<uint32_t>(dynamicStates.size());
        dynamicState.pDynamicStates    = dynamicStates.data();
        shaderStages[1].pSpecializationInfo = &additiveInfo;
        additive = vk::raii::Pipeline(context.GetDevice(), context.GetPipelineCache(), pipelineCreateInfoChain.get<vk::GraphicsPipelineCreateInfo>());

        // The fourth: transparent (alpha-blended) materials. The shader's kTransparent constant on
        // (constant 2: the lit colour times its alpha out, with that alpha; zero line data with zero
        // alpha), blended ONE + (1 - source alpha) - "premultiplied", the particles' blend - so the
        // colour is laid over what is behind it and the line data, again, is left as it is. Depth
        // tested, not written (still off from the additive pipeline above).
        const vk::Bool32               transparentOn = vk::True;
        const vk::SpecializationMapEntry transparentEntry{ .constantID = 2, .offset = 0, .size = sizeof(vk::Bool32) };
        const vk::SpecializationInfo   transparentInfo{ .mapEntryCount = 1, .pMapEntries = &transparentEntry, .dataSize = sizeof(vk::Bool32), .pData = &transparentOn };
        const vk::PipelineColorBlendAttachmentState transparentAttachment{
            .blendEnable = vk::True,
            .srcColorBlendFactor = vk::BlendFactor::eOne,
            .dstColorBlendFactor = vk::BlendFactor::eOneMinusSrcAlpha,
            .colorBlendOp = vk::BlendOp::eAdd,
            .srcAlphaBlendFactor = vk::BlendFactor::eOne,
            .dstAlphaBlendFactor = vk::BlendFactor::eOneMinusSrcAlpha,
            .alphaBlendOp = vk::BlendOp::eAdd,
            .colorWriteMask = vk::ColorComponentFlagBits::eR | vk::ColorComponentFlagBits::eG | vk::ColorComponentFlagBits::eB | vk::ColorComponentFlagBits::eA };
        const vk::PipelineColorBlendAttachmentState transparentAttachments[2] = { transparentAttachment, transparentAttachment };
        colorBlending.pAttachments = transparentAttachments;
        depthStencil.depthWriteEnable = vk::False;
        shaderStages[1].pSpecializationInfo = &transparentInfo;
        transparent = vk::raii::Pipeline(context.GetDevice(), context.GetPipelineCache(), pipelineCreateInfoChain.get<vk::GraphicsPipelineCreateInfo>());

    }   // ScenePass::BuildMeshPipelines()

    void ScenePass::Record(vk::CommandBuffer cmd, PostTargets& t, vk::Image depthImage, vk::ImageView depthView, vk::Extent2D extent,
                           vk::DescriptorSet frameSet, const std::vector<DrawBatch>& meshes, vk::DescriptorSet skySet,
                           const std::vector<ParticleBatch>& particles, const std::vector<WaterDraw>& water,
                           const std::vector<WorldUIDraw>& worldUI) const {

        // Last sampled by the previous frame's bloom/tonemap; its contents are re-cleared.
        TransitionImageLayout(cmd, t.hdrImage.GetImage(), vk::ImageAspectFlagBits::eColor,
            vk::ImageLayout::eUndefined, vk::ImageLayout::eColorAttachmentOptimal,
            {}, vk::AccessFlagBits2::eColorAttachmentRead | vk::AccessFlagBits2::eColorAttachmentWrite,
            vk::PipelineStageFlagBits2::eFragmentShader | vk::PipelineStageFlagBits2::eColorAttachmentOutput,
            vk::PipelineStageFlagBits2::eColorAttachmentOutput);
        // With MSAA this is the depth resolve's target, and resolves write at the colour-attachment
        // stage (as colour-attachment writes), so that stage waits for the layout change too.
        TransitionImageLayout(cmd, depthImage, vk::ImageAspectFlagBits::eDepth,
            vk::ImageLayout::eUndefined, vk::ImageLayout::eDepthAttachmentOptimal,
            {}, vk::AccessFlagBits2::eDepthStencilAttachmentRead | vk::AccessFlagBits2::eDepthStencilAttachmentWrite | vk::AccessFlagBits2::eColorAttachmentWrite,
            vk::PipelineStageFlagBits2::eEarlyFragmentTests | vk::PipelineStageFlagBits2::eLateFragmentTests | vk::PipelineStageFlagBits2::eColorAttachmentOutput,
            vk::PipelineStageFlagBits2::eEarlyFragmentTests | vk::PipelineStageFlagBits2::eLateFragmentTests | vk::PipelineStageFlagBits2::eColorAttachmentOutput);
        // Last read by the previous frame's toon outline pass; re-cleared.
        TransitionImageLayout(cmd, t.lineData.GetImage(), vk::ImageAspectFlagBits::eColor,
            vk::ImageLayout::eUndefined, vk::ImageLayout::eColorAttachmentOptimal,
            {}, vk::AccessFlagBits2::eColorAttachmentRead | vk::AccessFlagBits2::eColorAttachmentWrite,
            vk::PipelineStageFlagBits2::eFragmentShader | vk::PipelineStageFlagBits2::eColorAttachmentOutput,
            vk::PipelineStageFlagBits2::eColorAttachmentOutput);

        // The depth copy is read through set 0 by any material whose shader asks for the scene's
        // depth, in whatever frame that is. It is put in the layout it is read in once, so that
        // a read before the first copy (a solid material that asks) is of a valid image.
        if (!t.depthCopyReady && *t.depthCopyView) {
            TransitionImageLayout(cmd, t.depthCopy.GetImage(), vk::ImageAspectFlagBits::eDepth,
                vk::ImageLayout::eUndefined, vk::ImageLayout::eShaderReadOnlyOptimal,
                {}, vk::AccessFlagBits2::eShaderSampledRead,
                vk::PipelineStageFlagBits2::eFragmentShader, vk::PipelineStageFlagBits2::eFragmentShader);
            t.depthCopyReady = true;
        }
        // The same for the colour copy (set 0's kSceneColourBinding).
        if (!t.sceneCopyReady && *t.sceneCopyView) {
            TransitionImageLayout(cmd, t.sceneCopy.GetImage(), vk::ImageAspectFlagBits::eColor,
                vk::ImageLayout::eUndefined, vk::ImageLayout::eShaderReadOnlyOptimal,
                {}, vk::AccessFlagBits2::eShaderSampledRead,
                vk::PipelineStageFlagBits2::eFragmentShader, vk::PipelineStageFlagBits2::eFragmentShader);
            t.sceneCopyReady = true;
        }

        vk::RenderingAttachmentInfo color{
            .imageView   = t.hdrView,
            .imageLayout = vk::ImageLayout::eColorAttachmentOptimal,
            .loadOp      = vk::AttachmentLoadOp::eClear,
            .storeOp     = vk::AttachmentStoreOp::eStore,
            .clearValue  = vk::ClearColorValue(0.05f, 0.05f, 0.06f, 1.0f)
        };
        // Cleared to all zeros: 1/depth 0 (infinitely far), no line - what the sky leaves.
        vk::RenderingAttachmentInfo lines{
            .imageView   = t.lineDataView,
            .imageLayout = vk::ImageLayout::eColorAttachmentOptimal,
            .loadOp      = vk::AttachmentLoadOp::eClear,
            .storeOp     = vk::AttachmentStoreOp::eStore,
            .clearValue  = vk::ClearColorValue(0.0f, 0.0f, 0.0f, 0.0f)
        };
        vk::RenderingAttachmentInfo depth{
            .imageView   = depthView,
            .imageLayout = vk::ImageLayout::eDepthAttachmentOptimal,
            .loadOp      = vk::AttachmentLoadOp::eClear,
            .storeOp     = vk::AttachmentStoreOp::eStore,   // the debug lines of the final pass test against it
            .clearValue  = vk::ClearDepthStencilValue(1.0f, 0)
        };
        // MSAA: draw into the multisampled pair instead. When the pass ends the GPU resolves them
        // into the images set up above - colour by averaging the samples of each pixel (that is
        // the anti-aliasing), depth by taking one sample - so everything after this pass (bloom,
        // tonemap, debug lines, outline) carries on with ordinary one-sample images.
        const bool msaa = t.samples > 1 && *t.msaaColorView && *t.msaaDepthView && *t.msaaLineDataView;
        // Water in sight: two halves (see ScenePass.h). The first half then keeps what it drew
        // (the multisampled images too), so the second can carry on drawing into it.
        const bool withWater = !water.empty() && *t.waterSet && *t.sceneCopyView && *t.depthCopyView;
        // A see-through material that reads the scene's depth needs the two halves too: it is
        // drawn in the second, after the depth so far has been copied for it.
        bool depthReaders = false;
        if (*t.depthCopyView) {
            for (const DrawBatch& batch : meshes) {
                const GpuMaterial& mat = m_resources.Materials()[batch.material.id];
                if ((mat.data.additive || mat.data.transparent) && m_shaders.ReadsSceneDepth(mat.data.shader)) { depthReaders = true; break; }
            }
        }
        // So do particles with a soft distance (ParticlePush::soft): they are drawn in the second
        // half anyway, and read the same copy.
        bool softParticles = false;
        if (*t.depthCopyView) {
            for (const ParticleBatch& batch : particles) {
                // (A batch drawn with a material's surface counts: its surface may ask about the depth.)
                if (batch.push.soft.x > 0.0f || batch.material.IsValid()) { softParticles = true; break; }
            }
        }
        // A see-through material (or a particle's material) that reads the scene's COLOUR, to bend
        // what is behind it: the colour is copied with the depth. (ReadsSceneDepth is true for such
        // a shader too, so depthReaders / softParticles above already count it.)
        bool colourReaders = false;
        if (*t.sceneCopyView && *t.depthCopyView) {
            for (const DrawBatch& batch : meshes) {
                const GpuMaterial& mat = m_resources.Materials()[batch.material.id];
                if ((mat.data.additive || mat.data.transparent) && m_shaders.ReadsSceneColour(mat.data.shader)) { colourReaders = true; break; }
            }
            for (const ParticleBatch& batch : particles) {
                if (colourReaders) { break; }
                if (batch.material.IsValid() && m_shaders.ReadsSceneColour(m_resources.Materials()[batch.material.id].data.shader)) { colourReaders = true; }
            }
        }
        const bool twoHalves = withWater || depthReaders || softParticles;
        const vk::AttachmentStoreOp msaaStore = twoHalves ? vk::AttachmentStoreOp::eStore : vk::AttachmentStoreOp::eDontCare;
        if (msaa) {
            TransitionImageLayout(cmd, t.msaaColor.GetImage(), vk::ImageAspectFlagBits::eColor,
                vk::ImageLayout::eUndefined, vk::ImageLayout::eColorAttachmentOptimal,
                {}, vk::AccessFlagBits2::eColorAttachmentRead | vk::AccessFlagBits2::eColorAttachmentWrite,
                vk::PipelineStageFlagBits2::eColorAttachmentOutput, vk::PipelineStageFlagBits2::eColorAttachmentOutput);
            TransitionImageLayout(cmd, t.msaaDepth.GetImage(), vk::ImageAspectFlagBits::eDepth,
                vk::ImageLayout::eUndefined, vk::ImageLayout::eDepthAttachmentOptimal,
                {}, vk::AccessFlagBits2::eDepthStencilAttachmentRead | vk::AccessFlagBits2::eDepthStencilAttachmentWrite,
                vk::PipelineStageFlagBits2::eEarlyFragmentTests | vk::PipelineStageFlagBits2::eLateFragmentTests,
                vk::PipelineStageFlagBits2::eEarlyFragmentTests | vk::PipelineStageFlagBits2::eLateFragmentTests);

            color.imageView          = t.msaaColorView;
            color.resolveMode        = vk::ResolveModeFlagBits::eAverage;
            color.resolveImageView   = t.hdrView;
            color.resolveImageLayout = vk::ImageLayout::eColorAttachmentOptimal;
            color.storeOp            = msaaStore;   // otherwise only the resolved image is kept

            // Line data averages too: at an object's edge the pixel gets a mix of the two
            // surfaces, which the outline pass's tests treat as a soft step.
            TransitionImageLayout(cmd, t.msaaLineData.GetImage(), vk::ImageAspectFlagBits::eColor,
                vk::ImageLayout::eUndefined, vk::ImageLayout::eColorAttachmentOptimal,
                {}, vk::AccessFlagBits2::eColorAttachmentRead | vk::AccessFlagBits2::eColorAttachmentWrite,
                vk::PipelineStageFlagBits2::eColorAttachmentOutput, vk::PipelineStageFlagBits2::eColorAttachmentOutput);
            lines.imageView          = t.msaaLineDataView;
            lines.resolveMode        = vk::ResolveModeFlagBits::eAverage;
            lines.resolveImageView   = t.lineDataView;
            lines.resolveImageLayout = vk::ImageLayout::eColorAttachmentOptimal;
            lines.storeOp            = msaaStore;

            depth.imageView          = t.msaaDepthView;
            depth.resolveMode        = vk::ResolveModeFlagBits::eSampleZero;
            depth.resolveImageView   = depthView;
            depth.resolveImageLayout = vk::ImageLayout::eDepthAttachmentOptimal;
            depth.storeOp            = msaaStore;
        }

        const uint32_t samples = msaa ? t.samples : 1;
        {
            const vk::RenderingAttachmentInfo colourAttachments[2] = { color, lines };
            vk::RenderingInfo renderingInfo{
                .renderArea           = { .offset = { 0, 0 }, .extent = extent },
                .layerCount           = 1,
                .colorAttachmentCount = 2,
                .pColorAttachments    = colourAttachments,
                .pDepthAttachment     = &depth
            };
            static const std::vector<ParticleBatch> kNoParticles;
            static const std::vector<WorldUIDraw> kNoWorldUI;
            cmd.beginRendering(renderingInfo);
            DrawQueue(cmd, samples, extent, frameSet, meshes, skySet, twoHalves ? kNoParticles : particles, twoHalves ? kNoWorldUI : worldUI,
                      depthReaders ? DrawPart::BeforeCopy : DrawPart::All);
            cmd.endRendering();
        }

        if (twoHalves) {
            // Copies of the scene so far (the depth; the colour too for the water to read), then the
            // second half: the same attachments, loaded instead of cleared (and resolved again at its end).
            // The depth copy is what the water, the depth-reading materials and the soft particles read.
            CopyForWater(cmd, t, depthImage, extent, msaa, withWater || colourReaders);
            color.loadOp = vk::AttachmentLoadOp::eLoad;
            lines.loadOp = vk::AttachmentLoadOp::eLoad;
            depth.loadOp = vk::AttachmentLoadOp::eLoad;
            if (msaa) {
                color.storeOp = vk::AttachmentStoreOp::eDontCare;
                lines.storeOp = vk::AttachmentStoreOp::eDontCare;
                depth.storeOp = vk::AttachmentStoreOp::eDontCare;
            }
            const vk::RenderingAttachmentInfo colourAttachments[2] = { color, lines };
            vk::RenderingInfo renderingInfo{
                .renderArea           = { .offset = { 0, 0 }, .extent = extent },
                .layerCount           = 1,
                .colorAttachmentCount = 2,
                .pColorAttachments    = colourAttachments,
                .pDepthAttachment     = &depth
            };
            cmd.beginRendering(renderingInfo);
            cmd.setViewport(0, vk::Viewport(0.0f, static_cast<float>(extent.height), static_cast<float>(extent.width), -static_cast<float>(extent.height), 0.0f, 1.0f));
            cmd.setScissor(0, vk::Rect2D(vk::Offset2D(0, 0), extent));
            if (withWater) { m_water.Record(cmd, samples, frameSet, *t.waterSet, water); }
            if (depthReaders) {
                // The see-through materials that read the depth just copied: over the water, under the particles.
                static const std::vector<ParticleBatch> kNoParticles;
                static const std::vector<WorldUIDraw> kNoWorldUI;
                DrawQueue(cmd, samples, extent, frameSet, meshes, vk::DescriptorSet{}, kNoParticles, kNoWorldUI, DrawPart::AfterCopy);
            }
            m_particles.Record(cmd, samples, frameSet, particles);   // over the water: splashes, smoke
            m_worldUI.Record(cmd, samples, frameSet, worldUI);   // over both: signs above the water stay readable
            cmd.endRendering();
        }

        TransitionImageLayout(cmd, t.hdrImage.GetImage(), vk::ImageAspectFlagBits::eColor,
            vk::ImageLayout::eColorAttachmentOptimal, vk::ImageLayout::eShaderReadOnlyOptimal,
            vk::AccessFlagBits2::eColorAttachmentWrite, vk::AccessFlagBits2::eShaderSampledRead,
            vk::PipelineStageFlagBits2::eColorAttachmentOutput, vk::PipelineStageFlagBits2::eFragmentShader);
        TransitionImageLayout(cmd, t.lineData.GetImage(), vk::ImageAspectFlagBits::eColor,
            vk::ImageLayout::eColorAttachmentOptimal, vk::ImageLayout::eShaderReadOnlyOptimal,
            vk::AccessFlagBits2::eColorAttachmentWrite, vk::AccessFlagBits2::eShaderSampledRead,
            vk::PipelineStageFlagBits2::eColorAttachmentOutput, vk::PipelineStageFlagBits2::eFragmentShader);

    }   // ScenePass::Record()

    void ScenePass::CopyForWater(vk::CommandBuffer cmd, PostTargets& t, vk::Image depthImage, vk::Extent2D extent, bool msaa, bool withColour) const {

        // What the first half wrote: colour (and, with MSAA, the resolves into the one-sample
        // images) at the colour-attachment stage; depth at the depth-test stages. Resolve writes
        // count as colour-attachment writes, depth resolves included.
        const vk::PipelineStageFlags2 depthStages = vk::PipelineStageFlagBits2::eEarlyFragmentTests | vk::PipelineStageFlagBits2::eLateFragmentTests
                                                  | vk::PipelineStageFlagBits2::eColorAttachmentOutput;
        const vk::AccessFlags2        depthWrites = vk::AccessFlagBits2::eDepthStencilAttachmentWrite | vk::AccessFlagBits2::eColorAttachmentWrite;

        // Sources and destinations into copy layouts. The copies were last read by the previous
        // frame's fragment shaders (the water; materials that read the depth); their old contents
        // don't matter. The colour is only copied for the water (withColour).
        if (withColour) {
            TransitionImageLayout(cmd, t.hdrImage.GetImage(), vk::ImageAspectFlagBits::eColor,
                vk::ImageLayout::eColorAttachmentOptimal, vk::ImageLayout::eTransferSrcOptimal,
                vk::AccessFlagBits2::eColorAttachmentWrite, vk::AccessFlagBits2::eTransferRead,
                vk::PipelineStageFlagBits2::eColorAttachmentOutput, vk::PipelineStageFlagBits2::eCopy);
        }
        TransitionImageLayout(cmd, depthImage, vk::ImageAspectFlagBits::eDepth,
            vk::ImageLayout::eDepthAttachmentOptimal, vk::ImageLayout::eTransferSrcOptimal,
            depthWrites, vk::AccessFlagBits2::eTransferRead,
            depthStages, vk::PipelineStageFlagBits2::eCopy);
        if (withColour) {
            TransitionImageLayout(cmd, t.sceneCopy.GetImage(), vk::ImageAspectFlagBits::eColor,
                vk::ImageLayout::eUndefined, vk::ImageLayout::eTransferDstOptimal,
                {}, vk::AccessFlagBits2::eTransferWrite,
                vk::PipelineStageFlagBits2::eFragmentShader, vk::PipelineStageFlagBits2::eCopy);
        }
        TransitionImageLayout(cmd, t.depthCopy.GetImage(), vk::ImageAspectFlagBits::eDepth,
            vk::ImageLayout::eUndefined, vk::ImageLayout::eTransferDstOptimal,
            {}, vk::AccessFlagBits2::eTransferWrite,
            vk::PipelineStageFlagBits2::eFragmentShader, vk::PipelineStageFlagBits2::eCopy);

        const auto copy = [&](vk::Image from, vk::Image to, vk::ImageAspectFlags aspect) {
            const vk::ImageSubresourceLayers layers{ .aspectMask = aspect, .mipLevel = 0, .baseArrayLayer = 0, .layerCount = 1 };
            const vk::ImageCopy region{ .srcSubresource = layers, .srcOffset = { 0, 0, 0 }, .dstSubresource = layers, .dstOffset = { 0, 0, 0 },
                                        .extent = { extent.width, extent.height, 1 } };
            cmd.copyImage(from, vk::ImageLayout::eTransferSrcOptimal, to, vk::ImageLayout::eTransferDstOptimal, region);
        };
        if (withColour) { copy(t.hdrImage.GetImage(), t.sceneCopy.GetImage(), vk::ImageAspectFlagBits::eColor); }
        copy(depthImage, t.depthCopy.GetImage(), vk::ImageAspectFlagBits::eDepth);

        // The copies, ready to be sampled (by the water; by materials that read the depth).
        if (withColour) {
            TransitionImageLayout(cmd, t.sceneCopy.GetImage(), vk::ImageAspectFlagBits::eColor,
                vk::ImageLayout::eTransferDstOptimal, vk::ImageLayout::eShaderReadOnlyOptimal,
                vk::AccessFlagBits2::eTransferWrite, vk::AccessFlagBits2::eShaderSampledRead,
                vk::PipelineStageFlagBits2::eCopy, vk::PipelineStageFlagBits2::eFragmentShader);
        }
        TransitionImageLayout(cmd, t.depthCopy.GetImage(), vk::ImageAspectFlagBits::eDepth,
            vk::ImageLayout::eTransferDstOptimal, vk::ImageLayout::eShaderReadOnlyOptimal,
            vk::AccessFlagBits2::eTransferWrite, vk::AccessFlagBits2::eShaderSampledRead,
            vk::PipelineStageFlagBits2::eCopy, vk::PipelineStageFlagBits2::eFragmentShader);

        // The originals back to attachments for the second half (loaded, or with MSAA written
        // again by its resolve).
        if (withColour) {
            TransitionImageLayout(cmd, t.hdrImage.GetImage(), vk::ImageAspectFlagBits::eColor,
                vk::ImageLayout::eTransferSrcOptimal, vk::ImageLayout::eColorAttachmentOptimal,
                {}, vk::AccessFlagBits2::eColorAttachmentRead | vk::AccessFlagBits2::eColorAttachmentWrite,
                vk::PipelineStageFlagBits2::eCopy, vk::PipelineStageFlagBits2::eColorAttachmentOutput);
        }
        TransitionImageLayout(cmd, depthImage, vk::ImageAspectFlagBits::eDepth,
            vk::ImageLayout::eTransferSrcOptimal, vk::ImageLayout::eDepthAttachmentOptimal,
            {}, vk::AccessFlagBits2::eDepthStencilAttachmentRead | vk::AccessFlagBits2::eDepthStencilAttachmentWrite | vk::AccessFlagBits2::eColorAttachmentWrite,
            vk::PipelineStageFlagBits2::eCopy, depthStages);

        // The attachments not copied are carried straight over from one half to the other: what
        // the first half wrote must be visible to the second half's loads (and resolves).
        const auto carryColour = [&](vk::Image image) {
            TransitionImageLayout(cmd, image, vk::ImageAspectFlagBits::eColor,
                vk::ImageLayout::eColorAttachmentOptimal, vk::ImageLayout::eColorAttachmentOptimal,
                vk::AccessFlagBits2::eColorAttachmentWrite, vk::AccessFlagBits2::eColorAttachmentRead | vk::AccessFlagBits2::eColorAttachmentWrite,
                vk::PipelineStageFlagBits2::eColorAttachmentOutput, vk::PipelineStageFlagBits2::eColorAttachmentOutput);
        };
        carryColour(t.lineData.GetImage());
        if (!withColour) { carryColour(t.hdrImage.GetImage()); }   // not copied this time: carried over like the line data
        if (msaa) {
            carryColour(t.msaaColor.GetImage());
            carryColour(t.msaaLineData.GetImage());
            TransitionImageLayout(cmd, t.msaaDepth.GetImage(), vk::ImageAspectFlagBits::eDepth,
                vk::ImageLayout::eDepthAttachmentOptimal, vk::ImageLayout::eDepthAttachmentOptimal,
                vk::AccessFlagBits2::eDepthStencilAttachmentWrite,
                vk::AccessFlagBits2::eDepthStencilAttachmentRead | vk::AccessFlagBits2::eDepthStencilAttachmentWrite,
                vk::PipelineStageFlagBits2::eEarlyFragmentTests | vk::PipelineStageFlagBits2::eLateFragmentTests,
                vk::PipelineStageFlagBits2::eEarlyFragmentTests | vk::PipelineStageFlagBits2::eLateFragmentTests);
        }

    }   // ScenePass::CopyForWater()

    void ScenePass::DrawQueue(vk::CommandBuffer cmd, uint32_t samples, vk::Extent2D extent, vk::DescriptorSet cameraSet,
                              const std::vector<DrawBatch>& meshes, vk::DescriptorSet skySet, const std::vector<ParticleBatch>& particles,
                              const std::vector<WorldUIDraw>& worldUI, DrawPart part) const {

        const std::vector<DrawBatch>& batches = meshes;

        // Starts on the built-in shader's solid pipeline; each material then binds its own shader's
        // (below). Every mesh pipeline shares m_meshLayout, so the sets stay bound across them.
        const uint32_t msaa = RenderLayouts::MsaaIndex(samples);
        vk::Pipeline boundPipeline = m_shaders.Pipeline(MaterialShaderHandle{}, msaa, false);
        cmd.bindPipeline(vk::PipelineBindPoint::eGraphics, boundPipeline);
        cmd.setViewport(0, vk::Viewport(0.0f, static_cast<float>(extent.height), static_cast<float>(extent.width), -static_cast<float>(extent.height), 0.0f, 1.0f));
        cmd.setScissor(0, vk::Rect2D(vk::Offset2D(0, 0), extent));
        cmd.setCullMode(vk::CullModeFlagBits::eBack);
        cmd.setFrontFace(vk::FrontFace::eCounterClockwise);
        bool mirroredBound = false;
        // Which faces are drawn (the cull mode), and - for the see-through pipelines, which leave
        // it to be set - whether the depth test keeps what is BEHIND the scene (a Projected
        // material's far faces) instead of what is in front of it.
        SeeThroughOrder::Faces facesBound  = SeeThroughOrder::Faces::Near;
        bool                   behindBound = false;

        // Per-view data (camera, lights, instances, shadow map) is bound once for the whole pass.
        cmd.bindDescriptorSets(vk::PipelineBindPoint::eGraphics, *m_meshLayout, 0, cameraSet, nullptr);

        // One instanced draw per batch (PrepareView/AppendBatches). Batches are in (shader, material,
        // mesh) order, so the pipeline, the material set (set 1) and the mesh's buffers rebind only
        // on change.
        MeshHandle     boundMesh;       // starts Invalid
        MaterialHandle boundMaterial;   // starts Invalid
        bool           boundFading = false;   // boundMaterial was bound for faded objects
        uint32_t       indexCount = 0;  // of boundMesh
        // Rounds over the same batches: everything solid or cut-out now (round 0); after the sky
        // (below), the see-through materials by their order (MaterialData::order), lowest first, and
        // within one order the transparent ones (round 1: they come last in the list, one object per
        // batch, farthest first - RenderScene::BuildViewBatches) and then the additive ("glow") ones
        // (round 2). Neither writes depth, so the sky would otherwise be drawn over them. With every
        // order 0 these are the three rounds there always were (SeeThroughOrder.h).
        SeeThroughOrder::Seen seeThrough;   // which orders have something of each kind: found in round 0
        const auto drawMeshes = [&](int round, int order) {
        const bool additiveRound = round == SeeThroughOrder::kAdditiveRound;
        for (const DrawBatch& batch : batches) {

            if (batch.mirrored != mirroredBound) {
                cmd.setFrontFace(batch.mirrored ? vk::FrontFace::eClockwise : vk::FrontFace::eCounterClockwise);
                mirroredBound = batch.mirrored;
            }

            const GpuMaterial& mat  = m_resources.Materials()[batch.material.id];   // default-substituted when batched
            const int ownRound = SeeThroughOrder::RoundOf(mat.data.additive, mat.data.transparent);
            const int ownOrder = SeeThroughOrder::OrderOf(ownRound, mat.data.order);
            // A see-through material that reads the scene's depth waits for the copy, and so does one
            // whose order is above 0 (to stay after those): they are the only things the AfterCopy
            // part draws, and the only things the BeforeCopy part leaves out.
            if (part != DrawPart::All) {
                const bool late = SeeThroughOrder::Late(ownRound, ownRound != 0 && m_shaders.ReadsSceneDepth(mat.data.shader), ownOrder);
                if (!SeeThroughOrder::InPart(part, late)) { continue; }
            }
            if (ownRound != round || ownOrder != order) {   // another round's, or another order's
                if (round == SeeThroughOrder::kSolidRound) { seeThrough.Note(ownRound, ownOrder); }
                continue;
            }

            if (!(batch.material == boundMaterial) || batch.fading != boundFading) {
                boundFading = batch.fading;
                // The pipeline is the material's shader's - the one that can discard, for a cut-out
                // material and for objects that are partly faded (their holes are cut the same way:
                // SurfaceTemplate.slang; a solid material's own cutoff is 0, which cuts nothing).
                // While a shader's pipelines are still being built, its materials get the
                // built-in shader's (MaterialShaders::Pipeline). Double-sided materials draw
                // without culling.
                const vk::Pipeline pipeline = m_shaders.Pipeline(mat.data.shader, msaa, mat.data.alphaCutoff > 0.0f || batch.fading, additiveRound, round == SeeThroughOrder::kTransparentRound);
                if (pipeline != boundPipeline) {
                    cmd.bindPipeline(vk::PipelineBindPoint::eGraphics, pipeline);
                    boundPipeline = pipeline;
                }
                // A Projected see-through material is a volume drawn from its far faces, where the
                // scene is in front of them: its shader then draws the scene inside the volume, with
                // the camera outside it or in it (SeeThroughOrder.h). Never a solid one: round 0's
                // pipelines have the usual comparison built in.
                const bool projects = SeeThroughOrder::Projects(mat.data.additive, mat.data.transparent, mat.data.projected);
                const SeeThroughOrder::Faces faces = SeeThroughOrder::FacesOf(mat.data.doubleSided, projects);
                if (faces != facesBound) {
                    facesBound = faces;
                    cmd.setCullMode(faces == SeeThroughOrder::Faces::Far  ? vk::CullModeFlagBits::eFront
                                  : faces == SeeThroughOrder::Faces::Both ? vk::CullModeFlagBits::eNone : vk::CullModeFlagBits::eBack);
                }
                if (round != SeeThroughOrder::kSolidRound && projects != behindBound) {
                    behindBound = projects;
                    cmd.setDepthCompareOp(projects ? vk::CompareOp::eGreaterOrEqual : vk::CompareOp::eLess);
                }
                cmd.bindDescriptorSets(vk::PipelineBindPoint::eGraphics, *m_meshLayout, 1, *mat.descriptorSet, nullptr);
                // The material's settings (MakeMaterialPush), recorded into the command buffer (so
                // an Inspector slider change needs no GPU synchronization). Constant across the batch.
                cmd.pushConstants<PushConstants>(*m_meshLayout, kMeshPushStages, 0, mat.push);
                boundMaterial = batch.material;
            }

            if (!(batch.mesh == boundMesh)) {
                // Mesh validated when batched; a dynamic mesh binds this frame's buffers.
                indexCount = m_resources.BindMesh(cmd, batch.mesh);
                boundMesh  = batch.mesh;
            }

            // SV_VulkanInstanceID = firstInstance + i, which indexes the instance buffer directly.
            if (indexCount != 0) { cmd.drawIndexed(indexCount, batch.instanceCount, 0, 0, batch.firstInstance); }
        }
        };   // drawMeshes
        drawMeshes(SeeThroughOrder::kSolidRound, 0);

        // Sky last: it's depth-tested against everything drawn above, so only uncovered pixels
        // pay for it. Viewport/scissor are dynamic state and stay set across the pipeline switch.
        if (skySet) {
            cmd.bindPipeline(vk::PipelineBindPoint::eGraphics, *m_skyPipelines[RenderLayouts::MsaaIndex(samples)]);
            // Set 0 must be rebound even though the mesh pass just bound the same set: the skybox
            // layout has no push-constant range, so it isn't "compatible" with the main layout for
            // set 0 and the earlier binding is disturbed by this pipeline's layout.
            const std::array<vk::DescriptorSet, 2> sets{ cameraSet, skySet };
            cmd.bindDescriptorSets(vk::PipelineBindPoint::eGraphics, *m_skyLayout, 0, sets, nullptr);
            cmd.draw(36, 1, 0, 0);
        }

        // The see-through materials: over everything opaque and the sky, under the particles and
        // the world-space UI. The sky's pipeline has another layout, so set 0 is bound again and
        // nothing is assumed still bound.
        if (seeThrough.Any()) {
            const bool anyTransparent = seeThrough.transparent != 0;
            boundPipeline = m_shaders.Pipeline(MaterialShaderHandle{}, msaa, false, !anyTransparent, anyTransparent);
            cmd.bindPipeline(vk::PipelineBindPoint::eGraphics, boundPipeline);
            cmd.bindDescriptorSets(vk::PipelineBindPoint::eGraphics, *m_meshLayout, 0, cameraSet, nullptr);
            cmd.setCullMode(vk::CullModeFlagBits::eBack);
            cmd.setFrontFace(vk::FrontFace::eCounterClockwise);
            // The see-through pipelines' depth comparison is dynamic state, and binding a pipeline
            // that has it built in (the solid ones, the sky's) leaves it unset: set here, after the
            // last of those, and only see-through pipelines are bound from here to the particles.
            cmd.setDepthCompareOp(vk::CompareOp::eLess);
            mirroredBound = false;
            facesBound    = SeeThroughOrder::Faces::Near;
            behindBound   = false;
            boundMesh     = MeshHandle{};
            boundMaterial = MaterialHandle{};
            indexCount    = 0;
            SeeThroughOrder::ForEach(seeThrough, drawMeshes);
        }

        // Particles after everything opaque and the sky: they blend over what is behind them.
        m_particles.Record(cmd, samples, cameraSet, particles);

        // World-space UI last (WorldUIPass): over the particles, under nothing.
        m_worldUI.Record(cmd, samples, cameraSet, worldUI);

    }   // ScenePass::DrawQueue()

}   // NAMESPACE CRUCIBLE
