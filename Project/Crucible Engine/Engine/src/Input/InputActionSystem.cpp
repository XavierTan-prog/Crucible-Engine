/*************************************************************************
* \file:         InputActionSystem.cpp
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.1
* \brief
*                Crucible::InputActions: loads the asset, then once per
*                frame turns Input's snapshot into every action's state.
*
* \details
*                Per action, per frame (Impl::UpdateAction):
*                  1. each binding gives "down" and a value: a key, a
*                     composite's keys, or an analog control; processors
*                     then change the value;
*                  2. the bindings are combined: down if any is down, the
*                     values summed (keys and sticks kept within 1, mouse
*                     movement left as pixels);
*                  3. a Button held since its map came on stays up until
*                     released (needsRelease);
*                  4. the interaction (Hold, Tap, MultiTap) decides
*                     "performed".
*
*                Modifier rule: a plain key ignores Ctrl / Shift / Alt, so
*                Shift+W still walks; a chord needs its modifiers; and when
*                two enabled bindings share a key, the one with more
*                modifiers held wins (Ctrl+Z beats Z), as Unity's shortcut
*                rule does.
*
*                Rebinds: the player's overrides (UserSettings) are put over
*                a COPY of the team's asset whenever either changes
*                (ApplyOverrides), and the frame only ever reads that copy.
*
* \history
*    -v1.0       first version
*    -v1.1       12 December 2026: FindById (slots re-pointed by id), map
*                on / off kept by map id, unmatched rebinds parked not erased
*
**************************************************************************/
#include "Input/InputActionSystem.h"

// STL
#include <algorithm>
#include <cmath>
#include <utility>

// Crucible engine
#include "Diagnostics/Logger.h"
#include "Input/InputActionInternal.h"
#include "Input/InputActionIO.h"
#include "Input/InputRebind.h"
#include "Input/InputSystem.h"

namespace Crucible {

    namespace {

        // The single instance whose Impl the static queries read (same single-instance design
        // as Input). Set by Init, cleared by Shutdown.
        InputActions* s_instance = nullptr;

        // How far an analog control must be pushed to count as "pressed": Unity's
        // defaultButtonPressPoint. A key is either 0 or 1, so it only matters for sticks,
        // triggers and value actions.
        constexpr float kPressPoint = 0.5f;

        // Modifier bits, so a chord's modifiers compare as one small number.
        constexpr std::uint8_t kCtrl  = 1;
        constexpr std::uint8_t kShift = 2;
        constexpr std::uint8_t kAlt   = 4;

        std::uint8_t ModsOf(const KeyChord& chord) {
            return static_cast<std::uint8_t>((chord.ctrl ? kCtrl : 0) | (chord.shift ? kShift : 0) | (chord.alt ? kAlt : 0));
        }

        // The modifiers held right now, either side.
        std::uint8_t HeldMods() {
            std::uint8_t held = 0;
            if (Input::IsDown(KeyCode::LeftControl) || Input::IsDown(KeyCode::RightControl)) held |= kCtrl;
            if (Input::IsDown(KeyCode::LeftShift)   || Input::IsDown(KeyCode::RightShift))   held |= kShift;
            if (Input::IsDown(KeyCode::LeftAlt)     || Input::IsDown(KeyCode::RightAlt))     held |= kAlt;
            return held;
        }

        // Keys and sticks give at most 1; mouse movement and scroll give whatever the mouse did,
        // and clamping those would cap how fast the camera can turn.
        bool IsBounded(AnalogSource source) {
            return source != AnalogSource::MouseDelta && source != AnalogSource::MouseScroll;
        }

        Math::vec2 AnalogValue(AnalogSource source) {
            switch (source) {
            case AnalogSource::MouseDelta:   return Input::GetMouseDelta();
            case AnalogSource::MouseScroll:  return Input::GetMouseScroll();
            case AnalogSource::LeftStick:    return Input::GetGamepadLeftStick();
            case AnalogSource::RightStick:   return Input::GetGamepadRightStick();
            case AnalogSource::LeftTrigger:  return Math::vec2(Input::GetGamepadLeftTrigger(), 0.0f);
            case AnalogSource::RightTrigger: return Math::vec2(Input::GetGamepadRightTrigger(), 0.0f);
            case AnalogSource::None:         break;
            }
            return Math::vec2(0.0f);
        }

        // max(min()) rather than std::clamp: clamp is undefined when someone types the limits the
        // wrong way round in the editor, and in Debug it asserts mid-Play.
        float SafeClamp(float value, float low, float high) {
            return std::max(low, std::min(value, high));
        }

