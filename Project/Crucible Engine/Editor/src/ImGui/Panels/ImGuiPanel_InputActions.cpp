/*************************************************************************
* \file:         ImGuiPanel_InputActions.cpp
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.4
* \brief
*                The Input Actions window: draws the asset in three
*                columns, edits it, keeps undo, saves it and hands it to
*                InputActions. See ImGuiPanel_InputActions.h.
*
* \history
*    -v1.0       first version
*    -v1.1       11 December 2026: the close prompt (DrawClosePrompt); the
*                Listen message says when two directions of one composite clash
*    -v1.2       12 December 2026: ids, delete prompt, mismatch fix button
*    -v1.3       14 December 2026: the Ctrl-chord warning (ChordClash); the X
*                and the Input menu close through RequestClose
*    -v1.4       14 December 2026: colour coding - map dots, action type and
*                scheme tags, composite parts, coloured section titles, a
*                gold "pressed", a green Save Asset while there are edits;
*                colours follow the editor theme (palette, darker on light
*                themes), scheme tags coloured by place in the scheme list;
*                ember-orange accent on buttons and check marks; grey
*                selected rows and column titles
*
**************************************************************************/
#include "ImGuiPanel_InputActions.h"

// STL
#include <algorithm>
#include <array>
#include <cctype>
#include <format>
#include <utility>

// ImGui
#include <imgui.h>
#include "misc/cpp/imgui_stdlib.h"   // ImGui::InputText(std::string*)

// Crucible engine
#include "AssetPipe/Assetmanager.h"
#include "Core.h"
#include "Diagnostics/Logger.h"
#include "Input/InputActionIO.h"
#include "Input/InputActionSystem.h"
#include "Input/InputRebind.h"
#include "Input/KeyChord.h"

// Editor
#include "ImGui/EditorTheme.h"   // GetPalette(): the theme's warning / error / ok colours

namespace Crucible {

    namespace {

        // --- colour coding ------------------------------------------------------------------- //
        // One colour per kind of thing, the same in every column, so the eye finds a map, an
        // action's type or a scheme without reading (Unity's window colours its columns too).
        //
        // Every colour follows the editor theme (View > Theme), like the Console's do:
        //  - warning, error and "ok" ARE the theme's own (EditorTheme::GetPalette()), so this
        //    window's warnings look like every other panel's.
        //  - the coding colours below are soft tones made for a dark background; on a light
        //    theme (Light, or a Custom one with a pale background) Tone() darkens them, else
        //    pale blue text on white would be unreadable. A function, not a constant, because
        //    the theme can change while the window is open.

        // A light window background (Light theme, or a pale Custom one)? The same test the theme
        // itself uses to pick its palette (EditorTheme.cpp, HasLightBackground): perceived
        // brightness of the window colour above one half.
        bool LightTheme() {
            const ImVec4 bg = ImGui::GetStyle().Colors[ImGuiCol_WindowBg];
            return 0.2126f * bg.x + 0.7152f * bg.y + 0.0722f * bg.z > 0.5f;
        }   // LightTheme()

        // A coding colour as drawn on the current theme: as is on a dark one, darker on a light
        // one. Why 0.32 and not about 0.6 (how much darker the theme's own light palette is):
        // the editor draws into an sRGB target (Vulkan), which brightens every mid-tone ImGui
        // colour on screen, so a colour has to be scaled by about 0.6 ^ 2.2 = 0.32 to LOOK 0.6
        // as bright. Measured on the Light theme: 0.6 left the tags pale and hard to read.
        ImVec4 Tone(float r, float g, float b) {
            const float k = LightTheme() ? 0.32f : 1.0f;
            return { r * k, g * k, b * k, 1.0f };
        }   // Tone()

        ImVec4 ErrorColor() { return EditorTheme::GetPalette().error; }
        ImVec4 GoodColor()  { return EditorTheme::GetPalette().success; }
        ImVec4 WarnColor()  { return EditorTheme::GetPalette().warning; }

        ImVec4 ActionColor()  { return Tone(0.56f, 0.86f, 0.60f); }   // green: actions, the Action section
        ImVec4 BindingColor() { return Tone(0.45f, 0.84f, 0.86f); }   // teal: bindings, composite parts
        ImVec4 ExtraColor()   { return Tone(0.78f, 0.64f, 1.00f); }   // violet: interactions, processors
        ImVec4 LiveColor()    { return Tone(1.00f, 0.84f, 0.38f); }   // gold: the Live section, "pressed"

        // Each map its own colour, by its place in the list (so a new map always gets one), and
        // its actions' header and Action Map section match it. Past five it starts again.
        ImVec4 MapColor(int index) {
            constexpr std::array<std::array<float, 3>, 5> kMapColors = { {
                { 0.47f, 0.70f, 1.00f },   // blue
                { 0.45f, 0.84f, 0.86f },   // teal
                { 0.95f, 0.62f, 0.42f },   // coral
                { 0.78f, 0.64f, 1.00f },   // violet
                { 0.95f, 0.55f, 0.75f },   // pink
            } };
            const auto& c = kMapColors[static_cast<std::size_t>(std::max(index, 0)) % kMapColors.size()];
            return Tone(c[0], c[1], c[2]);
        }   // MapColor()

        // An action's type: what a script reads from it. Always one of the three, so every
        // action has a colour.
        ImVec4 TypeColor(InputActionType type) {
            switch (type) {
            case InputActionType::Button:  return Tone(0.55f, 0.75f, 1.00f);   // sky
            case InputActionType::Axis:    return Tone(1.00f, 0.68f, 0.45f);   // orange
            case InputActionType::Vector2: return Tone(0.62f, 0.90f, 0.55f);   // green
            }
            return BindingColor();
        }   // TypeColor()

        /*! \brief
            A binding's control scheme tag colour, by the scheme's place in the asset's scheme
            list: any scheme someone adds gets a colour, whatever it is called. The first two
            are blue and green (Keyboard&Mouse and Gamepad in Game.inputactions), so the two
            devices tell apart at a glance; more schemes take the colours after them.
            A name not in the list (a typo in the file) gets the theme's disabled grey.
        */
        ImVec4 SchemeColor(const InputActionAsset& asset, const std::string& scheme) {
            constexpr std::array<std::array<float, 3>, 5> kSchemeColors = { {
                { 0.60f, 0.72f, 1.00f },   // blue (Keyboard&Mouse, the first)
                { 0.62f, 0.90f, 0.62f },   // green (Gamepad, the second)
                { 0.95f, 0.55f, 0.75f },   // pink
                { 0.95f, 0.80f, 0.45f },   // sand
                { 0.95f, 0.62f, 0.42f },   // coral
            } };
            for (std::size_t s = 0; s < asset.schemes.size(); ++s) {
                if (asset.schemes[s].name != scheme) continue;
                const auto& c = kSchemeColors[s % kSchemeColors.size()];
                return Tone(c[0], c[1], c[2]);
            }
            return ImGui::GetStyleColorVec4(ImGuiCol_TextDisabled);
        }   // SchemeColor()

        // `from` moved `t` of the way to `to`: tints a theme colour without replacing it.
        // Alpha too: the Light theme's rows and buttons are see-through (alpha 0.3 - 0.4), so a
        // tint that kept their alpha would barely show.
        ImVec4 Mix(const ImVec4& from, const ImVec4& to, float t) {
            return { from.x + (to.x - from.x) * t, from.y + (to.y - from.y) * t,
                     from.z + (to.z - from.z) * t, from.w + (to.w - from.w) * t };
        }   // Mix()

        // The window's accent: ember orange, on what you click (the + buttons, the small buttons,
        // the dropdown arrows, ticked boxes). The selected row and the column titles are a plain
        // grey (Neutral), so orange and the coding tags are the only colour. The values look low for a bright
        // orange because the sRGB target brightens them on screen (see Tone). Not through Tone on a
        // light theme: darkened that much it turns brown, and the tinted rows and buttons grey;
        // a slightly deeper orange still reads on white and stays orange.
        ImVec4 Accent() { return LightTheme() ? ImVec4{ 0.80f, 0.22f, 0.02f, 1.0f } : ImVec4{ 0.95f, 0.35f, 0.06f, 1.0f }; }

        /*! \brief
            Pushes the accent into the theme colours the columns use: buttons (the +, Copy,
            Reset, dropdown arrows) and check marks. On a dark theme each is the theme's own
            colour moved part of the way to orange, so it still fits the theme. A light theme's
            own button colour is a see-through blue, and blue mixed with orange comes out pink,
            so there it is orange itself, see-through enough for black text.
            The selected and hovered rows (Header) are grey instead: the theme's background
            moved a little toward its text colour, so it is a light grey on a light theme and a
            dark grey on a dark one, and the row's text stays readable on both.
            Pair with PopAccent().
        */
        void PushAccent() {
            const ImVec4 text = ImGui::GetStyleColorVec4(ImGuiCol_Text);
            const ImVec4 back = ImGui::GetStyleColorVec4(ImGuiCol_WindowBg);
            ImGui::PushStyleColor(ImGuiCol_Header,        Mix(back, text, 0.20f));
            ImGui::PushStyleColor(ImGuiCol_HeaderHovered, Mix(back, text, 0.13f));
            ImGui::PushStyleColor(ImGuiCol_HeaderActive,  Mix(back, text, 0.27f));

            const ImVec4 orange = Accent();
            const bool   light  = LightTheme();
            const auto tint = [&](ImGuiCol col, float t) {
                const ImVec4 seeThrough{ orange.x, orange.y, orange.z, t * 0.6f };
                ImGui::PushStyleColor(col, light ? seeThrough : Mix(ImGui::GetStyleColorVec4(col), orange, t));
            };
            tint(ImGuiCol_Button,        0.55f);
            tint(ImGuiCol_ButtonHovered, 0.70f);
            tint(ImGuiCol_ButtonActive,  0.85f);
            ImGui::PushStyleColor(ImGuiCol_CheckMark, orange);
        }   // PushAccent()

        void PopAccent() { ImGui::PopStyleColor(7); }

        // The column titles' grey: between the theme's text and its disabled text, so a title
        // reads as a label, not as greyed out.
        ImVec4 Neutral() {
            return Mix(ImGui::GetStyleColorVec4(ImGuiCol_Text), ImGui::GetStyleColorVec4(ImGuiCol_TextDisabled), 0.5f);
        }   // Neutral()

