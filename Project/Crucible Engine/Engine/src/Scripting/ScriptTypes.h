/*************************************************************************
* \file:         ScriptTypes.h
* \author:       Tan Chun Kwang Xavier
* \par:          Email: chunkwangxavier.tan@digipen.edu
* \date          30 October 2026
* \version       1.0
* \brief         Plain data types shared by the scripting system.
*
* \details
*    Everything here is ordinary C++ with no Mono types, so any engine or
*    editor file can include it (ScriptComponent in Components.h does).
*    The "handle" structs are opaque IDs handed out by ScriptRuntime; the
*    real Mono pointers stay hidden inside ScriptRuntime.cpp.
*
**************************************************************************/
#pragma once
#include <algorithm>
#include <cstddef>
#include <cstdint>
#include <iterator>
#include <string>
#include <string_view>
#include <variant>
#include <vector>

namespace Crucible
{
	/*********************************************************************
	 \brief  C# field types that can be shown in the Inspector and saved
	         in scenes (bool, int, float, double, string, Crucible.Entity,
	         Crucible.Prefab, Crucible.AudioClip, Crucible.Texture,
	         Crucible.Font, Crucible.Material, Crucible.Model, Crucible.StateGraph,
	         Crucible.InputActionReference, and the
	         component wrappers in kScriptComponentTypes).
	 *********************************************************************/
	enum class ScriptFieldType
	{
		Boolean,
		Int32,
		Single,
		Double,
		String,
		Entity,    // a reference to another entity, saved as its scene id
		Prefab,    // a .cprefab asset, saved as its asset guid
		AudioClip, // an audio file (.wav, .ogg, ...), saved as its asset guid
		Texture,   // an image (.png, .jpg, ...), saved as its asset guid
		Font,      // a font (.ttf / .otf / .cfont), saved as its asset guid
		Material,  // a material (.mat), saved as its asset guid
		Model,     // a model (.gltf / .glb / .fbx ...), saved as its asset guid
		Component, // a component of another entity (public Transform t;): saved as the
		           // entity's scene id (entityId) + which component (componentType)
		DataAsset, // a data asset (public PartData weapon;): a field whose class derives from
		           // Crucible.ScriptableObject. Saved as the .asset file's guid (assetId); componentType
		           // holds the field's C# class ("Namespace.Class") so the picker only offers matching files
		Enum,      // an int-based C# enum (public MechPartKind kind;): saved as its number (integer);
		           // componentType holds the enum's class ("Namespace.Enum") for the Inspector's list
		           // of names (ScriptRuntime::GetEnumValues)
		InputAction, // a Crucible.InputActionReference: one action of Game.inputactions, saved
		             // as the ACTION's id (InputAction::id) in assetId, so renames keep it
		List,        // a C# array of any type above or a Struct (public BulletStep[] steps;): the
		             // items are `elements`, each a full ScriptFieldValue of the element type;
		             // componentType is the element type's tag (ScriptElementTag), e.g. "Float",
		             // "DataAsset:Crucible.Scripts.PartData" or "Struct:Crucible.Scripts.BulletStep"
		Struct,      // a [Serializable] class or struct with public fields of the types above (and
		             // Crucible.Vector2 / Vector3 / Color): its fields are `elements`, matched by
		             // name like a script's; componentType is its class ("Namespace.Class")
		StateGraph   // a .stategraph asset (Crucible.StateGraph: an enemy's brain), saved as its asset
		             // guid. Last, so the numbers of the types above stay as they were
	};

	/*********************************************************************
	 \brief  The name of a field type in saved files ("Bool", "Float",
	         "DataAsset"...): the same names ScriptComponentReflection.cpp
	         registers with RTTR.
	 *********************************************************************/
	inline constexpr const char* kScriptFieldTypeNames[] = {
	    "Bool",     "Int",       "Float",     "Double", "String",    "Entity",      "Prefab",
	    "AudioClip", "Texture",  "Font",      "Material", "Model",   "Component",   "DataAsset",
	    "Enum",     "InputAction", "List",    "Struct",    "StateGraph"};

	inline const char* ScriptFieldTypeName(ScriptFieldType type)
	{
		const auto index = static_cast<std::size_t>(type);
		return index < std::size(kScriptFieldTypeNames) ? kScriptFieldTypeNames[index] : "";
	}

	/*********************************************************************
	 \brief  The C# component classes a public field can reference
	         (`public Transform target;`), by their Crucible.<name>.
	 \note   Must match what Entity.GetComponent<T>() accepts
	         (ManagedScripts/Runtime/Entity.cs, GetComponentOfType), minus
	         script classes.
	 *********************************************************************/
	inline constexpr const char* kScriptComponentTypes[] = {
	    "Transform",       "RigidBody",       "Animator",         "AudioSource",      "CharacterController",
	    "Camera",          "CameraOrbit",     "Light",            "ParticleEmitter",  "Collider",
	    "MeshRenderer",    "PlayerController", "WorldText",       "MaterialParams",   "FlowFieldAgent",
	    "FlowFieldSurface", "StateGraphAgent", "Terrain",         "UIText",           "UIImage",
	    "UISlider",        "UIButton",        "UIRect",           "UICanvas",         "UIScrollView"};