        // A value made `length` long in the same direction (zero stays zero).
        Math::vec2 WithLength(const Math::vec2& value, float length) {
            const float current = glm::length(value);
            return current > 1.0e-6f ? value * (length / current) : Math::vec2(0.0f);
        }

        // The binding's processors, in order. `axis`: the action is an Axis, so only x matters
        // and the "length" of a value is |x|.
        Math::vec2 ApplyProcessors(Math::vec2 value, const std::vector<InputProcessor>& processors, bool axis) {
            for (const InputProcessor& p : processors) {
                const float magnitude = axis ? std::abs(value.x) : glm::length(value);
                switch (p.kind) {
                case ProcessorKind::Invert:
                    if (p.x != 0.0f) value.x = -value.x;
                    if (p.y != 0.0f) value.y = -value.y;
                    break;
                case ProcessorKind::Scale:
                    value.x *= p.x;
                    value.y *= p.y;
                    break;
                case ProcessorKind::Clamp:
                    if (axis) value.x = SafeClamp(value.x, p.x, p.y);
                    else if (magnitude > 0.0f) value = WithLength(value, SafeClamp(magnitude, p.x, p.y));
                    break;
                case ProcessorKind::Normalize:
                    if (axis) value.x = value.x > 0.0f ? 1.0f : value.x < 0.0f ? -1.0f : 0.0f;
                    else      value = WithLength(value, 1.0f);
                    break;
                case ProcessorKind::Deadzone: {
                    // Below min reads 0, above max reads full, and between is stretched to 0..1, so
                    // the first movement past the dead zone is small rather than a jump.
                    const float range  = p.y - p.x;
                    const float scaled = magnitude <= p.x ? 0.0f
                                       : (magnitude >= p.y || range <= 0.0f) ? 1.0f
                                       : (magnitude - p.x) / range;
                    if (axis) value.x = value.x < 0.0f ? -scaled : scaled;
                    else      value   = WithLength(value, scaled);
                    break;
                }
                }
            }
            return value;
        }

        // The key of binding `id` (a plain binding) or of its part `part` (a composite), in
        // `asset`; null if there is no such key: no such id, a stick or mouse-movement
        // binding, or a part the composite doesn't have. `rebindable` gets its action's flag.
        const KeyChord* FindKey(const InputActionAsset& asset, std::uint64_t id, std::string_view part, bool* rebindable) {
            for (const InputActionMap& map : asset.maps)
                for (const InputAction& action : map.actions)
                    for (const InputBinding& binding : action.bindings) {
                        if (binding.id != id || binding.analog != AnalogSource::None) continue;
                        if (rebindable) *rebindable = action.rebindable;
                        if (binding.composite == CompositeKind::None) return part.empty() ? &binding.chord : nullptr;
                        for (const InputBindingPart& p : binding.parts)
                            if (p.name == part) return &p.chord;
                        return nullptr;
                    }
            return nullptr;
        }

        // "Player/Jump" -> ("Player", "Jump"). The first '/' splits: names cannot contain one.
        std::pair<std::string_view, std::string_view> SplitPath(std::string_view path) {
            const std::size_t slash = path.find('/');
            if (slash == std::string_view::npos) return { std::string_view{}, path };
            return { path.substr(0, slash), path.substr(slash + 1) };
        }

    }   // ANONYMOUS NAMESPACE

    // =========================================================================================== //
    //  Impl: building and evaluating
    // =========================================================================================== //

    void InputActions::Impl::ApplyOverrides(std::vector<std::string>* unused) {

        effective       = asset;
        parkedOverrides = 0;
        if (!settings || settings->bindingOverrides.empty()) return;

        // Walk every key the asset has and look its override up, rather than parsing each
        // override's id and searching for it: one pass, and whatever was never looked up is,
        // by definition, an override that fits nothing.
        std::unordered_set<std::string> used;
        const auto apply = [&](bool rebindable, std::uint64_t id, std::string_view part, KeyChord& chord) {
            const std::string key   = OverrideKey(id, part);
            const auto        found = settings->bindingOverrides.find(key);
            if (found == settings->bindingOverrides.end() || !rebindable) return;
            KeyChord parsed;
            if (!ParseBindingKey(found->second, parsed)) return;   // a typo in the file: unused
            chord = parsed;
            used.insert(key);
        };
        for (InputActionMap& map : effective.maps)
            for (InputAction& action : map.actions)
                for (InputBinding& binding : action.bindings) {
                    if (binding.analog != AnalogSource::None) continue;     // a stick has no key to rebind
                    if (binding.composite == CompositeKind::None) apply(action.rebindable, binding.id, {}, binding.chord);
                    else for (InputBindingPart& part : binding.parts) apply(action.rebindable, binding.id, part.name, part.chord);
                }

        // Whatever was never used is parked: counted, kept in the file (see parkedOverrides).
        for (const auto& [key, text] : settings->bindingOverrides) {
            if (used.contains(key)) continue;
            ++parkedOverrides;
            if (unused) unused->push_back(key);
        }

    }   // InputActions::Impl::ApplyOverrides()

