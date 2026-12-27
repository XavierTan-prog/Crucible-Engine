/*!
 * \file    ImGuiPanel_AssetGenerator.cpp
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    7 December 2026
 * \version 1.2
 *
 * \brief   The Asset Generator window (see ImGuiPanel_AssetGenerator.h).
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  step 2a: recipe picker, 3 x 3 preview, near/far, labels, seed table
 *   - v1.1  step 2b: recipe editing, approving seeds, approved-only view,
 *           Save / Revert / Save as, unsaved-changes prompt
 *   - v1.2  phase 3a: a save refreshes the Asset Browser, so trees in the open
 *           scene (ProceduralModel) pick up the new recipe at once
 */
#include "ImGui/Panels/ImGuiPanel_AssetGenerator.h"

#include "AssetPipe/AssetPaths.h"
#include "ImGui/Panels/ImGuiPanel_AssetBrowser.h"
#include "Core.h"
#include "Graphics/RenderSystem.h"
#include "ProcGen/TreeGenerator.h"

#include <glm/gtc/matrix_transform.hpp>

#include <algorithm>
#include <cctype>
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
		constexpr char const* kDiscardPopup = "Unsaved changes##AssetGenerator";
		constexpr char const* kSaveAsPopup  = "Save recipe as##AssetGenerator";

		// Per-object colour (InstanceData::params: x emissive multiplier, yzw tint).
		constexpr glm::vec4 kGroundTint{ 1.0f, 0.42f, 0.40f, 0.36f };
		constexpr glm::vec4 kScaleTint{ 1.0f, 0.95f, 0.45f, 0.15f };
		constexpr glm::vec4 kNoTint{ 1.0f, 0.0f, 0.0f, 0.0f };

		ImVec4 const kErrorText{ 1.0f, 0.45f, 0.4f, 1.0f };
		ImVec4 const kWarnText{ 1.0f, 0.8f, 0.35f, 1.0f };
		ImVec4 const kGoodText{ 0.55f, 0.9f, 0.55f, 1.0f };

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

		// ---- Colours: the recipe keeps linear RGB, the colour picker shows sRGB (as the file does) ----

		float ToSrgb(float c)   { c = std::clamp(c, 0.0f, 1.0f); return c <= 0.0031308f ? c * 12.92f : 1.055f * std::pow(c, 1.0f / 2.4f) - 0.055f; }
		float ToLinear(float c) { c = std::clamp(c, 0.0f, 1.0f); return c <= 0.04045f ? c / 12.92f : std::pow((c + 0.055f) / 1.055f, 2.4f); }

		bool EditColour(char const* label, glm::vec3& linear, ImGuiColorEditFlags flags = 0) {
			float srgb[3] = { ToSrgb(linear.r), ToSrgb(linear.g), ToSrgb(linear.b) };
			if (!ImGui::ColorEdit3(label, srgb, flags)) { return false; }
			linear = { ToLinear(srgb[0]), ToLinear(srgb[1]), ToLinear(srgb[2]) };
			return true;
		}

		// A list of colours (each face picks one): swatches, then + (copy the last) and - (drop the last).
		bool EditColours(char const* label, std::vector<glm::vec3>& colours, std::size_t keep, char const* tip) {
			bool changed = false;
			ImGui::PushID(label);
			ImGui::TextUnformatted(label);
			ImGui::SetItemTooltip("%s", tip);
			for (std::size_t i = 0; i < colours.size(); ++i) {
				ImGui::PushID(static_cast<int>(i));
				if (i % 8 != 0) { ImGui::SameLine(); }
				changed |= EditColour("##colour", colours[i], ImGuiColorEditFlags_NoInputs | ImGuiColorEditFlags_NoLabel);
				ImGui::PopID();
			}
			if (!colours.empty()) { ImGui::SameLine(); }
			if (ImGui::SmallButton("+")) {
				colours.push_back(colours.empty() ? glm::vec3(0.3f) : colours.back());
				changed = true;
			}
			ImGui::SetItemTooltip("Add a colour (a copy of the last one).");
			ImGui::SameLine();
			ImGui::BeginDisabled(colours.size() <= keep);
			if (ImGui::SmallButton("-")) { colours.pop_back(); changed = true; }
			ImGui::EndDisabled();
			ImGui::SetItemTooltip("Remove the last colour.");
			ImGui::PopID();
			return changed;
		}

		// ---- Fields. Limits match the ones TreeRecipe.cpp clamps to when loading. ----

		bool EditFloat(char const* label, float& value, float lo, float hi, char const* tip, char const* format = "%.2f") {
			bool const changed = hi - lo <= 1.0f
				? ImGui::SliderFloat(label, &value, lo, hi, format, ImGuiSliderFlags_AlwaysClamp)
				: ImGui::DragFloat(label, &value, 0.01f, lo, hi, format, ImGuiSliderFlags_AlwaysClamp);
			ImGui::SetItemTooltip("%s", tip);
			return changed;
		}

		bool EditInt(char const* label, int& value, int lo, int hi, char const* tip) {
			bool const changed = ImGui::SliderInt(label, &value, lo, hi, "%d", ImGuiSliderFlags_AlwaysClamp);
			ImGui::SetItemTooltip("%s", tip);
			return changed;
		}

		// A range: drag either end; drag both to the same value for a fixed one.
		bool EditRange(char const* label, ProcGen::FloatRange& range, float speed, float lo, float hi, char const* tip,
		               char const* format = "%.2f") {
			bool const changed = ImGui::DragFloatRange2(label, &range.min, &range.max, speed, lo, hi, format, format,
			                                            ImGuiSliderFlags_AlwaysClamp);
			ImGui::SetItemTooltip("%s\n(min .. max: each tree picks its own value in between)", tip);
			return changed;
		}

		bool EditRange(char const* label, ProcGen::IntRange& range, int lo, int hi, char const* tip) {
			bool const changed = ImGui::DragIntRange2(label, &range.min, &range.max, 0.1f, lo, hi, "%d", "%d",
			                                          ImGuiSliderFlags_AlwaysClamp);
			ImGui::SetItemTooltip("%s\n(min .. max: each tree picks its own value in between)", tip);
			return changed;
		}

		template <typename Enum>
		bool EditChoice(char const* label, Enum& value, char const* items, char const* tip) {
			int index = static_cast<int>(value);
			bool const changed = ImGui::Combo(label, &index, items);
			if (changed) { value = static_cast<Enum>(index); }
			ImGui::SetItemTooltip("%s", tip);
			return changed;
		}

		// A file name the recipe folder can take: letters, digits, space, _ and -, nothing else.
		std::string CheckRecipeName(std::string const& name) {
			if (name.empty()) { return "Type a name."; }
			for (char const c : name) {
				if (!std::isalnum(static_cast<unsigned char>(c)) && c != ' ' && c != '_' && c != '-')
					return "Use letters, digits, spaces, _ or - only.";
			}
			if (name.front() == ' ' || name.back() == ' ') { return "No spaces at the start or end."; }
			return {};
		}

		// The Asset Browser's refresh re-indexes the saved file and hot-reloads it, so trees in
		// the open scene (ProceduralModel) show the new recipe at once. Skipped while playing.
		void RefreshAssets() {
			if (auto browser = EditorManager::GetInstance().GetPanel<AssetBrowser>(ImguiPanels::ASSETBROWSER)) { browser->Refresh(); }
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
		m_listed = true;
		RequestOpen(file);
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

		// Closing the window keeps unsaved edits: they are still here when it opens again.
		bool open = true;
		ImGui::PushStyleVar(ImGuiStyleVar_WindowPadding, m_windowPadding);
		if (ImGui::Begin(m_panelName.c_str(), &open, m_flags)) {
			ImGui::BeginChild("Sidebar", { 340.0f, 0.0f }, ImGuiChildFlags_Borders | ImGuiChildFlags_ResizeX);
			DrawSidebar();
			ImGui::EndChild();
			ImGui::SameLine();
			ImGui::BeginChild("Preview", { 0.0f, 0.0f }, ImGuiChildFlags_Borders,
			                  ImGuiWindowFlags_NoScrollbar | ImGuiWindowFlags_NoScrollWithMouse);
			DrawPreview();
			ImGui::EndChild();
			DrawPopups();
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
		m_status.clear();
		ProcGen::TreeRecipe recipe;
		if (!ProcGen::LoadTreeRecipe(file, recipe, m_warnings)) {
			m_warnings.push_back("Not opened: " + PathToUtf8(file.filename()));
			return false;
		}
		m_recipe       = std::move(recipe);
		m_saved        = m_recipe;
		m_recipeFile   = file;
		m_hasRecipe    = true;
		m_approvedPage = 0;
		m_regenerate   = true;
		return true;
	}

	void AssetGeneratorPanel::RequestOpen(std::filesystem::path const& file) {
		if (m_hasRecipe && file == m_recipeFile) { return; }
		if (!IsDirty()) { LoadRecipe(file); return; }
		m_pending     = Pending::Open;
		m_pendingFile = file;
		m_openDiscard = true;
	}

	void AssetGeneratorPanel::RequestReload() {
		if (!IsDirty()) {
			RefreshRecipeList();
			if (m_hasRecipe) { LoadRecipe(m_recipeFile); }
			return;
		}
		m_pending     = Pending::Reload;
		m_openDiscard = true;
	}

	bool AssetGeneratorPanel::Save() {
		std::string const file = PathToUtf8(m_recipeFile.filename());
		if (!ProcGen::SaveTreeRecipe(m_recipeFile, m_recipe)) {
			m_status        = "Couldn't save " + file + ". Is it read-only, or open in another program?";
			m_statusIsError = true;
			return false;
		}
		m_saved = m_recipe;
		RefreshAssets();
		m_warnings.clear();   // they were about the file as it was; the saved file has every field, in range
		m_status        = "Saved " + file + ".";
		m_statusIsError = false;
		return true;
	}

	void AssetGeneratorPanel::Revert() {
		m_recipe     = m_saved;
		m_status.clear();
		m_regenerate = true;
	}

	bool AssetGeneratorPanel::SaveAsNew(std::string const& name) {
		m_saveAsError = CheckRecipeName(name);
		if (!m_saveAsError.empty()) { return false; }
		std::filesystem::path const file = AssetPath(kRecipeFolder) / (name + ".json");   // ASCII only (CheckRecipeName)
		std::error_code error;
		if (std::filesystem::exists(file, error)) { m_saveAsError = "There is already a recipe called " + name + "."; return false; }

		// A new species: its own name, and no approved seeds yet (they were picked for the old numbers).
		ProcGen::TreeRecipe copy = m_recipe;
		copy.name = name;
		copy.variants.approvedSeeds.clear();
		if (!ProcGen::SaveTreeRecipe(file, copy)) { m_saveAsError = "Couldn't write " + name + ".json."; return false; }

		RefreshAssets();    // gives the new file its .meta (and asset id)
		RefreshRecipeList();
		LoadRecipe(file);   // the old recipe keeps its last save; its unsaved edits went into the copy
		m_status        = "Saved as " + name + ".json.";
		m_statusIsError = false;
		return true;
	}

	// ---------------------------------------------------------------------------------------- //
	//  Seeds

	bool AssetGeneratorPanel::IsApproved(std::uint32_t seed) const {
		auto const& seeds = m_recipe.variants.approvedSeeds;
		return std::find(seeds.begin(), seeds.end(), seed) != seeds.end();
	}

	void AssetGeneratorPanel::SetApproved(std::uint32_t seed, bool approved) {
		auto& seeds = m_recipe.variants.approvedSeeds;
		auto const it = std::find(seeds.begin(), seeds.end(), seed);
		if (approved && it == seeds.end()) {
			seeds.insert(std::upper_bound(seeds.begin(), seeds.end(), seed), seed);
		}
		else if (!approved && it != seeds.end()) {
			seeds.erase(it);
		}
		if (m_approvedOnly) { m_regenerate = true; }   // the shown seeds are the approved ones
	}

	std::vector<std::uint32_t> AssetGeneratorPanel::ShownSeeds() const {
		std::vector<std::uint32_t> seeds;
		if (m_approvedOnly) {
			auto const& approved = m_recipe.variants.approvedSeeds;
			std::size_t const first = static_cast<std::size_t>(m_approvedPage) * kTileCount;
			for (std::size_t i = first; i < approved.size() && i < first + kTileCount; ++i) { seeds.push_back(approved[i]); }
		}
		else {
			for (int i = 0; i < kTileCount; ++i) { seeds.push_back(static_cast<std::uint32_t>(m_firstSeed + i)); }
		}
		return seeds;
	}

	// ---------------------------------------------------------------------------------------- //
	//  Generation

	void AssetGeneratorPanel::Regenerate() {
		m_regenerate = false;
		m_tiles.clear();   // their GPU meshes are freed here (UploadedMesh)
		if (!m_hasRecipe) { return; }

		// Approved only: stay on a page that exists after seeds were unticked.
		int const approvedCount = static_cast<int>(m_recipe.variants.approvedSeeds.size());
		m_approvedPage = std::clamp(m_approvedPage, 0, (std::max)(0, (approvedCount - 1) / kTileCount));

		Renderer& renderer = m_core.GetRenderer();
		ProcGen::TreeGenerator const generator(m_recipe);
		std::vector<std::uint32_t> const seeds = ShownSeeds();
		m_tiles.reserve(seeds.size());
		float widest = 1.0f;
		m_tallest = 1.0f;
		for (std::uint32_t const seed : seeds) {
			Tile tile;
			tile.seed = seed;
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
		for (std::size_t i = 0; i < m_tiles.size(); ++i) {
			int const index = static_cast<int>(i);
			float const column = static_cast<float>(index % kGridSide - 1), row = static_cast<float>(index / kGridSide - 1);
			m_tiles[i].place = kPreviewPlace + glm::vec3(column * m_spacing, 0.0f, row * m_spacing);
		}
	}

	void AssetGeneratorPanel::SubmitPreview() {
		Renderer& renderer = m_core.GetRenderer();
		MaterialHandle const material = renderer.GetDefaultMaterial();
		if (!m_matte.IsValid()) { m_matte = ProcGen::CreateMatteMaterial(renderer); }   // the trees: as levels draw them

		for (Tile const& tile : m_tiles) {
			ProcGen::UploadedMesh const& mesh = m_showFar ? tile.farMesh : tile.nearMesh;
			if (mesh.IsValid()) { renderer.Submit(mesh.Handle(), m_matte, glm::translate(glm::mat4(1.0f), tile.place), kNoTint); }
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
	//  Drawing: the sidebar

	void AssetGeneratorPanel::DrawSidebar() {
		DrawRecipeBar();
		if (!m_hasRecipe) { return; }

		if (ImGui::BeginTabBar("##sidebarTabs")) {
			if (ImGui::BeginTabItem("Seeds")) {
				ImGui::BeginChild("##seeds");
				DrawSeedsTab();
				ImGui::EndChild();
				ImGui::EndTabItem();
			}
			if (ImGui::BeginTabItem("Recipe")) {
				ImGui::BeginChild("##recipe");
				DrawRecipeTab();
				ImGui::EndChild();
				ImGui::EndTabItem();
			}
			ImGui::EndTabBar();
		}
	}

	void AssetGeneratorPanel::DrawRecipeBar() {
		bool const dirty = IsDirty();

		// Which recipe.
		ImGui::TextUnformatted("Recipe");
		ImGui::SetNextItemWidth(-60.0f);
		std::string const current = m_hasRecipe ? PathToUtf8(m_recipeFile.stem()) + (dirty ? " *" : "") : std::string("(none)");
		if (ImGui::BeginCombo("##recipe", current.c_str())) {
			for (std::filesystem::path const& file : m_recipeFiles) {
				std::string const name = PathToUtf8(file.stem());
				if (ImGui::Selectable(name.c_str(), file == m_recipeFile)) { RequestOpen(file); }
			}
			if (m_recipeFiles.empty()) { ImGui::TextDisabled("No recipes in Assets/%s", kRecipeFolder); }
			ImGui::EndCombo();
		}
		ImGui::SameLine();
		if (ImGui::SmallButton("Reload")) { RequestReload(); }
		ImGui::SetItemTooltip("Read the recipe list and the open recipe from disk again.");

		if (m_hasRecipe) {
			// Save / Revert / Save as.
			ImGui::BeginDisabled(!dirty);
			if (ImGui::Button("Save")) { Save(); }
			ImGui::SetItemTooltip("Write the recipe to %s.", PathToUtf8(m_recipeFile.filename()).c_str());
			ImGui::SameLine();
			if (ImGui::Button("Revert")) { Revert(); }
			ImGui::SetItemTooltip("Undo every change since the last save.");
			ImGui::EndDisabled();
			ImGui::SameLine();
			if (ImGui::Button("Save as...")) {
				std::snprintf(m_saveAsName, sizeof m_saveAsName, "%s Copy", PathToUtf8(m_recipeFile.stem()).c_str());
				m_saveAsError.clear();
				m_openSaveAs = true;
			}
			ImGui::SetItemTooltip("Save the recipe as it is now as a new species (a new file), with no approved seeds.\n"
			                      "The open recipe keeps its last save.");

			if (dirty)                  { ImGui::TextColored(kWarnText, "Unsaved changes"); }
			else if (!m_status.empty()) { ImGui::TextColored(m_statusIsError ? kErrorText : kGoodText, "%s", m_status.c_str()); }
			else                        { ImGui::TextDisabled("Saved"); }
		}

		// What the loader said about the file, then checks on the recipe as edited.
		for (std::string const& warning : m_warnings) {
			ImGui::PushStyleColor(ImGuiCol_Text, kWarnText);
			ImGui::TextWrapped("%s", warning.c_str());
			ImGui::PopStyleColor();
		}
		if (!m_hasRecipe) { return; }
		if (m_recipe.colour.bark.empty()) { ImGui::TextColored(kWarnText, "No bark colours."); }
		if (m_recipe.crown.shape != ProcGen::CrownShape::None && m_recipe.colour.leaf.empty()) {
			ImGui::TextColored(kWarnText, "No leaf colours for the crown.");
		}

		ImGui::TextDisabled("%s crown, %s, budget %d triangles", ShapeName(m_recipe.crown.shape),
		                    m_recipe.variants.useRandom ? "random variants" : "approved seeds", m_recipe.maxTriangles);
		ImGui::Separator();
	}

	void AssetGeneratorPanel::DrawSeedsTab() {
		int const approvedCount = static_cast<int>(m_recipe.variants.approvedSeeds.size());

		// Which seeds: nine in a row, or the approved ones.
		ImGui::TextUnformatted("Show");
		ImGui::SameLine();
		if (ImGui::RadioButton("All seeds", !m_approvedOnly)) { m_approvedOnly = false; m_regenerate = true; }
		ImGui::SameLine();
		char approvedLabel[32];
		std::snprintf(approvedLabel, sizeof approvedLabel, "Approved (%d)", approvedCount);
		if (ImGui::RadioButton(approvedLabel, m_approvedOnly)) { m_approvedOnly = true; m_regenerate = true; }
		ImGui::SetItemTooltip("Only the approved seeds: check them after changing the recipe.");

		if (!m_approvedOnly) {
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
		}
		else {
			int const pages = (std::max)(1, (approvedCount + kTileCount - 1) / kTileCount);
			if (ImGui::SmallButton("<") && m_approvedPage > 0) { --m_approvedPage; m_regenerate = true; }
			ImGui::SameLine();
			ImGui::Text("page %d of %d", m_approvedPage + 1, pages);
			ImGui::SameLine();
			if (ImGui::SmallButton(">") && m_approvedPage + 1 < pages) { ++m_approvedPage; m_regenerate = true; }
		}

		ImGui::TextUnformatted("Detail");
		ImGui::SameLine();
		if (ImGui::RadioButton("Near", !m_showFar)) { m_showFar = false; }
		ImGui::SameLine();
		if (ImGui::RadioButton("Far", m_showFar)) { m_showFar = true; }
		ImGui::Checkbox("Labels", &m_showLabels);
		ImGui::Separator();

		// The shown seeds, each with its Approve box.
		if (ImGui::BeginTable("Tiles", 5, ImGuiTableFlags_RowBg | ImGuiTableFlags_BordersInnerH | ImGuiTableFlags_SizingStretchProp)) {
			ImGui::TableSetupColumn("Seed");
			ImGui::TableSetupColumn("Near");
			ImGui::TableSetupColumn("Far");
			ImGui::TableSetupColumn("Height");
			ImGui::TableSetupColumn("Approve");
			ImGui::TableHeadersRow();
			for (Tile const& tile : m_tiles) {
				ImGui::PushID(static_cast<int>(tile.seed));
				ImGui::TableNextRow();
				ImGui::TableNextColumn(); ImGui::Text("%u", tile.seed);
				ImGui::TableNextColumn();
				if (tile.overBudget) { ImGui::TextColored(kErrorText, "%zu", tile.nearTriangles); }
				else { ImGui::Text("%zu", tile.nearTriangles); }
				ImGui::TableNextColumn(); ImGui::Text("%zu", tile.farTriangles);
				ImGui::TableNextColumn(); ImGui::Text("%.1f m", static_cast<double>(tile.boundsMax.y));
				ImGui::TableNextColumn();
				bool approved = IsApproved(tile.seed);
				if (ImGui::Checkbox("##approve", &approved)) { SetApproved(tile.seed, approved); }
				ImGui::PopID();
			}
			ImGui::EndTable();
		}
		if (m_approvedOnly && m_tiles.empty()) { ImGui::TextDisabled("No approved seeds yet: tick some under All seeds."); }

		ImGui::Spacing();
		ImGui::TextWrapped("Grid: back row first, left to right. The orange capsule is 2 m (the mech). "
		                   "Approved seeds are the variants the game builds; Save to keep them.");
	}

	void AssetGeneratorPanel::DrawRecipeTab() {
		using namespace ProcGen;
		bool changed = false;
		ImGui::PushItemWidth(ImGui::GetContentRegionAvail().x * 0.58f);

		if (ImGui::CollapsingHeader("Trunk", ImGuiTreeNodeFlags_DefaultOpen)) {
			ImGui::PushID("trunk");
			TrunkParams& t = m_recipe.trunk;
			changed |= EditRange("height (m)", t.height, 0.05f, 0.1f, 100.0f, "The whole tree's height.");
			changed |= EditFloat("visible", t.visible, 0.05f, 1.0f, "Share of the height that is trunk (the crown covers the rest).");
			changed |= EditRange("radius (m)", t.radius, 0.01f, 0.01f, 10.0f, "The trunk's radius at the base.");
			changed |= EditFloat("taper", t.taper, 0.0f, 1.0f, "Top radius = base x (1 - taper).");
			changed |= EditFloat("bend", t.bend, 0.0f, 1.0f, "0 = straight, about 0.2 = crooked.");
			changed |= EditInt("segments", t.segments, 1, 16, "Pieces the trunk bends at.");
			changed |= EditInt("sides", t.sides, 3, 16, "Sides of its cross-section.");
			changed |= EditFloat("sink (m)", t.sink, 0.0f, 5.0f, "Reaches this far below the ground, so it never floats on a slope.");
			ImGui::PopID();
		}

		if (ImGui::CollapsingHeader("Branches")) {
			ImGui::PushID("branches");
			BranchParams& b = m_recipe.branches;
			changed |= EditRange("count", b.count, 0, 32, "Branches off the trunk (0 = none).");
			if (b.count.max == 0) { ImGui::TextDisabled("No branches: the rest has no effect."); }
			changed |= EditRange("from", b.from, 0.005f, 0.0f, 1.0f, "Where they leave the trunk: 0 = ground, 1 = top.");
			changed |= EditRange("length (m)", b.length, 0.05f, 0.01f, 50.0f, "Branch length.");
			changed |= EditFloat("shorter up", b.shorterUp, 0.0f, 1.0f, "Higher branches are shorter by this share per trunk segment.");
			changed |= EditRange("angle (deg)", b.angle, 0.5f, -90.0f, 90.0f, "Angle above horizontal.", "%.0f");
			changed |= EditFloat("radius", b.radius, 0.01f, 1.0f, "x the trunk's radius where the branch leaves it.");
			changed |= EditFloat("bend", b.bend, 0.0f, 1.0f, "0 = straight.");
			changed |= EditInt("sides", b.sides, 3, 16, "Sides of its cross-section.");
			ImGui::PopID();
		}

		if (ImGui::CollapsingHeader("Crown", ImGuiTreeNodeFlags_DefaultOpen)) {
			ImGui::PushID("crown");
			CrownParams& c = m_recipe.crown;
			changed |= EditChoice("shape", c.shape, "cones\0blobs\0none\0", "Cones: stacked ragged cones (pine). Blobs: lumpy leaf blobs (broadleaf). None: no leaves.");
			if (c.shape == CrownShape::None) {
				ImGui::TextDisabled("No crown: the rest has no effect.");
			}
			else {
				changed |= EditChoice("attach", c.attach, "trunk top\0branch tips\0", "Where the crown grows.");
				changed |= EditRange("count", c.count, 0, 32, c.shape == CrownShape::Cones ? "Cone tiers." : "Blobs.");
				changed |= EditRange("radius (m)", c.radius, 0.02f, 0.01f, 50.0f,
				                     c.shape == CrownShape::Cones ? "The lowest tier's radius." : "The main blob's radius.");
				if (c.shape == CrownShape::Cones) {
					changed |= EditRange("start", c.start, 0.005f, 0.0f, 1.0f, "The lowest tier, as a share of the height.");
					changed |= EditFloat("shrink", c.shrink, 0.0f, 1.0f, "Each tier this much narrower than the last.");
					changed |= EditFloat("rim dip", c.rimDip, 0.0f, 1.0f, "How far alternate rim points dip (share of the tier's height).");
					changed |= EditInt("sides", c.sides, 3, 32, "Rim points per cone.");
				}
				else {
					changed |= EditRange("spread (m)", c.spread, 0.02f, 0.0f, 50.0f, "Side blobs' distance from the main one.");
					changed |= EditRange("side scale", c.sideScale, 0.005f, 0.01f, 2.0f, "Side blobs' size, x the main one.");
					changed |= EditRange("squash", c.squash, 0.005f, 0.05f, 4.0f, "Height x width.");
					changed |= EditInt("subdivisions", c.subdivisions, 0, 3, "Icosphere subdivisions: 0 = 20 faces, 1 = 80 (x4 each step).");
				}
				changed |= EditFloat("lumpiness", c.lumpiness, 0.0f, 1.0f, "Surface noise, share of the size.");
			}
			ImGui::PopID();
		}

		if (ImGui::CollapsingHeader("Colour")) {
			ImGui::PushID("colour");
			ColourParams& c = m_recipe.colour;
			changed |= EditColours("Bark", c.bark, 1, "Each bark face picks one of these.");
			std::size_t const keepLeaf = m_recipe.crown.shape == CrownShape::None ? 0u : 1u;
			changed |= EditColours("Leaf", c.leaf, keepLeaf, "Each leaf face picks one of these (none needed without a crown).");
			changed |= EditFloat("variation", c.variation, 0.0f, 0.5f, "Each face nudged by up to this share.");
			changed |= EditFloat("underside", c.underside, 0.0f, 1.0f, "Faces turned down are darkened to this (fake self-shadow).");
			changed |= EditColour("ember", c.ember);
			ImGui::SetItemTooltip("Burnt trees: the colour of glowing bark faces.");
			changed |= EditFloat("ember share", c.emberShare, 0.0f, 1.0f, "Share of bark faces that glow (0 = none).");
			ImGui::PopID();
		}

		if (ImGui::CollapsingHeader("Far detail")) {
			ImGui::PushID("far");
			FarParams& f = m_recipe.farDetail;
			ImGui::TextDisabled("The same trees with fewer pieces. Tick Far on the Seeds tab to see it.");
			changed |= EditInt("sides", f.sides, 3, 16, "Trunk and branch sides.");
			changed |= EditInt("trunk segments", f.trunkSegments, 1, 16, "Pieces the trunk bends at.");
			changed |= EditInt("branches", f.branchCount, 0, 32, "At most this many branches.");
			changed |= EditInt("crown pieces", f.crownCount, 0, 32, "At most this many blobs or cone tiers.");
			changed |= EditInt("crown sides", f.crownSides, 3, 32, "Cones: rim points.");
			changed |= EditInt("subdivisions", f.crownSubdivisions, 0, 3, "Blobs: icosphere subdivisions.");
			ImGui::PopID();
		}

		if (ImGui::CollapsingHeader("Collider and budget")) {
			ImGui::PushID("other");
			changed |= EditChoice("collider", m_recipe.collider, "auto\0none\0", "Auto: a capsule round the trunk, sized from it. None: e.g. small decor.");
			changed |= ImGui::DragInt("max triangles", &m_recipe.maxTriangles, 5.0f, 0, 1000000, "%d", ImGuiSliderFlags_AlwaysClamp);
			ImGui::SetItemTooltip("The preview marks near trees above this in red (0 = no limit).");
			ImGui::PopID();
		}

		if (ImGui::CollapsingHeader("Variants")) {
			ImGui::PushID("variants");
			VariantParams& v = m_recipe.variants;
			changed |= ImGui::Checkbox("random variants", &v.useRandom);
			ImGui::SetItemTooltip("On: the game makes its own seeds from the level seed.\nOff: it builds the approved seeds.");
			ImGui::BeginDisabled(!v.useRandom);
			changed |= EditInt("how many", v.randomCount, 1, 64, "Random variants per level.");
			ImGui::EndDisabled();
			std::string list;
			for (std::uint32_t const seed : v.approvedSeeds) { list += (list.empty() ? "" : ", ") + std::to_string(seed); }
			ImGui::TextWrapped("Approved seeds: %s", list.empty() ? "none" : list.c_str());
			ImGui::TextDisabled("Tick seeds on the Seeds tab.");
			ImGui::PopID();
		}

		ImGui::PopItemWidth();
		if (changed) { m_regenerate = true; }
	}

	void AssetGeneratorPanel::DrawPopups() {
		// Unsaved changes, before opening another recipe or reloading.
		if (m_openDiscard) { ImGui::OpenPopup(kDiscardPopup); m_openDiscard = false; }
		if (ImGui::BeginPopupModal(kDiscardPopup, nullptr, ImGuiWindowFlags_AlwaysAutoResize)) {
			ImGui::Text("%s has unsaved changes.", PathToUtf8(m_recipeFile.filename()).c_str());
			auto const carryOn = [this] {
				if (m_pending == Pending::Open) { LoadRecipe(m_pendingFile); }
				else if (m_pending == Pending::Reload) { RefreshRecipeList(); LoadRecipe(m_recipeFile); }
				m_pending = Pending::None;
			};
			if (ImGui::Button("Save")) { if (Save()) { carryOn(); } else { m_pending = Pending::None; } ImGui::CloseCurrentPopup(); }
			ImGui::SameLine();
			if (ImGui::Button("Discard")) { carryOn(); ImGui::CloseCurrentPopup(); }
			ImGui::SameLine();
			if (ImGui::Button("Cancel") || ImGui::IsKeyPressed(ImGuiKey_Escape)) { m_pending = Pending::None; ImGui::CloseCurrentPopup(); }
			ImGui::EndPopup();
		}

		// Save as: a new recipe file.
		if (m_openSaveAs) { ImGui::OpenPopup(kSaveAsPopup); m_openSaveAs = false; }
		if (ImGui::BeginPopupModal(kSaveAsPopup, nullptr, ImGuiWindowFlags_AlwaysAutoResize)) {
			ImGui::TextUnformatted("Name of the new recipe:");
			if (ImGui::IsWindowAppearing()) { ImGui::SetKeyboardFocusHere(); }
			ImGui::SetNextItemWidth(240.0f);
			bool const enter = ImGui::InputText("##name", m_saveAsName, sizeof m_saveAsName, ImGuiInputTextFlags_EnterReturnsTrue);
			ImGui::TextDisabled("Saved to Assets/%s/<name>.json", kRecipeFolder);
			if (!m_saveAsError.empty()) { ImGui::TextColored(kErrorText, "%s", m_saveAsError.c_str()); }
			if (ImGui::Button("Save") || enter) {
				if (SaveAsNew(m_saveAsName)) { ImGui::CloseCurrentPopup(); }
			}
			ImGui::SameLine();
			if (ImGui::Button("Cancel") || ImGui::IsKeyPressed(ImGuiKey_Escape)) { ImGui::CloseCurrentPopup(); }
			ImGui::EndPopup();
		}
	}

	// ---------------------------------------------------------------------------------------- //
	//  Drawing: the preview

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

		// Labels over the trees: seed and triangles (green when approved, red when over the budget).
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
