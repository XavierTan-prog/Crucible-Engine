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
#include "Scripting/PreviewDraw.h"
#include "Graphics/RenderSystem.h"
#include "Resources/RenderedModel.h"

#include <algorithm>
#include <cmath>
#include <filesystem>
#include <glm/gtc/matrix_transform.hpp>
#include <glm/gtc/quaternion.hpp>

namespace {
	constexpr char ProjectScriptAssembly[] = "Managed/Crucible.Scripts.dll";   // the same DLL the Inspector uses
	// Where previews are drawn: far from any scene and from the Shader Graph's preview (0, 5000, 0),
	// so neither camera sees the other's objects.
	constexpr glm::vec3 kPreviewPlace{ 5000.0f, 5000.0f, 5000.0f };
	constexpr float kLineThickness = 0.04f;
}

Crucible::DataAssetPanel::DataAssetPanel(Core& core) : m_core(core), m_view(core.GetRenderer()) {}

Crucible::DataAssetPanel::~DataAssetPanel() {
	ReleasePreview();
	for (auto& [key, material] : m_colourMaterials) { (void)key; m_core.GetRenderer().DestroyMaterial(material); }
}

// ---------------------------------------------------------------------------- preview

void Crucible::DataAssetPanel::ReleasePreview() {
	ScriptRuntime& runtime = m_core.GetScriptRuntime();
	if (m_previewObject && runtime.IsRunning() && runtime.ReloadCount() == m_previewReload) {
		ScriptObjectHandle handle{ m_previewObject };
		runtime.DestroyObject(handle);
	}
	m_previewObject = 0;
	m_previewFields.clear();
	m_previewError.clear();
	m_controls.clear();
}

namespace {
	// A drag bar between two columns, as tall as height. Returns how far it was dragged this frame.
	float Splitter(char const* id, float height, char const* tooltip) {
		constexpr float kWidth = 6.0f;
		ImGui::InvisibleButton(id, ImVec2(kWidth, std::max(1.0f, height)));
		bool const hovered = ImGui::IsItemHovered(), active = ImGui::IsItemActive();
		if (hovered || active) ImGui::SetMouseCursor(ImGuiMouseCursor_ResizeEW);
		ImVec2 const barMin = ImGui::GetItemRectMin(), barMax = ImGui::GetItemRectMax();
		float const barX = std::floor((barMin.x + barMax.x) * 0.5f);
		ImGui::GetWindowDrawList()->AddLine(ImVec2(barX, barMin.y), ImVec2(barX, barMax.y),
			ImGui::GetColorU32(active ? ImGuiCol_SeparatorActive : hovered ? ImGuiCol_SeparatorHovered : ImGuiCol_Separator),
			active || hovered ? 2.0f : 1.0f);
		if (hovered && !active) ImGui::SetTooltip("%s", tooltip);
		return active ? ImGui::GetIO().MouseDelta.x : 0.0f;
	}
}

// The preview's own settings (Preview.Choice / Number / Button), laid out like the fields: the value,
// then its label. Their values live in PreviewControlValues for the session, not in the asset.
void Crucible::DataAssetPanel::DrawPreviewControls() {
	ImGui::TextDisabled("Preview settings");
	ImGui::Separator();
	std::unordered_map<std::string, float>& values = PreviewControlValues();
	for (PreviewControl const& control : m_controls) {
		ImGui::PushID(control.label.c_str());
		float const width = std::max(60.0f, ImGui::GetContentRegionAvail().x * 0.55f);
		switch (control.kind) {
		case PreviewControl::Kind::Choice: {
			float& value = values[control.label];
			int const count = static_cast<int>(control.options.size());
			int index = std::clamp(static_cast<int>(value), 0, std::max(0, count - 1));
			ImGui::SetNextItemWidth(width);
			if (ImGui::BeginCombo(control.label.c_str(), count > 0 ? control.options[index].c_str() : "")) {
				for (int i = 0; i < count; ++i) {
					bool const chosen = i == index;
					if (ImGui::Selectable(control.options[i].c_str(), chosen)) value = static_cast<float>(i);
					if (chosen) ImGui::SetItemDefaultFocus();
				}
				ImGui::EndCombo();
			}
			break;
		}
		case PreviewControl::Kind::Number: {
			float& value = values[control.label];
			ImGui::SetNextItemWidth(width);
			// A number field with - / + steps (no slider: an exact value can be typed).
			if (ImGui::InputFloat(control.label.c_str(), &value, 0.5f, 1.0f, "%.2f"))
				value = std::clamp(value, control.min, control.max);
			break;
		}
		case PreviewControl::Kind::Button:
			if (ImGui::Button(control.label.c_str(), ImVec2(-FLT_MIN, 0.0f))) PreviewButtonPresses().insert(control.label);
			break;
		}
		if (!control.tooltip.empty() && ImGui::IsItemHovered()) ImGui::SetTooltip("%s", control.tooltip.c_str());
		ImGui::PopID();
	}
}