    void InputActions::Impl::Rebuild(std::vector<std::string>* unused) {

        ApplyOverrides(unused);

        actions.clear();
        firstBinding.clear();
        chords.clear();
        std::size_t bindingCount = 0;

        for (std::size_t m = 0; m < effective.maps.size(); ++m) {
            const InputActionMap& map = effective.maps[m];
            // A map seen for the first time starts as the asset says; one seen before keeps its
            // state, so the editor saving during Play doesn't switch Player back on under a menu.
            mapEnabled.try_emplace(map.id, map.enabledOnStart);

            for (std::size_t a = 0; a < map.actions.size(); ++a) {
                const InputAction& action = map.actions[a];
                actions.push_back({ m, a });
                firstBinding.push_back(bindingCount);
                bindingCount += action.bindings.size();

                for (const InputBinding& binding : action.bindings) {
                    if (binding.analog != AnalogSource::None) continue;
                    if (binding.composite == CompositeKind::None) {
                        if (ModsOf(binding.chord) != 0) chords.push_back({ m, binding.chord.key, ModsOf(binding.chord) });
                    }
                    else {
                        for (const InputBindingPart& part : binding.parts)
                            if (ModsOf(part.chord) != 0) chords.push_back({ m, part.chord.key, ModsOf(part.chord) });
                    }
                }
            }
        }

        // Fresh states. Buttons start needing a release, so a key held while the asset changes
        // (or at startup) doesn't count as a new press.
        states.assign(actions.size(), InputActionState{});
        for (std::size_t i = 0; i < actions.size(); ++i) {
            const InputAction& action = effective.maps[actions[i].map].actions[actions[i].action];
            states[i].needsRelease = action.type == InputActionType::Button;
        }
        bindingActive.assign(bindingCount, false);

        // Point every handle at its action again: an id slot by id, so it follows a rename; a
        // name slot by name, so it finds whatever now has that name.
        for (std::size_t slot = 0; slot < slotPaths.size(); ++slot) {
            if (slotIds[slot] != 0) { slotAction[slot] = IndexOfId(slotIds[slot]); continue; }
            const auto [mapName, actionName] = SplitPath(slotPaths[slot]);
            slotAction[slot] = -1;
            for (std::size_t i = 0; i < actions.size(); ++i) {
                const InputActionMap& map = effective.maps[actions[i].map];
                if (map.name == mapName && map.actions[actions[i].action].name == actionName) { slotAction[slot] = static_cast<int>(i); break; }
            }
        }

    }   // InputActions::Impl::Rebuild()

    int InputActions::Impl::IndexOfId(std::uint64_t actionId) const {

        if (actionId == 0) return -1;      // 0 = "none": an unassigned reference
        for (std::size_t i = 0; i < actions.size(); ++i)
            if (effective.maps[actions[i].map].actions[actions[i].action].id == actionId) return static_cast<int>(i);
        return -1;

    }   // InputActions::Impl::IndexOfId()

    std::string InputActions::Impl::PathOf(std::size_t index) const {

        const InputActionMap& map = effective.maps[actions[index].map];
        return map.name + "/" + map.actions[actions[index].action].name;

    }   // InputActions::Impl::PathOf()

    bool InputActions::Impl::MapOn(std::size_t index) const {

        const InputActionMap& map = effective.maps[index];
        if (map.editorOnly && !inEditor) return false;      // the Debug keys never reach players
        const auto found = mapEnabled.find(map.id);
        return found != mapEnabled.end() ? found->second : map.enabledOnStart;

    }   // InputActions::Impl::MapOn()

    bool InputActions::Impl::ChordDown(const KeyChord& chord, std::uint8_t heldMods) const {

        if (chord.key == KeyCode::Unknown || !Input::IsDown(chord.key)) return false;

        // Its own modifiers must be held. EXTRA ones are fine: Shift+W still walks.
        const std::uint8_t mods = ModsOf(chord);
        if ((heldMods & mods) != mods) return false;

        // ...unless another enabled binding on the same key needs more of the held modifiers:
        // then that one wins, so Ctrl+Z doesn't also fire Z.
        for (const InputChordUse& use : chords) {
            if (use.key != chord.key || use.mods == mods || !MapOn(use.map)) continue;
            const bool moreSpecific = (use.mods & mods) == mods;        // a superset of ours
            const bool held         = (heldMods & use.mods) == use.mods;
            if (moreSpecific && held) return false;
        }
        return true;

    }   // InputActions::Impl::ChordDown()

