/*!
 * \file    ImGuiPanel_AssetGenerator.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.0
 *
 * \brief   The Asset Generator window: pick an environment asset recipe
 *          and see what the generator makes from it, nine seeds at a time.
 *
 * \details
 *   A floating window (View > Asset Generator). Left: the recipe (from
 *   Assets/Generators/Trees), which seeds are shown, near or far detail,
 *   and a table of the shown seeds. Right: the PREVIEW - the real renderer
 *   looking at a 3 x 3 grid of trees parked far above the scene, at
 *   kPreviewPlace, the way the Shader Graph window previews its mesh
 *   (well clear of its spot). A ground disc and an orange 2 m capsule (the
 *   mech's height) stand with them for scale. Drag to turn, the wheel
 *   zooms; each tree is labelled with its seed and triangle count, in red
 *   when over the recipe's budget.
 *
 *   The trees are made by ProcGen::TreeGenerator and uploaded as
 *   ProcGen::UploadedMesh, which frees each GPU mesh itself: regenerating
 *   simply replaces the tiles.
 *
 *   Step 2a: viewing only. Editing the recipe, approving seeds and saving
 *   come in step 2b.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  step 2a: recipe picker, 3 x 3 preview, near/far, labels, seed table
 */
#pragma once

#include "ImGui/ImGuiManager.h"
#include <Graphics/ViewportPanel.h>

#include "ProcGen/GenMeshUpload.h"
#include "ProcGen/TreeRecipe.h"

#include <cstdint>
#include <filesystem>
#include <string>
#include <vector>

namespace Crucible {

	class Core;

	/// The Asset Generator window (see the file comment).
	class AssetGeneratorPanel final : public EditorPanel {
	public:
		explicit AssetGeneratorPanel(Core& core);

		void Init() override;
		void Update(float) override;

		void Show()             { m_visible = true; m_makeFocus = true; }
		bool IsOpen() const     { return m_visible; }
		void SetOpen(bool open) { m_visible = open; }

		/// Opens a recipe file and shows the window (for the Asset Browser's double-click, later).
		void OpenRecipe(std::filesystem::path const& file);

	private:
		/// One tree in the preview grid.
		struct Tile {
			std::uint32_t        seed = 0;
			ProcGen::UploadedMesh nearMesh;
			ProcGen::UploadedMesh farMesh;
			std::size_t          nearTriangles = 0;
			std::size_t          farTriangles = 0;
			glm::vec3            boundsMin{ 0.0f };
			glm::vec3            boundsMax{ 0.0f };
			glm::vec3            place{ 0.0f };   //!< where its base stands (world space)
			bool                 overBudget = false;
		};

		void RefreshRecipeList();
		bool LoadRecipe(std::filesystem::path const& file);
		void Regenerate();            // the nine tiles for the recipe and m_firstSeed
		void DrawSidebar();
		void DrawPreview();
		void SubmitPreview();         // this frame's draws: tiles, ground, scale capsule
		bool IsApproved(std::uint32_t seed) const;

		Core&                              m_core;
		ViewportPanel                      m_preview;
		bool                               m_visible = false;
		bool                               m_listed = false;    // the recipe folder has been read

		std::vector<std::filesystem::path> m_recipeFiles;     // Assets/Generators/Trees/*.json
		std::filesystem::path              m_recipeFile;      // the open one (empty: none)
		ProcGen::TreeRecipe                m_recipe;
		bool                               m_hasRecipe = false;
		std::vector<std::string>           m_warnings;        // from loading the recipe

		std::vector<Tile>                  m_tiles;
		int                                m_firstSeed = 1;   // the grid shows m_firstSeed .. m_firstSeed + 8
		bool                               m_showFar = false;
		bool                               m_showLabels = true;
		bool                               m_regenerate = false;
		float                              m_spacing = 8.0f;  // metres between tree bases in the grid
		float                              m_tallest = 10.0f; // the tallest tile, for the camera

		float                              m_orbitYaw = -60.0f;   // the preview camera turning round the grid (degrees)
		float                              m_orbitPitch = -15.0f;
		float                              m_orbitZoom = 1.0f;    // 1 = the grid fills the view
	};

}	// namespace Crucible
