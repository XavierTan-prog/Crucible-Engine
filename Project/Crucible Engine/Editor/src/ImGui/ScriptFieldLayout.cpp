/*!
* @file		ScriptFieldLayout.cpp
* @brief	The layout of a script's / data asset's fields from their C# attributes
*			(ManagedScripts/Runtime/InspectorAttributes.cs): [Header] titles, [Section]s with
*			an on/off box, a class's [SectionTabs] buttons, and [ShowIf] / [HideIf]. Shared by
*			the Inspector and the Data Asset window (ScriptFieldWidgets.h).
*/
#include "ImGui/ScriptFieldWidgets.h"
#include "ImGui/ImGuiManager.h"
#include "Core.h"
#include "Scripting/ScriptRuntime.h"

#include <imgui.h>
#include <algorithm>
#include <map>

namespace {
	constexpr char ProjectScriptAssembly[] = "Managed/Crucible.Scripts.dll";

	Crucible::ScriptRuntime* Runtime() {
		Crucible::Core* core = Crucible::EditorManager::GetInstance().GetCore();
		return core && core->GetScriptRuntime().IsRunning() ? &core->GetScriptRuntime() : nullptr;
	}

	// A field's value as a number, for [ShowIf]: bools 0/1, ints and enums, references set or
	// not, lists and groups empty or not.
	std::int64_t ConditionValue(Crucible::ScriptFieldValue const& field) {
		using Crucible::ScriptFieldType;
		switch (field.type) {
		case ScriptFieldType::Boolean: return field.boolean ? 1 : 0;
		case ScriptFieldType::Int32:
		case ScriptFieldType::Enum:    return field.integer;
		case ScriptFieldType::Single:  return field.single != 0.0f ? 1 : 0;
		case ScriptFieldType::Double:  return field.real != 0.0 ? 1 : 0;
		case ScriptFieldType::String:  return field.text.empty() ? 0 : 1;
		case ScriptFieldType::Entity:
		case ScriptFieldType::Component: return field.entityId != 0 ? 1 : 0;
		case ScriptFieldType::List:
		case ScriptFieldType::Struct:  return field.elements.empty() ? 0 : 1;
		default:                       return field.assetId != 0 ? 1 : 0;
		}
	}

	// The open tab of each [SectionTabs] object, by scope + class.
	std::map<std::string, int>& OpenTabs() { static std::map<std::string, int> tabs; return tabs; }

	struct Section {
		std::string title;
		std::ptrdiff_t toggle = -1;   // the bool field that switches it on, or -1
		std::size_t first = 0;        // its first field
	};
}

Crucible::ScriptClassUi const& Crucible::ScriptFieldWidgets::ClassUi(std::string const& fullName) {
	struct Cached { std::uint64_t reload = ~0ull; ScriptClassUi ui; };
	static std::map<std::string, Cached> cache;
	static ScriptClassUi const none;
	if (fullName.empty()) return none;
	ScriptRuntime* runtime = Runtime();
	Cached& entry = cache[fullName];
	if (runtime && entry.reload != runtime->ReloadCount()) {
		entry.reload = runtime->ReloadCount();
		ScriptAssemblyHandle assembly;
		if (!runtime->LoadAssembly(ProjectScriptAssembly, assembly) || !runtime->GetClassUi(assembly, fullName, entry.ui))
			entry.ui = ScriptClassUi{};
	}
	return entry.ui;
}

Crucible::ScriptFieldUi const* Crucible::ScriptFieldWidgets::FieldUi(ScriptFieldValue const& field) {
	if (field.declaringType.empty() || field.name.empty()) return nullptr;
	return ClassUi(field.declaringType).Field(field.name);
}