    void InputActions::Impl::UpdateAction(std::size_t index, float dt, std::uint8_t heldMods) {

        const InputActionRef ref    = actions[index];
        const InputAction&   action = effective.maps[ref.map].actions[ref.action];
        InputActionState&    state  = states[index];

        // A switched-off map reads zero. Reset with no "released" edge (nothing happened in the
        // game, the map just stopped listening), and a Button must be released before it counts
        // again once the map is back on. The same while a rebind listens.
        if (suspended || !MapOn(ref.map)) {
            state = InputActionState{};
            state.needsRelease = action.type == InputActionType::Button;
            for (std::size_t b = 0; b < action.bindings.size(); ++b) bindingActive[firstBinding[index] + b] = false;
            return;
        }

        const bool axis = action.type == InputActionType::Axis;

        // 1. Each binding: down, and its value with its processors applied.
        bool       anyDown      = false;
        bool       bounded      = true;
        float      strongest    = 0.0f;       // a Button's value: its most-pushed binding
        Math::vec2 sum(0.0f);

        for (std::size_t b = 0; b < action.bindings.size(); ++b) {
            const InputBinding& binding = action.bindings[b];
            bool       down  = false;
            Math::vec2 value(0.0f);

            if (binding.composite != CompositeKind::None) {
                const auto partDown = [&](const char* name) {
                    for (const InputBindingPart& part : binding.parts)
                        if (part.name == name) return ChordDown(part.chord, heldMods);
                    return false;
                };
                if (binding.composite == CompositeKind::Axis1D) {
                    const bool negative = partDown("Negative"), positive = partDown("Positive");
                    value.x = (positive ? 1.0f : 0.0f) - (negative ? 1.0f : 0.0f);
                    down    = negative || positive;
                }
                else {
                    const bool up = partDown("Up"), dn = partDown("Down"), left = partDown("Left"), right = partDown("Right");
                    value = Math::vec2((right ? 1.0f : 0.0f) - (left ? 1.0f : 0.0f), (up ? 1.0f : 0.0f) - (dn ? 1.0f : 0.0f));
                    down  = up || dn || left || right;
                }
                value = ApplyProcessors(value, binding.processors, axis);
            }
            else if (binding.analog != AnalogSource::None) {
                value   = ApplyProcessors(AnalogValue(binding.analog), binding.processors, axis);
                down    = (axis ? std::abs(value.x) : glm::length(value)) >= kPressPoint;
                bounded = bounded && IsBounded(binding.analog);
            }
            else {
                down  = ChordDown(binding.chord, heldMods);
                value = ApplyProcessors(Math::vec2(down ? 1.0f : 0.0f, 0.0f), binding.processors, axis);
            }

            // Control scheme: whichever binding STARTED being used last decides it. Started, not
            // "is in use", so holding W while nudging the stick doesn't flicker between the two.
            const bool active = down || glm::dot(value, value) > 1.0e-8f;
            const std::size_t slot = firstBinding[index] + b;
            // A pad that clicks in a menu holds the left mouse button (Input::SetPointerButton): still the pad.
            const bool padClick = binding.chord.key == KeyCode::MouseLeft && Input::IsPointerButtonFromGamepad();
            if (active && !bindingActive[slot] && !binding.scheme.empty() && !padClick) currentScheme = binding.scheme;
            bindingActive[slot] = active;

            anyDown   = anyDown || down;
            sum      += value;
            strongest = std::max(strongest, axis ? std::abs(value.x) : glm::length(value));
        }

        // 2. Combine. Summing is what walking did before actions existed (keys plus stick), so
        // it feels the same; the length is cut back to 1 only when over it, so half a stick
        // still walks slowly.
        Math::vec2 value(0.0f);
        bool       down = false;
        switch (action.type) {
        case InputActionType::Button:
            value = Math::vec2(strongest, 0.0f);
            down  = anyDown;
            break;
        case InputActionType::Axis:
            value = Math::vec2(bounded ? SafeClamp(sum.x, -1.0f, 1.0f) : sum.x, 0.0f);
            down  = std::abs(value.x) >= kPressPoint;
            break;
        case InputActionType::Vector2:
            value = bounded && glm::dot(sum, sum) > 1.0f ? glm::normalize(sum) : sum;
            down  = glm::length(value) >= kPressPoint;
            break;
        }

        // 3. A Button that was held when its map came on stays up until everything is let go.
        if (state.needsRelease) {
            if (!anyDown) state.needsRelease = false;
            down  = false;
            value = Math::vec2(0.0f);
        }

        state.previousDown = state.down;
        state.down         = down;
        state.value        = value;
        state.performed    = false;

        // 4. The interaction. Only Buttons have one; a value action is "performed" when it
        // starts being pushed, like a Button with none.
        const bool pressed  = state.down && !state.previousDown;
        const bool released = !state.down && state.previousDown;
        const InputInteraction& rule = action.interaction;
        const InteractionKind kind = action.type == InputActionType::Button ? rule.kind : InteractionKind::None;

        switch (kind) {
        case InteractionKind::None:
            state.performed  = pressed;
            state.inProgress = false;
            break;

        case InteractionKind::Hold:
            if (pressed)         { state.heldTime = 0.0f; state.fired = false; state.inProgress = true; }
            else if (state.down) { state.heldTime += dt; }
            if (state.down && !state.fired && state.heldTime >= rule.duration) {
                state.performed = true;         // once per press, however long it is held after
                state.fired      = true;
                state.inProgress = false;
            }
            if (!state.down) { state.inProgress = false; state.fired = false; state.heldTime = 0.0f; }
            break;

        case InteractionKind::Tap:
            if (pressed) { state.heldTime = 0.0f; state.tooLong = false; state.inProgress = true; }
            else if (state.down) {
                state.heldTime += dt;
                if (state.heldTime > rule.duration) { state.tooLong = true; state.inProgress = false; }
            }
            if (released) { state.performed = !state.tooLong; state.inProgress = false; }
            break;

        case InteractionKind::MultiTap:
            if (pressed) { state.heldTime = 0.0f; state.tooLong = false; state.inProgress = true; }
            else if (state.down) {
                state.heldTime += dt;
                // Held too long: that is not a tap, so the count starts over.
                if (!state.tooLong && state.heldTime > rule.duration) { state.tooLong = true; state.taps = 0; state.inProgress = false; }
            }
            if (released) {
                if (!state.tooLong && ++state.taps >= rule.tapCount) {
                    state.performed  = true;
                    state.taps       = 0;
                    state.inProgress = false;
                }
                state.gapTime = 0.0f;
            }
            else if (!state.down && state.taps > 0) {
                // Waiting for the next tap; too long a gap and the count starts over.
                state.gapTime += dt;
                if (state.gapTime > rule.tapDelay) { state.taps = 0; state.inProgress = false; }
            }
            break;
        }

    }   // InputActions::Impl::UpdateAction()

