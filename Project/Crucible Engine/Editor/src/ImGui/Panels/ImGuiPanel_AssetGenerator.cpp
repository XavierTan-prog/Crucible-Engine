/*!
 * \file    ImGuiPanel_AssetGenerator.cpp
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.0
 *
 * \brief   The Asset Generator window (see ImGuiPanel_AssetGenerator.h).
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  step 2a: recipe picker, 3 x 3 preview, near/far, labels, seed table
 */
#include "ImGui/Panels/ImGuiPanel_AssetGenerator.h"

#include "AssetPipe/AssetPaths.h"
#include "Core.h"
#include "Graphics/RenderSystem.h"
#include "ProcGen/TreeGenerator.h"

#include <glm/gtc/matrix_transform.hpp>

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <system_error>

namespace Crucible {

	namespace {

		// Where the grid is parked: far above the scene like the Shader Graph's preview (which
		// uses (0, 5000, 0)), and 2 km to the side of it so the two never meet.
		constexpr glm::vec3 kPreviewPlace{ 2000.0f, 5000.0f, 0.0f };
		constexpr int       kGridSide   = 3;          // 3 x 3 trees
		constexpr int       kTileCount  = kGridSide * kGridSide;
		constexpr float     kGap        = 2.0f;       // metres between the widest crowns
		constexpr float     kScaleHeight = 2.0f;      // the scale capsule: the mech's height, metres
		constexpr char const* kRecipeFolder = "Generators/Trees";

		// Per-object colour (InstanceData::params: x emissive multiplier, yzw tint).
		constexpr glm::vec4 kGroundTint{ 1.0f, 0.42f, 0.40f, 0.36f };
		constexpr glm::vec4 kScaleTint{ 1.0f, 0.95f, 0.45f, 0.15f };
		constexpr glm::vec4 kNoTint{ 1.0f, 0.0f, 0.0f, 0.0f };

		ImVec4 const kErrorText{ 1.0f, 0.45f, 0.4f, 1.0f };
		ImVec4 const kWarnText{ 1.0f, 0.8f, 0.35f, 1.0f };

		MeshHandle Primitive(Renderer& renderer, char const* name) {
			for (MeshHandle const mesh : renderer.GetPrimitiveMeshes())
				if (renderer.GetMeshName(mesh) == name) return mesh;
			return MeshHandle{};
		}

		char const* ShapeName(ProcGen::CrownShape shape) {
			switch (shape) {
			case ProcGen::CrownShape::Cones: return "cones";
			case ProcGen::CrownShape::Blobs: return "blobs";
			default:                         return "none";
			}
		}

	}	// anonymous namespace

	AssetGeneratorPanel::AssetGeneratorPanel(Core& core) : m_core(core), m_preview(core.GetRenderer()) {}

	void AssetGeneratorPanel::Init() {
		m_panelName     = "Asset Generator";
		m_windowPadding = { 8.0f, 8.0f };
		m_docked        = false;   // floating, like the Shader Graph window
		m_flags         = ImGuiWindowFlags_NoScrollbar | ImGuiWindowFlags_NoScrollWithMouse;
	}

	void AssetGeneratorPanel::OpenRecipe(std::filesystem::path const& file) {
		RefreshRecipeList();
		LoadRecipe(file);
		Show();
	}

	void AssetGeneratorPanel::Update(float) {
		// The preview is only rendered while the window is open and has trees to show.
		m_preview.SetActive(m_visible && m_hasRecipe);
		if (!m_visible) { return; }

		if (!m_listed) {   // the first time the window opens: list the recipes, open the first
			m_listed = true;
			RefreshRecipeList();
			if (!m_recipeFiles.empty()) { LoadRecipe(m_recipeFiles.front()); }
		}
		if (m_regenerate) { Regenerate(); }

		ImGui::SetNextWindowSize({ 1280.0f, 720.0f }, ImGuiCond_FirstUseEver);
		if (m_makeFocus) { ImGui::SetNextWindowFocus(); m_makeFocus = false; }

		bool open = true;
		ImGui::PushStyleVar(ImGuiStyleVar_WindowPadding, m_windowPadding);
		if (ImGui::Begin(m_panelName.c_str(), &open, m_flags)) {
			ImGui::BeginChild("Sidebar", { 300.0f, 0.0f }, ImGuiChildFlags_Borders);
			DrawSidebar();
			ImGui::EndChild();
			ImGui::SameLine();
			ImGui::BeginChild("Preview", { 0.0f, 0.0f }, ImGuiChildFlags_Borders,
			                  ImGuiWindowFlags_NoScrollbar | ImGuiWindowFlags_NoScrollWithMouse);
			DrawPreview();
			ImGui::EndChild();
		}
		ImGui::End();
		ImGui::PopStyleVar();
		if (!open) { m_visible = false; }
	}

