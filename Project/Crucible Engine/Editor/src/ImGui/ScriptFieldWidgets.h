#pragma once
/*!
* @file		ScriptFieldWidgets.h
* @brief	The Inspector's widgets for C# public fields, shared with the Data Asset window
*			(ImGuiPanel_DataAsset). Defined in ImGuiPanel_Inspector.cpp, next to the
*			Inspector's other field pickers.
*/
#include "Scripting/ScriptTypes.h"
#include <cstdint>
#include <string>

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

	/// One field's editor, for every field type: lists (add / remove / reorder), [Serializable]
	/// groups (a fold-out; Vector2 / Vector3 / Color on one row) and, inside them, the same
	/// widgets again. Entity and Component references need a scene: with allowSceneRefs false
	/// (a data asset) they are drawn disabled with a note. `label` is shown; the ImGui ID comes
	/// from the field's name. True when the value changed (never to a non-finite number).
	bool DrawValue(ScriptFieldValue& field, std::string const& label, bool allowSceneRefs = false);

	/// The class saved in a .asset file ("Namespace.Class"), or "" if it can't be read. Cached by
	/// file time, so it is cheap to call every frame.
	std::string ClassOfDataAsset(std::string const& virtualPath);
}