bool Crucible::DataAssetPanel::PreparePreview() {
	ScriptRuntime& runtime = m_core.GetScriptRuntime();
	if (!runtime.IsRunning() || !m_schemaError.empty() || m_file.className.empty()) return false;
	if (m_previewObject && runtime.ReloadCount() != m_previewReload) {   // scripts reloaded: the handle is stale
		m_previewObject = 0;
		m_previewChecked = false;
	}
	if (!m_previewObject) {
		ScriptAssemblyHandle assembly;
		ScriptObjectHandle object;
		if (!runtime.LoadAssembly(ProjectScriptAssembly, assembly) ||
		    !runtime.CreateObject(assembly, m_file.nameSpace, m_file.className, object)) {
			m_previewError = runtime.LastError();
			m_previewChecked = true;
			m_hasPreview = false;
			return false;
		}
		m_previewObject = object.value;
		m_previewReload = runtime.ReloadCount();
		m_previewFields.clear();
		m_previewRefresh = 0.0f;
		m_hasPreview = runtime.HasMethod(object, "DrawPreview", 1);
		m_previewChecked = true;
	}
	if (!m_hasPreview) return false;
	// The values being edited, written again when they change - and every second, so an asset
	// this one names (a bullet in a shot), saved meanwhile, is read again.
	if (m_previewFields != m_file.fields || m_previewRefresh <= 0.0f) {
		if (!runtime.SetObjectFields(ScriptObjectHandle{ m_previewObject }, m_file.fields)) m_previewError = runtime.LastError();
		m_previewFields = m_file.fields;
		m_previewRefresh = 1.0f;
	}
	return true;
}

Crucible::MeshHandle Crucible::DataAssetPanel::PrimitiveMesh(char const* name) {
	Renderer& renderer = m_core.GetRenderer();
	for (MeshHandle const primitive : renderer.GetPrimitiveMeshes())
		if (renderer.GetMeshName(primitive) == name) return primitive;
	return {};
}

Crucible::MaterialHandle Crucible::DataAssetPanel::ColourMaterial(glm::vec4 const& colour) {
	auto const byte = [](float v) { return static_cast<std::uint32_t>(std::clamp(v, 0.0f, 1.0f) * 255.0f + 0.5f); };
	std::uint32_t const key = byte(colour.r) | byte(colour.g) << 8 | byte(colour.b) << 16 | byte(colour.a) << 24;
	if (auto found = m_colourMaterials.find(key); found != m_colourMaterials.end()) return found->second;
	if (m_colourMaterials.size() > 256) return m_core.GetRenderer().GetDefaultMaterial();   // a preview cycling colours: stop making more
	MaterialData data;
	data.factors.albedoTint = glm::vec4(glm::vec3(colour), 1.0f);
	data.factors.emissiveFactor = glm::vec3(colour) * 0.35f;   // reads in shade too
	data.factors.metallicFactor = 0.0f;
	data.factors.roughnessFactor = 0.6f;
	MaterialHandle const material = m_core.GetRenderer().CreateMaterial(data);
	m_colourMaterials[key] = material;
	return material;
}

