#pragma once
/*!
* @file		ImGuiPanel_DataAsset.h
* @brief	The Data Asset window: edits one .asset file (Unity's ScriptableObject inspector).
*
* Opened by double-clicking a .asset in the Asset Browser, or right after Asset Browser > Create
* Data Asset. Shows the file's C# class and every public field of it: the saved value where the
* file has one, else the class's C# initializer. Edits are kept in memory until Save (or Revert).
*
* The file is a DataAssetFile (Scripting/ScriptTypes.h); saving goes through
* ResourceManager::SaveTextAsset (temporary file, then swapped in) and drops the loaded copies
* (ScriptRuntime::ClearDataAssets), so the next Play reads the new values.
*
* Preview: if the class has a public `void DrawPreview(float deltaTime)`, the window splits in two -
* a 3D view on the left, the fields on the right (drag the bar between them to resize; each keeps
* its share as the window is resized). If the script asks for settings of its own (Preview.Choice,
* Number, Button), they show in a third column left of the view. A C# object of the class holds the values being
* edited (unsaved ones too) and is called every frame; what it draws with Crucible.Preview
* (models, spheres, lines, the camera's focus - Scripting/PreviewDraw.h) is shown in the view.
* Drag to turn the camera, scroll to zoom; Pause, Restart (a fresh object) and a speed field sit
* under it.
*/
#include "ImGui/ImGuiManager.h"
#include "Scripting/ScriptTypes.h"
#include "Scripting/PreviewDraw.h"
#include "Graphics/ViewportPanel.h"
#include "Graphics/MaterialHandle.h"
#include "Graphics/MeshHandle.h"
#include <glm/glm.hpp>
#include <cstdint>
#include <map>
#include <string>
#include <vector>

namespace Crucible {
	class Core;

	class DataAssetPanel : public EditorPanel {
	public:
		explicit DataAssetPanel(Core& core);
		~DataAssetPanel() override;

		void Init() override;
		void Update(float dt) override;

		/// Shows the window on a .asset (a virtual path in Assets).
		void Open(std::string const& virtualPath);
		bool IsOpen() const { return m_open; }
		void SetOpen(bool open) { m_open = open; }

		// For the Menu's quit prompt (closing the Editor with unsaved edits here).
		bool IsDirty() const { return m_dirty && !m_path.empty(); }
		std::string const& Path() const { return m_path; }
		std::string const& LastError() const { return m_error; }
		bool Save();                                   // writes m_file; false (m_error) if it can't

	private:
		bool Load(std::string const& virtualPath);   // reads the file; false (m_error) if it can't
		void Undo();                                   // Ctrl+Z: the fields as they were before the last edit
		void Redo();                                   // Ctrl+Y / Ctrl+Shift+Z
		void RefreshSchema();                          // the class's fields and defaults, from the scripts
		void DrawFields();

		// ---- Preview (see the file comment)
		bool PreparePreview();                         // the C# object exists and has the current values; false = no preview
		void ReleasePreview();                         // drops the object (Restart, another file, scripts reloaded)
		void DrawPreviewPane(float dt);                // calls DrawPreview, renders its frame, draws the image and controls
		void DrawPreviewControls();                    // the script's own settings (Preview.Choice / Number / Button), left of the view
		void SubmitPreviewFrame();                     // the collected Preview.* commands -> the renderer, at kPreviewPlace
		MaterialHandle ColourMaterial(glm::vec4 const& colour);
		MeshHandle PrimitiveMesh(char const* name);

		Core&                          m_core;
		bool                           m_open = false;
		std::string                    m_path;          // the open file; "" = none
		DataAssetFile                  m_file;          // what Save writes
		bool                           m_dirty = false;
		// Undo / Redo (as the Input Actions window): a copy of the fields per edit. A drag or typing
		// changes them over many frames while its widget is active: one step for all of it.
		std::vector<ScriptFieldValue>              m_savedFields;   // as on disk: the * when they differ
		std::vector<std::vector<ScriptFieldValue>> m_undo;
		std::vector<std::vector<ScriptFieldValue>> m_redo;
		bool                                       m_editing = false;
		bool                                       m_jumped = false;   // Undo / Redo / Load changed the fields: not an edit
		std::string                    m_error;         // why the file or class can't be shown
		std::vector<ScriptFieldValue>  m_schema;        // the class's fields with their C# defaults
		std::string                    m_schemaError;
		std::uint64_t                  m_schemaReload = ~0ull;   // ScriptRuntime::ReloadCount it was read at
		std::string                    m_pendingOpen;   // asked to open while the current one has unsaved edits
		bool                           m_closeAsked = false;   // the window's X with unsaved edits: Save / Don't Save / Cancel first

		ViewportPanel                  m_view;           // the preview's own camera and image
		std::uint64_t                  m_previewObject = 0;      // ScriptObjectHandle value; 0 = none
		std::uint64_t                  m_previewReload = ~0ull;  // ReloadCount the object was made at
		bool                           m_previewChecked = false; // looked for DrawPreview on this class yet
		bool                           m_hasPreview = false;
		std::string                    m_previewError;
		std::vector<ScriptFieldValue>  m_previewFields;  // the values last written into the object
		float                          m_previewRefresh = 0.0f;  // seconds until the values are written again
		bool                           m_paused = false;
		float                          m_fieldsShare = 0.38f;    // the fields' share of the window's width (the drag bar)
		float                          m_controlsShare = 0.18f;  // the preview settings' share (left column; only when the script has some)
		std::vector<PreviewControl>    m_controls;               // the settings the script asked for last frame
		float                          m_speed = 1.0f;
		float                          m_yaw = -35.0f, m_pitch = 30.0f, m_zoom = 1.0f;
		std::map<std::uint32_t, MaterialHandle> m_colourMaterials;   // one per colour (RGBA8)
	};
}