    const InputActionState* InputActions::Impl::StateOf(const InputActionHandle& handle) const {

        if (!handle.IsValid() || handle.slot >= slotAction.size()) return nullptr;
        const int index = slotAction[handle.slot];
        return index < 0 ? nullptr : &states[static_cast<std::size_t>(index)];

    }   // InputActions::Impl::StateOf()

    const InputAction* InputActions::Impl::ActionOf(const InputActionHandle& handle) const {

        if (!handle.IsValid() || handle.slot >= slotAction.size()) return nullptr;
        const int index = slotAction[handle.slot];
        if (index < 0) return nullptr;
        const InputActionRef ref = actions[static_cast<std::size_t>(index)];
        return &effective.maps[ref.map].actions[ref.action];

    }   // InputActions::Impl::ActionOf()

    // =========================================================================================== //
    //  Lifecycle
    // =========================================================================================== //

    InputActions::InputActions() : m_impl(new Impl) {}

    InputActions::~InputActions() {
        if (s_instance == this) s_instance = nullptr;
        delete m_impl;
    }

    InputActions::Impl* InputActions::Current() {
        return s_instance ? s_instance->m_impl : nullptr;
    }

    bool InputActions::Init(const std::filesystem::path& assetFile, bool inEditor, InputSettings* settings) {

        m_impl->assetFile = assetFile;
        m_impl->inEditor  = inEditor;
        m_impl->settings  = settings;
        s_instance        = this;

        InputActionsResult result = LoadInputActions(assetFile);
        for (const std::string& warning : result.warnings) CRU_WARN("[InputActions] {}", warning);
        if (!result.ok) {
            // Not fatal: the engine and editor still start, and every Find says what is wrong.
            // The player's overrides are left alone: with no asset there is nothing to check
            // them against, and dropping them all would lose every rebind over a typo.
            CRU_ERROR("[InputActions] {} - no actions this run", result.error);
            m_impl->asset = InputActionAsset{};
            m_impl->Rebuild();
            return false;
        }

        m_impl->asset = std::move(result.asset);
        std::vector<std::string> unused;
        m_impl->Rebuild(&unused);

        // An override that fits no binding (the team deleted it or made its action not
        // rebindable, or the file was edited by hand) is PARKED: kept in UserSettings.json but
        // unused. Erasing it, as v1.0 did, lost the player's key for good, even when the team
        // only undid their change or switched branch. One line each, so a typo is still seen.
        for (const std::string& key : unused) {
            CRU_INFO("[InputActions] kept the rebind \"{}\" = \"{}\" unused: no rebindable key binding has that id now (or the text is not a key). Reset or Clear Rebinds drops it.",
                     key, settings->bindingOverrides[key]);
        }

        CRU_INFO("[InputActions] loaded {} maps, {} actions from '{}', {} rebind(s) ({} parked){}",
                 m_impl->asset.maps.size(), m_impl->actions.size(), assetFile.filename().string(),
                 settings ? settings->bindingOverrides.size() : 0, unused.size(),
                 inEditor ? " (editor: editor-only maps on)" : "");
        return true;

    }   // InputActions::Init()

