/*************************************************************************
* \file:         ActionUsage.h
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          12 December 2026
* \version       1.1
* \brief
*                Finds what uses an input action or map before the Input
*                Actions window deletes it: script lines that name it,
*                scenes and prefabs whose InputActionReference fields point
*                at it, and this PC's rebinds on its bindings.
*
* \details
*                Deleting an action breaks whatever uses it whatever we do,
*                since there is nothing left to point at; this makes sure the
*                person deleting sees the list first (Unreal's Delete Assets
*                dialog does the same; Unity has no such check).
*
*                Plain text search of the files ON DISK, run once when
*                Delete is pressed (about 1000 files, well under a second):
*                  - code: every .cs under Assets/Scripts and every .h / .cpp
*                    under Engine/src and Game/src, for "Map/Action" in
*                    quotes (a map: each of its actions that way, plus
*                    FindActionMap("Map")), and for the action's id in hex
*                    (C++ keeps ids as constants); comment lines are skipped;
*                  - scenes and prefabs: every .scene / .cprefab under Assets
*                    for "assetId": <the id in decimal>, which is how an
*                    InputActionReference field is saved.
*
*                Limits, fine for this team: a name built at run time
*                ("Player/" + name) is missed; a "//" inside a string hides
*                the rest of that line; a scene's unsaved edits are not on
*                disk yet; a script
*                that exists only on another branch is not seen.
*
* \history
*    -v1.0       first version
*    -v1.1       skips comment lines; a map is searched by its actions' names
*
**************************************************************************/
#pragma once

// STL
#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <map>
#include <string>
#include <vector>

namespace Crucible {

    struct InputActionMap;

    // One place that uses the thing being deleted.
    struct ActionUse {
        std::string where;      // "Assets/Scripts/Player/MechPlayerInput.cs:52", or "Assets/Prefabs/Mech Player.cprefab"
        std::string text;       // the line, trimmed (code); "2 InputActionReference field(s)" (scene / prefab)
    };  // ACTIONUSE STRUCT

    struct ActionUsage {
        std::vector<ActionUse> code;        // script and C++ lines
        std::vector<ActionUse> assets;      // scenes and prefabs with reference fields
        std::size_t            rebinds = 0; // this PC's rebinds on the bindings that go

        bool Empty() const { return code.empty() && assets.empty() && rebinds == 0; }
    };  // ACTIONUSAGE STRUCT

    /*!
        \brief
        What uses `map`, or only its action `action` when one is given (an index into
        map.actions; -1 = the whole map), or only its binding `binding` of that action (-1 =
        the whole action). A binding has no script uses, since scripts reach bindings through
        their action, so only its rebinds are counted.
        \param projectRoot
        The folder holding Assets, Engine and Game.
        \param overrides
        This PC's rebinds (UserSettings::input.bindingOverrides), keyed "<binding id>[/part]".
    */
    ActionUsage FindActionUsage(const std::filesystem::path& projectRoot, const InputActionMap& map, int action, int binding,
                                const std::map<std::string, std::string>& overrides);

}   // NAMESPACE CRUCIBLE