        /*! \brief
            A small rounded tag ("Button", "Gamepad") at the cursor: the text in `color` on a faint
            fill of the same colour. Takes one text line of height, like the text beside it, so
            rows don't grow.
        */
        void Badge(const char* text, const ImVec4& color) {
            const ImVec2 size = ImGui::CalcTextSize(text);
            const float  padX = 5.0f;
            const ImVec2 at   = ImGui::GetCursorScreenPos();
            ImVec4 fill = color;
            fill.w = 0.18f;
            ImDrawList* draw = ImGui::GetWindowDrawList();
            draw->AddRectFilled({ at.x, at.y - 1.0f }, { at.x + size.x + padX * 2.0f, at.y + size.y + 1.0f }, ImGui::GetColorU32(fill), 4.0f);
            draw->AddText({ at.x + padX, at.y }, ImGui::GetColorU32(color), text);
            ImGui::Dummy({ size.x + padX * 2.0f, size.y });
        }   // Badge()

        // SeparatorText with the title and its line in `color`: tells the property sections apart.
        void Section(const char* title, const ImVec4& color) {
            ImVec4 line = color;
            line.w = 0.45f;
            ImGui::PushStyleColor(ImGuiCol_Text, color);
            ImGui::PushStyleColor(ImGuiCol_Separator, line);
            ImGui::SeparatorText(title);
            ImGui::PopStyleColor(2);
        }   // Section()

        // Undo steps kept. Each is a whole copy of the asset (a few KB), so 100 is still small.
        constexpr std::size_t kMaxUndo = 100;

        // The width of the label column in the properties, so the fields line up.
        constexpr float kLabelWidth = 96.0f;

        constexpr std::array kActionTypes = { InputActionType::Button, InputActionType::Axis, InputActionType::Vector2 };
        constexpr std::array kInteractions = { InteractionKind::None, InteractionKind::Hold, InteractionKind::Tap, InteractionKind::MultiTap };
        constexpr std::array kAnalogs = { AnalogSource::MouseDelta, AnalogSource::MouseScroll, AnalogSource::LeftStick,
                                          AnalogSource::RightStick, AnalogSource::LeftTrigger, AnalogSource::RightTrigger };
        constexpr std::array kProcessors = { ProcessorKind::Invert, ProcessorKind::Scale, ProcessorKind::Clamp,
                                             ProcessorKind::Normalize, ProcessorKind::Deadzone };

        // A combo for any of the asset's enums: each has a ToString (InputActionIO.h), which is
        // also the text saved in the file, so the window and the file use the same words.
        template <class Enum, std::size_t N>
        bool EnumCombo(const char* label, Enum& value, const std::array<Enum, N>& values) {
            bool changed = false;
            if (ImGui::BeginCombo(label, ToString(value))) {
                for (Enum option : values) {
                    const bool selected = option == value;
                    if (ImGui::Selectable(ToString(option), selected) && !selected) { value = option; changed = true; }
                    if (selected) ImGui::SetItemDefaultFocus();
                }
                ImGui::EndCombo();
            }
            return changed;
        }   // EnumCombo()

        // A label on the left and the field after it, like the Inspector. ImGui puts labels on
        // the right by default, which reads badly in a narrow column.
        void Label(const char* text) {
            ImGui::AlignTextToFramePadding();
            ImGui::TextUnformatted(text);
            ImGui::SameLine(kLabelWidth);
            ImGui::SetNextItemWidth(-1.0f);
        }   // Label()

        // Moves the next SmallButton to the right end of the line (the column's "+" buttons).
        void RightAlign(const char* label) {
            const float width = ImGui::CalcTextSize(label, nullptr, true).x + ImGui::GetStyle().FramePadding.x * 2.0f;
            ImGui::SameLine();
            ImGui::SetCursorPosX(ImGui::GetCursorPosX() + std::max(0.0f, ImGui::GetContentRegionAvail().x - width));
        }   // RightAlign()

        // A name nothing in `list` has yet: `base`, else "base 1", "base 2"... (Unity does the same).
        template <class List>
        std::string UniqueName(const List& list, const std::string& base) {
            const auto used = [&](const std::string& name) {
                return std::any_of(list.begin(), list.end(), [&](const auto& item) { return item.name == name; });
            };
            if (!used(base)) return base;
            for (int n = 1;; ++n) {
                std::string name = std::format("{} {}", base, n);
                if (!used(name)) return name;
            }
        }   // UniqueName()

        bool ValidName(const std::string& name) { return !name.empty() && name.find('/') == std::string::npos; }

        // Case-insensitive "does `text` contain `search`", for the key list's search box.
        bool Contains(const char* text, const char* search) {
            const std::string_view haystack(text);
            const std::string_view needle(search);
            return std::search(haystack.begin(), haystack.end(), needle.begin(), needle.end(), [](char a, char b) {
                return std::tolower(static_cast<unsigned char>(a)) == std::tolower(static_cast<unsigned char>(b));
            }) != haystack.end();
        }   // Contains()

        // The four shapes a binding can have (InputActionTypes.h). Picking one in the window
        // resets the binding to an empty one of that shape.
        enum class Shape { Key, Axis1D, Vector2, Analog };
        constexpr std::array kShapeNames = { "Key", "1D Axis (Negative / Positive keys)", "2D Vector (Up / Down / Left / Right keys)", "Stick, trigger or mouse" };

        Shape ShapeOf(const InputBinding& binding) {
            if (binding.analog != AnalogSource::None)          return Shape::Analog;
            if (binding.composite == CompositeKind::Axis1D)    return Shape::Axis1D;
            if (binding.composite == CompositeKind::Vector2)   return Shape::Vector2;
            return Shape::Key;
        }   // ShapeOf()

        void SetShape(InputBinding& binding, Shape shape, InputActionType type) {
            binding.composite = CompositeKind::None;
            binding.analog    = AnalogSource::None;
            binding.chord     = KeyChord{};
            binding.parts.clear();
            switch (shape) {
            case Shape::Key:     break;
            case Shape::Axis1D:  binding.composite = CompositeKind::Axis1D;  break;
            case Shape::Vector2: binding.composite = CompositeKind::Vector2; break;
            case Shape::Analog:  binding.analog = type == InputActionType::Vector2 ? AnalogSource::LeftStick : AnalogSource::LeftTrigger; break;
            }
            for (const char* name : CompositePartNames(binding.composite)) binding.parts.push_back({ name, KeyChord{} });
        }   // SetShape()

        // A binding's row in the middle column.
        std::string BindingLabel(const InputBinding& binding) {
            switch (ShapeOf(binding)) {
            case Shape::Axis1D:  return "1D Axis";
            case Shape::Vector2: return "2D Vector";
            case Shape::Key:
            case Shape::Analog:  break;
            }
            return BindingDisplayString(binding);   // "Space", "Ctrl+K", "LeftStick", "None"
        }   // BindingLabel()

        const char* ShapeHelp(Shape shape) {
            switch (shape) {
            case Shape::Key:     return "One key, mouse button or gamepad button; a keyboard key may need Ctrl / Shift / Alt held (Ctrl+K).";
            case Shape::Axis1D:  return "Two keys that make one number: Positive minus Negative (-1, 0 or 1).";
            case Shape::Vector2: return "Four keys that make a direction, like W/A/S/D. Diagonals are kept at length 1.";
            case Shape::Analog:  return "A stick or trigger (gamepad), or mouse movement / scroll.";
            }
            return "";
        }   // ShapeHelp()

        const char* InteractionHelp(InteractionKind kind) {
            switch (kind) {
            case InteractionKind::None:     return "Performed the moment it is pressed.";
            case InteractionKind::Hold:     return "Performed once held for the hold time (a charge, \"hold F to swap\"). GetTimeoutCompletionPercentage fills a ring.";
            case InteractionKind::Tap:      return "Performed on release, only if let go within the tap time (a quick press).";
            case InteractionKind::MultiTap: return "Performed on the last of several quick taps (a double-tap dodge).";
            }
            return "";
        }   // InteractionHelp()

        const char* ProcessorHelp(ProcessorKind kind) {
            switch (kind) {
            case ProcessorKind::Invert:    return "Flips the sign: tick X, Y or both (invert Y for a camera).";
            case ProcessorKind::Scale:     return "Multiplies X and Y (mouse sensitivity, a slower walk key).";
            case ProcessorKind::Clamp:     return "Keeps the value (a Vector2: its length) between Min and Max.";
            case ProcessorKind::Normalize: return "Full strength in its direction: an Axis -1, 0 or 1, a Vector2 length 1.";
            case ProcessorKind::Deadzone:  return "Below Min reads 0, above Max reads full, rescaled between (a worn stick that drifts).";
            }
            return "";
        }   // ProcessorHelp()

        // --- the Ctrl-chord warning -------------------------------------------------------- //
        // A bare modifier key (TorsoAbility = LeftControl) and a chord with that modifier
        // (Ctrl+S) can't both work cleanly: Ctrl goes down first, so the bare-Ctrl action fires
        // before the S arrives, because nothing can know an S is coming. Unity has the same
        // limit. The window can't fix it, so it says so on both keys.

        enum class Modifier { None, Ctrl, Shift, Alt };

        // Which chord modifier a key is when bound on its own (either side), or None.
        Modifier ModifierOf(KeyCode key) {
            switch (key) {
            case KeyCode::LeftControl: case KeyCode::RightControl: return Modifier::Ctrl;
            case KeyCode::LeftShift:   case KeyCode::RightShift:   return Modifier::Shift;
            case KeyCode::LeftAlt:     case KeyCode::RightAlt:     return Modifier::Alt;
            default:                                               return Modifier::None;
            }
        }   // ModifierOf()

        bool Holds(const KeyChord& chord, Modifier modifier) {
            switch (modifier) {
            case Modifier::Ctrl:  return chord.ctrl;
            case Modifier::Shift: return chord.shift;
            case Modifier::Alt:   return chord.alt;
            default:              return false;
            }
        }   // Holds()

