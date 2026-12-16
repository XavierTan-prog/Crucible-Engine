/*************************************************************************
* \file:         InputActionBindings.cpp
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.1
* \brief         Internal calls behind the C# InputAction, InputActionMap,
*                InputActions, InputActionReference, InputBinding and
*                InputRebind classes (ManagedScripts/Runtime/Input*.cs).
*                v1.1 (12 December 2026): FindById and the live Path, for
*                InputActionReference fields.
*
* \details
*    Views of Crucible::InputActions and Crucible::InputRebind
*    (Engine/src/Input). Same shape as the other bindings: noexcept, catch
*    everything, results through out pointers, return 1 on success and 0 on
*    failure, booleans as int.
*
*    An action crosses as its handle's slot (uint): slots never dangle, so
*    a C# InputAction kept in a field stays good when the asset changes.
*    A binding crosses as its id (ulong) plus a part name ("" for a plain
*    binding). Keys and chords cross as TEXT ("Ctrl+K", "None" = unbound),
*    the same text UserSettings.json and Game.inputactions hold, so C# never
*    needs the modifier rules. Lists (map names, action names, part names)
*    cross as one string joined by '\n', which C# splits, rather than as a
*    C# array built here.
*
**************************************************************************/
#include "Scripting/ScriptBindings.h"
#include "Scripting/ScriptInterop.h"
#include "Input/InputActionIO.h"
#include "Input/InputActionSystem.h"
#include "Input/InputActionTypes.h"
#include "Input/InputRebind.h"
#if CRUCIBLE_WITH_MONO
#include <string>
#include <string_view>
#include <mono/metadata/appdomain.h>
#include <mono/metadata/loader.h>

namespace Crucible::ScriptBindings
{
	namespace
	{
		using namespace ScriptingDetail;

		// ======================================================================
		// Helpers
		// ======================================================================

		// A C# string as UTF-8. Null is "" (a part or scheme left out); false
		// only for text that is not valid UTF-16.
		bool ReadString(MonoString* value, std::string& out)
		{
			out.clear();
			if (!value)
				return true;
			GcRoot root(reinterpret_cast<MonoObject*>(value));
			return FromManagedString(reinterpret_cast<MonoString*>(root.Get()), out);
		}

		// A new C# string, or null if the text cannot be converted.
		MonoString* NewString(const std::string& text)
		{
			std::wstring wide;
			if (!ToUtf16(text, wide))
				return nullptr;
			return mono_string_new_utf16(mono_domain_get(), reinterpret_cast<const mono_unichar2*>(wide.data()),
			                             static_cast<int32_t>(wide.size()));
		}

		InputActionHandle Handle(uint32_t slot)
		{
			return InputActionHandle{ slot };
		}

		// The team's copy of the action behind a slot, for its bindings' shape
		// (ids, parts, schemes: the same with or without the player's overrides).
		const InputAction* TeamAction(uint32_t slot)
		{
			const InputActionAsset* asset = InputActions::GetAsset();
			const std::string path = InputActions::GetPath(Handle(slot));
			const std::size_t slash = path.find('/');
			if (!asset || slash == std::string::npos)
				return nullptr;
			const std::string_view mapName = std::string_view(path).substr(0, slash);
			const std::string_view actionName = std::string_view(path).substr(slash + 1);
			for (const InputActionMap& map : asset->maps)
				if (map.name == mapName)
					for (const InputAction& action : map.actions)
						if (action.name == actionName)
							return &action;
			return nullptr;
		}

		const InputBinding* TeamBinding(uint32_t slot, int32_t index)
		{
			const InputAction* action = TeamAction(slot);
			if (!action || index < 0 || static_cast<std::size_t>(index) >= action->bindings.size())
				return nullptr;
			return &action->bindings[static_cast<std::size_t>(index)];
		}

		// ======================================================================
		// Actions
		// ======================================================================

