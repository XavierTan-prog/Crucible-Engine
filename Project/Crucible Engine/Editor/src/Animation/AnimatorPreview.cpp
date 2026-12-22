/*************************************************************************
* \file:         AnimatorPreview.cpp
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          20 December 2026
* \brief         See AnimatorPreview.h.
*
* \details
*    The model's parts are drawn as RenderExtractSystem draws an entity's
*    model: one render proxy per primitive of every node with a mesh, placed
*    at the node's pose and given its skin palette. Here the model's own
*    materials are used, and the proxies carry no entity (user data 0).
**************************************************************************/
#include "Animation/AnimatorPreview.h"
#include "Graphics/DebugDraw.h"
#include "Graphics/ModelBounds.h"
#include "Resources/RenderedModel.h"
#include <glm/gtc/matrix_transform.hpp>
#include <algorithm>
#include <cmath>

namespace Crucible {
    namespace Setup = AnimatorPreviewSetup;

    AnimatorPreview::AnimatorPreview(Renderer& renderer) : m_renderer(renderer), m_viewport(renderer) {
        m_viewport.SetDebugDraw(true);   // the grid under the model
        m_viewport.SetActive(false);     // until it is first drawn
    }

    AnimatorPreview::~AnimatorPreview() {
        Release();
        if (m_floorMaterial.IsValid()) m_renderer.DestroyMaterial(m_floorMaterial);
    }

    void AnimatorPreview::Release() {
        for (const Part& part : m_parts) m_renderer.DestroyRenderProxy(part.proxy);
        m_parts.clear();
        m_model.reset();
        m_root = InvalidModelIndex;
    }

    void AnimatorPreview::Build(const std::shared_ptr<const RenderedModel>& model, uint32_t root) {
        Release();
        m_model = model;
        m_root = root;
        m_frame = true;
        m_orbit.pan = glm::vec3(0.0f);
        m_orbit.zoom = 1.0f;
        const ModelResource& definition = *model->definition;
        // Every node with a mesh under the roots shown, as RenderExtractSystem::ExtractModel.
        std::vector<uint32_t> pending = definition.sceneRoots;
        if (root != InvalidModelIndex) {
            pending.clear();
            if (root < definition.nodes.size()) pending.push_back(root);
        }
        size_t visits = 0;
        while (!pending.empty() && visits++ <= definition.nodes.size()) {
            const uint32_t index = pending.back();
            pending.pop_back();
            if (index >= definition.nodes.size()) continue;
            const ModelNode& node = definition.nodes[index];
            pending.insert(pending.end(), node.children.begin(), node.children.end());
            if (node.mesh == InvalidModelIndex || node.mesh >= definition.meshes.size() ||
                node.mesh >= model->meshes.size() || node.mesh >= model->bounds.size()) continue;
            const auto primitives = static_cast<uint32_t>(definition.meshes[node.mesh].primitives.size());
            for (uint32_t primitive = 0; primitive < primitives; ++primitive) {
                if (primitive >= model->meshes[node.mesh].size() || primitive >= model->bounds[node.mesh].size()) continue;
                m_parts.push_back({ index, primitive, m_renderer.CreateRenderProxy(0) });   // 0: no entity
            }
        }
    }

    void AnimatorPreview::Hide() {
        if (!m_shown) return;
        for (const Part& part : m_parts) m_renderer.SetRenderProxy(part.proxy, {}, {}, glm::mat4(1.0f), false);
        m_viewport.SetActive(false);
        m_shown = false;
    }

