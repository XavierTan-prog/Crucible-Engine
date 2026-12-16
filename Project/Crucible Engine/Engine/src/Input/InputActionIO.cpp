/*************************************************************************
* \file:         InputActionIO.cpp
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.1
* \brief
*                The .inputactions JSON format (see InputActionIO.h):
*                writing an asset, and reading one back with every check a
*                hand-edited file needs.
*
* \details
*                Same never-throw shape as BehaviorGraphIO: rapidjson parses
*                into a DOM, and every member is looked up with Member(), so
*                a missing or wrongly typed field is a checked case rather
*                than an assert inside rapidjson.
*
* \history
*    -v1.0       first version
*    -v1.1       12 December 2026: maps and actions save an "id" too (a
*                missing one is made on load, like a binding's)
*
**************************************************************************/
#include "Input/InputActionIO.h"

// STL
#include <algorithm>
#include <array>
#include <cctype>
#include <charconv>     // std::from_chars / to_chars: binding ids as hex
#include <format>
#include <fstream>
#include <iterator>
#include <random>
#include <unordered_set>

// rapidjson
#include <rapidjson/document.h>
#include <rapidjson/error/en.h>
#include <rapidjson/prettywriter.h>
#include <rapidjson/stringbuffer.h>

// Crucible engine
#include "AssetPipe/AssetPaths.h"   // PathToUtf8, for error messages

namespace Crucible {

    namespace {

        using Allocator = rapidjson::Document::AllocatorType;

        // --- Enum name tables, in enum order. ToString / FromString index them. ------------- //

        constexpr std::array<const char*, 3> kActionTypeNames  = { "Button", "Axis", "Vector2" };
        constexpr std::array<const char*, 3> kCompositeNames   = { "None", "Axis1D", "Vector2" };
        constexpr std::array<const char*, 7> kAnalogNames      = { "None", "MouseDelta", "MouseScroll",
                                                                   "LeftStick", "RightStick", "LeftTrigger", "RightTrigger" };
        constexpr std::array<const char*, 4> kDeviceNames      = { "None", "Keyboard", "Mouse", "Gamepad" };
        constexpr std::array<const char*, 4> kInteractionNames = { "None", "Hold", "Tap", "MultiTap" };
        constexpr std::array<const char*, 5> kProcessorNames   = { "Invert", "Scale", "Clamp", "Normalize", "Deadzone" };

        template <typename Enum, std::size_t N>
        const char* NameOf(const std::array<const char*, N>& names, Enum value) {
            const auto index = static_cast<std::size_t>(value);
            return index < N ? names[index] : names[0];
        }

        template <typename Enum, std::size_t N>
        bool ValueOf(const std::array<const char*, N>& names, std::string_view text, Enum& out) {
            for (std::size_t i = 0; i < N; ++i) {
                if (text == names[i]) { out = static_cast<Enum>(i); return true; }
            }
            return false;
        }

        // --- Text helpers ------------------------------------------------------------------- //

        bool EqualsNoCase(std::string_view a, std::string_view b) {
            if (a.size() != b.size()) return false;
            for (std::size_t i = 0; i < a.size(); ++i) {
                if (std::tolower(static_cast<unsigned char>(a[i])) != std::tolower(static_cast<unsigned char>(b[i]))) return false;
            }
            return true;
        }

        std::string_view Trim(std::string_view text) {
            while (!text.empty() && std::isspace(static_cast<unsigned char>(text.front()))) text.remove_prefix(1);
            while (!text.empty() && std::isspace(static_cast<unsigned char>(text.back())))  text.remove_suffix(1);
            return text;
        }

        bool IsModifierKey(KeyCode key) {
            switch (key) {
            case KeyCode::LeftShift:   case KeyCode::RightShift:
            case KeyCode::LeftControl: case KeyCode::RightControl:
            case KeyCode::LeftAlt:     case KeyCode::RightAlt:
            case KeyCode::LeftSuper:   case KeyCode::RightSuper:
                return true;
            default:
                return false;
            }
        }