        /*! \brief
            The warning for `chord` (the key `id` / `part` being edited), or "" when nothing
            clashes. Checks every key of every binding in `asset`, every map: a map that is off
            now can be switched on later.
        */
        std::string ChordClash(const InputActionAsset& asset, const KeyChord& chord, std::uint64_t id, const std::string& part) {
            if (!chord.IsValid()) return {};
            const Modifier bare = ModifierOf(chord.key);
            constexpr Modifier kAll[] = { Modifier::Ctrl, Modifier::Shift, Modifier::Alt };

            std::vector<std::string> clashes;   // "Player/TorsoAbility (LeftControl)"
            const auto check = [&](const std::string& path, const KeyChord& other, std::uint64_t otherId, const std::string& otherPart) {
                if ((otherId == id && otherPart == part) || !other.IsValid()) return;    // itself, or unbound
                const Modifier otherBare = ModifierOf(other.key);
                for (const Modifier m : kAll) {
                    // This is a chord holding m and the other is m alone, or the other way round.
                    if ((Holds(chord, m) && otherBare == m) || (bare == m && Holds(other, m))) {
                        std::string entry = std::format("{} ({})", path, BindingKeyToString(other));
                        if (std::find(clashes.begin(), clashes.end(), entry) == clashes.end()) clashes.push_back(std::move(entry));
                    }
                }
            };
            for (const InputActionMap& map : asset.maps)
                for (const InputAction& action : map.actions) {
                    const std::string path = map.name + "/" + action.name;
                    for (const InputBinding& binding : action.bindings) {
                        if (binding.composite == CompositeKind::None) check(path, binding.chord, binding.id, {});
                        else for (const InputBindingPart& p : binding.parts) check(path, p.chord, binding.id, p.name);
                    }
                }
            if (clashes.empty()) return {};

            std::string list;
            for (const std::string& each : clashes) list += (list.empty() ? "" : ", ") + each;
            if (bare != Modifier::None)
                return std::format("{} is also held for {}. Pressing that chord fires this action too, first, "
                                   "since the chord's last key isn't down yet.", KeyCodeToString(chord.key), list);
            return std::format("This chord's modifier is bound on its own to {}. That action fires first when the "
                               "modifier goes down, since nothing can know {} is coming. Use a key no action has alone.",
                               list, KeyCodeToString(chord.key));
        }   // ChordClash()

    }   // ANONYMOUS NAMESPACE

    // =========================================================================================== //
    //  Panel
    // =========================================================================================== //

    void InputActionsPanel::Init() {

        m_panelName     = "Input Actions";
        m_windowPadding = { 8.0f, 8.0f };
        m_docked        = false;    // floating, opened from Input > Input Actions Window (ImGuiPanel_Menu.cpp)
        m_file          = m_core.GetAssets().Resolve(kGameInputActionsPath);

    }   // InputActionsPanel::Init()