	// ---------------------------------------------------------------------------------------- //
	//  Recipes

	void AssetGeneratorPanel::RefreshRecipeList() {
		m_recipeFiles.clear();
		std::error_code error;
		std::filesystem::path const folder = AssetPath(kRecipeFolder);
		for (auto const& entry : std::filesystem::directory_iterator(folder, error)) {
			if (entry.is_regular_file(error) && entry.path().extension() == ".json") { m_recipeFiles.push_back(entry.path()); }
		}
		std::sort(m_recipeFiles.begin(), m_recipeFiles.end());
	}

	bool AssetGeneratorPanel::LoadRecipe(std::filesystem::path const& file) {
		m_warnings.clear();
		ProcGen::TreeRecipe recipe;
		if (!ProcGen::LoadTreeRecipe(file, recipe, m_warnings)) {
			m_warnings.push_back("Not opened: " + PathToUtf8(file.filename()));
			return false;
		}
		m_recipe     = std::move(recipe);
		m_recipeFile = file;
		m_hasRecipe  = true;
		m_regenerate = true;
		return true;
	}

	bool AssetGeneratorPanel::IsApproved(std::uint32_t seed) const {
		auto const& seeds = m_recipe.variants.approvedSeeds;
		return std::find(seeds.begin(), seeds.end(), seed) != seeds.end();
	}

	// ---------------------------------------------------------------------------------------- //
	//  Generation

	void AssetGeneratorPanel::Regenerate() {
		m_regenerate = false;
		m_tiles.clear();   // their GPU meshes are freed here (UploadedMesh)
		if (!m_hasRecipe) { return; }

		Renderer& renderer = m_core.GetRenderer();
		ProcGen::TreeGenerator const generator(m_recipe);
		m_tiles.reserve(kTileCount);
		float widest = 1.0f;
		m_tallest = 1.0f;
		for (int i = 0; i < kTileCount; ++i) {
			Tile tile;
			tile.seed = static_cast<std::uint32_t>(m_firstSeed + i);
			ProcGen::GenResult const result = generator.Generate(tile.seed);
			std::string const name = m_recipe.name + " #" + std::to_string(tile.seed);
			tile.nearMesh      = ProcGen::UploadedMesh(renderer, result.mesh, name);
			tile.farMesh       = ProcGen::UploadedMesh(renderer, result.farMesh, name + " far");
			tile.nearTriangles = result.mesh.TriangleCount();
			tile.farTriangles  = result.farMesh.TriangleCount();
			tile.boundsMin     = result.boundsMin;
			tile.boundsMax     = result.boundsMax;
			tile.overBudget    = m_recipe.maxTriangles > 0 && tile.nearTriangles > static_cast<std::size_t>(m_recipe.maxTriangles);
			widest    = (std::max)(widest, (std::max)(tile.boundsMax.x - tile.boundsMin.x, tile.boundsMax.z - tile.boundsMin.z));
			m_tallest = (std::max)(m_tallest, tile.boundsMax.y);
			m_tiles.push_back(std::move(tile));
		}

		// Space the grid by the widest crown, then place each tree (row 0 at the back).
		m_spacing = widest + kGap;
		for (int i = 0; i < kTileCount; ++i) {
			float const column = static_cast<float>(i % kGridSide - 1), row = static_cast<float>(i / kGridSide - 1);
			m_tiles[static_cast<std::size_t>(i)].place = kPreviewPlace + glm::vec3(column * m_spacing, 0.0f, row * m_spacing);
		}
	}

	void AssetGeneratorPanel::SubmitPreview() {
		Renderer& renderer = m_core.GetRenderer();
		MaterialHandle const material = renderer.GetDefaultMaterial();

		for (Tile const& tile : m_tiles) {
			ProcGen::UploadedMesh const& mesh = m_showFar ? tile.farMesh : tile.nearMesh;
			if (mesh.IsValid()) { renderer.Submit(mesh.Handle(), material, glm::translate(glm::mat4(1.0f), tile.place), kNoTint); }
		}

		// The ground: the built-in plane, stretched under the whole grid.
		float const groundSide = m_spacing * static_cast<float>(kGridSide) + 4.0f;
		if (MeshHandle const plane = Primitive(renderer, "Plane"); plane.IsValid()) {
			glm::vec3 low(-0.5f), high(0.5f);
			renderer.GetMeshBounds(plane, low, high);
			glm::vec3 const size = glm::max(high - low, glm::vec3(1e-3f));
			glm::mat4 model = glm::translate(glm::mat4(1.0f), kPreviewPlace - glm::vec3(0.0f, 0.02f, 0.0f));
			model = glm::scale(model, glm::vec3(groundSide / size.x, 1.0f, groundSide / size.z));
			renderer.Submit(plane, material, model, kGroundTint);
		}

		// The scale capsule: 2 m tall, standing at the grid's front-left corner.
		if (MeshHandle const capsule = Primitive(renderer, "Capsule"); capsule.IsValid()) {
			glm::vec3 low(-0.5f, -1.0f, -0.5f), high(0.5f, 1.0f, 0.5f);
			renderer.GetMeshBounds(capsule, low, high);
			float const scale = kScaleHeight / (std::max)(high.y - low.y, 1e-3f);
			glm::vec3 const corner = kPreviewPlace + glm::vec3(-1.5f * m_spacing, -low.y * scale, 1.5f * m_spacing);
			renderer.Submit(capsule, material, glm::scale(glm::translate(glm::mat4(1.0f), corner), glm::vec3(scale)), kScaleTint);
		}
	}