        // The float as the number a person would type: 0.4f is written 0.4, not 0.4000000059604645
        // (the float's exact value, which is what plain widening to double writes).
        double Tidy(float value) {
            return std::stod(std::format("{}", value));
        }

        // --- Reading JSON safely ------------------------------------------------------------ //

        const rapidjson::Value* Member(const rapidjson::Value& in, const char* name) {
            if (!in.IsObject()) return nullptr;
            const auto found = in.FindMember(name);
            return found == in.MemberEnd() ? nullptr : &found->value;
        }

        std::string ReadString(const rapidjson::Value& in, const char* name, const std::string& fallback = {}) {
            const rapidjson::Value* value = Member(in, name);
            return value && value->IsString() ? std::string(value->GetString(), value->GetStringLength()) : fallback;
        }

        bool ReadBool(const rapidjson::Value& in, const char* name, bool fallback) {
            const rapidjson::Value* value = Member(in, name);
            return value && value->IsBool() ? value->GetBool() : fallback;
        }

        float ReadFloat(const rapidjson::Value& in, const char* name, float fallback) {
            const rapidjson::Value* value = Member(in, name);
            return value && value->IsNumber() ? value->GetFloat() : fallback;
        }

        // An Invert processor's x / y: true / false in the file, but 1 / 0 is accepted too.
        float ReadFlag(const rapidjson::Value& in, const char* name, float fallback) {
            const rapidjson::Value* value = Member(in, name);
            if (value && value->IsBool())   return value->GetBool() ? 1.0f : 0.0f;
            if (value && value->IsNumber()) return value->GetDouble() != 0.0 ? 1.0f : 0.0f;
            return fallback;
        }

        // A name must be non-empty and free of '/', because "Map/Action" is how gameplay finds an action.
        bool IsValidName(const std::string& name) {
            return !name.empty() && name.find('/') == std::string::npos;
        }

        // Reads an enum field by name. Missing keeps the fallback quietly; a wrong name keeps it too,
        // with a warning, so a typo is reported instead of silently meaning the default.
        template <typename Enum>
        Enum ReadEnum(const rapidjson::Value& in, const char* name, Enum fallback, const std::string& where,
                      std::vector<std::string>& warnings) {
            const rapidjson::Value* value = Member(in, name);
            if (!value) return fallback;
            Enum result = fallback;
            if (!value->IsString() || !FromString(value->GetString(), result)) {
                warnings.push_back(std::format("{}: \"{}\" is not a known value - using {}", where, name, ToString(fallback)));
                return fallback;
            }
            return result;
        }

        // A key field ("Space", "Ctrl+Z"). A name that is no key leaves it unbound, with a warning.
        KeyChord ReadKey(const rapidjson::Value& value, const std::string& where, std::vector<std::string>& warnings) {
            KeyChord chord;
            if (!value.IsString() || !ParseBindingKey(value.GetString(), chord)) {
                warnings.push_back(std::format("{}: \"{}\" is not a key - left unbound",
                                               where, value.IsString() ? value.GetString() : "(not text)"));
                return KeyChord{};
            }
            return chord;
        }

        // --- Reading the parts -------------------------------------------------------------- //

        InputInteraction ReadInteraction(const rapidjson::Value& in, const std::string& where, std::vector<std::string>& warnings) {
            InteractionKind kind = InteractionKind::None;
            const std::string type = ReadString(in, "type");
            if (!FromString(type, kind)) {
                warnings.push_back(std::format("{}: interaction \"{}\" is not Hold, Tap or MultiTap - ignored", where, type));
                return InputInteraction{};
            }
            // Start from the kind's defaults, so a file may give only what it changes.
            InputInteraction interaction = DefaultInteraction(kind);
            interaction.duration = std::max(0.0f, ReadFloat(in, "duration", interaction.duration));
            interaction.tapDelay = std::max(0.0f, ReadFloat(in, "tapDelay", interaction.tapDelay));
            if (const rapidjson::Value* count = Member(in, "tapCount"); count && count->IsInt())
                interaction.tapCount = std::max(1, count->GetInt());
            return interaction;
        }