namespace {
	// A list's new-item default for an element tag ("Struct:Ns.Class"), from the scripts; cached.
	Crucible::ScriptFieldValue const* ElementDefault(std::string const& tag) {
		struct Cached { std::uint64_t reload = ~0ull; bool ok = false; Crucible::ScriptFieldValue value; };
		static std::map<std::string, Cached> cache;
		Crucible::ScriptRuntime* runtime = Runtime();
		if (!runtime) return nullptr;
		Cached& entry = cache[tag];
		if (entry.reload != runtime->ReloadCount()) {
			entry.reload = runtime->ReloadCount();
			Crucible::ScriptAssemblyHandle assembly;
			entry.ok = runtime->LoadAssembly(ProjectScriptAssembly, assembly) && runtime->GetElementDefault(assembly, tag, entry.value);
		}
		return entry.ok ? &entry.value : nullptr;
	}

	bool SameMember(Crucible::ScriptFieldValue const& a, Crucible::ScriptFieldValue const& b) {
		return a.name == b.name && a.type == b.type &&
		       (a.type != Crucible::ScriptFieldType::Struct && a.type != Crucible::ScriptFieldType::List &&
		        a.type != Crucible::ScriptFieldType::Enum && a.type != Crucible::ScriptFieldType::DataAsset &&
		        a.type != Crucible::ScriptFieldType::Component || a.componentType == b.componentType);
	}
}

Crucible::ScriptFieldValue const* Crucible::ScriptFieldWidgets::ClassDefault(std::string const& className) {
	return className.empty() ? nullptr : ElementDefault(ScriptElementTag(ScriptFieldType::Struct, className));
}

bool Crucible::ScriptFieldWidgets::SubclassPicker(ScriptFieldValue& field, std::string const& label, ScriptClassUi const& base) {
	auto const shortName = [](std::string const& full) { return MemberLabel(full.substr(full.rfind('.') + 1)); };
	std::string const current = field.text.empty() ? std::string("None") : shortName(field.text);
	bool changed = false;
	if (ImGui::BeginCombo(label.c_str(), current.c_str())) {
		if (ImGui::Selectable("None", field.text.empty()) && !field.text.empty()) { field.text.clear(); field.elements.clear(); changed = true; }
		for (std::string const& subclass : base.subclasses) {
			bool const selected = subclass == field.text;
			if (ImGui::Selectable(shortName(subclass).c_str(), selected) && !selected) {
				ScriptFieldValue const* made = ClassDefault(subclass);
				field.elements = made ? made->elements : std::vector<ScriptFieldValue>{};
				field.text = subclass;
				changed = true;
			}
			if (ImGui::IsItemHovered()) ImGui::SetTooltip("%s", subclass.c_str());
		}
		if (base.subclasses.empty()) ImGui::TextDisabled("No [Serializable] subclasses yet");
		ImGui::EndCombo();
	}
	return changed;
}

Crucible::ScriptFieldValue Crucible::ScriptFieldWidgets::WithSchema(ScriptFieldValue const& schema, ScriptFieldValue const& saved) {
	if (saved.type == ScriptFieldType::Struct) {
		if (!saved.text.empty()) {
			// A polymorphic group: laid over the defaults of the subclass it was saved as.
			ScriptFieldValue const* own = ClassDefault(saved.text);
			if (!own || saved.elements.empty()) return saved;
			ScriptFieldValue result = saved;
			result.elements = own->elements;
			for (auto& member : result.elements) {
				auto const found = std::find_if(saved.elements.begin(), saved.elements.end(),
				                                [&](ScriptFieldValue const& value) { return SameMember(member, value); });
				if (found != saved.elements.end()) member = WithSchema(member, *found);
			}
			return result;
		}
		if (saved.elements.empty() || schema.elements.empty()) return saved;   // a class field saved as none
		ScriptFieldValue result = schema;
		for (auto& member : result.elements) {
			auto const found = std::find_if(saved.elements.begin(), saved.elements.end(),
			                                [&](ScriptFieldValue const& value) { return SameMember(member, value); });
			if (found != saved.elements.end()) member = WithSchema(member, *found);
		}
		return result;
	}
	if (saved.type == ScriptFieldType::List) {
		ScriptFieldValue result = saved;
		ScriptFieldType itemType = ScriptFieldType::Boolean;
		std::string itemClass;
		if (!ParseScriptElementTag(saved.componentType, itemType, itemClass) || itemType != ScriptFieldType::Struct) return result;
		ScriptFieldValue const* item = ElementDefault(saved.componentType);
		for (auto& element : result.elements) {
			if (element.type != ScriptFieldType::Struct || element.elements.empty()) continue;
			if (!element.text.empty()) element = WithSchema(element, element);   // its own subclass's defaults
			else if (item) element = WithSchema(*item, element);
		}
		return result;
	}
	return saved;
}