	// ---------------------------------------------------------------------------------------- //
	//  Drawing

	void AssetGeneratorPanel::DrawSidebar() {
		// Recipe.
		ImGui::TextUnformatted("Recipe");
		ImGui::SetNextItemWidth(-60.0f);
		std::string const current = m_hasRecipe ? PathToUtf8(m_recipeFile.stem()) : std::string("(none)");
		if (ImGui::BeginCombo("##recipe", current.c_str())) {
			for (std::filesystem::path const& file : m_recipeFiles) {
				std::string const name = PathToUtf8(file.stem());
				if (ImGui::Selectable(name.c_str(), file == m_recipeFile) && file != m_recipeFile) { LoadRecipe(file); }
			}
			if (m_recipeFiles.empty()) { ImGui::TextDisabled("No recipes in Assets/%s", kRecipeFolder); }
			ImGui::EndCombo();
		}
		ImGui::SameLine();
		if (ImGui::SmallButton("Reload")) {
			RefreshRecipeList();
			if (m_hasRecipe) { LoadRecipe(m_recipeFile); }
		}
		ImGui::SetItemTooltip("Read the recipe list and the open recipe from disk again.");

		for (std::string const& warning : m_warnings) {
			ImGui::PushStyleColor(ImGuiCol_Text, kWarnText);
			ImGui::TextWrapped("%s", warning.c_str());
			ImGui::PopStyleColor();
		}
		if (!m_hasRecipe) { return; }

		ImGui::TextDisabled("%s crown, %s, budget %d triangles", ShapeName(m_recipe.crown.shape),
		                    m_recipe.variants.useRandom ? "random variants" : "approved seeds", m_recipe.maxTriangles);
		ImGui::Separator();

		// Which seeds.
		ImGui::TextUnformatted("Seeds");
		ImGui::SetNextItemWidth(120.0f);
		int first = m_firstSeed;
		if (ImGui::InputInt("first", &first, 1, kTileCount)) {
			m_firstSeed = (std::max)(first, 0);
			m_regenerate = true;
		}
		ImGui::SameLine();
		if (ImGui::SmallButton("<") && m_firstSeed > 0) { m_firstSeed = (std::max)(0, m_firstSeed - kTileCount); m_regenerate = true; }
		ImGui::SameLine();
		if (ImGui::SmallButton(">")) { m_firstSeed += kTileCount; m_regenerate = true; }
		ImGui::SetItemTooltip("The next nine seeds.");

		ImGui::TextUnformatted("Detail");
		ImGui::SameLine();
		if (ImGui::RadioButton("Near", !m_showFar)) { m_showFar = false; }
		ImGui::SameLine();
		if (ImGui::RadioButton("Far", m_showFar)) { m_showFar = true; }
		ImGui::Checkbox("Labels", &m_showLabels);
		ImGui::Separator();

		// The shown seeds.
		if (ImGui::BeginTable("Tiles", 5, ImGuiTableFlags_RowBg | ImGuiTableFlags_BordersInnerH | ImGuiTableFlags_SizingStretchProp)) {
			ImGui::TableSetupColumn("Seed");
			ImGui::TableSetupColumn("Near");
			ImGui::TableSetupColumn("Far");
			ImGui::TableSetupColumn("Height");
			ImGui::TableSetupColumn("Approved");
			ImGui::TableHeadersRow();
			for (Tile const& tile : m_tiles) {
				ImGui::TableNextRow();
				ImGui::TableNextColumn(); ImGui::Text("%u", tile.seed);
				ImGui::TableNextColumn();
				if (tile.overBudget) { ImGui::TextColored(kErrorText, "%zu", tile.nearTriangles); }
				else { ImGui::Text("%zu", tile.nearTriangles); }
				ImGui::TableNextColumn(); ImGui::Text("%zu", tile.farTriangles);
				ImGui::TableNextColumn(); ImGui::Text("%.1f m", static_cast<double>(tile.boundsMax.y));
				ImGui::TableNextColumn(); ImGui::TextUnformatted(IsApproved(tile.seed) ? "yes" : "");
			}
			ImGui::EndTable();
		}
		ImGui::Spacing();
		ImGui::TextDisabled("Grid: back row first, left to right. The orange capsule is 2 m (the mech).");
		ImGui::TextDisabled("Editing the recipe and approving seeds come next (step 2b).");
	}