        bool ReadProcessor(const rapidjson::Value& in, InputProcessor& out, const std::string& where, std::vector<std::string>& warnings) {
            ProcessorKind kind = ProcessorKind::Scale;
            const std::string type = ReadString(in, "type");
            if (!FromString(type, kind)) {
                warnings.push_back(std::format("{}: processor \"{}\" is not a known processor - ignored", where, type));
                return false;
            }
            InputProcessor processor = DefaultProcessor(kind);
            switch (kind) {
            case ProcessorKind::Invert:
                processor.x = ReadFlag(in, "x", processor.x);
                processor.y = ReadFlag(in, "y", processor.y);
                break;
            case ProcessorKind::Scale:
                processor.x = ReadFloat(in, "x", processor.x);
                processor.y = ReadFloat(in, "y", processor.y);
                break;
            case ProcessorKind::Clamp:
            case ProcessorKind::Deadzone:
                processor.x = ReadFloat(in, "min", processor.x);
                processor.y = ReadFloat(in, "max", processor.y);
                break;
            case ProcessorKind::Normalize:
                break;
            }
            out = processor;
            return true;
        }

        void ReadBinding(const rapidjson::Value& in, InputBinding& binding, const std::string& where,
                         const InputActionAsset& asset, std::vector<std::string>& warnings) {

            // The id: kept as saved when it parses; a missing or broken one gets a new id (the
            // editor saves it, so it only happens once). Duplicates are caught by the caller.
            const std::string idText = ReadString(in, "id");
            if (!ParseBindingId(idText, binding.id)) {
                binding.id = NewBindingId();
                warnings.push_back(std::format("{}: no valid \"id\" - given {} (save the asset to keep it)",
                                               where, BindingIdToString(binding.id)));
            }

            binding.scheme = ReadString(in, "scheme");
            if (!binding.scheme.empty()) {
                bool known = false;
                for (const InputControlScheme& scheme : asset.schemes) known = known || scheme.name == binding.scheme;
                if (!known) warnings.push_back(std::format("{}: control scheme \"{}\" is not in \"controlSchemes\"", where, binding.scheme));
            }

            // Shape: composite, else analog, else key. One shape only; a second one is ignored loudly.
            const rapidjson::Value* composite = Member(in, "composite");
            const rapidjson::Value* analog    = Member(in, "analog");
            const rapidjson::Value* key       = Member(in, "key");
            if ((composite != nullptr) + (analog != nullptr) + (key != nullptr) > 1)
                warnings.push_back(std::format("{}: more than one of \"composite\", \"analog\" and \"key\" - using the first of those", where));

            if (composite) {
                binding.composite = ReadEnum(in, "composite", CompositeKind::None, where, warnings);
                const rapidjson::Value* parts = Member(in, "parts");
                // Every part the composite has, in its own order, even if the file misses some:
                // the editor then shows an empty row to fill in rather than nothing at all.
                for (const char* partName : CompositePartNames(binding.composite)) {
                    InputBindingPart part;
                    part.name = partName;
                    if (const rapidjson::Value* value = parts ? Member(*parts, partName) : nullptr)
                        part.chord = ReadKey(*value, where + "/" + partName, warnings);
                    binding.parts.push_back(part);
                }
                if (parts && parts->IsObject()) {
                    for (auto it = parts->MemberBegin(); it != parts->MemberEnd(); ++it) {
                        bool known = false;
                        for (const InputBindingPart& part : binding.parts) known = known || part.name == it->name.GetString();
                        if (!known) warnings.push_back(std::format("{}: \"{}\" is not a part of a {} composite - ignored",
                                                                   where, it->name.GetString(), ToString(binding.composite)));
                    }
                }
            }
            else if (analog) {
                binding.analog = ReadEnum(in, "analog", AnalogSource::None, where, warnings);
            }
            else if (key) {
                binding.chord = ReadKey(*key, where, warnings);
            }

            if (const rapidjson::Value* processors = Member(in, "processors"); processors && processors->IsArray()) {
                for (const rapidjson::Value& entry : processors->GetArray()) {
                    InputProcessor processor;
                    if (ReadProcessor(entry, processor, where, warnings)) binding.processors.push_back(processor);
                }
            }

        }   // ReadBinding()