	/*********************************************************************
	 \brief  true if `name` is in kScriptComponentTypes.
	 *********************************************************************/
	inline bool IsScriptComponentType(std::string_view name)
	{
		return std::find(std::begin(kScriptComponentTypes), std::end(kScriptComponentTypes), name) !=
		       std::end(kScriptComponentTypes);
	}

	/*********************************************************************
	 \brief  The saved value of one public C# field on a ScriptComponent.
	 \note   Only the member matching `type` is meaningful (e.g. `single`
	         for ScriptFieldType::Single); the others stay at defaults.
	 *********************************************************************/
	// Scene-safe field override. Identity includes the declaring type so hidden
	// inherited fields cannot overwrite one another. No Mono pointers/GC handles.
	struct ScriptFieldValue
	{
		std::string declaringType, name;                 // class that declares the field + field name
		ScriptFieldType type = ScriptFieldType::Boolean; // which value member below is used
		bool boolean = false;
		int32_t integer = 0;
		float single = 0;
		double real = 0;
		std::string text;          // String; and a polymorphic Struct (an abstract [Serializable] class): the subclass it holds, "" = none
		bool stringIsNull = false; // distinguishes a null string from ""
		uint64_t entityId = 0;     // Entity / Component: the target's scene id (Scene::EnsureId); 0 = none
		std::string componentType; // Component: which one, e.g. "Transform" (see kScriptComponentTypes);
		                           // DataAsset: the field's class, e.g. "Crucible.Scripts.PartData";
		                           // Enum: the enum's class, e.g. "Crucible.Scripts.MechPartKind"
		uint64_t assetId = 0;      // Prefab / AudioClip / Texture / Font / Material / Model / DataAsset / StateGraph: the asset guid (from its .meta);
		                           // InputAction: the action's id in Game.inputactions; 0 = none
		std::vector<ScriptFieldValue> elements; // List: the items (no names); Struct: its fields (named).
		                                        // Not written to files when empty.
		bool operator==(const ScriptFieldValue&) const = default;
	};

	/*********************************************************************
	 \brief  A List's element type as one word: the type's saved name, and
	         for types that carry a class, ":" and the class - "Float",
	         "Enum:Crucible.Scripts.MechPartKind", "Component:Transform".
	         Stored in the List's componentType.
	 *********************************************************************/
	inline std::string ScriptElementTag(ScriptFieldType type, const std::string& componentType)
	{
		std::string tag = ScriptFieldTypeName(type);
		if (!componentType.empty())
			tag += ":" + componentType;
		return tag;
	}

	/*********************************************************************
	 \brief  Splits a tag made by ScriptElementTag. false if the type name is
	         not one of kScriptFieldTypeNames.
	 *********************************************************************/
	inline bool ParseScriptElementTag(const std::string& tag, ScriptFieldType& type, std::string& componentType)
	{
		const auto colon = tag.find(':');
		const std::string name = tag.substr(0, colon);
		componentType = colon == std::string::npos ? std::string() : tag.substr(colon + 1);
		for (std::size_t i = 0; i < std::size(kScriptFieldTypeNames); ++i)
			if (name == kScriptFieldTypeNames[i])
			{
				type = static_cast<ScriptFieldType>(i);
				return true;
			}
		return false;
	}

	/*********************************************************************
	 \brief  True if a and b describe the same field (same declaring class,
	         name and type), regardless of their values. For a component
	         field the component type counts too, so changing
	         `public Transform t` to `public RigidBody t` drops the old value.
	 *********************************************************************/
	inline bool SameScriptField(const ScriptFieldValue& a, const ScriptFieldValue& b)
	{
		return a.declaringType == b.declaringType && a.name == b.name && a.type == b.type &&
		       ((a.type != ScriptFieldType::Component && a.type != ScriptFieldType::DataAsset &&
		         a.type != ScriptFieldType::Enum && a.type != ScriptFieldType::List &&
		         a.type != ScriptFieldType::Struct) ||
		        a.componentType == b.componentType);
	}

	/*********************************************************************
	 \brief  How the Inspector should show one public field, from the C#
	         attributes on it (ManagedScripts/Runtime/InspectorAttributes.cs).
	         Layout only: nothing here is saved.
	 *********************************************************************/
	struct ScriptFieldUi
	{
		std::string name;                    // the field (ScriptFieldValue::name)
		std::string header;                  // [Header]: a title line above it
		std::string tooltip;                 // [Tooltip]
		std::string section;                 // [Section]: starts a section with this title
		bool endSection = false;             // [EndSection]: outside any section from here
		std::string showIf;                  // [ShowIf] / [HideIf]: a field of the same object...
		std::vector<int32_t> showIfValues;   // ...and the values that show (or hide) it; empty = "is set"
		bool hideIf = false;                 // true for [HideIf]
		bool hasRange = false;               // [Range]: a slider
		float rangeMin = 0.0f, rangeMax = 0.0f;
		bool hasMin = false;                 // [Min]
		float min = 0.0f;
		int32_t stepSmall = 0, stepBig = 0;  // [Stepper]: 0 = none
		bool inlineRows = false;             // [Inline] on a list: one row per item
		bool flatten = false;                // [Flatten] on a group: its fields drawn at this level
		std::string pickFrom, pickName;      // [PickFrom]: a list field of the edited object, and its items' name field
	};

