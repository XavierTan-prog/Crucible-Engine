/*!
 * \file    ImGuiPanel_AssetGenerator.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    7 December 2026
 * \version 1.1
 *
 * \brief   The Asset Generator window: open an environment asset recipe,
 *          edit it, and see what the generator makes from it, nine seeds
 *          at a time.
 *
 * \details
 *   A floating window (View > Asset Generator). Left: the recipe (from
 *   Assets/Generators/Trees) with Save / Revert / Save as, then two tabs:
 *     - Seeds:  which seeds are shown (or only the approved ones), near or
 *               far detail, and a table of the shown seeds with an Approve
 *               box each (approved seeds are the ones the game builds).
 *     - Recipe: every recipe field, grouped by the generator's stages
 *               (trunk, branches, crown, colour, far, collider, variants).
 *               The grid regenerates as you drag - a tree takes milliseconds.
 *   Right: the PREVIEW - the real renderer looking at a 3 x 3 grid of trees
 *   parked far above the scene, at kPreviewPlace, the way the Shader Graph
 *   window previews its mesh (well clear of its spot). A ground plane and an
 *   orange 2 m capsule (the mech's height) stand with them for scale. Drag to
 *   turn, the wheel zooms; each tree is labelled with its seed and triangle
 *   count: green when approved, red when over the recipe's budget.
 *
 *   Edits stay in the window until saved: switching recipe or reloading with
 *   unsaved changes asks first. Saving uses SaveTreeRecipe (temporary file,
 *   then replace), so a failed save leaves the old file as it was.
 *
 *   The trees are made by ProcGen::TreeGenerator and uploaded as
 *   ProcGen::UploadedMesh, which frees each GPU mesh itself: regenerating
 *   simply replaces the tiles.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  step 2a: recipe picker, 3 x 3 preview, near/far, labels, seed table
 *   - v1.1  step 2b: recipe editing, approving seeds, approved-only view,
 *           Save / Revert / Save as, unsaved-changes prompt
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

		/// What waits for the "discard unsaved changes?" answer.
		enum class Pending { None, Open, Reload };

		// Recipes
		void RefreshRecipeList();
		bool LoadRecipe(std::filesystem::path const& file);
		void RequestOpen(std::filesystem::path const& file);   // asks first if there are unsaved changes
		void RequestReload();
		bool Save();
		void Revert();
		bool SaveAsNew(std::string const& name);   // the recipe as it is now, as a new file; opens it
		bool IsDirty() const { return m_hasRecipe && !(m_recipe == m_saved); }

		// Seeds
		bool IsApproved(std::uint32_t seed) const;
		void SetApproved(std::uint32_t seed, bool approved);
		std::vector<std::uint32_t> ShownSeeds() const;

		// Generation
		void Regenerate();            // the tiles for the recipe and the shown seeds
		void SubmitPreview();         // this frame's draws: tiles, ground, scale capsule

		// Drawing
		void DrawSidebar();
		void DrawRecipeBar();         // picker, Reload, Save / Revert / Save as, warnings
		void DrawSeedsTab();
		void DrawRecipeTab();         // any edit sets m_regenerate
		void DrawPopups();            // discard changes, save as
		void DrawPreview();

		Core&                              m_core;
		ViewportPanel                      m_preview;
		bool                               m_visible = false;
		bool                               m_listed = false;    // the recipe folder has been read

		std::vector<std::filesystem::path> m_recipeFiles;     // Assets/Generators/Trees/*.json
		std::filesystem::path              m_recipeFile;      // the open one (empty: none)
		ProcGen::TreeRecipe                m_recipe;          // as edited
		ProcGen::TreeRecipe                m_saved;           // as last loaded or saved (for "unsaved changes")
		bool                               m_hasRecipe = false;
		std::vector<std::string>           m_warnings;        // from loading the recipe
		std::string                        m_status;          // the last save's result
		bool                               m_statusIsError = false;

		Pending                            m_pending = Pending::None;
		std::filesystem::path              m_pendingFile;     // for Pending::Open
		bool                               m_openDiscard = false;  // open the "discard changes?" popup next frame
		bool                               m_openSaveAs = false;   // open the "save as" popup next frame
		char                               m_saveAsName[64] = {};
		std::string                        m_saveAsError;

		std::vector<Tile>                  m_tiles;
		int                                m_firstSeed = 1;   // all seeds: the grid shows m_firstSeed .. m_firstSeed + 8
		bool                               m_approvedOnly = false;
		int                                m_approvedPage = 0;  // approved only: which nine
		bool                               m_showFar = false;
		bool                               m_showLabels = true;
		bool                               m_regenerate = false;
		float                              m_spacing = 8.0f;  // metres between tree bases in the grid
		float                              m_tallest = 10.0f; // the tallest tile, for the camera

		float                              m_orbitYaw = -60.0f;   // the preview camera turning round the grid (degrees)
		float                              m_orbitPitch = -15.0f;
		float                              m_orbitZoom = 1.0f;    // 1 = the grid fills the view

		MaterialHandle m_matte;   // what the previewed trees are drawn with (ProcGen::CreateMatteMaterial)
	};

}	// namespace Crucible