        // --- Writing the parts -------------------------------------------------------------- //

        rapidjson::Value Text(const std::string& text, Allocator& allocator) {
            rapidjson::Value value;
            value.SetString(text.c_str(), static_cast<rapidjson::SizeType>(text.size()), allocator);
            return value;
        }

        rapidjson::Value Text(const char* text, Allocator& allocator) {
            return Text(std::string(text), allocator);
        }

        rapidjson::Value WriteBinding(const InputBinding& binding, Allocator& allocator) {
            rapidjson::Value out(rapidjson::kObjectType);
            out.AddMember("id", Text(BindingIdToString(binding.id), allocator), allocator);
            if (!binding.scheme.empty()) out.AddMember("scheme", Text(binding.scheme, allocator), allocator);

            if (binding.composite != CompositeKind::None) {
                out.AddMember("composite", Text(ToString(binding.composite), allocator), allocator);
                rapidjson::Value parts(rapidjson::kObjectType);
                for (const InputBindingPart& part : binding.parts)
                    parts.AddMember(Text(part.name, allocator), Text(BindingKeyToString(part.chord), allocator), allocator);
                out.AddMember("parts", parts, allocator);
            }
            else if (binding.analog != AnalogSource::None) {
                out.AddMember("analog", Text(ToString(binding.analog), allocator), allocator);
            }
            else {
                out.AddMember("key", Text(BindingKeyToString(binding.chord), allocator), allocator);
            }

            if (!binding.processors.empty()) {
                rapidjson::Value processors(rapidjson::kArrayType);
                for (const InputProcessor& processor : binding.processors) {
                    rapidjson::Value entry(rapidjson::kObjectType);
                    entry.AddMember("type", Text(ToString(processor.kind), allocator), allocator);
                    switch (processor.kind) {
                    case ProcessorKind::Invert:
                        entry.AddMember("x", processor.x != 0.0f, allocator);
                        entry.AddMember("y", processor.y != 0.0f, allocator);
                        break;
                    case ProcessorKind::Scale:
                        entry.AddMember("x", Tidy(processor.x), allocator);
                        entry.AddMember("y", Tidy(processor.y), allocator);
                        break;
                    case ProcessorKind::Clamp:
                    case ProcessorKind::Deadzone:
                        entry.AddMember("min", Tidy(processor.x), allocator);
                        entry.AddMember("max", Tidy(processor.y), allocator);
                        break;
                    case ProcessorKind::Normalize:
                        break;
                    }
                    processors.PushBack(entry, allocator);
                }
                out.AddMember("processors", processors, allocator);
            }
            return out;
        }   // WriteBinding()

    }   // ANONYMOUS NAMESPACE

    // =========================================================================================== //
    //  Enum names
    // =========================================================================================== //

    const char* ToString(InputActionType type)  { return NameOf(kActionTypeNames, type); }
    const char* ToString(CompositeKind kind)    { return NameOf(kCompositeNames, kind); }
    const char* ToString(AnalogSource source)   { return NameOf(kAnalogNames, source); }
    const char* ToString(InputDevice device)    { return NameOf(kDeviceNames, device); }
    const char* ToString(InteractionKind kind)  { return NameOf(kInteractionNames, kind); }
    const char* ToString(ProcessorKind kind)    { return NameOf(kProcessorNames, kind); }

