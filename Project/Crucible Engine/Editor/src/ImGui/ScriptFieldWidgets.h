#pragma once
/*!
* @file		ScriptFieldWidgets.h
* @brief	The Inspector's widgets for C# public fields, shared with the Data Asset window
*			(ImGuiPanel_DataAsset). Defined in ImGuiPanel_Inspector.cpp, next to the
*			Inspector's other field pickers.
*/
#include "Scripting/ScriptTypes.h"
#include <cstddef>
#include <cstdint>
#include <functional>
#include <string>
#include <vector>

namespace Crucible::ScriptFieldWidgets {

	/// "maxWalkableSlope" -> "Max Walkable Slope": a C# member name as a label.
	std::string MemberLabel(std::string const& name);

	/// Picker for a data asset field (`public PartData weapon;`): a list of the .asset files of
	/// `className` ("Namespace.Class"; "Crucible.ScriptableObject" takes any), plus drag-drop from
	/// the Asset Browser and X to clear. Stores the file's guid. True when `id` changed.
	bool DataAssetRefField(char const* label, std::uint64_t& id, std::string const& className);

	/// Drop-down of an enum field's names (`enumClass` = ScriptFieldValue::componentType). A number
	/// that is not one of the names (an old save) shows as the number. True when `value` changed.
	bool EnumField(char const* label, std::int32_t& value, std::string const& enumClass);

	/// Where the fields being drawn belong.
	struct FieldContext {
		bool allowSceneRefs = false;                           // a scene object (not a data asset): entity references allowed
		std::vector<ScriptFieldValue> const* root = nullptr;   // the edited object's own fields, for [PickFrom]
		std::string scope;                                     // a unique name for remembered state (the open tab)
	};

	/// The Inspector attributes of a C# class ("Namespace.Class"), read from the compiled scripts
	/// once per class and again after a reload. Empty without scripts.
	ScriptClassUi const& ClassUi(std::string const& fullName);

	/// A field's attributes ([Range], [ShowIf]...), found by its declaringType and name; null if none.
	ScriptFieldUi const* FieldUi(ScriptFieldValue const& field);

	/// One field's editor, for every field type: lists (add / remove / reorder, or one row per item
	/// with [Inline]), [Serializable] groups (a fold-out; Vector2 / Vector3 / Color on one row;
	/// Crucible.Curve as a graph) and, inside them, the same widgets again. The field's attributes
	/// apply ([Range] slider, [Min], [Stepper], [PickFrom] dropdown, [Tooltip]). Entity and
	/// Component references need a scene: without context.allowSceneRefs (a data asset) they are
	/// drawn disabled with a note. `label` is shown; a label starting with "##" is hidden (a cell
	/// of an inline row). The ImGui ID comes from the field's name. True when the value changed
	/// (never to a non-finite number).
	bool DrawValue(ScriptFieldValue& field, std::string const& label, FieldContext const& context);
	bool DrawValue(ScriptFieldValue& field, std::string const& label, bool allowSceneRefs = false);

	/// The fields of one object (a script, a data asset, a group) in order, laid out by their
	/// attributes: [Header] titles, [Section]s (with an on/off box on a bool, and the class's
	/// [SectionTabs] buttons), and [ShowIf] / [HideIf]. `className` is the object's class (for
	/// [SectionTabs]). `onEdit(i)` is called for each field that changed this frame.
	void DrawFields(std::vector<ScriptFieldValue>& fields, std::string const& className, FieldContext const& context,
	                std::function<void(std::size_t)> const& onEdit);

	/// A saved value shown against the class as it is now: `schema` (the field with its C# default)
	/// with every saved value laid over it, inside groups and list items too. So a group or list item
	/// saved with only some of its fields still shows all of them (the rest at their defaults).
	ScriptFieldValue WithSchema(ScriptFieldValue const& schema, ScriptFieldValue const& saved);

	/// A [Serializable] class's fields at their C# defaults (elements of a Struct value), read from
	/// the scripts and cached; null if the class can't be made (abstract, unknown, no scripts).
	ScriptFieldValue const* ClassDefault(std::string const& className);

	/// The type dropdown of a polymorphic group (a field or list item whose type is an abstract
	/// [Serializable] class): None, or one of its subclasses; picking one fills the fields with that
	/// class's defaults (`field.text` = the subclass). True when changed.
	bool SubclassPicker(ScriptFieldValue& field, std::string const& label, ScriptClassUi const& base);

	/// Should this field show, given its [ShowIf] / [HideIf] and the other fields of its object?
	bool IsShown(ScriptFieldValue const& field, std::vector<ScriptFieldValue> const& siblings);

	/// The Crucible.Curve editor: a graph of the points (click it for the big editor with presets)
	/// and the curve's Wrap / Period settings. True when changed. (CurveWidget.cpp)
	bool CurveField(ScriptFieldValue& curve, std::string const& label);

	/// The value of a Crucible.Curve's points at time t (0..1), the same maths as Curve.cs.
	float EvaluateCurvePoints(std::vector<float> const& xs, std::vector<float> const& ys, bool smooth, float t);

	/// The class saved in a .asset file ("Namespace.Class"), or "" if it can't be read. Cached by
	/// file time, so it is cheap to call every frame.
	std::string ClassOfDataAsset(std::string const& virtualPath);
}