		/*********************************************************************
		 \brief  C# InputActions.FindAction("Map/Action"): the action's slot.
		 \return 1 with the slot, 0 if there is no such action (the engine has
		         already logged it once).
		 *********************************************************************/
		int32_t ManagedFind(MonoString* path, uint32_t* slot) noexcept
		{
			try
			{
				std::string text;
				if (!slot || !ReadString(path, text))
					return 0;
				const InputActionHandle handle = InputActions::Find(text);
				*slot = handle.slot;
				return handle.IsValid() ? 1 : 0;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# InputActions.FindActionById(id), behind every
		         InputActionReference field: the slot of the action with that
		         id, which keeps working when the action is renamed.
		 \return 1 with the slot, 0 if no action has the id (logged once).
		 *********************************************************************/
		int32_t ManagedFindById(uint64_t id, uint32_t* slot) noexcept
		{
			try
			{
				if (!slot)
					return 0;
				const InputActionHandle handle = InputActions::FindById(id);
				*slot = handle.slot;
				return handle.IsValid() ? 1 : 0;
			}
			catch (...)
			{
				return 0;
			}
		}

		// C# InputAction.Path: "Map/Action" as the asset names it NOW, so a
		// reference's Path follows a rename. Null for an invalid slot.
		MonoString* ManagedGetPath(uint32_t slot) noexcept
		{
			try
			{
				const std::string path = InputActions::GetPath(Handle(slot));
				return path.empty() ? nullptr : NewString(path);
			}
			catch (...)
			{
				return nullptr;
			}
		}

		// Shared body of the bool queries (IsPressed, WasPressedThisFrame, ...).
		template <bool (*Query)(const InputActionHandle&)>
		int32_t QueryAction(uint32_t slot, int32_t* out) noexcept
		{
			try
			{
				if (!out)
					return 0;
				*out = Query(Handle(slot)) ? 1 : 0;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		// Shared body of the float queries (ReadValue, GetTimeoutCompletionPercentage).
		template <float (*Query)(const InputActionHandle&)>
		int32_t QueryActionFloat(uint32_t slot, float* out) noexcept
		{
			try
			{
				if (!out)
					return 0;
				*out = Query(Handle(slot));
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedReadVector2(uint32_t slot, ScriptVec2* out) noexcept
		{
			try
			{
				if (!out)
					return 0;
				const Math::vec2 value = InputActions::ReadVector2(Handle(slot));
				out->x = value.x;
				out->y = value.y;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# InputAction.GetBindingDisplayString: "Space / GamepadA",
		         only `scheme`'s bindings if one is given.
		 *********************************************************************/
		MonoString* ManagedGetBindingDisplayString(uint32_t slot, MonoString* scheme) noexcept
		{
			try
			{
				std::string schemeText;
				if (!ReadString(scheme, schemeText))
					return nullptr;
				return NewString(InputActions::GetBindingDisplayString(Handle(slot), schemeText));
			}
			catch (...)
			{
				return nullptr;
			}
		}

		/*********************************************************************
		 \brief  C# InputAction's type (0 Button, 1 Axis, 2 Vector2), Rebindable
		         flag and number of bindings.
		 *********************************************************************/
		int32_t ManagedGetActionInfo(uint32_t slot, int32_t* type, int32_t* rebindable, int32_t* bindingCount) noexcept
		{
			try
			{
				const InputAction* action = TeamAction(slot);
				if (!action || !type || !rebindable || !bindingCount)
					return 0;
				*type = static_cast<int32_t>(action->type);
				*rebindable = action->rebindable ? 1 : 0;
				*bindingCount = static_cast<int32_t>(action->bindings.size());
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		// ======================================================================
		// Bindings
		// ======================================================================

		/*********************************************************************
		 \brief  C# InputBinding: binding `index` of the action's id, whether it
		         is an analog control (no key), and its parts, joined by '\n'
		         ("Up\nDown\nLeft\nRight"; "" for a plain key or a stick).
		 *********************************************************************/
		int32_t ManagedGetBindingInfo(uint32_t slot, int32_t index, uint64_t* id, int32_t* analog) noexcept
		{
			try
			{
				const InputBinding* binding = TeamBinding(slot, index);
				if (!binding || !id || !analog)
					return 0;
				*id = binding->id;
				*analog = binding->analog != AnalogSource::None ? 1 : 0;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		MonoString* ManagedGetBindingParts(uint32_t slot, int32_t index) noexcept
		{
			try
			{
				const InputBinding* binding = TeamBinding(slot, index);
				if (!binding)
					return nullptr;
				std::string joined;
				for (const InputBindingPart& part : binding->parts)
					joined += (joined.empty() ? "" : "\n") + part.name;
				return NewString(joined);
			}
			catch (...)
			{
				return nullptr;
			}
		}

		MonoString* ManagedGetBindingScheme(uint32_t slot, int32_t index) noexcept
		{
			try
			{
				const InputBinding* binding = TeamBinding(slot, index);
				return binding ? NewString(binding->scheme) : nullptr;
			}
			catch (...)
			{
				return nullptr;
			}
		}

		/*********************************************************************
		 \brief  C# InputBinding.GetKeyText: the key it uses now (the player's
		         rebind, else the team's), as text ("Ctrl+K", "None").
		 *********************************************************************/
		MonoString* ManagedGetBindingKeyText(uint64_t id, MonoString* part) noexcept
		{
			try
			{
				std::string partText;
				if (!ReadString(part, partText))
					return nullptr;
				return NewString(BindingKeyToString(InputActions::GetBindingKey(id, partText)));
			}
			catch (...)
			{
				return nullptr;
			}
		}

		/*********************************************************************
		 \brief  C# InputBinding.GetKey: just the key (no modifiers), as int.
		 *********************************************************************/
		int32_t ManagedGetBindingKey(uint64_t id, MonoString* part, int32_t* key) noexcept
		{
			try
			{
				std::string partText;
				if (!key || !ReadString(part, partText))
					return 0;
				*key = static_cast<int32_t>(InputActions::GetBindingKey(id, partText).key);
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedHasBindingOverride(uint64_t id, MonoString* part, int32_t* out) noexcept
		{
			try
			{
				std::string partText;
				if (!out || !ReadString(part, partText))
					return 0;
				*out = InputActions::HasBindingOverride(id, partText) ? 1 : 0;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# InputBinding.ApplyOverride(part, "Ctrl+K"): a rebind.
		 \return 1 if applied; 0 for text that is not a key, or a binding
		         InputActions refuses (not rebindable, no key there).
		 *********************************************************************/
		int32_t ManagedSetBindingOverride(uint64_t id, MonoString* part, MonoString* keyText) noexcept
		{
			try
			{
				std::string partText, chordText;
				KeyChord chord;
				if (!ReadString(part, partText) || !ReadString(keyText, chordText) || !ParseBindingKey(chordText, chord))
					return 0;
				return InputActions::SetBindingOverride(id, partText, chord) ? 1 : 0;
			}
			catch (...)
			{
				return 0;
			}
		}

		// C# InputBinding.ApplyOverride(part, KeyCode): a key with no modifiers.
		int32_t ManagedSetBindingOverrideKey(uint64_t id, MonoString* part, int32_t key) noexcept
		{
			try
			{
				std::string partText;
				if (key < 0 || key >= static_cast<int32_t>(KeyCode::Count) || !ReadString(part, partText))
					return 0;
				return InputActions::SetBindingOverride(id, partText, KeyChord{ static_cast<KeyCode>(key) }) ? 1 : 0;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedRemoveBindingOverride(uint64_t id, MonoString* part) noexcept
		{
			try
			{
				std::string partText;
				if (!ReadString(part, partText))
					return 0;
				return InputActions::RemoveBindingOverride(id, partText) ? 1 : 0;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedRemoveAllBindingOverrides() noexcept
		{
			try
			{
				InputActions::RemoveAllBindingOverrides();
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		// ======================================================================
		// Maps and schemes
		// ======================================================================

		// C# InputActions.ActionMapNames: every map's name, joined by '\n'.
		MonoString* ManagedGetMapNames() noexcept
		{
			try
			{
				const InputActionAsset* asset = InputActions::GetAsset();
				if (!asset)
					return nullptr;
				std::string joined;
				for (const InputActionMap& map : asset->maps)
					joined += (joined.empty() ? "" : "\n") + map.name;
				return NewString(joined);
			}
			catch (...)
			{
				return nullptr;
			}
		}

		// C# InputActionMap.ActionNames: the map's actions' names, joined by '\n'.
		MonoString* ManagedGetMapActionNames(MonoString* mapName) noexcept
		{
			try
			{
				std::string name;
				const InputActionAsset* asset = InputActions::GetAsset();
				if (!asset || !ReadString(mapName, name))
					return nullptr;
				std::string joined;
				for (const InputActionMap& map : asset->maps)
					if (map.name == name)
						for (const InputAction& action : map.actions)
							joined += (joined.empty() ? "" : "\n") + action.name;
				return NewString(joined);
			}
			catch (...)
			{
				return nullptr;
			}
		}

		int32_t ManagedSetMapEnabled(MonoString* mapName, int32_t enabled) noexcept
		{
			try
			{
				std::string name;
				if (!ReadString(mapName, name))
					return 0;
				return InputActions::SetMapEnabled(name, enabled != 0) ? 1 : 0;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedIsMapEnabled(MonoString* mapName, int32_t* out) noexcept
		{
			try
			{
				std::string name;
				if (!out || !ReadString(mapName, name))
					return 0;
				*out = InputActions::IsMapEnabled(name) ? 1 : 0;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		MonoString* ManagedGetCurrentControlScheme() noexcept
		{
			try
			{
				return NewString(InputActions::GetCurrentControlScheme());
			}
			catch (...)
			{
				return nullptr;
			}
		}

		// ======================================================================
		// Rebinding (InputRebind)
		// ======================================================================

		int32_t ManagedRebindStart(uint64_t id, MonoString* part, int32_t allowMouse) noexcept
		{
			try
			{
				std::string partText;
				if (!ReadString(part, partText))
					return 0;
				return InputRebind::Start(id, partText, allowMouse != 0) ? 1 : 0;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedRebindCancel() noexcept
		{
			try
			{
				InputRebind::Cancel();
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		// 0 Idle, 1 Listening, 2 Done, 3 Cancelled (InputRebind::State's order).
		int32_t ManagedRebindGetState() noexcept
		{
			try
			{
				return static_cast<int32_t>(InputRebind::GetState());
			}
			catch (...)
			{
				return 0;
			}
		}

		MonoString* ManagedRebindGetResult() noexcept
		{
			try
			{
				return NewString(BindingKeyToString(InputRebind::GetResult()));
			}
			catch (...)
			{
				return nullptr;
			}
		}

		MonoString* ManagedRebindGetConflict() noexcept
		{
			try
			{
				return NewString(InputRebind::GetConflict());
			}
			catch (...)
			{
				return nullptr;
			}
		}

		// C# InputRebind.ConflictBindingId / ConflictPart: who to give the old key to, for a swap.
		uint64_t ManagedRebindGetConflictBindingId() noexcept
		{
			return InputRebind::GetConflictBindingId();
		}

		MonoString* ManagedRebindGetConflictPart() noexcept
		{
			try
			{
				return NewString(InputRebind::GetConflictPart());
			}
			catch (...)
			{
				return nullptr;
			}
		}

		template <typename Fn>
		void Add(const char* name, Fn* function)
		{
			mono_add_internal_call(name, reinterpret_cast<const void*>(function));
		}
	}

	void RegisterInputActionBindings()
	{
		Add("Crucible.InputActions::FindInternal", &ManagedFind);
		Add("Crucible.InputActions::FindByIdInternal", &ManagedFindById);
		Add("Crucible.InputAction::GetPathInternal", &ManagedGetPath);
		Add("Crucible.InputAction::IsPressedInternal", &QueryAction<&InputActions::IsPressed>);
		Add("Crucible.InputAction::WasPressedThisFrameInternal", &QueryAction<&InputActions::WasPressedThisFrame>);
		Add("Crucible.InputAction::WasReleasedThisFrameInternal", &QueryAction<&InputActions::WasReleasedThisFrame>);
		Add("Crucible.InputAction::WasPerformedThisFrameInternal", &QueryAction<&InputActions::WasPerformedThisFrame>);
		Add("Crucible.InputAction::IsInProgressInternal", &QueryAction<&InputActions::IsInProgress>);
		Add("Crucible.InputAction::GetTimeoutCompletionPercentageInternal", &QueryActionFloat<&InputActions::GetTimeoutCompletionPercentage>);
		Add("Crucible.InputAction::ReadValueInternal", &QueryActionFloat<&InputActions::ReadValue>);
		Add("Crucible.InputAction::ReadVector2Internal", &ManagedReadVector2);
		Add("Crucible.InputAction::GetBindingDisplayStringInternal", &ManagedGetBindingDisplayString);
		Add("Crucible.InputAction::GetActionInfoInternal", &ManagedGetActionInfo);

		Add("Crucible.InputBinding::GetBindingInfoInternal", &ManagedGetBindingInfo);
		Add("Crucible.InputBinding::GetBindingPartsInternal", &ManagedGetBindingParts);
		Add("Crucible.InputBinding::GetBindingSchemeInternal", &ManagedGetBindingScheme);
		Add("Crucible.InputBinding::GetKeyTextInternal", &ManagedGetBindingKeyText);
		Add("Crucible.InputBinding::GetKeyInternal", &ManagedGetBindingKey);
		Add("Crucible.InputBinding::HasOverrideInternal", &ManagedHasBindingOverride);
		Add("Crucible.InputBinding::SetOverrideInternal", &ManagedSetBindingOverride);
		Add("Crucible.InputBinding::SetOverrideKeyInternal", &ManagedSetBindingOverrideKey);
		Add("Crucible.InputBinding::RemoveOverrideInternal", &ManagedRemoveBindingOverride);
		Add("Crucible.InputActions::RemoveAllBindingOverridesInternal", &ManagedRemoveAllBindingOverrides);

		Add("Crucible.InputActions::GetMapNamesInternal", &ManagedGetMapNames);
		Add("Crucible.InputActionMap::GetActionNamesInternal", &ManagedGetMapActionNames);
		Add("Crucible.InputActionMap::SetEnabledInternal", &ManagedSetMapEnabled);
		Add("Crucible.InputActionMap::IsEnabledInternal", &ManagedIsMapEnabled);
		Add("Crucible.InputActions::GetCurrentControlSchemeInternal", &ManagedGetCurrentControlScheme);

		Add("Crucible.InputRebind::StartInternal", &ManagedRebindStart);
		Add("Crucible.InputRebind::CancelInternal", &ManagedRebindCancel);
		Add("Crucible.InputRebind::GetStateInternal", &ManagedRebindGetState);
		Add("Crucible.InputRebind::GetResultInternal", &ManagedRebindGetResult);
		Add("Crucible.InputRebind::GetConflictInternal", &ManagedRebindGetConflict);
		Add("Crucible.InputRebind::GetConflictBindingIdInternal", &ManagedRebindGetConflictBindingId);
		Add("Crucible.InputRebind::GetConflictPartInternal", &ManagedRebindGetConflictPart);
		// The same function as InputBinding.ApplyOverride: SwapWithConflict sets the conflict's key by id.
		Add("Crucible.InputRebind::SetOverrideInternal", &ManagedSetBindingOverride);
	}
}
#endif