    bool FromString(std::string_view text, InputActionType& out)  { return ValueOf(kActionTypeNames, text, out); }
    bool FromString(std::string_view text, CompositeKind& out)    { return ValueOf(kCompositeNames, text, out); }
    bool FromString(std::string_view text, AnalogSource& out)     { return ValueOf(kAnalogNames, text, out); }
    bool FromString(std::string_view text, InputDevice& out)      { return ValueOf(kDeviceNames, text, out); }
    bool FromString(std::string_view text, InteractionKind& out)  { return ValueOf(kInteractionNames, text, out); }
    bool FromString(std::string_view text, ProcessorKind& out)    { return ValueOf(kProcessorNames, text, out); }

    // =========================================================================================== //
    //  Keys as text
    // =========================================================================================== //

    std::string BindingKeyToString(const KeyChord& chord) {

        if (chord.key == KeyCode::Unknown || chord.key >= KeyCode::Count) return "None";
        std::string text;
        if (chord.ctrl)  text += "Ctrl+";
        if (chord.shift) text += "Shift+";
        if (chord.alt)   text += "Alt+";
        text += KeyCodeToString(chord.key);
        return text;

    }   // BindingKeyToString()

    bool ParseBindingKey(std::string_view text, KeyChord& out) {

        text = Trim(text);
        if (text.empty() || EqualsNoCase(text, "None")) { out = KeyChord{}; return true; }

        // Same walk as Xavier's ParseKeyChord (KeyChord.cpp), but any key may be the key.
        KeyChord chord;
        while (true) {
            const std::size_t plus = text.find('+');
            const std::string_view part = Trim(text.substr(0, plus));
            if (part.empty()) return false;                                          // "Ctrl+", "++"

            if      (EqualsNoCase(part, "Ctrl") || EqualsNoCase(part, "Control")) { if (chord.ctrl)  return false; chord.ctrl  = true; }
            else if (EqualsNoCase(part, "Shift"))                                 { if (chord.shift) return false; chord.shift = true; }
            else if (EqualsNoCase(part, "Alt"))                                   { if (chord.alt)   return false; chord.alt   = true; }
            else {
                if (chord.key != KeyCode::Unknown) return false;                     // two keys
                chord.key = KeyCodeFromString(part);
                if (chord.key == KeyCode::Unknown) return false;                     // no such key
            }

            if (plus == std::string_view::npos) break;
            text.remove_prefix(plus + 1);
        }

        if (chord.key == KeyCode::Unknown) return false;                             // modifiers only
        const bool anyModifier = chord.ctrl || chord.shift || chord.alt;
        if (anyModifier && IsModifierKey(chord.key)) return false;                   // "Ctrl+LeftShift"
        out = chord;
        return true;

    }   // ParseBindingKey()

    std::string BindingDisplayString(const InputBinding& binding) {

        if (binding.analog != AnalogSource::None) return ToString(binding.analog);
        if (binding.composite == CompositeKind::None) return BindingKeyToString(binding.chord);

        // A part by name, "" while unbound, so a half-bound composite still shows what it has.
        const auto partText = [&](const char* name) -> std::string {
            for (const InputBindingPart& part : binding.parts)
                if (part.name == name && part.chord.key != KeyCode::Unknown) return BindingKeyToString(part.chord);
            return {};
        };
        const std::string text = binding.composite == CompositeKind::Vector2
            ? partText("Up") + "/" + partText("Left") + "/" + partText("Down") + "/" + partText("Right")
            : partText("Negative") + "/" + partText("Positive");
        return text.find_first_not_of('/') == std::string::npos ? "None" : text;

    }   // BindingDisplayString()

    // =========================================================================================== //
    //  Binding ids
    // =========================================================================================== //

    std::string BindingIdToString(std::uint64_t id) {
        return std::format("{:016x}", id);
    }   // BindingIdToString()