void Crucible::DataAssetPanel::SubmitPreviewFrame() {
	Renderer& renderer = m_core.GetRenderer();
	ResourceManager* resources = EditorManager::GetInstance().GetResources();
	PreviewFrame const& frame = CurrentPreviewFrame();
	MeshHandle const sphere = PrimitiveMesh("Sphere"), cube = PrimitiveMesh("Cube");
	glm::vec3 sphereLow(-0.5f), sphereHigh(0.5f), cubeLow(-0.5f), cubeHigh(0.5f);
	if (sphere.IsValid()) renderer.GetMeshBounds(sphere, sphereLow, sphereHigh);
	if (cube.IsValid()) renderer.GetMeshBounds(cube, cubeLow, cubeHigh);
	float const sphereRadius = std::max(0.001f, (sphereHigh.x - sphereLow.x) * 0.5f);
	glm::vec3 const cubeSize = glm::max(cubeHigh - cubeLow, glm::vec3(0.001f));

	for (PreviewCommand const& command : frame.commands) {
		switch (command.kind) {
		case PreviewCommand::Kind::Sphere: {
			if (!sphere.IsValid()) break;
			glm::mat4 const model = glm::scale(glm::translate(glm::mat4(1.0f), kPreviewPlace + command.a),
			                                   glm::vec3(command.radius / sphereRadius));
			renderer.Submit(sphere, ColourMaterial(command.colour), model);
			break;
		}
		case PreviewCommand::Kind::Line: {
			// A thin box from a to b (debug lines can be switched off; these always show).
			if (!cube.IsValid()) break;
			glm::vec3 const along = command.b - command.a;
			float const length = glm::length(along);
			if (length < 1e-4f) break;
			glm::vec3 const forward = along / length;
			glm::vec3 const helper = std::abs(forward.y) > 0.99f ? glm::vec3(1, 0, 0) : glm::vec3(0, 1, 0);
			glm::vec3 const right = glm::normalize(glm::cross(helper, forward));
			glm::vec3 const up = glm::cross(forward, right);
			glm::mat4 basis(1.0f);
			basis[0] = glm::vec4(right, 0.0f);
			basis[1] = glm::vec4(up, 0.0f);
			basis[2] = glm::vec4(forward, 0.0f);
			basis[3] = glm::vec4(kPreviewPlace + (command.a + command.b) * 0.5f, 1.0f);
			glm::mat4 const model = glm::scale(basis, glm::vec3(kLineThickness, kLineThickness, length) / cubeSize);
			renderer.Submit(cube, ColourMaterial(command.colour), model);
			break;
		}
		case PreviewCommand::Kind::Model: {
			// Every mesh node of the model at its rest pose, under one transform.
			auto const rendered = resources ? resources->GetRenderedModel(command.modelId) : nullptr;
			if (!rendered || !rendered->definition) break;
			ModelResource const& definition = *rendered->definition;
			glm::mat4 const root = glm::scale(glm::rotate(glm::translate(glm::mat4(1.0f), kPreviewPlace + command.a),
			                                              glm::radians(command.yaw), glm::vec3(0, 1, 0)),
			                                  glm::vec3(command.scale));
			std::vector<glm::mat4> world(definition.nodes.size(), glm::mat4(1.0f));
			for (std::uint32_t const index : definition.nodeOrder) {
				if (index >= definition.nodes.size()) continue;
				ModelNode const& node = definition.nodes[index];
				glm::mat4 const local = node.local.hasMatrix ? node.local.matrix
				    : glm::translate(glm::mat4(1.0f), node.local.translation) * glm::mat4_cast(node.local.rotation) *
				      glm::scale(glm::mat4(1.0f), node.local.scale);
				world[index] = (node.parent < definition.nodes.size() ? world[node.parent] : root) * local;
				if (node.mesh >= definition.meshes.size() || node.mesh >= rendered->meshes.size()) continue;
				auto const& primitives = definition.meshes[node.mesh].primitives;
				for (std::size_t p = 0; p < primitives.size() && p < rendered->meshes[node.mesh].size(); ++p) {
					std::uint32_t const materialIndex = primitives[p].material;
					MaterialHandle const material = materialIndex < rendered->materials.size() ? rendered->materials[materialIndex]
					                                                                            : renderer.GetDefaultMaterial();
					renderer.Submit(rendered->meshes[node.mesh][p], material, world[index]);
				}
			}
			break;
		}
		}
	}
}

