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
*/
#include "ImGui/ImGuiManager.h"
#include "Scripting/ScriptTypes.h"
#include <cstdint>
#include <string>
#include <vector>

namespace Crucible {
	class Core;

	class DataAssetPanel : public EditorPanel {
	public:
		explicit DataAssetPanel(Core& core) : m_core(core) {}

		void Init() override;
		void Update(float dt) override;

		/// Shows the window on a .asset (a virtual path in Assets).
		void Open(std::string const& virtualPath);
		bool IsOpen() const { return m_open; }
		void SetOpen(bool open) { m_open = open; }

	private:
		bool Load(std::string const& virtualPath);   // reads the file; false (m_error) if it can't
		bool Save();                                   // writes m_file; false (m_error) if it can't
		void RefreshSchema();                          // the class's fields and defaults, from the scripts
		void DrawFields();

		Core&                          m_core;
		bool                           m_open = false;
		std::string                    m_path;          // the open file; "" = none
		DataAssetFile                  m_file;          // what Save writes
		bool                           m_dirty = false;
		std::string                    m_error;         // why the file or class can't be shown
		std::vector<ScriptFieldValue>  m_schema;        // the class's fields with their C# defaults
		std::string                    m_schemaError;
		std::uint64_t                  m_schemaReload = ~0ull;   // ScriptRuntime::ReloadCount it was read at
		std::string                    m_pendingOpen;   // asked to open while the current one has unsaved edits
	};
}