    AnimatorPreview::Shown AnimatorPreview::Draw(const std::shared_ptr<const RenderedModel>& model, uint32_t root, uint32_t clip,
                                                 float time, ImVec2 size) {
        Shown shown;
        const float width = std::floor(std::max(size.x, 0.0f)), height = std::floor(std::max(size.y, 0.0f));
        if (!model || !model->definition || !(width >= 16.0f) || !(height >= 16.0f)) { Hide(); return shown; }
        if (model != m_model || root != m_root) Build(model, root);
        m_shown = true;
        m_viewport.SetActive(true);
        m_viewport.Resize(static_cast<uint32_t>(width), static_cast<uint32_t>(height));

        // ---- The pose: the clip at the playhead, else the model's rest pose ----
        const ModelResource& definition = *model->definition;
        bool valid = EvaluateModelPose(definition, clip, std::isfinite(time) ? time : 0.0f, m_pose);
        if (!valid && clip != InvalidModelIndex) valid = EvaluateModelPose(definition, InvalidModelIndex, 0.0f, m_pose);
        glm::mat4 rootInverse(1.0f);
        valid = valid && m_pose.global.size() == definition.nodes.size() && m_pose.palettes.size() == definition.nodes.size() &&
                ModelRootInverse(m_pose, root, rootInverse);
        const glm::mat4 modelToWorld = glm::translate(glm::mat4(1.0f), Setup::kPlace) * rootInverse;
        AABB drawn;   // what is drawn this frame, to frame it when asked
        for (const Part& part : m_parts) {
            if (!valid) { m_renderer.SetRenderProxy(part.proxy, {}, {}, glm::mat4(1.0f), false); continue; }
            const ModelNode& node = definition.nodes[part.node];
            const ModelPrimitive& primitive = definition.meshes[node.mesh].primitives[part.primitive];
            MaterialHandle material = primitive.material < model->materials.size() ? model->materials[primitive.material] : MaterialHandle{};
            if (!material.IsValid()) material = m_renderer.GetDefaultMaterial();
            const auto& palette = m_pose.palettes[part.node];
            const AABB bounds = EvaluateModelPrimitiveBounds(model->bounds[node.mesh][part.primitive], palette);
            const bool skinned = primitive.hasSkinning && node.skin != InvalidModelIndex;
            const bool visible = bounds.IsValid() && (!skinned || !palette.empty());
            const glm::mat4 matrix = modelToWorld * m_pose.global[part.node];
            m_renderer.SetRenderProxy(part.proxy, model->meshes[node.mesh][part.primitive], material, matrix, visible);
            m_renderer.SetRenderProxyAnimation(part.proxy, palette, bounds.min, bounds.max);
            if (visible && m_frame) drawn = AABB::Union(drawn, TransformModelBounds(bounds, matrix));
        }
        shown.posed = valid;
        if (m_frame && drawn.IsValid()) {
            const Setup::Framing framing = Setup::FrameBox(drawn.min, drawn.max);
            if (framing.valid) { m_target = framing.target; m_radius = framing.radius; m_frame = false; }
        }

        // ---- The camera, turning round the model ----
        const Setup::View view = Setup::OrbitView(m_target, m_radius, m_orbit, width / height);
        if (m_viewport.IsValid()) {
            Camera& camera = m_viewport.GetCamera();
            camera.useBasis = false;
            camera.fovY = Setup::kFovY;
            camera.yaw = m_orbit.yaw;
            camera.pitch = std::clamp(m_orbit.pitch, -89.0f, 89.0f);
            camera.position = view.position;
            camera.nearZ = view.nearZ;
            camera.farZ = view.farZ;
        }

        // ---- The floor and the grid, at the model's ground (its y = 0) ----
        if (valid) {
            const float ground = (modelToWorld * glm::vec4(0.0f, 0.0f, 0.0f, 1.0f)).y;
            if (!m_plane.IsValid())
                for (const MeshHandle mesh : m_renderer.GetPrimitiveMeshes())
                    if (m_renderer.GetMeshName(mesh) == "Plane") { m_plane = mesh; break; }
            if (!m_floorMaterial.IsValid()) {
                MaterialData data;
                data.factors.albedoTint = glm::vec4(0.11f, 0.12f, 0.13f, 1.0f);
                data.factors.metallicFactor = 0.0f;
                data.factors.roughnessFactor = 0.95f;
                m_floorMaterial = m_renderer.CreateMaterial(data);
            }
            if (m_plane.IsValid() && m_floorMaterial.IsValid())
                m_renderer.Submit(m_plane, m_floorMaterial, Setup::FloorPlacement(m_target, ground, m_radius));
            const float spacing = Setup::GridSpacing(m_radius);
            DebugStyle style;
            style.color = glm::vec4(0.36f, 0.39f, 0.44f, 1.0f);
            style.depthTest = true;
            style.category = DebugCategory::Grid;
            DebugDraw::Grid({ m_target.x, ground + m_radius * 0.002f, m_target.z }, Setup::GridHalfCells(m_radius, spacing), spacing, style);
        }

        // ---- The image, with the mouse over it ----
        const ImVec2 corner = ImGui::GetCursorScreenPos();
        m_viewport.DrawImage({ width, height });
        ImGui::SetCursorScreenPos(corner);
        ImGui::InvisibleButton("##AnimatorPreviewImage", { width, height },
                               ImGuiButtonFlags_MouseButtonLeft | ImGuiButtonFlags_MouseButtonRight | ImGuiButtonFlags_MouseButtonMiddle);
        const ImGuiIO& io = ImGui::GetIO();
        if (ImGui::IsItemActive() && (io.MouseDelta.x != 0.0f || io.MouseDelta.y != 0.0f)) {
            if (ImGui::IsMouseDown(ImGuiMouseButton_Left)) Setup::Turn(m_orbit, io.MouseDelta.x, io.MouseDelta.y);
            else m_orbit.pan += Setup::PanBy(view, io.MouseDelta.x, io.MouseDelta.y, height);
        }
        if (ImGui::IsItemHovered()) {
            ImGui::SetItemKeyOwner(ImGuiKey_MouseWheelY);   // the wheel zooms here; it does not scroll the panel
            if (io.MouseWheel != 0.0f) Setup::ZoomBy(m_orbit, io.MouseWheel);
            if (ImGui::IsMouseDoubleClicked(ImGuiMouseButton_Left) || (!io.WantTextInput && ImGui::IsKeyPressed(ImGuiKey_F, false))) Reframe();
        }
        shown.min = corner;
        shown.max = { corner.x + width, corner.y + height };
        return shown;
    }
}
