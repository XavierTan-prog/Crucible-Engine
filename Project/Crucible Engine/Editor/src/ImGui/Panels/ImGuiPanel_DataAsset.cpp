/*!
* @file		ImGuiPanel_DataAsset.cpp
* @brief	The Data Asset window - see ImGuiPanel_DataAsset.h.
*/
#include "ImGuiPanel_DataAsset.h"
#include "ImGui/ScriptFieldWidgets.h"
#include "ImGui/Panels/ImGuiPanel_AssetBrowser.h"
#include "AssetPipe/Assetmanager.h"
#include "Core.h"
#include "Diagnostics/Logger.h"
#include "Reflection/Serialization.h"
#include "Resources/ResourceManager.h"
#include "Scripting/ScriptRuntime.h"

#include <algorithm>
#include <filesystem>

namespace {
	constexpr char ProjectScriptAssembly[] = "Managed/Crucible.Scripts.dll";   // the same DLL the Inspector uses
}

void Crucible::DataAssetPanel::Init() {
	m_panelName = "Data Asset";
	m_docked = false;   // floating, like the Font and Texture Importers
}

void Crucible::DataAssetPanel::Open(std::string const& virtualPath) {
	m_open = true;
	m_makeFocus = true;
	if (virtualPath.empty() || virtualPath == m_path) return;
	if (m_dirty) { m_pendingOpen = virtualPath; return; }   // asked first (Update)
	Load(virtualPath);
}

bool Crucible::DataAssetPanel::Load(std::string const& virtualPath) {
	m_path = virtualPath;
	m_file = DataAssetFile{};
	m_dirty = false;
	m_error.clear();
	m_schema.clear();
	m_schemaError.clear();
	m_schemaReload = ~0ull;
	std::string text;
	if (!m_core.GetAssets().ReadText(virtualPath, text)) { m_error = "Could not read the file."; return false; }
	if (!Reflection::FromJson(text, m_file) || m_file.className.empty()) {
		m_error = "Not a valid data asset: it needs \"namespace\", \"class\" and \"fields\".";
		return false;
	}
	RefreshSchema();
	return true;
}

void Crucible::DataAssetPanel::RefreshSchema() {
	ScriptRuntime& runtime = m_core.GetScriptRuntime();
	m_schemaReload = runtime.IsRunning() ? runtime.ReloadCount() : 0;
	m_schema.clear();
	m_schemaError.clear();
	if (!runtime.IsRunning()) { m_schemaError = "A Mono-enabled Editor is needed to show the class's fields."; return; }
	ScriptAssemblyHandle assembly;
	if (!runtime.LoadAssembly(ProjectScriptAssembly, assembly) ||
	    !runtime.GetDataAssetFieldDefaults(assembly, m_file.nameSpace, m_file.className, m_schema)) {
		m_schemaError = runtime.LastError();
		m_schema.clear();
	}
}

bool Crucible::DataAssetPanel::Save() {
	ResourceManager* resources = EditorManager::GetInstance().GetResources();
	std::string const json = Reflection::ToJson(m_file);
	std::string error;
	if (!resources || !resources->SaveTextAsset(m_path, json, false, &error)) {
		m_error = "Save failed: " + error;
		CRU_USER_ERROR("[Data Asset] Could not save {}: {}", m_path, error);
		return false;
	}
	m_core.GetScriptRuntime().ClearDataAssets();   // the next Play (or Load) reads the new values
	m_dirty = false;
	m_error.clear();
	CRU_USER_INFO("[Data Asset] Saved {}", m_path);
	return true;
}

void Crucible::DataAssetPanel::DrawFields() {
	// The class's fields in declaration order, each showing the saved value if the file has one.
	std::vector<ScriptFieldValue> shown = m_schema;
	if (!m_schemaError.empty()) shown = m_file.fields;   // the class is unavailable: still show what is saved
	else for (auto& field : shown) {
		auto const saved = std::find_if(m_file.fields.begin(), m_file.fields.end(),
		                                [&](ScriptFieldValue const& value) { return SameScriptField(field, value); });
		if (saved != m_file.fields.end()) field = *saved;
	}
	// Laid out by the class's Inspector attributes ([Section], [ShowIf]...: ScriptFieldWidgets.h).
	ScriptFieldWidgets::FieldContext context;
	context.root = &shown;
	context.scope = m_path;
	std::string const className = (m_file.nameSpace.empty() ? "" : m_file.nameSpace + ".") + m_file.className;
	ScriptFieldWidgets::DrawFields(shown, className, context, [&](std::size_t i) {
		ScriptFieldValue const& field = shown[i];
		auto saved = std::find_if(m_file.fields.begin(), m_file.fields.end(),
		                          [&](ScriptFieldValue const& value) { return SameScriptField(field, value); });
		if (saved == m_file.fields.end()) m_file.fields.push_back(field); else *saved = field;
		m_dirty = true;
	});
	if (shown.empty() && m_schemaError.empty()) ImGui::TextDisabled("This class has no public fields.");
}