	/*********************************************************************
	 \brief  The Inspector layout of a class: its fields' attributes (in the
	         order ScriptRuntime lists fields) and the class's own.
	 *********************************************************************/
	struct ScriptClassUi
	{
		bool sectionTabs = false;            // [SectionTabs]: one section at a time, picked by buttons
		bool inlineRows = false;             // [Inline] on the class: lists of it draw one row per item
		bool isAbstract = false;             // an abstract [Serializable] class: a field of it holds one of...
		std::vector<std::string> subclasses; // ...these ("Namespace.Class"), picked in the Inspector
		std::vector<ScriptFieldUi> fields;   // only fields with at least one attribute

		const ScriptFieldUi* Field(const std::string& fieldName) const
		{
			for (const auto& field : fields)
				if (field.name == fieldName)
					return &field;
			return nullptr;
		}
	};

	/*********************************************************************
	 \brief  The contents of a data asset (.asset): which C# class it is and
	         the values of its public fields, in the same form a script's
	         Inspector values are saved in scenes. Unity's ScriptableObject.
	 \details
	    { "namespace": "Crucible.Scripts", "class": "PartData",
	      "fields": [ { "declaringType": "Crucible.Scripts.PartData",
	                    "name": "damage", "type": "Float", "single": 12 }, ... ] }
	    A field missing from "fields" keeps its C# initializer value.
	    Loaded by ScriptRuntime (one shared object per file, see
	    ScriptRuntime::ClearDataAssets) and edited in the Editor's Data Asset
	    window. Registered with RTTR in ScriptComponentReflection.cpp.
	 *********************************************************************/
	struct DataAssetFile
	{
		std::string nameSpace, className;
		std::vector<ScriptFieldValue> fields;
	};

	// Host-local handles, never serialized. Copying does not create another object.

	/*********************************************************************
	 \brief  ID of a loaded C# DLL. 0 = empty.
	 *********************************************************************/
	struct ScriptAssemblyHandle
	{
		uint64_t value = 0;
		explicit operator bool() const
		{
			return value != 0;
		}
	};

	/*********************************************************************
	 \brief  ID of a raw C# object created with ScriptRuntime::CreateObject
	         (no lifecycle callbacks). 0 = empty.
	 *********************************************************************/
	struct ScriptObjectHandle
	{
		uint64_t value = 0;
		explicit operator bool() const
		{
			return value != 0;
		}
	};

	/*********************************************************************
	 \brief  ID of a script instance with OnCreate/OnUpdate/OnDestroy,
	         either standalone or attached to an entity. 0 = empty.
	 *********************************************************************/
	struct ScriptInstanceHandle
	{
		uint64_t value = 0;
		explicit operator bool() const
		{
			return value != 0;
		}
	};

	/*********************************************************************
	 \brief  Running  = receives OnUpdate every frame.
	         Disabled = alive, but OnUpdate is skipped.
	         Faulted  = a callback threw; the object was cleaned up and
	                    will not run again.
	 *********************************************************************/
	enum class ScriptInstanceState
	{
		Running,
		Disabled,
		Faulted
	};

	/*********************************************************************
	 \brief  Read-only snapshot of a script instance, for diagnostics and
	         the Inspector status display.
	 *********************************************************************/
	struct ScriptInstanceInfo
	{
		ScriptInstanceHandle handle;
		ScriptAssemblyHandle assembly;
		std::string nameSpace, name; // C# class
		ScriptInstanceState state = ScriptInstanceState::Disabled;
		uint64_t updateCount = 0;    // successful OnUpdate calls
		double elapsedSeconds = 0;   // sum of deltaTime over those calls
		std::string lastError;       // set when Faulted
		bool entityOwned = false;    // true = created by EntityScriptSystem for a ScriptComponent
		uint32_t entityIndex = 0, entityGeneration = 0;
	};

	/*********************************************************************
	 \brief  One C# class found in a DLL by DiscoverClasses().
	 *********************************************************************/
	struct ScriptClassInfo
	{
		std::string nameSpace, name;
		bool isAbstract = false;
		bool hasPublicDefaultConstructor = false; // required to create it from C++
	};

	/*********************************************************************
	 \brief  A value passed to or returned from a C# method by
	         ScriptRuntime::Invoke / InvokeStatic.
	 *********************************************************************/
	// monostate = void, nullptr = null String. Arguments require exact managed types.
	using ScriptValue =
	    std::variant<std::monostate, bool, int32_t, float, double, std::string, std::nullptr_t>;
}