    bool ParseBindingId(std::string_view text, std::uint64_t& out) {

        if (text.empty() || text.size() > 16) return false;
        std::uint64_t id = 0;
        const auto [end, error] = std::from_chars(text.data(), text.data() + text.size(), id, 16);
        if (error != std::errc{} || end != text.data() + text.size() || id == 0) return false;
        out = id;
        return true;

    }   // ParseBindingId()

    std::uint64_t NewBindingId() {

        // One generator, seeded once from the OS. random_device alone may be slow per call.
        static std::mt19937_64 generator{ (static_cast<std::uint64_t>(std::random_device{}()) << 32) ^ std::random_device{}() };
        std::uint64_t id = 0;
        while (id == 0) id = generator();
        return id;

    }   // NewBindingId()

    std::string OverrideKey(std::uint64_t id, std::string_view part) {
        std::string key = BindingIdToString(id);
        if (!part.empty()) { key += '/'; key += part; }
        return key;
    }   // OverrideKey()

    // =========================================================================================== //
    //  The asset
    // =========================================================================================== //

    InputActionsResult DecodeInputActions(std::span<const unsigned char> bytes) {

        InputActionsResult result;
        if (bytes.size() > kMaxInputActionsBytes) { result.error = "the file is too big to be an Input Actions asset"; return result; }

        rapidjson::Document document;
        document.Parse<rapidjson::kParseValidateEncodingFlag>(reinterpret_cast<const char*>(bytes.data()), bytes.size());
        if (document.HasParseError()) {
            result.error = std::format("invalid JSON at byte {}: {}", document.GetErrorOffset(), rapidjson::GetParseError_En(document.GetParseError()));
            return result;
        }

        const rapidjson::Value* version = Member(document, "version");
        if (!version || !version->IsInt() || version->GetInt() != 1) { result.error = "unsupported version (expected 1)"; return result; }

        InputActionAsset asset;
        std::vector<std::string>& warnings = result.warnings;

        // Control schemes first: bindings check their "scheme" against these.
        if (const rapidjson::Value* schemes = Member(document, "controlSchemes"); schemes && schemes->IsArray()) {
            for (const rapidjson::Value& entry : schemes->GetArray()) {
                InputControlScheme scheme;
                scheme.name = ReadString(entry, "name");
                if (scheme.name.empty()) { warnings.push_back("a control scheme has no name - ignored"); continue; }
                for (const InputControlScheme& other : asset.schemes) {
                    if (other.name == scheme.name) { result.error = std::format("two control schemes are called \"{}\"", scheme.name); return result; }
                }
                if (const rapidjson::Value* devices = Member(entry, "devices"); devices && devices->IsArray()) {
                    for (const rapidjson::Value& device : devices->GetArray()) {
                        InputDevice value = InputDevice::None;
                        if (device.IsString() && FromString(device.GetString(), value) && value != InputDevice::None) scheme.devices.push_back(value);
                        else warnings.push_back(std::format("control scheme \"{}\": a device is not Keyboard, Mouse or Gamepad - ignored", scheme.name));
                    }
                }
                asset.schemes.push_back(std::move(scheme));
            }
        }

        const rapidjson::Value* maps = Member(document, "maps");
        if (!maps || !maps->IsArray()) { result.error = "the file has no \"maps\" list"; return result; }

        // Ids must be unique across the whole asset, maps, actions and bindings together: a
        // player's rebind finds its binding by id, and a script's InputActionReference its action.
        std::unordered_set<std::uint64_t> usedIds;

        // A map's or an action's id. Kept when it parses and is not taken yet; otherwise a new
        // one, with a warning: the editor saves it, so it only happens once. A file from before
        // maps and actions had ids (12 December 2026) gets them this way on its first load.
        const auto readId = [&](const rapidjson::Value& in, const std::string& where) {
            std::uint64_t id = 0;
            const std::string text = ReadString(in, "id");
            if (ParseBindingId(text, id) && usedIds.insert(id).second) return id;
            do { id = NewBindingId(); } while (!usedIds.insert(id).second);
            warnings.push_back(std::format("{}: {} - given {} (save the asset to keep it; until then a script's reference to it can't find it)",
                                           where, text.empty() ? "no \"id\"" : "its \"id\" is broken or used twice", BindingIdToString(id)));
            return id;
        };

        for (const rapidjson::Value& mapValue : maps->GetArray()) {
            InputActionMap map;
            map.name = ReadString(mapValue, "name");
            // Names are refused rather than repaired: two maps with one name would make
            // "Player/Jump" mean two things, which is worse than a clear error.
            if (!IsValidName(map.name)) { result.error = std::format("a map's name \"{}\" is empty or has a '/'", map.name); return result; }
            for (const InputActionMap& other : asset.maps) {
                if (other.name == map.name) { result.error = std::format("two maps are called \"{}\"", map.name); return result; }
            }
            map.id             = readId(mapValue, map.name);
            map.enabledOnStart = ReadBool(mapValue, "enabledOnStart", true);
            map.editorOnly     = ReadBool(mapValue, "editorOnly", false);

            if (const rapidjson::Value* actions = Member(mapValue, "actions"); actions && actions->IsArray()) {
                for (const rapidjson::Value& actionValue : actions->GetArray()) {
                    InputAction action;
                    action.name = ReadString(actionValue, "name");
                    const std::string where = map.name + "/" + action.name;
                    if (!IsValidName(action.name)) { result.error = std::format("an action in \"{}\" has an empty name or one with a '/'", map.name); return result; }
                    for (const InputAction& other : map.actions) {
                        if (other.name == action.name) { result.error = std::format("two actions are called \"{}\"", where); return result; }
                    }
                    action.id         = readId(actionValue, where);
                    action.type       = ReadEnum(actionValue, "type", InputActionType::Button, where, warnings);
                    action.rebindable = ReadBool(actionValue, "rebindable", true);
                    if (const rapidjson::Value* interaction = Member(actionValue, "interaction"))
                        action.interaction = ReadInteraction(*interaction, where, warnings);

                    if (const rapidjson::Value* bindings = Member(actionValue, "bindings"); bindings && bindings->IsArray()) {
                        for (const rapidjson::Value& bindingValue : bindings->GetArray()) {
                            InputBinding binding;
                            ReadBinding(bindingValue, binding, where, asset, warnings);
                            if (!usedIds.insert(binding.id).second) {
                                // A copy-paste in a text editor. The first keeps the id (and any
                                // rebind saved against it); this one gets a new one.
                                const std::uint64_t old = binding.id;
                                do { binding.id = NewBindingId(); } while (!usedIds.insert(binding.id).second);
                                warnings.push_back(std::format("{}: id {} is used twice - this one is now {} (save the asset to keep it)",
                                                               where, BindingIdToString(old), BindingIdToString(binding.id)));
                            }
                            action.bindings.push_back(std::move(binding));
                        }
                    }
                    map.actions.push_back(std::move(action));
                }
            }
            asset.maps.push_back(std::move(map));
        }

        result.ok    = true;
        result.asset = std::move(asset);
        return result;

    }   // DecodeInputActions()