bool Crucible::ScriptFieldWidgets::IsShown(ScriptFieldValue const& field, std::vector<ScriptFieldValue> const& siblings) {
	ScriptFieldUi const* ui = FieldUi(field);
	if (!ui || ui->showIf.empty()) return true;
	auto const other = std::find_if(siblings.begin(), siblings.end(), [&](ScriptFieldValue const& value) { return value.name == ui->showIf; });
	if (other == siblings.end()) return true;   // a misspelt name: show it rather than lose it
	std::int64_t const value = ConditionValue(*other);
	bool const matches = ui->showIfValues.empty()
		? value != 0
		: std::find(ui->showIfValues.begin(), ui->showIfValues.end(), static_cast<std::int32_t>(value)) != ui->showIfValues.end();
	return ui->hideIf ? !matches : matches;
}

void Crucible::ScriptFieldWidgets::DrawFields(std::vector<ScriptFieldValue>& fields, std::string const& className,
                                              FieldContext const& context, std::function<void(std::size_t)> const& onEdit) {
	// The sections, in order: where each starts and its on/off box.
	std::vector<Section> sections;
	std::vector<int> sectionOf(fields.size(), -1);   // the section of each field, or -1
	int current = -1;
	for (std::size_t i = 0; i < fields.size(); ++i) {
		if (ScriptFieldUi const* ui = FieldUi(fields[i])) {
			if (ui->endSection) current = -1;
			if (!ui->section.empty()) {
				Section section;
				section.title = ui->section;
				section.first = i;
				if (fields[i].type == ScriptFieldType::Boolean) section.toggle = static_cast<std::ptrdiff_t>(i);
				sections.push_back(std::move(section));
				current = static_cast<int>(sections.size()) - 1;
			}
		}
		sectionOf[i] = current;
	}
	bool const tabs = !sections.empty() && ClassUi(className).sectionTabs;
	int& openTab = OpenTabs()[context.scope + "|" + className];
	if (openTab < 0 || openTab >= static_cast<int>(sections.size())) openTab = 0;

	auto const sectionOn = [&](Section const& section) {
		return section.toggle < 0 || fields[static_cast<std::size_t>(section.toggle)].boolean;
	};

	int indented = -1;   // the section whose fields are indented right now
	for (std::size_t i = 0; i < fields.size(); ++i) {
		ScriptFieldValue& field = fields[i];
		ScriptFieldUi const* ui = FieldUi(field);
		int const s = sectionOf[i];
		if (indented >= 0 && s != indented) { ImGui::Unindent(); indented = -1; }

		// The tab buttons, where the first section starts.
		if (tabs && s == 0 && i == sections[0].first) {
			ImGui::Spacing();
			float const right = ImGui::GetWindowPos().x + ImGui::GetWindowContentRegionMax().x;
			for (std::size_t t = 0; t < sections.size(); ++t) {
				Section const& section = sections[t];
				bool const on = section.toggle >= 0 && sectionOn(section);
				bool const open = static_cast<int>(t) == openTab;
				ImVec4 colour = on ? ImVec4(0.10f, 0.45f, 0.38f, 1.0f) : ImGui::GetStyleColorVec4(ImGuiCol_Button);
				if (open) colour = ImVec4(colour.x + 0.12f, colour.y + 0.12f, colour.z + 0.12f, 1.0f);
				ImGui::PushStyleColor(ImGuiCol_Button, colour);
				ImGui::PushStyleColor(ImGuiCol_Text, on ? ImVec4(0.55f, 1.0f, 0.85f, 1.0f) : ImGui::GetStyleColorVec4(ImGuiCol_Text));
				if (open) ImGui::PushStyleVar(ImGuiStyleVar_FrameBorderSize, 1.0f);
				ImGui::PushID(static_cast<int>(t));
				if (ImGui::Button(section.title.c_str())) openTab = static_cast<int>(t);
				if (ImGui::IsItemHovered())
					ImGui::SetTooltip("%s%s", section.title.c_str(), section.toggle < 0 ? "" : on ? " (on)" : " (off)");
				ImGui::PopID();
				if (open) ImGui::PopStyleVar();
				ImGui::PopStyleColor(2);
				// Wrap to the next line when the next button would not fit.
				if (t + 1 < sections.size()) {
					float const next = ImGui::CalcTextSize(sections[t + 1].title.c_str()).x + ImGui::GetStyle().FramePadding.x * 2.0f;
					if (ImGui::GetItemRectMax().x + ImGui::GetStyle().ItemSpacing.x + next < right) ImGui::SameLine();
				}
			}
			ImGui::Separator();
		}

		bool const visibleSection = s < 0 || !tabs || s == openTab;
		if (!visibleSection) continue;

		// A section's title (and on/off box) at its first field.
		if (s >= 0 && i == sections[static_cast<std::size_t>(s)].first) {
			Section const& section = sections[static_cast<std::size_t>(s)];
			ImGui::Spacing();
			if (section.toggle >= 0) {
				ImGui::PushID(field.name.c_str());
				ImGui::PushStyleColor(ImGuiCol_Text, ImVec4(0.55f, 0.85f, 1.0f, 1.0f));
				bool value = field.boolean;
				if (ImGui::Checkbox(section.title.c_str(), &value)) { field.boolean = value; onEdit(i); }
				ImGui::PopStyleColor();
				if (ui && !ui->tooltip.empty() && ImGui::IsItemHovered()) ImGui::SetTooltip("%s", ui->tooltip.c_str());
				ImGui::PopID();
			}
			else ImGui::SeparatorText(section.title.c_str());
			if (!sectionOn(section)) continue;   // off: its fields are hidden
			ImGui::Indent();
			indented = s;
			if (section.toggle == static_cast<std::ptrdiff_t>(i)) continue;   // the box was the field
		}
		if (s >= 0 && !sectionOn(sections[static_cast<std::size_t>(s)])) continue;
		if (!IsShown(field, fields)) continue;

		if (ui && !ui->header.empty()) { ImGui::Spacing(); ImGui::SeparatorText(ui->header.c_str()); }
		// [Flatten]: a group's fields right here, laid out by its own class's attributes.
		if (ui && ui->flatten && field.type == ScriptFieldType::Struct && !field.elements.empty()) {
			FieldContext inner = context;
			inner.scope += "/" + field.name;
			ImGui::PushID(field.name.c_str());
			DrawFields(field.elements, field.componentType, inner, [&](std::size_t) { onEdit(i); });
			ImGui::PopID();
			continue;
		}
		std::string label = MemberLabel(field.name);
		if (std::count_if(fields.begin(), fields.end(), [&](auto const& other) { return other.name == field.name; }) > 1)
			label += " (" + field.declaringType + ")";
		ImGui::PushID(field.declaringType.c_str());
		if (DrawValue(field, label, context)) onEdit(i);
		ImGui::PopID();
	}
	if (indented >= 0) ImGui::Unindent();
}
