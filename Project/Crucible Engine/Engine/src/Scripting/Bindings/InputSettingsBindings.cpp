/*************************************************************************
* \file:         InputSettingsBindings.cpp
* \author:       Tan Chun Kwang Xavier
* \par:          Email: chunkwangxavier.tan@digipen.edu
* \date          2 November 2026
* \version       1.2
* \brief         Internal calls behind the static C# InputSettings class
*                (ManagedScripts/Runtime/InputSettings.cs): the player's
*                look sensitivity and invert Y.
*
* \details
*    Edits Core's live UserSettings (the same object audio bus volumes use,
*    from GetUserSettings). ECSPlayerControllerSystem holds a reference to
*    UserSettings::input, so a change applies from that frame. Nothing is
*    written to UserSettings.json until SaveInternal (C# Save) - the same
*    contract as Audio.SaveSettings.
*
*    Sensitivities are clamped to the range UserSettingsLoader accepts, so
*    a script can't save a value the loader would change.
*
*    v1.1 (Hugo Low Ren Hao): the six keybinds are now Input Actions
*    bindings. The key getters and setters are shims over
*    InputActions::GetBindingKey / SetBindingOverride, one per entry of
*    kLegacyKeyBinds (UserSettings.h), kept until the C# InputSettings key
*    properties are deleted.
*
*    v1.2 (Hugo Low Ren Hao): those key shims removed with the C#
*    properties. Keys are rebound through Input Actions (InputBinding,
*    InputRebind), as the options menu does.
*
**************************************************************************/
#include "Scripting/ScriptBindings.h"
#include "Configuration/UserSettings.h"
#if CRUCIBLE_WITH_MONO
#include <algorithm>
#include <cmath>
#include <mono/metadata/loader.h>

namespace Crucible::ScriptBindings
{
	namespace
	{
		// Same range as UserSettingsLoader::Load clamps to.
		constexpr float kMinSensitivity = 0.1f;
		constexpr float kMaxSensitivity = 10.0f;

		InputSettings* Settings()
		{
			UserSettings* settings = GetUserSettings();
			return settings ? &settings->input : nullptr;
		}

		// ======================================================================
		// Look sensitivity, invert Y
		// ======================================================================

		template <float InputSettings::*Member>
		int32_t GetSensitivity(float* out) noexcept
		{
			try
			{
				const InputSettings* input = out ? Settings() : nullptr;
				if (!input)
					return 0;
				*out = input->*Member;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		template <float InputSettings::*Member>
		int32_t SetSensitivity(const float* value) noexcept
		{
			try
			{
				if (!value || !std::isfinite(*value))
					return 0;
				InputSettings* input = Settings();
				if (!input)
					return 0;
				input->*Member = std::clamp(*value, kMinSensitivity, kMaxSensitivity);
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedGetInvertY(int32_t* out) noexcept
		{
			try
			{
				const InputSettings* input = out ? Settings() : nullptr;
				if (!input)
					return 0;
				*out = input->invertY ? 1 : 0;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		int32_t ManagedSetInvertY(int32_t value) noexcept
		{
			try
			{
				InputSettings* input = Settings();
				if (!input)
					return 0;
				input->invertY = value != 0;
				return 1;
			}
			catch (...)
			{
				return 0;
			}
		}

		/*********************************************************************
		 \brief  C# InputSettings.Save: writes every player setting (rebinds,
		         sensitivity, volumes) to UserSettings.json.
		 *********************************************************************/
		int32_t ManagedSave() noexcept
		{
			try
			{
				UserSettings* settings = GetUserSettings();
				return settings && UserSettingsLoader::Save(*settings) ? 1 : 0;
			}
			catch (...)
			{
				return 0;
			}
		}

		template <typename Fn>
		void Add(const char* name, Fn* function)
		{
			mono_add_internal_call(name, reinterpret_cast<const void*>(function));
		}
	}

	void RegisterInputSettingsBindings()
	{
		Add("Crucible.InputSettings::GetMouseSensitivityInternal", &GetSensitivity<&InputSettings::mouseSensitivity>);
		Add("Crucible.InputSettings::SetMouseSensitivityInternal", &SetSensitivity<&InputSettings::mouseSensitivity>);
		Add("Crucible.InputSettings::GetStickSensitivityInternal", &GetSensitivity<&InputSettings::stickSensitivity>);
		Add("Crucible.InputSettings::SetStickSensitivityInternal", &SetSensitivity<&InputSettings::stickSensitivity>);
		Add("Crucible.InputSettings::GetInvertYInternal", &ManagedGetInvertY);
		Add("Crucible.InputSettings::SetInvertYInternal", &ManagedSetInvertY);

		Add("Crucible.InputSettings::SaveInternal", &ManagedSave);
	}
}
#endif