	void AssetGeneratorPanel::DrawPreview() {
		ImVec2 const area = ImGui::GetContentRegionAvail();
		if (area.x < 32.0f || area.y < 32.0f) { return; }
		auto const width = static_cast<uint32_t>(area.x), height = static_cast<uint32_t>(area.y);
		m_preview.Resize(width, height);

		Camera* camera = nullptr;
		if (m_preview.IsValid() && m_hasRecipe) {
			SubmitPreview();

			// The camera turning round the grid's middle, far enough out to see all of it.
			camera = &m_preview.GetCamera();
			camera->fovY  = 35.0f;
			camera->nearZ = 0.1f;
			camera->farZ  = 400.0f;
			camera->SetAspect(area.x, area.y);
			camera->yaw   = m_orbitYaw;
			camera->pitch = m_orbitPitch;
			glm::vec3 const target = kPreviewPlace + glm::vec3(0.0f, m_tallest * 0.4f, 0.0f);
			float const halfGrid = m_spacing * 1.5f;
			float const radius = std::sqrt(halfGrid * halfGrid * 2.0f + m_tallest * m_tallest * 0.25f);
			float const fit = (std::min)(camera->fovY, camera->fovY * camera->aspect);   // the narrower way
			float const distance = radius / std::sin(glm::radians(fit * 0.5f)) * m_orbitZoom;
			camera->position = target - camera->Forward() * distance;
		}

		// The image, with an invisible button over it for the mouse.
		ImVec2 const corner = ImGui::GetCursorScreenPos();
		m_preview.DrawImage(area);
		ImGui::SetCursorScreenPos(corner);
		ImGui::InvisibleButton("##preview", area);
		if (ImGui::IsItemActive() && ImGui::IsMouseDragging(ImGuiMouseButton_Left, 0.0f)) {
			m_orbitYaw += ImGui::GetIO().MouseDelta.x * 0.4f;
			m_orbitPitch = std::clamp(m_orbitPitch - ImGui::GetIO().MouseDelta.y * 0.4f, -85.0f, 10.0f);
		}
		if (ImGui::IsItemHovered()) {
			ImGui::SetItemKeyOwner(ImGuiKey_MouseWheelY);   // the wheel zooms here
			if (ImGui::GetIO().MouseWheel != 0.0f) { m_orbitZoom = std::clamp(m_orbitZoom * std::pow(0.9f, ImGui::GetIO().MouseWheel), 0.2f, 3.0f); }
		}
		ImGui::SetItemTooltip("Drag to turn, the wheel zooms.");

		// Labels over the trees: seed and triangles (red when over the budget).
		if (camera != nullptr && m_showLabels) {
			ImDrawList* draw = ImGui::GetWindowDrawList();
			glm::mat4 const viewProjection = camera->GetViewProjection();
			for (Tile const& tile : m_tiles) {
				glm::vec4 const clip = viewProjection * glm::vec4(tile.place + glm::vec3(0.0f, tile.boundsMax.y + 0.6f, 0.0f), 1.0f);
				if (clip.w <= 1e-4f) { continue; }   // behind the camera
				glm::vec2 const ndc = glm::vec2(clip) / clip.w;
				ImVec2 const at{ corner.x + (ndc.x * 0.5f + 0.5f) * area.x, corner.y + (0.5f - ndc.y * 0.5f) * area.y };
				char text[48];
				std::snprintf(text, sizeof text, "#%u  %zu", tile.seed, m_showFar ? tile.farTriangles : tile.nearTriangles);
				ImVec2 const size = ImGui::CalcTextSize(text);
				ImVec2 const topLeft{ at.x - size.x * 0.5f - 4.0f, at.y - size.y - 2.0f };
				draw->AddRectFilled(topLeft, { topLeft.x + size.x + 8.0f, topLeft.y + size.y + 4.0f }, IM_COL32(20, 20, 20, 170), 3.0f);
				ImU32 const colour = tile.overBudget && !m_showFar ? ImGui::GetColorU32(kErrorText)
				                   : IsApproved(tile.seed) ? IM_COL32(140, 230, 140, 255) : IM_COL32(235, 235, 235, 255);
				draw->AddText({ topLeft.x + 4.0f, topLeft.y + 2.0f }, colour, text);
			}
		}
	}

}	// namespace Crucible