void Crucible::DataAssetPanel::DrawPreviewPane(float dt) {
	ScriptRuntime& runtime = m_core.GetScriptRuntime();
	ImVec2 const available = ImGui::GetContentRegionAvail();
	float const controls = ImGui::GetFrameHeightWithSpacing() + 4.0f;
	float const width = std::floor(std::max(64.0f, available.x));
	float const height = std::floor(std::max(64.0f, available.y - controls));
	m_view.Resize(static_cast<std::uint32_t>(width), static_cast<std::uint32_t>(height));
	m_view.SetActive(true);

	// Run the script's DrawPreview: it draws with Crucible.Preview into the frame collected here.
	BeginPreviewFrame();
	if (m_previewError.empty()) {
		ScriptValue result;
		if (!runtime.Invoke(ScriptObjectHandle{ m_previewObject }, "DrawPreview",
		                    { m_paused ? 0.0f : std::min(dt, 0.1f) * m_speed }, result))
			m_previewError = runtime.LastError();   // shown under the view; Restart tries again
	}
	PreviewFrame const& frame = CurrentPreviewFrame();
	m_controls = frame.controls;   // drawn in the settings column next frame (it sits left of this view)
	SubmitPreviewFrame();

	if (m_view.IsValid()) {
		Camera& camera = m_view.GetCamera();
		camera.fovY = 40.0f;
		camera.nearZ = 0.1f;
		camera.farZ = 800.0f;
		camera.yaw = m_yaw;
		camera.pitch = m_pitch;
		float const radius = frame.hasFocus ? frame.focusRadius : 10.0f;
		float const distance = radius / std::sin(glm::radians(camera.fovY * 0.5f)) * m_zoom;
		camera.position = kPreviewPlace + (frame.hasFocus ? frame.focus : glm::vec3(0.0f)) - camera.Forward() * distance;
	}

	ImVec2 const corner = ImGui::GetCursorScreenPos();
	m_view.DrawImage({ width, height });
	ImGui::SetCursorScreenPos(corner);
	ImGui::InvisibleButton("##preview", { width, height });
	if (ImGui::IsItemActive() && ImGui::IsMouseDragging(ImGuiMouseButton_Left, 0.0f)) {
		m_yaw += ImGui::GetIO().MouseDelta.x * 0.4f;
		m_pitch = std::clamp(m_pitch - ImGui::GetIO().MouseDelta.y * 0.4f, -10.0f, 89.0f);
	}
	if (ImGui::IsItemHovered()) {
		ImGui::SetItemKeyOwner(ImGuiKey_MouseWheelY);
		if (float const wheel = ImGui::GetIO().MouseWheel; wheel != 0.0f) m_zoom = std::clamp(m_zoom * (wheel > 0 ? 0.9f : 1.1f), 0.2f, 5.0f);
		ImGui::SetTooltip("Drag to turn, scroll to zoom");
	}
	if (!m_previewError.empty()) {
		ImGui::SetCursorScreenPos(ImVec2(corner.x + 6.0f, corner.y + 6.0f));
		ImGui::PushTextWrapPos(corner.x + width - 6.0f);
		ImGui::TextColored(ImVec4(1.0f, 0.45f, 0.4f, 1.0f), "Preview stopped: %s", m_previewError.c_str());
		ImGui::PopTextWrapPos();
		ImGui::SetCursorScreenPos(ImVec2(corner.x, corner.y + height));
	}

	if (ImGui::Button(m_paused ? "Play" : "Pause")) m_paused = !m_paused;
	ImGui::SameLine();
	if (ImGui::Button("Restart")) ReleasePreview();   // a fresh object next frame: the preview starts over
	ImGui::SameLine();
	ImGui::SetNextItemWidth(std::min(160.0f, ImGui::GetContentRegionAvail().x));
	// A number field with - / + steps (no slider: an exact speed can be typed).
	ImGui::InputFloat("Speed", &m_speed, 0.25f, 0.5f, "%.2f");
	m_speed = std::clamp(m_speed, 0.05f, 4.0f);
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
	ReleasePreview();
	m_previewChecked = false;
	m_hasPreview = false;
	m_path = virtualPath;
	m_file = DataAssetFile{};
	m_dirty = false;
	m_undo.clear();   // another file (or Revert): a new history
	m_redo.clear();
	m_editing = false;
	m_jumped = true;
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
	m_savedFields = m_file.fields;
	RefreshSchema();
	return true;
}