    std::string EncodeInputActions(const InputActionAsset& asset) {

        rapidjson::Document document(rapidjson::kObjectType);
        Allocator& allocator = document.GetAllocator();
        document.AddMember("version", 1, allocator);

        rapidjson::Value schemes(rapidjson::kArrayType);
        for (const InputControlScheme& scheme : asset.schemes) {
            rapidjson::Value entry(rapidjson::kObjectType);
            entry.AddMember("name", Text(scheme.name, allocator), allocator);
            rapidjson::Value devices(rapidjson::kArrayType);
            for (InputDevice device : scheme.devices) devices.PushBack(Text(ToString(device), allocator), allocator);
            entry.AddMember("devices", devices, allocator);
            schemes.PushBack(entry, allocator);
        }
        document.AddMember("controlSchemes", schemes, allocator);

        rapidjson::Value maps(rapidjson::kArrayType);
        for (const InputActionMap& map : asset.maps) {
            rapidjson::Value mapValue(rapidjson::kObjectType);
            mapValue.AddMember("name", Text(map.name, allocator), allocator);
            mapValue.AddMember("id", Text(BindingIdToString(map.id), allocator), allocator);
            // Defaults are left out, so a diff shows only what someone actually changed.
            if (!map.enabledOnStart) mapValue.AddMember("enabledOnStart", false, allocator);
            if (map.editorOnly)      mapValue.AddMember("editorOnly", true, allocator);

            rapidjson::Value actions(rapidjson::kArrayType);
            for (const InputAction& action : map.actions) {
                rapidjson::Value actionValue(rapidjson::kObjectType);
                actionValue.AddMember("name", Text(action.name, allocator), allocator);
                actionValue.AddMember("id", Text(BindingIdToString(action.id), allocator), allocator);
                actionValue.AddMember("type", Text(ToString(action.type), allocator), allocator);
                if (!action.rebindable) actionValue.AddMember("rebindable", false, allocator);

                const InputInteraction& interaction = action.interaction;
                if (interaction.kind != InteractionKind::None) {
                    rapidjson::Value entry(rapidjson::kObjectType);
                    entry.AddMember("type", Text(ToString(interaction.kind), allocator), allocator);
                    entry.AddMember("duration", Tidy(interaction.duration), allocator);
                    if (interaction.kind == InteractionKind::MultiTap) {
                        entry.AddMember("tapCount", interaction.tapCount, allocator);
                        entry.AddMember("tapDelay", Tidy(interaction.tapDelay), allocator);
                    }
                    actionValue.AddMember("interaction", entry, allocator);
                }

                rapidjson::Value bindings(rapidjson::kArrayType);
                for (const InputBinding& binding : action.bindings) bindings.PushBack(WriteBinding(binding, allocator), allocator);
                actionValue.AddMember("bindings", bindings, allocator);
                actions.PushBack(actionValue, allocator);
            }
            mapValue.AddMember("actions", actions, allocator);
            maps.PushBack(mapValue, allocator);
        }
        document.AddMember("maps", maps, allocator);

        rapidjson::StringBuffer buffer;
        rapidjson::PrettyWriter<rapidjson::StringBuffer> writer(buffer);
        writer.SetIndent(' ', 2);
        document.Accept(writer);
        return std::string(buffer.GetString(), buffer.GetSize()) + "\n";

    }   // EncodeInputActions()

    InputActionsResult LoadInputActions(const std::filesystem::path& file) {

        std::ifstream stream(file, std::ios::binary);
        if (!stream) {
            InputActionsResult result;
            result.error = std::format("'{}' could not be opened", PathToUtf8(file));
            return result;
        }
        const std::vector<unsigned char> bytes{ std::istreambuf_iterator<char>(stream), std::istreambuf_iterator<char>() };
        return DecodeInputActions(std::span<const unsigned char>(bytes.data(), bytes.size()));

    }   // LoadInputActions()

    bool SaveInputActions(const std::filesystem::path& file, const InputActionAsset& asset, std::string& error) {

        const std::string text = EncodeInputActions(asset);
        std::ofstream stream(file, std::ios::binary | std::ios::trunc);
        if (!stream) { error = std::format("'{}' could not be opened for writing", PathToUtf8(file)); return false; }
        stream.write(text.data(), static_cast<std::streamsize>(text.size()));
        if (!stream) { error = std::format("'{}' could not be written", PathToUtf8(file)); return false; }
        return true;

    }   // SaveInputActions()

}   // NAMESPACE CRUCIBLE
