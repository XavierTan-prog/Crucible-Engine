/*************************************************************************
* \file:         ActionUsage.cpp
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          12 December 2026
* \version       1.1
* \brief
*                FindActionUsage: the text search behind the Input Actions
*                window's delete warning. See ActionUsage.h.
*
* \history
*    -v1.0       first version
*    -v1.1       comment lines skipped (InCode); a map is searched as each
*                action's full "Map/Action" name, not "Map/ (it matched
*                #include "UI/..." lines for the UI map)
*
**************************************************************************/
#include "Input/ActionUsage.h"

// STL
#include <algorithm>
#include <cctype>
#include <format>
#include <fstream>
#include <iterator>
#include <string_view>
#include <system_error>

// Crucible engine
#include "AssetPipe/AssetPaths.h"       // PathToUtf8
#include "Input/InputActionIO.h"        // BindingIdToString
#include "Input/InputActionTypes.h"

namespace Crucible {

    namespace {

        // The whole file, or "" if it can't be read (a file open in another program, say).
        std::string ReadAll(const std::filesystem::path& file) {
            std::ifstream stream(file, std::ios::binary);
            return stream ? std::string(std::istreambuf_iterator<char>(stream), std::istreambuf_iterator<char>()) : std::string{};
        }

        std::string Lower(std::string text) {
            std::transform(text.begin(), text.end(), text.begin(), [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
            return text;
        }

        // `file` relative to the project, with forward slashes, for the list.
        std::string Shown(const std::filesystem::path& file, const std::filesystem::path& root) {
            std::error_code error;
            const std::filesystem::path relative = std::filesystem::relative(file, root, error);
            std::string text = PathToUtf8(error ? file : relative);
            std::replace(text.begin(), text.end(), '\\', '/');
            return text;
        }

        // Every regular file under `folder` whose extension is one of `extensions`. A missing
        // folder (Game/src in a checkout without the game) just gives nothing.
        std::vector<std::filesystem::path> FilesUnder(const std::filesystem::path& folder, std::initializer_list<std::string_view> extensions) {
            std::vector<std::filesystem::path> files;
            std::error_code error;
            if (!std::filesystem::is_directory(folder, error)) return files;
            for (std::filesystem::recursive_directory_iterator it(folder, std::filesystem::directory_options::skip_permission_denied, error), end;
                 !error && it != end; it.increment(error)) {
                if (!it->is_regular_file(error)) continue;
                const std::string extension = it->path().extension().string();
                if (std::find(extensions.begin(), extensions.end(), extension) != extensions.end()) files.push_back(it->path());
            }
            return files;
        }

        // True if `needle` is in `line` as code, not only in a comment. Comments name actions all
        // the time ("Player/Jump" in the engine's own docs); listing those buries the real uses.
        // A line that starts as a comment ("//", "*" in a block comment, "/*") never counts, and
        // on a code line only the part before "//" does. A "//" inside a string fools it into
        // skipping that line's end: rare, and it only hides a hit, never adds a false one.
        bool InCode(std::string_view line, std::string_view needle) {
            const std::size_t first = line.find_first_not_of(" \t");
            if (first == std::string_view::npos) return false;
            const std::string_view body = line.substr(first);
            if (body.starts_with("//") || body.starts_with("*") || body.starts_with("/*")) return false;
            const std::size_t at = body.find(needle);
            return at != std::string_view::npos && at < body.find("//");
        }

        // Each code line of `text` holding any of `needles` (already lower case: the search
        // ignores case, so a hex id typed 0xC83E... is found too). One entry per line, however
        // many hit; comment lines are skipped (InCode).
        void SearchLines(const std::string& text, const std::vector<std::string>& needles, const std::string& shown,
                         std::vector<ActionUse>& out) {
            const std::string lower = Lower(text);
            std::size_t lineStart = 0;
            int lineNumber = 1;
            while (lineStart < text.size()) {
                std::size_t lineEnd = text.find('\n', lineStart);
                if (lineEnd == std::string::npos) lineEnd = text.size();
                const std::string_view line(lower.data() + lineStart, lineEnd - lineStart);
                const bool hit = std::any_of(needles.begin(), needles.end(), [&](const std::string& needle) { return InCode(line, needle); });
                if (hit) {
                    std::string original = text.substr(lineStart, lineEnd - lineStart);
                    const std::size_t first = original.find_first_not_of(" \t");
                    const std::size_t last  = original.find_last_not_of(" \t\r");
                    original = first == std::string::npos ? std::string{} : original.substr(first, last - first + 1);
                    if (original.size() > 140) original = original.substr(0, 137) + "...";
                    out.push_back({ std::format("{}:{}", shown, lineNumber), std::move(original) });
                }
                lineStart = lineEnd + 1;
                ++lineNumber;
            }
        }

    }   // ANONYMOUS NAMESPACE

    ActionUsage FindActionUsage(const std::filesystem::path& projectRoot, const InputActionMap& map, int action, int binding,
                                const std::map<std::string, std::string>& overrides) {

        ActionUsage usage;
        const bool wholeMap = action < 0 || action >= static_cast<int>(map.actions.size());

        // What goes: the actions (one, or the whole map's) and their bindings.
        std::vector<const InputAction*> actions;
        if (wholeMap) for (const InputAction& each : map.actions) actions.push_back(&each);
        else          actions.push_back(&map.actions[static_cast<std::size_t>(action)]);

        // --- this PC's rebinds on those bindings ----------------------------------------------- //
        // A rebind is saved as "<binding id>" or "<binding id>/<part>".
        std::vector<std::string> bindingIds;
        for (const InputAction* each : actions)
            for (int b = 0; b < static_cast<int>(each->bindings.size()); ++b)
                if (wholeMap || binding < 0 || b == binding) bindingIds.push_back(BindingIdToString(each->bindings[static_cast<std::size_t>(b)].id));
        for (const auto& [key, text] : overrides) {
            const std::string id = key.substr(0, key.find('/'));
            if (std::find(bindingIds.begin(), bindingIds.end(), id) != bindingIds.end()) ++usage.rebinds;
        }

        // A binding has no script uses: scripts reach bindings only through their action.
        if (!wholeMap && binding >= 0) return usage;

        // --- code ------------------------------------------------------------------------------ //
        // Each action by its whole quoted name, "Player/Jump". A map is not searched as just
        // "Player/ : that also matches folder paths such as #include "UI/UIButton.h" when the map
        // is called UI, and lists half the engine.
        std::vector<std::string> needles;     // lower case, see SearchLines
        for (const InputAction* each : actions) {
            needles.push_back(Lower("\"" + map.name + "/" + each->name + "\""));
            needles.push_back(BindingIdToString(each->id));                       // C++ FindById constants
        }
        if (wholeMap) {
            needles.push_back(Lower("FindActionMap(\"" + map.name + "\")"));       // C#
            needles.push_back(Lower("SetMapEnabled(\"" + map.name + "\""));        // C++
            needles.push_back(Lower("IsMapEnabled(\"" + map.name + "\""));
        }

        std::vector<std::filesystem::path> code = FilesUnder(projectRoot / "Assets" / "Scripts", { ".cs" });
        for (const char* folder : { "Engine/src", "Game/src" }) {
            std::vector<std::filesystem::path> more = FilesUnder(projectRoot / folder, { ".h", ".cpp" });
            code.insert(code.end(), std::make_move_iterator(more.begin()), std::make_move_iterator(more.end()));
        }
        for (const std::filesystem::path& file : code) SearchLines(ReadAll(file), needles, Shown(file, projectRoot), usage.code);

        // --- scenes and prefabs ---------------------------------------------------------------- //
        // An InputActionReference field saves the action's id in "assetId" as a decimal number.
        // The text after the number is checked too, so 12 never matches inside 123.
        std::vector<std::string> fields;
        for (const InputAction* each : actions) fields.push_back(std::format("\"assetId\": {}", each->id));
        for (const std::filesystem::path& file : FilesUnder(projectRoot / "Assets", { ".scene", ".cprefab" })) {
            const std::string text = ReadAll(file);
            int count = 0;
            for (const std::string& field : fields) {
                for (std::size_t at = text.find(field); at != std::string::npos; at = text.find(field, at + field.size())) {
                    const std::size_t after = at + field.size();
                    if (after >= text.size() || !std::isdigit(static_cast<unsigned char>(text[after]))) ++count;
                }
            }
            if (count > 0) usage.assets.push_back({ Shown(file, projectRoot), std::format("{} InputActionReference field(s)", count) });
        }

        return usage;

    }   // FindActionUsage()

}   // NAMESPACE CRUCIBLE
