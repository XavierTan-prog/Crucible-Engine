#pragma once
/*************************************************************************
* \file:         AnimatorPreview.h
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          20 December 2026
* \brief         The Animator panel's preview (animation plan step 4b): one
*                model, posed by the panel, in a viewport of its own with a
*                camera that turns round it.
*
* \details
*    The model is drawn by render proxies of the preview's own, parked far
*    from the scene (AnimatorPreviewSetup::kPlace), as the Shader Graph
*    preview parks its mesh: nothing in the scene is made, changed or marked
*    unsaved, and the Scene view never picks it (its proxies carry no
*    entity). A floor and a grid stand under it. The pose is the panel's:
*    the selected state's clip at the Timeline's playhead, or the model's
*    rest pose.
*
*    Call Draw() every frame the preview is shown and Hide() every frame it
*    is not (folded, its panel closed, Play mode): a hidden preview draws
*    nothing and its viewport is not rendered.
**************************************************************************/
#include "Animation/AnimatorPreviewSetup.h"
#include "Animation/ModelPose.h"
#include <Graphics/ViewportPanel.h>
#include <imgui.h>
#include <memory>
#include <vector>

namespace Crucible {
    struct RenderedModel;

    class AnimatorPreview {
    public:
        explicit AnimatorPreview(Renderer& renderer);
        ~AnimatorPreview();
        AnimatorPreview(const AnimatorPreview&) = delete;
        AnimatorPreview& operator=(const AnimatorPreview&) = delete;

        struct Shown {
            ImVec2 min{ 0.0f, 0.0f }, max{ 0.0f, 0.0f };   // the image, in screen pixels
            bool posed = false;                             // false: the model could not be posed, nothing is drawn
        };
        // Draws `model` posed `time` seconds into its clip `clip` (InvalidModelIndex: its rest pose) into
        // the current ImGui window at the cursor, `size` big. The mouse over the image turns (drag),
        // moves (right or middle drag) and zooms (wheel) the camera; F or a double-click frames the
        // model again. root: the node the model is shown from (the MeshRenderer's modelRoot;
        // InvalidModelIndex = the whole model).
        Shown Draw(const std::shared_ptr<const RenderedModel>& model, uint32_t root, uint32_t clip, float time, ImVec2 size);
        // Every frame the preview is not drawn: its model hidden, its viewport not rendered. Cheap.
        void Hide();
        // The camera back on the whole model, from the first angle.
        void Reframe() { m_frame = true; m_orbit = {}; }

    private:
        struct Part {
            uint32_t node = 0, primitive = 0;
            RenderProxyHandle proxy;
        };
        void Build(const std::shared_ptr<const RenderedModel>& model, uint32_t root);
        void Release();

        Renderer& m_renderer;
        ViewportPanel m_viewport;
        std::shared_ptr<const RenderedModel> m_model;   // the model the parts are for (a hot reload brings a new one)
        uint32_t m_root = 0xFFFFFFFFu;                  // InvalidModelIndex
        std::vector<Part> m_parts;
        ModelPose m_pose;
        AnimatorPreviewSetup::Orbit m_orbit;
        glm::vec3 m_target{ 0.0f };   // the middle of the model as framed (world)
        float m_radius = 1.0f;
        bool m_frame = true;          // frame the model on the next pose
        bool m_shown = false;         // drawn last frame (Hide has something to hide)
        MeshHandle m_plane{};
        MaterialHandle m_floorMaterial{};
    };
}