    void InputActions::Update(float dt) {

        // A rebind waiting for a key gets this frame's keys first. Actions read zero while it
        // listens AND on the frame it finishes, so the key that was bound doesn't also act
        // (Buttons then wait for it to be released, as after a map comes back on).
        const bool wasListening = InputRebind::IsListening();
        UpdateInputRebind();
        m_impl->suspended = wasListening || InputRebind::IsListening();

        const std::uint8_t held = HeldMods();
        for (std::size_t i = 0; i < m_impl->actions.size(); ++i) m_impl->UpdateAction(i, dt, held);

    }   // InputActions::Update()

    void InputActions::Shutdown() {

        if (s_instance == this) s_instance = nullptr;
        // Keep the slots (nothing can ask any more), drop the rest. The settings are Core's and
        // stay with Core.
        m_impl->settings = nullptr;
        m_impl->asset    = InputActionAsset{};
        m_impl->Rebuild();

    }   // InputActions::Shutdown()

    // =========================================================================================== //
    //  Finding
    // =========================================================================================== //

    InputActionHandle InputActions::Find(std::string_view path) {

        Impl* impl = Current();
        if (!impl) { CRU_ERROR("[InputActions] Find(\"{}\") before the engine started its input actions", path); return {}; }

        const std::string key(path);
        if (const auto found = impl->slotByPath.find(key); found != impl->slotByPath.end()) {
            // Known name: the same slot, so two scripts finding "Player/Jump" share one.
            return impl->slotAction[found->second] >= 0 ? InputActionHandle{ found->second } : InputActionHandle{};
        }

        const auto [mapName, actionName] = SplitPath(path);
        for (std::size_t i = 0; i < impl->actions.size(); ++i) {
            const InputActionMap& map = impl->effective.maps[impl->actions[i].map];
            if (map.name != mapName || map.actions[impl->actions[i].action].name != actionName) continue;
            const auto slot = static_cast<std::uint32_t>(impl->slotPaths.size());
            impl->slotPaths.push_back(key);
            impl->slotIds.push_back(0);            // a name slot
            impl->slotAction.push_back(static_cast<int>(i));
            impl->slotByPath.emplace(key, slot);
            return InputActionHandle{ slot };
        }

        if (impl->reportedMissing.insert(key).second) {
            CRU_ERROR("[InputActions] no action \"{}\" in {} - names are \"Map/Action\" and case-sensitive",
                      path, impl->assetFile.filename().string());
        }
        return {};

    }   // InputActions::Find()

    InputActionHandle InputActions::FindById(std::uint64_t actionId) {

        Impl* impl = Current();
        if (!impl) { CRU_ERROR("[InputActions] FindById({}) before the engine started its input actions", BindingIdToString(actionId)); return {}; }
        if (actionId == 0) return {};      // an unassigned reference: the caller says which field

        if (const auto found = impl->slotById.find(actionId); found != impl->slotById.end())
            return impl->slotAction[found->second] >= 0 ? InputActionHandle{ found->second } : InputActionHandle{};

        const int index = impl->IndexOfId(actionId);
        if (index >= 0) {
            const auto slot = static_cast<std::uint32_t>(impl->slotPaths.size());
            impl->slotPaths.push_back(impl->PathOf(static_cast<std::size_t>(index)));
            impl->slotIds.push_back(actionId);     // an id slot: Rebuild re-points it by id
            impl->slotAction.push_back(index);
            impl->slotById.emplace(actionId, slot);
            return InputActionHandle{ slot };
        }

        if (impl->reportedMissingIds.insert(actionId).second) {
            CRU_ERROR("[InputActions] no action has the id {} in {} - it was deleted, or the asset was not saved since it got its ids",
                      BindingIdToString(actionId), impl->assetFile.filename().string());
        }
        return {};

    }   // InputActions::FindById()