void Crucible::DataAssetPanel::Undo() {
	if (m_undo.empty()) return;
	m_redo.push_back(std::move(m_file.fields));
	m_file.fields = std::move(m_undo.back());
	m_undo.pop_back();
	m_jumped = true;
}

void Crucible::DataAssetPanel::Redo() {
	if (m_redo.empty()) return;
	m_undo.push_back(std::move(m_file.fields));
	m_file.fields = std::move(m_redo.back());
	m_redo.pop_back();
	m_jumped = true;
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
	m_savedFields = m_file.fields;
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
		if (saved != m_file.fields.end()) field = ScriptFieldWidgets::WithSchema(field, *saved);   // groups: all their fields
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

void Crucible::DataAssetPanel::Update(float dt) {
	m_view.SetActive(false);   // only while a preview is drawn below
	if (!m_open) { if (m_previewObject) ReleasePreview(); return; }
	m_previewRefresh -= dt;
	if (m_makeFocus) { ImGui::SetNextWindowFocus(); m_makeFocus = false; }
	ImGui::SetNextWindowSize(ImVec2(1050.0f, 620.0f), ImGuiCond_FirstUseEver);   // room for a preview beside the fields
	std::string const title = std::string(m_dirty ? "Data Asset*" : "Data Asset") + "###" + m_panelName;
	bool const shown = ImGui::Begin(title.c_str(), &m_open, m_flags);
	// The X with unsaved edits: stay open and ask first (the prompt below), as the scene and the
	// Animator do. A file that has gone from Assets can't be saved, so it just closes.
	if (!m_open && m_dirty && !m_path.empty() && m_core.GetAssets().Find(m_path)) { m_open = true; m_closeAsked = true; }
	if (!shown) { ImGui::End(); return; }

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

	// The fields before this frame's widgets: if they change, that is one undo step (below).
	std::vector<ScriptFieldValue> const before = m_file.fields;

	// While this window (or its fields / preview) has focus: Ctrl+S saves the asset, not the scene;
	// Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z undo and redo its edits (as the graph and Input Actions windows).
	bool const saveKey = ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiKey_S);
	if (ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiKey_Z)) Undo();
	if (ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiKey_Y) || ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiMod_Shift | ImGuiKey_Z)) Redo();
	ImGui::BeginDisabled(!m_dirty);
	if (ImGui::Button("Save") || (saveKey && m_dirty)) Save();
	ImGui::SameLine();
	if (ImGui::Button("Revert")) Load(m_path);
	ImGui::EndDisabled();
	ImGui::SameLine();
	ImGui::BeginDisabled(m_undo.empty());
	if (ImGui::Button("Undo")) Undo();
	ImGui::EndDisabled();
	if (ImGui::IsItemHovered(ImGuiHoveredFlags_AllowWhenDisabled)) ImGui::SetTooltip("Ctrl+Z");
	ImGui::SameLine();
	ImGui::BeginDisabled(m_redo.empty());
	if (ImGui::Button("Redo")) Redo();
	ImGui::EndDisabled();
	if (ImGui::IsItemHovered(ImGuiHoveredFlags_AllowWhenDisabled)) ImGui::SetTooltip("Ctrl+Y or Ctrl+Shift+Z");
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
	if (m_error.empty() || !m_file.className.empty()) {
		// With a preview (the class has DrawPreview): the preview's own settings on the left (if its
		// script asks for any: Preview.Choice / Number / Button), the 3D view in the middle, the fields
		// on the right. The bars between them drag; each column keeps its share of the width as the
		// window is resized, so a wider window widens all of them.
		if (m_error.empty() && PreparePreview()) {
			constexpr float kSplitter = 6.0f, kMinPreview = 120.0f, kMinFields = 200.0f, kMinControls = 150.0f;
			float const total = ImGui::GetContentRegionAvail().x;
			bool const side = !m_controls.empty();
			float controlsWidth = 0.0f;
			if (side) {
				float const mostControls = std::max(kMinControls, total - 2.0f * kSplitter - kMinPreview - kMinFields);
				controlsWidth = std::clamp(total * m_controlsShare, kMinControls, mostControls);
				if (ImGui::BeginChild("##controlsPane", ImVec2(controlsWidth, 0.0f))) DrawPreviewControls();
				ImGui::EndChild();
				float const height = ImGui::GetItemRectSize().y;
				ImGui::SameLine(0.0f, 0.0f);
				float const moved = Splitter("##splitControls", height, "Drag to resize the preview settings and the preview");
				if (moved != 0.0f && total > 0.0f) {
					controlsWidth = std::clamp(controlsWidth + moved, kMinControls, mostControls);
					m_controlsShare = controlsWidth / total;
				}
				ImGui::SameLine(0.0f, 0.0f);
			}
			float const rest = total - (side ? controlsWidth + kSplitter : 0.0f);
			float const mostFields = std::max(kMinFields, rest - kSplitter - kMinPreview);
			float fieldsWidth = std::clamp(total * m_fieldsShare, kMinFields, mostFields);
			if (ImGui::BeginChild("##previewPane", ImVec2(std::max(1.0f, rest - fieldsWidth - kSplitter), 0.0f))) DrawPreviewPane(dt);
			ImGui::EndChild();
			float const height = ImGui::GetItemRectSize().y;
			ImGui::SameLine(0.0f, 0.0f);
			float const moved = Splitter("##split", height, "Drag to resize the preview and the fields");
			if (moved != 0.0f && total > 0.0f) {
				fieldsWidth = std::clamp(fieldsWidth - moved, kMinFields, mostFields);
				m_fieldsShare = fieldsWidth / total;
			}
			ImGui::SameLine(0.0f, 0.0f);
			if (ImGui::BeginChild("##fieldsPane", ImVec2(0.0f, 0.0f))) DrawFields();
			ImGui::EndChild();
		}
		else DrawFields();
	}

	// One undo step per edit; a drag or typing over many frames is one step (only its first frame pushes).
	if (m_jumped) {
		m_jumped = false;
	}
	else if (m_file.fields != before) {
		if (!m_editing) {
			constexpr std::size_t kMaxUndo = 100;
			m_undo.push_back(before);
			if (m_undo.size() > kMaxUndo) m_undo.erase(m_undo.begin());
			m_redo.clear();
		}
		m_editing = ImGui::IsAnyItemActive();
	}
	else if (!ImGui::IsAnyItemActive()) {
		m_editing = false;
	}
	m_dirty = m_file.fields != m_savedFields;   // undoing back to the file clears the *

	// Unsaved edits and the window is being closed (its X), or another file was double-clicked:
	// Save / Don't Save / Cancel, like the scene's and the Animator's prompts.
	if (!m_pendingOpen.empty() || m_closeAsked) ImGui::OpenPopup("Unsaved data asset");
	ImGui::SetNextWindowPos(ImGui::GetMainViewport()->GetCenter(), ImGuiCond_Appearing, ImVec2(0.5f, 0.5f));
	if (ImGui::BeginPopupModal("Unsaved data asset", nullptr, ImGuiWindowFlags_AlwaysAutoResize)) {
		ImGui::Text("'%s' has unsaved changes.", std::filesystem::path(m_path).filename().string().c_str());
		ImGui::TextUnformatted(m_closeAsked ? "Save before closing?" : "Save before opening the other asset?");
		if (!m_error.empty()) ImGui::TextColored(ImVec4(1.0f, 0.55f, 0.4f, 1.0f), "%s", m_error.c_str());   // a failed Save stays here
		ImGui::Separator();
		bool done = false;
		if (ImGui::Button("Save", ImVec2(120.0f, 0.0f))) { done = Save(); }
		ImGui::SameLine();
		if (ImGui::Button("Don't Save", ImVec2(120.0f, 0.0f))) {
			m_dirty = false;
			m_error.clear();
			if (m_closeAsked) Load(m_path);   // back to the file: reopening it shows what is saved, with a fresh history
			done = true;
		}
		ImGui::SameLine();
		if (ImGui::Button("Cancel", ImVec2(120.0f, 0.0f))) { m_pendingOpen.clear(); m_closeAsked = false; ImGui::CloseCurrentPopup(); }
		if (done) {
			ImGui::CloseCurrentPopup();
			if (m_closeAsked) { m_closeAsked = false; m_open = false; }
			else {
				std::string const next = std::move(m_pendingOpen);
				m_pendingOpen.clear();
				Load(next);
			}
		}
		ImGui::EndPopup();
	}
	ImGui::End();
}