void Crucible::DataAssetPanel::Update(float) {
	if (!m_open) return;
	if (m_makeFocus) { ImGui::SetNextWindowFocus(); m_makeFocus = false; }
	ImGui::SetNextWindowSize(ImVec2(460.0f, 560.0f), ImGuiCond_FirstUseEver);
	std::string const title = std::string(m_dirty ? "Data Asset*" : "Data Asset") + "###" + m_panelName;
	if (!ImGui::Begin(title.c_str(), &m_open, m_flags)) { ImGui::End(); return; }

	if (m_path.empty()) {
		ImGui::TextWrapped("Double-click a .asset in the Asset Browser to edit it, or right-click in the Asset Browser "
		                   "> Create Data Asset to make one.");
		ImGui::End();
		return;
	}

	// The file vanished (deleted or renamed in the Asset Browser): follow a rename by guid.
	if (!m_core.GetAssets().Find(m_path)) {
		ImGui::TextWrapped("'%s' is no longer in Assets.", m_path.c_str());
		if (ImGui::Button("Close")) { m_path.clear(); m_dirty = false; }
		ImGui::End();
		return;
	}

	// Scripts recompiled: fields may have been added, removed or re-defaulted.
	ScriptRuntime& runtime = m_core.GetScriptRuntime();
	if (m_error.empty() && runtime.IsRunning() && runtime.ReloadCount() != m_schemaReload) RefreshSchema();

	ImGui::TextUnformatted(std::filesystem::path(m_path).filename().string().c_str());
	if (ImGui::IsItemHovered()) ImGui::SetTooltip("%s\nClick to show it in the Asset Browser", m_path.c_str());
	if (ImGui::IsItemClicked())
		if (auto browser = EditorManager::GetInstance().GetPanel<AssetBrowser>(ImguiPanels::ASSETBROWSER))
			browser->Reveal(m_path);
	ImGui::SameLine();
	ImGui::TextDisabled("(%s)", m_file.className.empty() ? "?" : m_file.className.c_str());

	ImGui::BeginDisabled(!m_dirty);
	if (ImGui::Button("Save")) Save();
	ImGui::SameLine();
	if (ImGui::Button("Revert")) Load(m_path);
	ImGui::EndDisabled();
	if (m_core.IsInPlaySession()) {
		ImGui::SameLine();
		ImGui::TextDisabled("Saved changes apply from the next Play");
	}
	ImGui::Separator();

	if (!m_error.empty()) ImGui::TextWrapped("%s", m_error.c_str());
	if (!m_schemaError.empty()) {
		ImGui::TextWrapped("Class %s is unavailable (%s). Showing the saved values only.",
		                   m_file.className.c_str(), m_schemaError.c_str());
	}
	if (m_error.empty() || !m_file.className.empty()) DrawFields();

	// Another file was double-clicked while this one has unsaved edits.
	if (!m_pendingOpen.empty()) ImGui::OpenPopup("Unsaved data asset");
	if (ImGui::BeginPopupModal("Unsaved data asset", nullptr, ImGuiWindowFlags_AlwaysAutoResize)) {
		ImGui::Text("%s has unsaved changes.", std::filesystem::path(m_path).filename().string().c_str());
		bool done = false;
		if (ImGui::Button("Save")) { done = Save(); }
		ImGui::SameLine();
		if (ImGui::Button("Discard")) { m_dirty = false; done = true; }
		ImGui::SameLine();
		if (ImGui::Button("Cancel")) { m_pendingOpen.clear(); ImGui::CloseCurrentPopup(); }
		if (done) {
			std::string const next = std::move(m_pendingOpen);
			m_pendingOpen.clear();
			Load(next);
			ImGui::CloseCurrentPopup();
		}
		ImGui::EndPopup();
	}
	ImGui::End();
}