    std::string InputActions::GetPathById(std::uint64_t actionId) {
        const Impl* impl = Current();
        const int index = impl ? impl->IndexOfId(actionId) : -1;
        return index >= 0 ? impl->PathOf(static_cast<std::size_t>(index)) : std::string{};
    }

    // =========================================================================================== //
    //  Reading
    // =========================================================================================== //

    bool InputActions::IsPressed(const InputActionHandle& action) {
        const Impl* impl = Current();
        const InputActionState* state = impl ? impl->StateOf(action) : nullptr;
        return state && state->down;
    }

    bool InputActions::WasPressedThisFrame(const InputActionHandle& action) {
        const Impl* impl = Current();
        const InputActionState* state = impl ? impl->StateOf(action) : nullptr;
        return state && state->down && !state->previousDown;
    }

    bool InputActions::WasReleasedThisFrame(const InputActionHandle& action) {
        const Impl* impl = Current();
        const InputActionState* state = impl ? impl->StateOf(action) : nullptr;
        return state && !state->down && state->previousDown;
    }

    bool InputActions::WasPerformedThisFrame(const InputActionHandle& action) {
        const Impl* impl = Current();
        const InputActionState* state = impl ? impl->StateOf(action) : nullptr;
        return state && state->performed;
    }

    bool InputActions::IsInProgress(const InputActionHandle& action) {
        const Impl* impl = Current();
        const InputActionState* state = impl ? impl->StateOf(action) : nullptr;
        return state && state->inProgress;
    }

    float InputActions::GetTimeoutCompletionPercentage(const InputActionHandle& action) {

        const Impl* impl = Current();
        const InputActionState* state = impl ? impl->StateOf(action) : nullptr;
        const InputAction* data = impl ? impl->ActionOf(action) : nullptr;
        if (!state || !data || data->type != InputActionType::Button || data->interaction.kind != InteractionKind::Hold) return 0.0f;
        if (state->fired) return 1.0f;
        if (!state->down) return 0.0f;
        return data->interaction.duration <= 0.0f ? 1.0f : std::min(1.0f, state->heldTime / data->interaction.duration);

    }   // InputActions::GetTimeoutCompletionPercentage()

    float InputActions::ReadValue(const InputActionHandle& action) {

        const Impl* impl = Current();
        const InputActionState* state = impl ? impl->StateOf(action) : nullptr;
        const InputAction* data = impl ? impl->ActionOf(action) : nullptr;
        if (!state || !data) return 0.0f;
        return data->type == InputActionType::Vector2 ? glm::length(state->value) : state->value.x;

    }   // InputActions::ReadValue()

    Math::vec2 InputActions::ReadVector2(const InputActionHandle& action) {
        const Impl* impl = Current();
        const InputActionState* state = impl ? impl->StateOf(action) : nullptr;
        return state ? state->value : Math::vec2(0.0f);
    }

    std::string InputActions::GetBindingDisplayString(const InputActionHandle& action, std::string_view scheme) {

        const Impl* impl = Current();
        const InputAction* data = impl ? impl->ActionOf(action) : nullptr;
        if (!data) return {};
        std::string text;
        for (const InputBinding& binding : data->bindings) {
            if (!scheme.empty() && binding.scheme != scheme) continue;
            if (!text.empty()) text += " / ";
            text += BindingDisplayString(binding);
        }
        return text;

    }   // InputActions::GetBindingDisplayString()

    std::string InputActions::GetPath(const InputActionHandle& action) {
        const Impl* impl = Current();
        if (!impl || !action.IsValid() || action.slot >= impl->slotPaths.size()) return {};
        // The name now, so a reference's path follows a rename; the found name while missing.
        const int index = impl->slotAction[action.slot];
        return index >= 0 ? impl->PathOf(static_cast<std::size_t>(index)) : impl->slotPaths[action.slot];
    }

    // =========================================================================================== //
    //  Maps and schemes
    // =========================================================================================== //