    void InputActionsPanel::Update(float) {

        if (!m_visible) {
            // Closed while listening: let the key go, or the next key pressed anywhere would
            // land in a window nobody is looking at.
            if (m_listening) { InputRebind::Cancel(); m_listening = false; }
            return;
        }
        if (!m_loaded) Load();     // on first open, not at editor start: most sessions never open it

        // A copy from before this frame's drawing: if the asset differs from it afterwards,
        // this frame edited it (see the undo step at the end).
        const InputActionAsset before = m_asset;
        PollRebind();

        // "###InputActions": the ImGui id stays the same while the * comes and goes.
        const bool dirty = m_asset != m_saved;
        const std::string title = std::string(dirty ? "Input Actions *" : "Input Actions") + "###InputActions";
        ImGui::SetNextWindowSize({ 960.0f, 560.0f }, ImGuiCond_FirstUseEver);
        if (m_makeFocus) { ImGui::SetNextWindowFocus(); m_makeFocus = false; }

        bool open = true;
        ImGui::PushStyleVar(ImGuiStyleVar_WindowPadding, m_windowPadding);
        if (ImGui::Begin(title.c_str(), &open, m_flags)) {

            // Shortcuts only while this window (or one of its columns) has focus; a focused
            // route beats the editor's global Ctrl+S / Ctrl+Z for the scene.
            if (ImGui::IsWindowFocused(ImGuiFocusedFlags_RootAndChildWindows) && !ImGui::GetIO().WantTextInput) {
                if (ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiKey_S)) Save();
                if (ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiKey_Z)) Undo();
                if (ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiKey_Y) || ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiMod_Shift | ImGuiKey_Z)) Redo();
                if (ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiKey_D)) DuplicateSelection();
                if (ImGui::Shortcut(ImGuiKey_Delete)) RequestDelete();
            }

            DrawToolbar();

            // Three columns. The right one is widest: it holds the key pickers.
            const float spacing = ImGui::GetStyle().ItemSpacing.x;
            const float full    = ImGui::GetContentRegionAvail().x;
            const float left    = 170.0f;
            const float right   = std::max(330.0f, full * 0.4f);
            const float middle  = std::max(140.0f, full - left - right - spacing * 2.0f);

            // Orange buttons and ticks, grey selection, in the three columns (PushAccent). Not
            // around the toolbar, whose Save Asset has its own green.
            PushAccent();
            ImGui::BeginChild("Maps", { left, 0.0f }, ImGuiChildFlags_Borders);
            DrawMaps();
            ImGui::EndChild();
            ImGui::SameLine();
            ImGui::BeginChild("Actions", { middle, 0.0f }, ImGuiChildFlags_Borders);
            DrawActions();
            ImGui::EndChild();
            ImGui::SameLine();
            ImGui::BeginChild("Properties", { 0.0f, 0.0f }, ImGuiChildFlags_Borders);
            DrawProperties();
            ImGui::EndChild();
            PopAccent();

        }
        ImGui::End();
        ImGui::PopStyleVar();

        // The X: with unsaved edits, ask first (the window stays until the prompt is answered);
        // with none, just hide. Hiding keeps nothing that isn't in the file, so a closed window
        // can't take edits down with the editor at exit.
        if (!open) RequestClose();
        DrawClosePrompt();
        DrawDeletePrompt();

        // One undo step per edit. A drag or typing in a name changes the asset over many frames
        // while its widget is active: only the first frame pushes, so one Ctrl+Z undoes it all.
        if (m_jumped) {
            m_jumped = false;
        }
        else if (m_asset != before) {
            if (!m_editing) {
                m_undo.push_back(before);
                if (m_undo.size() > kMaxUndo) m_undo.erase(m_undo.begin());
                m_redo.clear();
            }
            m_editing = ImGui::IsAnyItemActive();
        }
        else if (!ImGui::IsAnyItemActive()) {
            m_editing = false;
        }

    }   // InputActionsPanel::Update()

    void InputActionsPanel::DrawClosePrompt() {

        // Opened outside the window's Begin / End, like the Menu's quit prompts: the Menu found
        // that a prompt opened inside a window could be closed when that window took focus.
        if (m_askClose) { ImGui::OpenPopup("Unsaved Input Actions"); m_askClose = false; }

        ImGui::SetNextWindowPos(ImGui::GetMainViewport()->GetCenter(), ImGuiCond_Appearing, { 0.5f, 0.5f });
        if (!ImGui::BeginPopupModal("Unsaved Input Actions", nullptr, ImGuiWindowFlags_AlwaysAutoResize)) return;

        ImGui::Text("%s has unsaved changes.", kGameInputActionsPath);
        ImGui::TextUnformatted("Save them before closing the window?");
        // A failed save stays here with its reason, so the edits are never lost by surprise.
        if (!m_closeError.empty()) ImGui::TextColored(ErrorColor(), "%s", m_closeError.c_str());
        ImGui::Separator();

        if (ImGui::Button("Save", { 120.0f, 0.0f })) {
            if (Save()) { m_visible = false; ImGui::CloseCurrentPopup(); }
            else        m_closeError = m_message;
        }
        ImGui::SameLine();
        if (ImGui::Button("Discard", { 120.0f, 0.0f })) {
            Load();     // back to the file, so reopening shows what the game uses
            m_visible = false;
            ImGui::CloseCurrentPopup();
        }
        ImGui::SameLine();
        if (ImGui::Button("Cancel", { 120.0f, 0.0f })) ImGui::CloseCurrentPopup();     // keep editing
        ImGui::EndPopup();

    }   // InputActionsPanel::DrawClosePrompt()

    // =========================================================================================== //
    //  The file
    // =========================================================================================== //

    void InputActionsPanel::Load() {

        if (m_listening) { InputRebind::Cancel(); m_listening = false; }

        InputActionsResult result = LoadInputActions(m_file);
        m_loaded = true;
        m_jumped = true;        // not an edit: no undo step
        m_undo.clear();
        m_redo.clear();

        if (!result.ok) {
            // Empty, so the window still works; the message says the file was not read, so
            // nobody saves over a broken file by accident without knowing.
            m_asset = InputActionAsset{};
            m_saved = m_asset;
            SetMessage(std::format("Could not load {}: {}. Saving will replace it.", kGameInputActionsPath, result.error), true);
            CRU_WARN("[Input Actions window] could not load '{}': {}", kGameInputActionsPath, result.error);
        }
        else {
            m_asset = std::move(result.asset);
            m_saved = m_asset;
            for (const std::string& warning : result.warnings) CRU_WARN("[Input Actions window] {}", warning);
            SetMessage(result.warnings.empty() ? std::string{}
                       : std::format("Loaded with {} repair(s), see the Console. Save Asset keeps them.", result.warnings.size()), false);
        }
        FixSelection();

    }   // InputActionsPanel::Load()

    bool InputActionsPanel::Save() {

        if (const std::string problem = Problem(); !problem.empty()) {
            SetMessage("Not saved: " + problem, true);
            return false;
        }
        std::string error;
        if (!SaveInputActions(m_file, m_asset, error)) {
            SetMessage("Not saved: " + error, true);
            CRU_ERROR("[Input Actions window] {}", error);
            return false;
        }
        m_saved = m_asset;

        // The game uses it from the next frame, also during Play: handles find their actions
        // again by name, and the player's rebinds go back on top.
        InputActions::SetAsset(m_asset);
        SetMessage(std::format("Saved {}", kGameInputActionsPath), false);
        CRU_INFO("[Input Actions window] saved '{}' ({} maps)", kGameInputActionsPath, m_asset.maps.size());
        return true;

    }   // InputActionsPanel::Save()

    void InputActionsPanel::Undo() {

        if (m_undo.empty()) return;
        m_redo.push_back(std::move(m_asset));
        m_asset = std::move(m_undo.back());
        m_undo.pop_back();
        m_jumped = true;
        FixSelection();

    }   // InputActionsPanel::Undo()

    void InputActionsPanel::Redo() {

        if (m_redo.empty()) return;
        m_undo.push_back(std::move(m_asset));
        m_asset = std::move(m_redo.back());
        m_redo.pop_back();
        m_jumped = true;
        FixSelection();

    }   // InputActionsPanel::Redo()

    std::string InputActionsPanel::Problem() const {

        // The same checks as DecodeInputActions, which refuses the whole file on any of them.
        for (std::size_t m = 0; m < m_asset.maps.size(); ++m) {
            const InputActionMap& map = m_asset.maps[m];
            if (!ValidName(map.name)) return std::format("a map's name \"{}\" is empty or has a '/'", map.name);
            for (std::size_t other = 0; other < m; ++other)
                if (m_asset.maps[other].name == map.name) return std::format("two maps are called \"{}\"", map.name);

            for (std::size_t a = 0; a < map.actions.size(); ++a) {
                const InputAction& action = map.actions[a];
                if (!ValidName(action.name)) return std::format("an action in \"{}\" has an empty name or one with a '/'", map.name);
                for (std::size_t other = 0; other < a; ++other)
                    if (map.actions[other].name == action.name) return std::format("two actions in \"{}\" are called \"{}\"", map.name, action.name);
            }
        }
        return {};

    }   // InputActionsPanel::Problem()

    // =========================================================================================== //
    //  Drawing
    // =========================================================================================== //

    void InputActionsPanel::DrawToolbar() {

        const bool dirty = m_asset != m_saved;

        ImGui::BeginDisabled(!dirty);
        // Green while there is something to save, so unsaved edits are hard to miss. The theme's
        // own button colours tinted toward its "ok" green, rather than a fixed green, so the
        // button still matches the theme (and its text stays readable) on light and dark ones.
        if (dirty) {
            const ImVec4 green = GoodColor();
            ImGui::PushStyleColor(ImGuiCol_Button,        Mix(ImGui::GetStyleColorVec4(ImGuiCol_Button),        green, 0.45f));
            ImGui::PushStyleColor(ImGuiCol_ButtonHovered, Mix(ImGui::GetStyleColorVec4(ImGuiCol_ButtonHovered), green, 0.45f));
            ImGui::PushStyleColor(ImGuiCol_ButtonActive,  Mix(ImGui::GetStyleColorVec4(ImGuiCol_ButtonActive),  green, 0.45f));
        }
        const bool save = ImGui::Button("Save Asset");
        if (dirty) ImGui::PopStyleColor(3);
        if (save) Save();
        ImGui::SameLine();
        if (ImGui::Button("Revert")) Load();
        ImGui::EndDisabled();
        ImGui::SameLine();
        ImGui::BeginDisabled(m_undo.empty());
        if (ImGui::Button("Undo")) Undo();
        ImGui::EndDisabled();
        ImGui::SameLine();
        ImGui::BeginDisabled(m_redo.empty());
        if (ImGui::Button("Redo")) Redo();
        ImGui::EndDisabled();

        // The scheme filter (Unity's "All Control Schemes"): shows fewer bindings, changes nothing.
        ImGui::SameLine();
        const int schemes = static_cast<int>(m_asset.schemes.size());
        if (m_scheme > schemes) m_scheme = 0;
        ImGui::SetNextItemWidth(190.0f);
        if (ImGui::BeginCombo("##Scheme", m_scheme == 0 ? "All Control Schemes" : m_asset.schemes[static_cast<std::size_t>(m_scheme - 1)].name.c_str())) {
            if (ImGui::Selectable("All Control Schemes", m_scheme == 0)) m_scheme = 0;
            for (int s = 0; s < schemes; ++s)
                if (ImGui::Selectable(m_asset.schemes[static_cast<std::size_t>(s)].name.c_str(), m_scheme == s + 1)) m_scheme = s + 1;
            ImGui::EndCombo();
        }
        ImGui::SetItemTooltip("Show only one scheme's bindings. New bindings go into the scheme shown.");

        ImGui::SameLine();
        ImGui::TextDisabled("%s", kGameInputActionsPath);

        // This PC's player has rebound keys (options menu): in the game, those win over what
        // is shown here, which would otherwise look like the window is wrong.
        const std::size_t rebinds = m_core.GetUserSettings().input.bindingOverrides.size();
        if (rebinds > 0) {
            ImGui::TextColored(WarnColor(), "This PC's player has %d rebind(s) in UserSettings.json; in the game they replace these keys.", static_cast<int>(rebinds));
            // Parked: rebinds whose binding is gone, kept in case it comes back (InputActions).
            if (const std::size_t parked = InputActions::GetParkedBindingOverrideCount(); parked > 0) {
                ImGui::SameLine();
                ImGui::TextDisabled("(%d unused: their binding is gone)", static_cast<int>(parked));
                ImGui::SetItemTooltip("Kept in the file rather than erased, so an undo or a branch switch that brings\n"
                                      "the binding back brings the player's key back too. Clear rebinds drops them.");
            }
            ImGui::SameLine();
            if (ImGui::SmallButton("Clear rebinds")) {
                InputActions::RemoveAllBindingOverrides();
                m_core.SaveUserSettings();
                SetMessage("Cleared this PC's rebinds: the game uses the keys shown here.", false);
            }
            ImGui::SetItemTooltip("Back to the team's keys on this PC (the options menu's Reset). Writes UserSettings.json.");
        }

        if (const std::string problem = Problem(); !problem.empty())
            ImGui::TextColored(ErrorColor(), "Can't save yet: %s", problem.c_str());
        else if (!m_message.empty())
            ImGui::TextColored(m_messageIsError ? ErrorColor() : GoodColor(), "%s", m_message.c_str());

    }   // InputActionsPanel::DrawToolbar()

    void InputActionsPanel::DrawMaps() {

        ImGui::TextColored(Neutral(), "Action Maps");
        RightAlign("+##AddMap");
        if (ImGui::SmallButton("+##AddMap")) AddMap();
        ImGui::SetItemTooltip("Add an action map");
        ImGui::Separator();

        for (int m = 0; m < static_cast<int>(m_asset.maps.size()); ++m) {
            const InputActionMap& map = m_asset.maps[static_cast<std::size_t>(m)];
            ImGui::PushID(m);

            // A dot in the map's colour before its name (the Actions column's title uses the same
            // colour). The Selectable's label is drawn indented to leave room for the dot.
            const ImVec2 row = ImGui::GetCursorScreenPos();
            const std::string label = std::string("   ") + (map.name.empty() ? "<no name>" : map.name);
            if (ImGui::Selectable(label.c_str(), m == m_map)) Select(m, -1, -1, {});
            const float dotY = row.y + ImGui::GetTextLineHeight() * 0.5f;
            ImGui::GetWindowDrawList()->AddCircleFilled({ row.x + 7.0f, dotY }, 4.0f, ImGui::GetColorU32(MapColor(m)));

            bool changed = false;   // the list changed under us: stop drawing it this frame
            if (ImGui::BeginPopupContextItem("MapMenu")) {
                if (ImGui::MenuItem("Duplicate", "Ctrl+D")) { Select(m, -1, -1, {}); DuplicateSelection(); changed = true; }
                if (ImGui::MenuItem("Delete", "Del"))       { Select(m, -1, -1, {}); RequestDelete();      changed = true; }
                ImGui::EndPopup();
            }
            if (!changed && map.editorOnly) {
                ImGui::SameLine();
                Badge("editor", WarnColor());
                ImGui::SetItemTooltip("Editor only: on in the editor (also in Play), off in the built game.");
            }

            ImGui::PopID();
            if (changed) break;
        }

    }   // InputActionsPanel::DrawMaps()

    void InputActionsPanel::DrawActions() {

        ImGui::TextColored(Neutral(), "Actions");
        if (m_map < 0 || m_map >= static_cast<int>(m_asset.maps.size())) {
            ImGui::Separator();
            ImGui::TextDisabled("Add an action map first (+ on the left).");
            return;
        }
        // Which map these are, in that map's colour (its dot on the left).
        ImGui::SameLine();
        ImGui::TextColored(MapColor(m_map), "in %s", m_asset.maps[static_cast<std::size_t>(m_map)].name.c_str());
        RightAlign("+##AddAction");
        if (ImGui::SmallButton("+##AddAction")) AddAction();
        ImGui::SetItemTooltip("Add an action to this map");
        ImGui::Separator();

        InputActionMap& map = m_asset.maps[static_cast<std::size_t>(m_map)];
        for (int a = 0; a < static_cast<int>(map.actions.size()); ++a) {
            InputAction& action = map.actions[static_cast<std::size_t>(a)];
            ImGui::PushID(a);

            ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags_DefaultOpen | ImGuiTreeNodeFlags_OpenOnArrow
                                     | ImGuiTreeNodeFlags_SpanAvailWidth | ImGuiTreeNodeFlags_AllowOverlap;
            if (a == m_action && m_binding < 0) flags |= ImGuiTreeNodeFlags_Selected;
            if (action.bindings.empty())        flags |= ImGuiTreeNodeFlags_Leaf;
            const bool open = ImGui::TreeNodeEx("##Action", flags, "%s", action.name.empty() ? "<no name>" : action.name.c_str());
            if (ImGui::IsItemClicked() && !ImGui::IsItemToggledOpen()) Select(m_map, a, -1, {});

            // Drag the row onto an InputActionReference field in the Inspector. The payload is the
            // id, not the name, which is what the field stores. The field looks the id up in the
            // saved asset, so an action added since the last Save Asset shows "(missing)" there
            // until it is saved: the tooltip says so.
            if (ImGui::BeginDragDropSource()) {
                ImGui::SetDragDropPayload(kInputActionPayload, &action.id, sizeof(action.id));
                ImGui::Text("%s/%s", map.name.c_str(), action.name.c_str());
                if (IsDirty()) ImGui::TextColored(WarnColor(), "Save Asset first, or the field can't find it");
                ImGui::EndDragDropSource();
            }

            bool changed = false;   // map.actions changed: `action` may point at freed memory now
            if (ImGui::BeginPopupContextItem("ActionMenu")) {
                DrawAddBindingItems(a);
                ImGui::Separator();
                if (ImGui::MenuItem("Duplicate", "Ctrl+D")) { Select(m_map, a, -1, {}); DuplicateSelection(); changed = true; }
                if (ImGui::MenuItem("Delete", "Del"))       { Select(m_map, a, -1, {}); RequestDelete();      changed = true; }
                ImGui::EndPopup();
            }

            // Its type as a tag after the name, coloured per type: what a script reads from it.
            if (!changed) {
                ImGui::SameLine();
                Badge(ToString(action.type), TypeColor(action.type));
            }

            // Unity's "+" at the end of the action's row: add a binding.
            if (!changed) {
                RightAlign("+");
                if (ImGui::SmallButton("+")) ImGui::OpenPopup("AddBinding");
                ImGui::SetItemTooltip("Add a binding");
                if (ImGui::BeginPopup("AddBinding")) { DrawAddBindingItems(a); ImGui::EndPopup(); }
            }

            if (open) {
                for (int b = 0; !changed && b < static_cast<int>(action.bindings.size()); ++b) {
                    InputBinding& binding = action.bindings[static_cast<std::size_t>(b)];
                    if (!ShowBinding(binding)) continue;
                    ImGui::PushID(b);

                    const bool composite = binding.composite != CompositeKind::None;
                    ImGuiTreeNodeFlags bindingFlags = ImGuiTreeNodeFlags_SpanAvailWidth
                        | (composite ? ImGuiTreeNodeFlags_DefaultOpen | ImGuiTreeNodeFlags_OpenOnArrow
                                     : ImGuiTreeNodeFlags_Leaf | ImGuiTreeNodeFlags_NoTreePushOnOpen);
                    if (a == m_action && b == m_binding && m_part.empty()) bindingFlags |= ImGuiTreeNodeFlags_Selected;
                    // A composite's title ("2D Vector") in the binding colour; a plain key stays
                    // white, the most readable, since the key is what people look for.
                    const std::string label = BindingLabel(binding);
                    if (composite) ImGui::PushStyleColor(ImGuiCol_Text, BindingColor());
                    const bool partsOpen = ImGui::TreeNodeEx("##Binding", bindingFlags, "%s", label.c_str());
                    if (composite) ImGui::PopStyleColor();
                    if (ImGui::IsItemClicked() && !ImGui::IsItemToggledOpen()) Select(m_map, a, b, {});

                    if (ImGui::BeginPopupContextItem("BindingMenu")) {
                        if (ImGui::MenuItem("Duplicate", "Ctrl+D")) { Select(m_map, a, b, {}); DuplicateSelection(); changed = true; }
                        if (ImGui::MenuItem("Delete", "Del"))       { Select(m_map, a, b, {}); RequestDelete();      changed = true; }
                        ImGui::EndPopup();
                    }
                    if (!changed && !binding.scheme.empty()) {
                        ImGui::SameLine();
                        Badge(binding.scheme.c_str(), SchemeColor(m_asset, binding.scheme));
                    }

                    if (composite && partsOpen) {
                        for (std::size_t p = 0; !changed && p < binding.parts.size(); ++p) {
                            const InputBindingPart& part = binding.parts[p];
                            ImGuiTreeNodeFlags partFlags = ImGuiTreeNodeFlags_Leaf | ImGuiTreeNodeFlags_NoTreePushOnOpen | ImGuiTreeNodeFlags_SpanAvailWidth;
                            if (a == m_action && b == m_binding && m_part == part.name) partFlags |= ImGuiTreeNodeFlags_Selected;
                            // "Up:" in the binding colour, its key in white after it.
                            ImGui::PushStyleColor(ImGuiCol_Text, BindingColor());
                            ImGui::TreeNodeEx(part.name.c_str(), partFlags, "%s:", part.name.c_str());
                            ImGui::PopStyleColor();
                            if (ImGui::IsItemClicked()) Select(m_map, a, b, part.name);
                            ImGui::SameLine();
                            ImGui::TextUnformatted(BindingKeyToString(part.chord).c_str());
                        }
                        ImGui::TreePop();
                    }
                    ImGui::PopID();
                }
                ImGui::TreePop();
            }

            ImGui::PopID();
            if (changed) break;
        }

        if (map.actions.empty()) ImGui::TextDisabled("No actions yet: + above adds one.");

    }   // InputActionsPanel::DrawActions()

    void InputActionsPanel::DrawAddBindingItems(int action) {

        InputAction& target = m_asset.maps[static_cast<std::size_t>(m_map)].actions[static_cast<std::size_t>(action)];

        // A new binding goes into the scheme being shown, so it doesn't vanish from the list.
        const std::string scheme = m_scheme > 0 ? m_asset.schemes[static_cast<std::size_t>(m_scheme - 1)].name : std::string{};
        const auto add = [&](Shape shape) {
            InputBinding binding;
            SetShape(binding, shape, target.type);
            binding.id     = NewUniqueId();
            binding.scheme = scheme;
            target.bindings.push_back(std::move(binding));
            Select(m_map, action, static_cast<int>(target.bindings.size()) - 1, {});
        };

        if (ImGui::MenuItem("Add Binding"))                                                                   add(Shape::Key);
        if (target.type == InputActionType::Vector2 && ImGui::MenuItem("Add Up/Down/Left/Right Composite"))   add(Shape::Vector2);
        if (target.type == InputActionType::Axis    && ImGui::MenuItem("Add Negative/Positive Composite"))    add(Shape::Axis1D);
        if (ImGui::MenuItem("Add Stick / Trigger / Mouse"))                                                   add(Shape::Analog);

    }   // InputActionsPanel::DrawAddBindingItems()

    void InputActionsPanel::DrawProperties() {

        // Grey like the other column titles; the sections below have the colour of what is
        // selected (map, action, binding).
        const bool hasMap = m_map >= 0 && m_map < static_cast<int>(m_asset.maps.size());
        ImGui::TextColored(Neutral(), "Properties");
        ImGui::Separator();

        if (!hasMap) { ImGui::TextDisabled("Nothing selected."); return; }
        InputActionMap& map = m_asset.maps[static_cast<std::size_t>(m_map)];
        if (m_action < 0 || m_action >= static_cast<int>(map.actions.size())) { DrawMapProperties(map); return; }
        InputAction& action = map.actions[static_cast<std::size_t>(m_action)];
        if (m_binding < 0 || m_binding >= static_cast<int>(action.bindings.size())) { DrawActionProperties(map, action); return; }
        DrawBindingProperties(action.bindings[static_cast<std::size_t>(m_binding)]);

    }   // InputActionsPanel::DrawProperties()

    void InputActionsPanel::DrawMapProperties(InputActionMap& map) {

        Section("Action Map", MapColor(m_map));
        Label("Name");
        ImGui::InputText("##Name", &map.name);
        ImGui::Checkbox("On at start", &map.enabledOnStart);
        ImGui::SetItemTooltip("Off: nothing in it works until a script calls InputActions.FindActionMap(\"%s\").Enable().", map.name.c_str());
        ImGui::Checkbox("Editor only", &map.editorOnly);
        ImGui::SetItemTooltip("On only inside the editor (Edit and Play), never in the built game: test keys like Debug's K and H.\n"
                              "It goes by the app, not Debug / Release, because the team runs the editor in Release too.");

        Section("Live", LiveColor());
        const bool exists = InputActions::GetAsset() && std::any_of(InputActions::GetAsset()->maps.begin(), InputActions::GetAsset()->maps.end(),
                                                                    [&](const InputActionMap& live) { return live.name == map.name; });
        if (!exists) ImGui::TextDisabled("Not in the game yet: Save Asset first.");
        else         ImGui::Text("Now: %s", InputActions::IsMapEnabled(map.name) ? "on" : "off (a menu may have turned it off)");

    }   // InputActionsPanel::DrawMapProperties()

    void InputActionsPanel::DrawActionProperties(InputActionMap& map, InputAction& action) {

        Section("Action", ActionColor());
        Label("Name");
        ImGui::InputText("##Name", &action.name);

        // How code reaches it. A script's InputActionReference field (picked in the Inspector)
        // and C++'s FindById both keep the id, which a rename never changes; the name is for a
        // quick test only, since renaming breaks it.
        const std::string id = BindingIdToString(action.id);
        ImGui::TextDisabled("Id %s", id.c_str());
        ImGui::SetItemTooltip("Scripts: a public InputActionReference field, set to this action in the Inspector, saves this id.\n"
                              "Renaming the action or its map keeps every such field working.");
        ImGui::SameLine();
        if (ImGui::SmallButton("Copy for C++")) {
            const std::string code = std::format("InputActions::FindById(0x{}ull)   // {}/{}", id, map.name, action.name);
            ImGui::SetClipboardText(code.c_str());
        }
        ImGui::SetItemTooltip("Copies InputActions::FindById(0x%sull) for C++ gameplay, which has no Inspector", id.c_str());
        const std::string path = map.name + "/" + action.name;
        ImGui::TextDisabled("Name \"%s\"", path.c_str());
        ImGui::SameLine();
        if (ImGui::SmallButton("Copy")) ImGui::SetClipboardText(path.c_str());
        ImGui::SetItemTooltip("Copies \"%s\" for InputActions.FindAction - fine for a quick test, but a rename breaks it", path.c_str());

        Label("Type");
        EnumCombo("##Type", action.type, kActionTypes);
        ImGui::SetItemTooltip("Button: pressed or not (Jump). Axis: one number, -1 .. 1. Vector2: two numbers (Move, Look).");
        ImGui::Checkbox("Rebindable", &action.rebindable);
        ImGui::SetItemTooltip("Off: the options menu never lists it and the player can't change its keys (Pause, debug keys).");
        // Unticked while this PC has rebinds on it: say they stop applying (they are parked, not lost).
        if (!action.rebindable) {
            int rebound = 0;
            for (const auto& [key, text] : m_core.GetUserSettings().input.bindingOverrides)
                for (const InputBinding& binding : action.bindings)
                    if (key.substr(0, key.find('/')) == BindingIdToString(binding.id)) ++rebound;
            if (rebound > 0)
                ImGui::TextColored(WarnColor(), "This PC has %d rebind(s) on it: they stop applying while it is not rebindable (kept, not erased).", rebound);
        }

        Section("Interaction", ExtraColor());
        if (action.type != InputActionType::Button) {
            ImGui::TextDisabled("Interactions are for Button actions.");
            if (action.interaction.kind != InteractionKind::None) ImGui::TextColored(WarnColor(), "Its %s is ignored while it is not a Button.", ToString(action.interaction.kind));
        }
        else {
            InteractionKind kind = action.interaction.kind;
            Label("Kind");
            if (EnumCombo("##Interaction", kind, kInteractions)) action.interaction = DefaultInteraction(kind);   // Unity's default timings
            ImGui::TextWrapped("%s", InteractionHelp(action.interaction.kind));

            InputInteraction& interaction = action.interaction;
            constexpr ImGuiSliderFlags kClamp = ImGuiSliderFlags_AlwaysClamp;
            switch (interaction.kind) {
            case InteractionKind::None: break;
            case InteractionKind::Hold:
                Label("Hold time");
                ImGui::DragFloat("##Duration", &interaction.duration, 0.01f, 0.05f, 5.0f, "%.2f s", kClamp);
                break;
            case InteractionKind::Tap:
                Label("Tap time");
                ImGui::DragFloat("##Duration", &interaction.duration, 0.01f, 0.05f, 2.0f, "%.2f s", kClamp);
                ImGui::SetItemTooltip("The longest a press may last and still be a tap.");
                break;
            case InteractionKind::MultiTap:
                Label("Taps");
                ImGui::DragInt("##Taps", &interaction.tapCount, 0.05f, 2, 5, "%d", kClamp);
                Label("Tap time");
                ImGui::DragFloat("##Duration", &interaction.duration, 0.01f, 0.05f, 2.0f, "%.2f s", kClamp);
                ImGui::SetItemTooltip("The longest each press may last.");
                Label("Gap");
                ImGui::DragFloat("##Delay", &interaction.tapDelay, 0.01f, 0.05f, 2.0f, "%.2f s", kClamp);
                ImGui::SetItemTooltip("The longest wait between letting go and the next tap.");
                break;
            }
        }

        Section("Bindings", BindingColor());
        ImGui::TextDisabled("%d binding(s). Select one in the middle to edit its keys; + adds one.", static_cast<int>(action.bindings.size()));

        DrawLive(map, action);

    }   // InputActionsPanel::DrawActionProperties()

    void InputActionsPanel::DrawBindingProperties(InputBinding& binding) {

        const InputAction& action = m_asset.maps[static_cast<std::size_t>(m_map)].actions[static_cast<std::size_t>(m_action)];
        Section("Binding", BindingColor());

        // The scheme: which column of the options menu it shows in, and which devices Listen takes.
        Label("Scheme");
        if (ImGui::BeginCombo("##Scheme", binding.scheme.empty() ? "(every scheme)" : binding.scheme.c_str())) {
            if (ImGui::Selectable("(every scheme)", binding.scheme.empty())) binding.scheme.clear();
            for (const InputControlScheme& scheme : m_asset.schemes)
                if (ImGui::Selectable(scheme.name.c_str(), binding.scheme == scheme.name)) binding.scheme = scheme.name;
            ImGui::EndCombo();
        }
        ImGui::SetItemTooltip("Every scheme works at once. This only groups it: the options menu's keyboard and gamepad\n"
                              "columns, the filter above, and which devices Listen takes.");

        // A gamepad button in the Keyboard&Mouse scheme would show in the wrong menu column.
        const InputDevice device = DeviceOf(binding);
        for (const InputControlScheme& scheme : m_asset.schemes) {
            if (scheme.name != binding.scheme || device == InputDevice::None || scheme.devices.empty()) continue;
            if (std::find(scheme.devices.begin(), scheme.devices.end(), device) == scheme.devices.end())
                ImGui::TextColored(WarnColor(), "A %s control in the %s scheme: the options menu will show it in the wrong column.", ToString(device), scheme.name.c_str());
        }

        Shape shape = ShapeOf(binding);
        Label("Type");
        if (ImGui::BeginCombo("##Shape", kShapeNames[static_cast<std::size_t>(shape)])) {
            for (std::size_t s = 0; s < kShapeNames.size(); ++s) {
                const Shape option = static_cast<Shape>(s);
                if (ImGui::Selectable(kShapeNames[s], option == shape) && option != shape) {
                    SetShape(binding, option, action.type);
                    m_part.clear();
                    shape = option;
                }
                ImGui::SetItemTooltip("%s", ShapeHelp(option));
            }
            ImGui::EndCombo();
        }
        // A binding shaped for more than its action can hold (InputActions::Impl::UpdateAction
        // combines them so): say what the action really gets, and offer the type that fits.
        // Unity avoids it by only offering matching composites; our Type list allows any shape.
        const char* lost = nullptr;
        InputActionType fits = action.type;
        if (shape == Shape::Vector2 && action.type == InputActionType::Button) {
            lost = "This action is a Button, so it only knows that one of these keys is held, not which direction.";
            fits = InputActionType::Vector2;
        }
        else if (shape == Shape::Vector2 && action.type == InputActionType::Axis) {
            lost = "This action is an Axis (one number), so it only gets Left and Right; Up and Down do nothing.";
            fits = InputActionType::Vector2;
        }
        else if (shape == Shape::Axis1D && action.type == InputActionType::Button) {
            lost = "This action is a Button, so it only knows that one of the two keys is held, not which one.";
            fits = InputActionType::Axis;
        }
        if (lost) {
            ImGui::PushTextWrapPos(0.0f);
            ImGui::TextColored(WarnColor(), "%s", lost);
            ImGui::PopTextWrapPos();
            const std::string fix = std::format("Make the action {}", ToString(fits));
            if (ImGui::SmallButton(fix.c_str())) {
                // The action is const here (it is read for the checks above); change it through
                // the asset. One edit, so one Ctrl+Z undoes it.
                m_asset.maps[static_cast<std::size_t>(m_map)].actions[static_cast<std::size_t>(m_action)].type = fits;
            }
            ImGui::SetItemTooltip("Changes the action's Type to %s, so it reads all of this binding. Scripts that read it with\n"
                                  "IsPressed still work; ReadVector2 / ReadValue then give the direction too.", ToString(fits));
        }

        switch (shape) {
        case Shape::Key:
            DrawKeyEditor("Key", binding.chord, binding.id, {});
            break;
        case Shape::Axis1D:
        case Shape::Vector2:
            for (InputBindingPart& part : binding.parts) {
                ImGui::PushID(part.name.c_str());
                DrawKeyEditor(part.name.c_str(), part.chord, binding.id, part.name);
                ImGui::PopID();
            }
            break;
        case Shape::Analog:
            Label("Control");
            EnumCombo("##Analog", binding.analog, kAnalogs);
            ImGui::SetItemTooltip("Sticks: -1 .. 1 per axis. Triggers: 0 .. 1. Mouse: pixels (or notches) this frame, never times deltaTime.");
            break;
        }

        Section("Processors", ExtraColor());
        DrawProcessors(binding.processors);

        ImGui::Spacing();
        ImGui::TextDisabled("Id %s: the player's rebinds are saved against it.", BindingIdToString(binding.id).c_str());

    }   // InputActionsPanel::DrawBindingProperties()

    void InputActionsPanel::DrawKeyEditor(const char* label, KeyChord& chord, std::uint64_t id, const std::string& part) {

        ImGui::PushID(label);
        ImGui::AlignTextToFramePadding();
        ImGui::TextUnformatted(label);
        ImGui::SameLine(kLabelWidth);

        if (m_listening && m_listenId == id && m_listenPart == part) {
            ImGui::TextColored(WarnColor(), "Press a key...");
            ImGui::SameLine();
            if (ImGui::SmallButton("Cancel")) InputRebind::Cancel();    // PollRebind sees Cancelled next frame
            ImGui::PopID();
            return;
        }

        // Every key, with a search box: for the keys Listen can't take (Escape, mouse buttons).
        const float listenWidth = ImGui::CalcTextSize("Listen").x + ImGui::GetStyle().FramePadding.x * 2.0f + ImGui::GetStyle().ItemSpacing.x;
        ImGui::SetNextItemWidth(std::max(80.0f, ImGui::GetContentRegionAvail().x - listenWidth));
        if (ImGui::BeginCombo("##Key", BindingKeyToString(chord).c_str(), ImGuiComboFlags_HeightLarge)) {
            if (ImGui::IsWindowAppearing()) { m_keyFilter[0] = '\0'; ImGui::SetKeyboardFocusHere(); }
            ImGui::SetNextItemWidth(-1.0f);
            ImGui::InputTextWithHint("##Search", "Search keys", m_keyFilter, sizeof(m_keyFilter));
            if (ImGui::Selectable("None", !chord.IsValid())) chord = KeyChord{};
            for (auto k = static_cast<std::size_t>(KeyCode::Unknown) + 1; k < static_cast<std::size_t>(KeyCode::Count); ++k) {
                const auto key = static_cast<KeyCode>(k);
                const char* name = KeyCodeToString(key);
                if (m_keyFilter[0] != '\0' && !Contains(name, m_keyFilter)) continue;
                if (ImGui::Selectable(name, chord.key == key)) {
                    chord.key = key;
                    // Modifiers only go with keyboard keys: "Ctrl+MouseLeft" can't be saved.
                    if (DeviceOf(key) != InputDevice::Keyboard || !IsChordKey(key)) chord.ctrl = chord.shift = chord.alt = false;
                }
            }
            ImGui::EndCombo();
        }
        ImGui::SameLine();
        if (ImGui::Button("Listen")) {
            // The window's own copy, so a binding that isn't saved yet can be listened for too.
            // No mouse: the next click on the window would bind itself.
            if (InputRebind::Start(id, part, false, &m_asset)) {
                m_listening  = true;
                m_listenId   = id;
                m_listenPart = part;
            }
        }
        ImGui::SetItemTooltip("Press the key, with Ctrl / Shift / Alt held for a chord. Esc cancels.\n"
                              "For Escape or a mouse button, pick it from the list instead.");

        // The modifiers of a keyboard chord ("Ctrl+K"), under the key.
        if (DeviceOf(chord.key) == InputDevice::Keyboard && IsChordKey(chord.key)) {
            ImGui::SetCursorPosX(kLabelWidth);     // under the key list (Label's SameLine(kLabelWidth))
            ImGui::Checkbox("Ctrl", &chord.ctrl);
            ImGui::SameLine();
            ImGui::Checkbox("Shift", &chord.shift);
            ImGui::SameLine();
            ImGui::Checkbox("Alt", &chord.alt);
        }

        // A bare modifier on one action and a chord with it on another (see ChordClash).
        if (const std::string clash = ChordClash(m_asset, chord, id, part); !clash.empty()) {
            ImGui::PushTextWrapPos(0.0f);
            ImGui::TextColored(WarnColor(), "%s", clash.c_str());
            ImGui::PopTextWrapPos();
        }
        ImGui::PopID();

    }   // InputActionsPanel::DrawKeyEditor()

    void InputActionsPanel::DrawProcessors(std::vector<InputProcessor>& processors) {

        int remove = -1;
        int moveUp = -1;
        const float fieldWidth = 58.0f;

        for (int i = 0; i < static_cast<int>(processors.size()); ++i) {
            InputProcessor& processor = processors[static_cast<std::size_t>(i)];
            ImGui::PushID(i);

            ProcessorKind kind = processor.kind;
            ImGui::SetNextItemWidth(92.0f);
            if (EnumCombo("##Kind", kind, kProcessors)) processor = DefaultProcessor(kind);
            ImGui::SetItemTooltip("%s", ProcessorHelp(processor.kind));
            ImGui::SameLine();

            // x and y mean something different per kind (InputActionTypes.h).
            switch (processor.kind) {
            case ProcessorKind::Invert: {
                bool x = processor.x != 0.0f;
                bool y = processor.y != 0.0f;
                if (ImGui::Checkbox("X", &x)) processor.x = x ? 1.0f : 0.0f;
                ImGui::SameLine();
                if (ImGui::Checkbox("Y", &y)) processor.y = y ? 1.0f : 0.0f;
                break;
            }
            case ProcessorKind::Scale:
                ImGui::SetNextItemWidth(fieldWidth);
                ImGui::DragFloat("X##Scale", &processor.x, 0.01f, -100.0f, 100.0f, "%.2f");
                ImGui::SameLine();
                ImGui::SetNextItemWidth(fieldWidth);
                ImGui::DragFloat("Y##Scale", &processor.y, 0.01f, -100.0f, 100.0f, "%.2f");
                break;
            case ProcessorKind::Clamp:
                ImGui::SetNextItemWidth(fieldWidth);
                ImGui::DragFloat("Min##Clamp", &processor.x, 0.01f, -100.0f, processor.y, "%.2f");
                ImGui::SameLine();
                ImGui::SetNextItemWidth(fieldWidth);
                ImGui::DragFloat("Max##Clamp", &processor.y, 0.01f, processor.x, 100.0f, "%.2f");
                break;
            case ProcessorKind::Normalize:
                ImGui::TextDisabled("(nothing to set)");
                break;
            case ProcessorKind::Deadzone:
                ImGui::SetNextItemWidth(fieldWidth);
                ImGui::DragFloat("Min##Deadzone", &processor.x, 0.005f, 0.0f, processor.y, "%.3f", ImGuiSliderFlags_AlwaysClamp);
                ImGui::SameLine();
                ImGui::SetNextItemWidth(fieldWidth);
                ImGui::DragFloat("Max##Deadzone", &processor.y, 0.005f, processor.x, 1.0f, "%.3f", ImGuiSliderFlags_AlwaysClamp);
                break;
            }

            // Order matters (a deadzone before or after a scale reads differently): up, and remove.
            ImGui::SameLine();
            ImGui::BeginDisabled(i == 0);
            if (ImGui::ArrowButton("##Up", ImGuiDir_Up)) moveUp = i;
            ImGui::EndDisabled();
            ImGui::SetItemTooltip("Run it earlier: processors run top to bottom.");
            ImGui::SameLine();
            if (ImGui::SmallButton("x")) remove = i;
            ImGui::SetItemTooltip("Remove");

            ImGui::PopID();
        }
        if (remove >= 0)     processors.erase(processors.begin() + remove);
        else if (moveUp > 0) std::swap(processors[static_cast<std::size_t>(moveUp)], processors[static_cast<std::size_t>(moveUp - 1)]);

        ImGui::SetNextItemWidth(160.0f);
        if (ImGui::BeginCombo("##AddProcessor", "Add Processor...")) {
            for (ProcessorKind kind : kProcessors) {
                if (ImGui::Selectable(ToString(kind))) processors.push_back(DefaultProcessor(kind));
                ImGui::SetItemTooltip("%s", ProcessorHelp(kind));
            }
            ImGui::EndCombo();
        }
        if (processors.empty()) {
            ImGui::SameLine();
            ImGui::TextDisabled("Changes this binding's value only.");
        }

    }   // InputActionsPanel::DrawProcessors()

    void InputActionsPanel::DrawLive(const InputActionMap& map, const InputAction& action) {

        Section("Live", LiveColor());

        // Only once the game knows it: FindById would log an error for an id that isn't saved
        // yet. By id, like a script's reference, so an unsaved rename still shows it live.
        const std::string livePath = InputActions::GetPathById(action.id);
        if (livePath.empty()) { ImGui::TextDisabled("Not in the game yet: Save Asset first."); return; }

        const std::string path = BindingIdToString(action.id);
        if (path != m_livePath) { m_livePath = path; m_livePerformed = 0; }
        const InputActionHandle handle = InputActions::FindById(action.id);
        if (InputActions::WasPerformedThisFrame(handle)) ++m_livePerformed;

        // The map's on / off is asked by the name the GAME has (it may not have this rename yet).
        const std::string liveMap = livePath.substr(0, livePath.find('/'));
        if (!InputActions::IsMapEnabled(liveMap)) ImGui::TextColored(WarnColor(), "Its map is off: it reads nothing.");
        const Math::vec2 value = InputActions::ReadVector2(handle);
        // "yes" lights up gold while the key is held, so a press is seen from across the window.
        const bool pressed = InputActions::IsPressed(handle);
        ImGui::TextUnformatted("Pressed:");
        ImGui::SameLine();
        if (pressed) ImGui::TextColored(LiveColor(), "yes");
        else         ImGui::TextDisabled("no ");
        ImGui::SameLine();
        ImGui::Text("  Value: (%.2f, %.2f)", static_cast<double>(value.x), static_cast<double>(value.y));
        ImGui::Text("Performed: %d time(s)%s", m_livePerformed, InputActions::IsInProgress(handle) ? "   (in progress)" : "");
        ImGui::SameLine();
        if (ImGui::SmallButton("Reset")) m_livePerformed = 0;
        if (action.type == InputActionType::Button && action.interaction.kind == InteractionKind::Hold)
            ImGui::ProgressBar(InputActions::GetTimeoutCompletionPercentage(handle), { -1.0f, 0.0f }, "Hold");
        ImGui::TextDisabled("The saved keys plus this PC's rebinds. Keys pressed anywhere count, also while editing.");

    }   // InputActionsPanel::DrawLive()

    // =========================================================================================== //
    //  Edits
    // =========================================================================================== //

    void InputActionsPanel::AddMap() {

        InputActionMap map;
        map.id   = NewUniqueId();      // made once, kept through every rename
        map.name = UniqueName(m_asset.maps, "New Map");
        m_asset.maps.push_back(std::move(map));
        Select(static_cast<int>(m_asset.maps.size()) - 1, -1, -1, {});

    }   // InputActionsPanel::AddMap()

    void InputActionsPanel::AddAction() {

        if (m_map < 0 || m_map >= static_cast<int>(m_asset.maps.size())) return;
        InputActionMap& map = m_asset.maps[static_cast<std::size_t>(m_map)];
        InputAction action;
        action.id   = NewUniqueId();   // what a script's InputActionReference will save
        action.name = UniqueName(map.actions, "New Action");
        map.actions.push_back(std::move(action));
        Select(m_map, static_cast<int>(map.actions.size()) - 1, -1, {});

    }   // InputActionsPanel::AddAction()

    void InputActionsPanel::DeleteSelection() {

        if (m_map < 0 || m_map >= static_cast<int>(m_asset.maps.size())) return;
        InputActionMap& map = m_asset.maps[static_cast<std::size_t>(m_map)];

        if (m_action >= 0 && m_action < static_cast<int>(map.actions.size())) {
            InputAction& action = map.actions[static_cast<std::size_t>(m_action)];
            if (m_binding >= 0 && m_binding < static_cast<int>(action.bindings.size())) {
                InputBinding& binding = action.bindings[static_cast<std::size_t>(m_binding)];
                if (!m_part.empty()) {
                    // A composite always has all its parts: Delete on one unbinds it instead.
                    for (InputBindingPart& part : binding.parts) if (part.name == m_part) part.chord = KeyChord{};
                    return;
                }
                action.bindings.erase(action.bindings.begin() + m_binding);
                Select(m_map, m_action, -1, {});
                return;
            }
            map.actions.erase(map.actions.begin() + m_action);
            Select(m_map, -1, -1, {});
            return;
        }
        m_asset.maps.erase(m_asset.maps.begin() + m_map);
        Select(std::max(0, m_map - 1), -1, -1, {});

    }   // InputActionsPanel::DeleteSelection()

    void InputActionsPanel::RequestDelete() {

        if (m_map < 0 || m_map >= static_cast<int>(m_asset.maps.size())) return;
        const InputActionMap& map = m_asset.maps[static_cast<std::size_t>(m_map)];
        const bool isAction  = m_action >= 0 && m_action < static_cast<int>(map.actions.size());
        const bool isBinding = isAction && m_binding >= 0 && m_binding < static_cast<int>(map.actions[static_cast<std::size_t>(m_action)].bindings.size());

        // One part of a composite is only unbound, not deleted: nothing to ask.
        if (isBinding && !m_part.empty()) { DeleteSelection(); return; }

        // The search reads the project's files: done here, once per Delete, never per frame.
        const std::filesystem::path projectRoot = std::filesystem::path(m_core.GetAssets().GetAssetRoot()).parent_path();
        m_deleteUsage = FindActionUsage(projectRoot, map, isAction ? m_action : -1, isBinding ? m_binding : -1,
                                        m_core.GetUserSettings().input.bindingOverrides);
        if (m_deleteUsage.Empty()) { DeleteSelection(); return; }     // nothing uses it

        const InputAction* action = isAction ? &map.actions[static_cast<std::size_t>(m_action)] : nullptr;
        m_deleteWhat = isBinding ? std::format("the {} binding of {}/{}", BindingLabel(action->bindings[static_cast<std::size_t>(m_binding)]), map.name, action->name)
                     : isAction  ? std::format("the action {}/{}", map.name, action->name)
                                 : std::format("the map {} and its {} action(s)", map.name, map.actions.size());
        m_deleteMap     = m_map;
        m_deleteAction  = isAction ? m_action : -1;
        m_deleteBinding = isBinding ? m_binding : -1;
        m_askDelete     = true;

    }   // InputActionsPanel::RequestDelete()

    void InputActionsPanel::DrawDeletePrompt() {

        // Opened outside the window's Begin / End, like the close prompt.
        if (m_askDelete) { ImGui::OpenPopup("Delete Input Action?"); m_askDelete = false; }

        ImGui::SetNextWindowPos(ImGui::GetMainViewport()->GetCenter(), ImGuiCond_Appearing, { 0.5f, 0.5f });
        ImGui::SetNextWindowSizeConstraints({ 420.0f, 0.0f }, { 900.0f, 640.0f });
        if (!ImGui::BeginPopupModal("Delete Input Action?", nullptr, ImGuiWindowFlags_AlwaysAutoResize)) return;

        ImGui::Text("Delete %s?", m_deleteWhat.c_str());
        ImGui::Separator();

        const ActionUsage& usage = m_deleteUsage;
        if (!usage.code.empty() || !usage.assets.empty()) {
            ImGui::TextColored(WarnColor(), "These use it and will stop working (they read it as never pressed):");
            // A scroll box, so a long list can't push the buttons off the screen.
            const float rows = static_cast<float>(std::min<std::size_t>(usage.code.size() + usage.assets.size(), 12));
            ImGui::BeginChild("Uses", { 820.0f, rows * ImGui::GetTextLineHeightWithSpacing() + 8.0f }, ImGuiChildFlags_Borders);
            for (const ActionUse& use : usage.assets) {
                ImGui::TextUnformatted(use.where.c_str());
                ImGui::SameLine();
                ImGui::TextDisabled("%s", use.text.c_str());
            }
            for (const ActionUse& use : usage.code) {
                ImGui::TextUnformatted(use.where.c_str());
                ImGui::SameLine();
                ImGui::TextDisabled("%s", use.text.c_str());
            }
            ImGui::EndChild();
            if (!usage.assets.empty())
                ImGui::TextDisabled("Scenes and prefabs are read from disk: save the open scene first to include its changes.");
        }
        if (usage.rebinds > 0)
            ImGui::TextColored(WarnColor(), "This PC's player has %d rebind(s) on it. They stop applying, but stay in UserSettings.json,\n"
                                           "unused, so they work again if the binding comes back (an undo, a branch switch).", static_cast<int>(usage.rebinds));
        ImGui::TextDisabled("Undo (Ctrl+Z) brings it back, with its id, until you close the window.");
        ImGui::Separator();

        if (ImGui::Button("Delete anyway", { 140.0f, 0.0f })) {
            // The selection may have moved since Delete was pressed: delete what was asked about.
            Select(m_deleteMap, m_deleteAction, m_deleteBinding, {});
            FixSelection();
            DeleteSelection();
            ImGui::CloseCurrentPopup();
        }
        ImGui::SameLine();
        if (ImGui::Button("Cancel", { 140.0f, 0.0f }) || ImGui::IsKeyPressed(ImGuiKey_Escape)) ImGui::CloseCurrentPopup();
        ImGui::EndPopup();

    }   // InputActionsPanel::DrawDeletePrompt()

    void InputActionsPanel::DuplicateSelection() {

        if (m_map < 0 || m_map >= static_cast<int>(m_asset.maps.size())) return;

        // A copy is inserted first and gets new ids after: NewUniqueId checks the whole asset,
        // copy included, so no two items can end up sharing an id (a rebind saved against one
        // binding would then move both; a script's reference would pick either action).
        const auto newIds = [this](InputAction& action) {
            action.id = NewUniqueId();
            for (InputBinding& binding : action.bindings) binding.id = NewUniqueId();
        };

        InputActionMap& map = m_asset.maps[static_cast<std::size_t>(m_map)];
        if (m_action >= 0 && m_action < static_cast<int>(map.actions.size())) {
            InputAction& action = map.actions[static_cast<std::size_t>(m_action)];
            if (m_binding >= 0 && m_binding < static_cast<int>(action.bindings.size())) {
                if (!m_part.empty()) return;    // one part of a composite can't stand alone
                const InputBinding copy = action.bindings[static_cast<std::size_t>(m_binding)];
                action.bindings.insert(action.bindings.begin() + m_binding + 1, copy);
                action.bindings[static_cast<std::size_t>(m_binding + 1)].id = NewUniqueId();
                Select(m_map, m_action, m_binding + 1, {});
                return;
            }
            InputAction copy = action;
            copy.name = UniqueName(map.actions, action.name);
            map.actions.insert(map.actions.begin() + m_action + 1, std::move(copy));
            newIds(map.actions[static_cast<std::size_t>(m_action + 1)]);
            Select(m_map, m_action + 1, -1, {});
            return;
        }
        InputActionMap copy = map;
        copy.name = UniqueName(m_asset.maps, map.name);
        m_asset.maps.insert(m_asset.maps.begin() + m_map + 1, std::move(copy));
        m_asset.maps[static_cast<std::size_t>(m_map + 1)].id = NewUniqueId();
        for (InputAction& action : m_asset.maps[static_cast<std::size_t>(m_map + 1)].actions) newIds(action);
        Select(m_map + 1, -1, -1, {});

    }   // InputActionsPanel::DuplicateSelection()

    void InputActionsPanel::PollRebind() {

        if (!m_listening || InputRebind::IsListening()) return;
        m_listening = false;

        if (InputRebind::GetState() != InputRebind::State::Done) {
            SetMessage("Listen cancelled: the key is unchanged.", false);
            return;
        }
        KeyChord* key = FindKey(m_listenId, m_listenPart);
        if (!key) return;   // the binding went away meanwhile (an undo, a delete)

        *key = InputRebind::GetResult();
        const std::string conflict = InputRebind::GetConflict();
        if (conflict.empty())
            SetMessage(std::format("Set to {}.", BindingKeyToString(*key)), false);
        else if (InputRebind::GetConflictBindingId() == m_listenId)
            // Another direction of the same composite (Up and Down both S): they cancel out.
            SetMessage(std::format("Set to {}, which {} uses too: the two directions cancel out, so neither works.", BindingKeyToString(*key), conflict), true);
        else
            SetMessage(std::format("Set to {}, which {} uses too: both will happen on that key.", BindingKeyToString(*key), conflict), true);

    }   // InputActionsPanel::PollRebind()

    // =========================================================================================== //
    //  Helpers
    // =========================================================================================== //

    bool InputActionsPanel::ShowBinding(const InputBinding& binding) const {

        if (m_scheme <= 0 || m_scheme > static_cast<int>(m_asset.schemes.size()) || binding.scheme.empty()) return true;
        return binding.scheme == m_asset.schemes[static_cast<std::size_t>(m_scheme - 1)].name;

    }   // InputActionsPanel::ShowBinding()

    std::uint64_t InputActionsPanel::NewUniqueId() const {

        // Maps, actions and bindings share one id space (InputActionIO checks them together).
        for (;;) {
            const std::uint64_t id = NewBindingId();
            bool used = false;
            for (const InputActionMap& map : m_asset.maps) {
                used = used || map.id == id;
                for (const InputAction& action : map.actions) {
                    used = used || action.id == id;
                    for (const InputBinding& binding : action.bindings)
                        used = used || binding.id == id;
                }
            }
            if (!used) return id;
        }

    }   // InputActionsPanel::NewUniqueId()

    KeyChord* InputActionsPanel::FindKey(std::uint64_t id, const std::string& part) {

        for (InputActionMap& map : m_asset.maps) {
            for (InputAction& action : map.actions) {
                for (InputBinding& binding : action.bindings) {
                    if (binding.id != id) continue;
                    if (part.empty()) return binding.composite == CompositeKind::None && binding.analog == AnalogSource::None ? &binding.chord : nullptr;
                    for (InputBindingPart& p : binding.parts) if (p.name == part) return &p.chord;
                    return nullptr;
                }
            }
        }
        return nullptr;

    }   // InputActionsPanel::FindKey()

    void InputActionsPanel::Select(int map, int action, int binding, std::string part) {

        m_map     = map;
        m_action  = action;
        m_binding = binding;
        m_part    = std::move(part);

    }   // InputActionsPanel::Select()

    void InputActionsPanel::FixSelection() {

        const int maps = static_cast<int>(m_asset.maps.size());
        if (m_map >= maps) m_map = std::max(0, maps - 1);
        if (maps == 0) { Select(0, -1, -1, {}); return; }

        const InputActionMap& map = m_asset.maps[static_cast<std::size_t>(m_map)];
        if (m_action >= static_cast<int>(map.actions.size())) { Select(m_map, -1, -1, {}); return; }
        if (m_action < 0) { m_binding = -1; m_part.clear(); return; }

        const InputAction& action = map.actions[static_cast<std::size_t>(m_action)];
        if (m_binding >= static_cast<int>(action.bindings.size())) { Select(m_map, m_action, -1, {}); return; }
        if (m_binding < 0) { m_part.clear(); return; }

        const InputBinding& binding = action.bindings[static_cast<std::size_t>(m_binding)];
        if (std::none_of(binding.parts.begin(), binding.parts.end(), [&](const InputBindingPart& p) { return p.name == m_part; })) m_part.clear();

    }   // InputActionsPanel::FixSelection()

}   // NAMESPACE CRUCIBLE