    bool InputActions::SetMapEnabled(std::string_view map, bool enabled) {

        Impl* impl = Current();
        if (!impl) return false;

        for (std::size_t m = 0; m < impl->effective.maps.size(); ++m) {
            const InputActionMap& data = impl->effective.maps[m];
            if (data.name != map) continue;

            if (data.editorOnly && !impl->inEditor && enabled) {
                if (!impl->warnedEditorOnly) CRU_WARN("[InputActions] map \"{}\" is editor-only - it stays off in the game", data.name);
                impl->warnedEditorOnly = true;
                return false;
            }
            impl->mapEnabled[data.id] = enabled;

            // Switching off takes effect at once, not next frame: a script that closes the game
            // behind a menu this frame must not have a later script still see "Fire" pressed.
            if (!enabled) {
                for (std::size_t i = 0; i < impl->actions.size(); ++i) {
                    if (impl->actions[i].map != m) continue;
                    impl->states[i] = InputActionState{};
                    impl->states[i].needsRelease = data.actions[impl->actions[i].action].type == InputActionType::Button;
                }
            }
            return true;
        }
        return false;

    }   // InputActions::SetMapEnabled()

    bool InputActions::IsMapEnabled(std::string_view map) {

        const Impl* impl = Current();
        if (!impl) return false;
        for (std::size_t m = 0; m < impl->effective.maps.size(); ++m)
            if (impl->effective.maps[m].name == map) return impl->MapOn(m);
        return false;

    }   // InputActions::IsMapEnabled()

    std::string InputActions::GetCurrentControlScheme() {
        const Impl* impl = Current();
        return impl ? impl->currentScheme : std::string{};
    }

    // =========================================================================================== //
    //  The asset
    // =========================================================================================== //

    const InputActionAsset* InputActions::GetAsset() {
        const Impl* impl = Current();
        return impl ? &impl->asset : nullptr;
    }

    void InputActions::SetAsset(const InputActionAsset& asset) {

        Impl* impl = Current();
        if (!impl) return;
        impl->asset = asset;
        impl->Rebuild();    // the overrides go back on top; one that no longer fits is just not used

    }   // InputActions::SetAsset()

    // =========================================================================================== //
    //  The player's rebinds
    // =========================================================================================== //

    KeyChord InputActions::GetBindingKey(std::uint64_t bindingId, std::string_view part) {
        const Impl* impl = Current();
        const KeyChord* chord = impl ? FindKey(impl->effective, bindingId, part, nullptr) : nullptr;
        return chord ? *chord : KeyChord{};
    }

    bool InputActions::SetBindingOverride(std::uint64_t bindingId, std::string_view part, const KeyChord& chord) {

        Impl* impl = Current();
        if (!impl || !impl->settings) return false;

        bool rebindable = false;
        const KeyChord* teamKey = FindKey(impl->asset, bindingId, part, &rebindable);
        if (!teamKey || !rebindable) return false;

        // Only a chord the file can give back: "Ctrl+LeftShift" would be dropped at the next
        // launch, so it is refused now, while the menu can still say so.
        const std::string text = BindingKeyToString(chord);
        KeyChord readBack;
        if (!ParseBindingKey(text, readBack) || readBack != chord) return false;

        // The team's own key is no override: removing it keeps the file to real changes, and
        // this binding then follows the team if they ever change its default.
        const std::string key = OverrideKey(bindingId, part);
        if (chord == *teamKey) impl->settings->bindingOverrides.erase(key);
        else                   impl->settings->bindingOverrides[key] = text;

        impl->Rebuild();
        return true;

    }   // InputActions::SetBindingOverride()

    bool InputActions::RemoveBindingOverride(std::uint64_t bindingId, std::string_view part) {

        Impl* impl = Current();
        if (!impl || !impl->settings || impl->settings->bindingOverrides.erase(OverrideKey(bindingId, part)) == 0) return false;
        impl->Rebuild();
        return true;

    }   // InputActions::RemoveBindingOverride()

    void InputActions::RemoveAllBindingOverrides() {

        Impl* impl = Current();
        if (!impl || !impl->settings) return;
        impl->settings->bindingOverrides.clear();
        impl->Rebuild();

    }   // InputActions::RemoveAllBindingOverrides()

    bool InputActions::HasBindingOverride(std::uint64_t bindingId, std::string_view part) {
        const Impl* impl = Current();
        return impl && impl->settings && impl->settings->bindingOverrides.contains(OverrideKey(bindingId, part));
    }

    std::size_t InputActions::GetParkedBindingOverrideCount() {
        const Impl* impl = Current();
        return impl ? impl->parkedOverrides : 0;
    }

}   // NAMESPACE CRUCIBLE
