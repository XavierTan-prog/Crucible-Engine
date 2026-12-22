#include "Animation/AnimatorDocument.h"
#include "Resources/AnimatorControllerIO.h"
#include <rapidjson/document.h>
#include <rapidjson/prettywriter.h>
#include <rapidjson/stringbuffer.h>
#include <algorithm>
#include <charconv>
#include <cmath>
#include <cstdio>
#include <stdexcept>

namespace Crucible {
    namespace {
        bool ValidPoint(AnimatorGraphPoint p) {
            return std::isfinite(p.x) && std::isfinite(p.y) && std::abs(p.x) <= 1e6f && std::abs(p.y) <= 1e6f;
        }
        std::string UniqueName(const AnimatorController& c) {
            for (size_t index = 1; ; ++index) {
                auto name = "State " + std::to_string(index);
                if (std::none_of(c.states.begin(), c.states.end(), [&](const auto& s) { return s.name == name; })) return name;
            }
        }
        // A default layout for `count` states: rows of three.
        std::vector<AnimatorGraphPoint> GridLayout(size_t count) {
            std::vector<AnimatorGraphPoint> positions;
            for (size_t i = 0; i < count; ++i) positions.push_back({float(i % 3) * 280, float(i / 3) * 150});
            return positions;
        }
        // Every state machine of the controller: the base's, then each layer's.
        template<class F> void ForEachMachine(AnimatorController& c, F&& f) {
            f(c);
            for (auto& layer : c.layers) f(layer.machine);
        }
    }
    bool AnimatorDocument::SameRuntime(const AnimatorController& a, const AnimatorController& b) {
        return SameAnimatorControllerDefinition(a, b);
    }
    bool AnimatorDocument::Same(const Snapshot& a, const Snapshot& b) {
        const auto sameEvents = [&] {
            if (a.events.size() != b.events.size()) return false;
            for (size_t i = 0; i < a.events.size(); ++i)
                if (a.events[i].first != b.events[i].first || !SameAnimationEvents(a.events[i].second, b.events[i].second)) return false;
            return true;
        };
        return SameRuntime(a.controller, b.controller) && a.positions == b.positions &&
            a.anyState == b.anyState && a.previewModel == b.previewModel && a.layers == b.layers && sameEvents();
    }
    namespace {
        template<class S> auto* FindEvents(S& snapshot, uint64_t model) {
            for (auto& entry : snapshot.events) if (entry.first == model) return &entry.second;
            return static_cast<decltype(&snapshot.events.front().second)>(nullptr);
        }
    }
    AnimationEventLibrary* AnimatorDocument::Events(uint64_t model) { return FindEvents(m_data, model); }
    const AnimationEventLibrary* AnimatorDocument::Events(uint64_t model) const { return FindEvents(m_data, model); }
    const AnimationEventLibrary* AnimatorDocument::SavedEvents(uint64_t model) const { return FindEvents(m_saved, model); }
    void AnimatorDocument::AdoptEvents(uint64_t model, const AnimationEventLibrary& events) {
        // Into every snapshot (the open edit's start and the undo history too), so adopting is never
        // something to undo and never makes the document unsaved.
        const auto adopt = [&](Snapshot& s) { if (!FindEvents(s, model)) s.events.emplace_back(model, events); };
        adopt(m_data); adopt(m_saved);
        if (m_before) adopt(*m_before);
        for (auto& s : m_undo) adopt(s);
        for (auto& s : m_redo) adopt(s);
    }
    std::vector<uint64_t> AnimatorDocument::ChangedEvents() const {
        std::vector<uint64_t> changed;
        for (const auto& [model, events] : m_data.events) {
            const auto* saved = FindEvents(m_saved, model);
            if (!saved || !SameAnimationEvents(*saved, events)) changed.push_back(model);
        }
        return changed;
    }
    void AnimatorDocument::KeepEventsUnsaved(uint64_t model, const AnimationEventLibrary& saved) {
        if (auto* events = FindEvents(m_saved, model)) *events = saved;
    }
    void AnimatorDocument::New() {
        m_data = {};
        m_data.controller.states.push_back({"State 1"});
        m_data.positions.push_back({0, 0});
        m_saved = m_data; m_undo.clear(); m_redo.clear(); m_before.reset(); m_layer = -1;
        m_generatedBy.clear();
    }
    bool AnimatorDocument::Load(const std::string& json, std::string& error) {
        auto decoded = DecodeAnimatorController({reinterpret_cast<const unsigned char*>(json.data()), json.size()});
        if (!decoded.ok) { error = decoded.error; return false; }
        Snapshot data;
        data.controller = std::move(decoded.controller);
        data.positions = GridLayout(data.controller.states.size());
        for (const auto& layer : data.controller.layers) data.layers.push_back({GridLayout(layer.machine.states.size())});
        rapidjson::Document doc; doc.Parse(json.data(), json.size());
        try {
            if (doc.HasMember("editor")) {
                const auto& e = doc["editor"];
                if (!e.IsObject() || !e.HasMember("version") || !e["version"].IsUint() || e["version"].GetUint() != 1)
                    throw std::runtime_error("Unsupported Animator editor metadata version");
                const auto point = [](const rapidjson::Value& v) {
                    if (!v.IsArray() || v.Size() != 2 || !v[0].IsNumber() || !v[1].IsNumber())
                        throw std::runtime_error("Invalid graph position");
                    const double x = v[0].GetDouble(), y = v[1].GetDouble();
                    if (!std::isfinite(x) || !std::isfinite(y) || std::abs(x) > 1e6 || std::abs(y) > 1e6)
                        throw std::runtime_error("Graph position exceeds finite +/-1,000,000 range");
                    return AnimatorGraphPoint{float(x), float(y)};
                };
                if (e.HasMember("positions")) {
                    const auto& positions = e["positions"];
                    if (!positions.IsArray() || positions.Size() != data.positions.size()) throw std::runtime_error("Graph position count must match states");
                    for (size_t i = 0; i < data.positions.size(); ++i) data.positions[i] = point(positions[static_cast<rapidjson::SizeType>(i)]);
                }
                if (e.HasMember("anyState")) data.anyState = point(e["anyState"]);
                if (e.HasMember("layers")) {   // the layers' layouts (step 6), one per layer
                    const auto& layers = e["layers"];
                    if (!layers.IsArray() || layers.Size() != data.layers.size()) throw std::runtime_error("Layer layout count must match layers");
                    for (size_t l = 0; l < data.layers.size(); ++l) {
                        const auto& layout = layers[static_cast<rapidjson::SizeType>(l)];
                        if (!layout.IsObject()) throw std::runtime_error("Invalid layer layout");
                        auto& target = data.layers[l];
                        if (layout.HasMember("positions")) {
                            const auto& positions = layout["positions"];
                            if (!positions.IsArray() || positions.Size() != target.positions.size())
                                throw std::runtime_error("A layer's graph position count must match its states");
                            for (size_t i = 0; i < target.positions.size(); ++i) target.positions[i] = point(positions[static_cast<rapidjson::SizeType>(i)]);
                        }
                        if (layout.HasMember("anyState")) target.anyState = point(layout["anyState"]);
                    }
                }
                if (e.HasMember("previewModel")) {
                    const auto& id = e["previewModel"];
                    if (!id.IsString()) throw std::runtime_error("Preview model GUID must be hexadecimal text");
                    auto end = id.GetString() + id.GetStringLength();
                    auto result = std::from_chars(id.GetString(), end, data.previewModel, 16);
                    if (result.ec != std::errc{} || result.ptr != end) throw std::runtime_error("Invalid preview model GUID");
                }
            }
        } catch (const std::exception& e) { error = e.what(); return false; }
        m_data = std::move(data); MarkSaved(); m_undo.clear(); m_redo.clear(); m_before.reset(); error.clear(); m_layer = -1;
        // A file a tool wrote says so (Tools/make_controllers.py: "generatedBy"); one the panel has saved has its
        // layout ("editor") and is the user's, whatever else it says.
        m_generatedBy.clear();
        if (doc.IsObject() && !doc.HasMember("editor") && doc.HasMember("generatedBy") && doc["generatedBy"].IsString())
            m_generatedBy.assign(doc["generatedBy"].GetString(), doc["generatedBy"].GetStringLength());
        return true;
    }
    bool AnimatorDocument::Serialize(std::string& json, std::string& error, std::optional<uint64_t> sourceModel) const {
        try {
            if (m_data.positions.size() != m_data.controller.states.size() || !ValidPoint(m_data.anyState) ||
                std::any_of(m_data.positions.begin(), m_data.positions.end(), [](auto p) { return !ValidPoint(p); }))
                throw std::runtime_error("Invalid graph positions");
            if (m_data.layers.size() != m_data.controller.layers.size()) throw std::runtime_error("Invalid layer layouts");
            for (size_t l = 0; l < m_data.layers.size(); ++l) {
                const auto& layout = m_data.layers[l];
                if (layout.positions.size() != m_data.controller.layers[l].machine.states.size() || !ValidPoint(layout.anyState) ||
                    std::any_of(layout.positions.begin(), layout.positions.end(), [](auto p) { return !ValidPoint(p); }))
                    throw std::runtime_error("Invalid graph positions in layer '" + m_data.controller.layers[l].name + "'");
            }
            const auto runtime = EncodeAnimatorController(m_data.controller);
            rapidjson::Document doc; doc.Parse(runtime.data(), runtime.size());
            auto& allocator = doc.GetAllocator();
            rapidjson::Value editor(rapidjson::kObjectType), positions(rapidjson::kArrayType);
            const auto point = [&](AnimatorGraphPoint p) {
                rapidjson::Value value(rapidjson::kArrayType);
                value.PushBack(p.x, allocator).PushBack(p.y, allocator); return value;
            };
            for (auto p : m_data.positions) positions.PushBack(point(p), allocator);
            editor.AddMember("version", 1, allocator);
            editor.AddMember("positions", positions, allocator);
            editor.AddMember("anyState", point(m_data.anyState), allocator);
            char guid[17]; std::snprintf(guid, sizeof(guid), "%016llX", static_cast<unsigned long long>(sourceModel.value_or(m_data.previewModel)));
            editor.AddMember("previewModel", rapidjson::Value(guid, allocator), allocator);
            if (!m_data.layers.empty()) {   // written only with layers, so other files stay as before
                rapidjson::Value layers(rapidjson::kArrayType);
                for (const auto& layout : m_data.layers) {
                    rapidjson::Value entry(rapidjson::kObjectType), points(rapidjson::kArrayType);
                    for (auto p : layout.positions) points.PushBack(point(p), allocator);
                    entry.AddMember("positions", points, allocator);
                    entry.AddMember("anyState", point(layout.anyState), allocator);
                    layers.PushBack(entry, allocator);
                }
                editor.AddMember("layers", layers, allocator);
            }
            doc.AddMember("editor", editor, allocator);
            rapidjson::StringBuffer buffer; rapidjson::PrettyWriter<rapidjson::StringBuffer> writer(buffer); doc.Accept(writer);
            if (buffer.GetSize() > MaxAnimatorControllerBytes) throw std::runtime_error("Controller plus layout exceeds 4 MiB");
            json.assign(buffer.GetString(), buffer.GetSize()); error.clear(); return true;
        } catch (const std::exception& e) { error = e.what(); return false; }
    }
    void AnimatorDocument::MarkSaved(std::optional<uint64_t> sourceModel) {
        EndEdit();
        // Remember automatically inferred context only after a successful write,
        // without adding a separate undo step or dirtying the draft on selection.
        if (sourceModel) {
            m_generatedBy.clear();   // the controller's file was written by the panel: no longer the tool's
            m_data.previewModel = *sourceModel;
            if (m_before) m_before->previewModel = *sourceModel;
        }
        m_saved = m_data;
    }
    void AnimatorDocument::DiscardChanges() {
        m_data = m_saved;
        m_before.reset(); m_undo.clear(); m_redo.clear();
        SelectLayer(m_layer);
    }
    bool AnimatorDocument::Dirty() const { return !Same(m_data, m_saved); }
    bool AnimatorDocument::ControllerDirty() const {
        return !(SameRuntime(m_data.controller, m_saved.controller) && m_data.positions == m_saved.positions &&
                 m_data.anyState == m_saved.anyState && m_data.previewModel == m_saved.previewModel && m_data.layers == m_saved.layers);
    }
    bool AnimatorDocument::RuntimeMatchesSaved() const { return SameRuntime(m_data.controller, m_saved.controller); }
    void AnimatorDocument::BeginEdit() { if (!m_before) m_before = m_data; }
    void AnimatorDocument::EndEdit(bool keepOpen) {
        if (keepOpen || !m_before) return;
        SyncLayers();
        if (!Same(*m_before, m_data)) {
            if (m_undo.size() == 20) m_undo.erase(m_undo.begin());
            m_undo.push_back(std::move(*m_before)); m_redo.clear();
            m_before = m_data;
        }
    }
    bool AnimatorDocument::CanUndo() const { return !m_undo.empty() || (m_before && !Same(*m_before, m_data)); }
    void AnimatorDocument::Undo() {
        EndEdit(); if (m_undo.empty()) return;
        m_redo.push_back(std::move(m_data)); m_data = std::move(m_undo.back()); m_undo.pop_back(); m_before = m_data;
        SelectLayer(m_layer);
    }
    void AnimatorDocument::Redo() {
        EndEdit(); if (m_redo.empty()) return;
        m_undo.push_back(std::move(m_data)); m_data = std::move(m_redo.back()); m_redo.pop_back(); m_before = m_data;
        SelectLayer(m_layer);
    }
    uint32_t AnimatorDocument::AddState(AnimatorGraphPoint position) {
        auto& machine = Machine();
        if (machine.states.size() >= 4096) return InvalidModelIndex;
        BeginEdit(); auto index = static_cast<uint32_t>(machine.states.size());
        machine.states.push_back({UniqueName(machine)}); Positions().push_back(position); return index;
    }
    uint32_t AnimatorDocument::DuplicateState(uint32_t state) {
        auto& machine = Machine();
        if (state >= machine.states.size()) return InvalidModelIndex;
        const auto source = machine.states[state]; auto p = Positions()[state]; p.x += 35; p.y += 35;
        auto index = AddState(p); if (index != InvalidModelIndex) { auto name = machine.states[index].name; machine.states[index] = source; machine.states[index].name = name; } return index;
    }
    uint32_t AnimatorDocument::AddClipState(const ModelResource& model, uint32_t clip, AnimatorGraphPoint position) {
        if (clip >= model.animations.size() || !ValidPoint(position)) return InvalidModelIndex;
        const auto index = AddState(position);
        if (index == InvalidModelIndex) return index;
        auto& states = Machine().states;
        const auto base = model.animations[clip].name.empty() ? "Clip " + std::to_string(clip) : model.animations[clip].name;
        auto name = base;
        for (size_t suffix = 2; std::any_of(states.begin(), states.end(), [&](const auto& state) { return &state != &states[index] && state.name == name; }); ++suffix)
            name = base + " " + std::to_string(suffix);
        states[index].name = std::move(name); states[index].clip = clip;
        states[index].clipName = model.animations[clip].name;
        return index;
    }
    size_t AnimatorDocument::BindClipNames(const ModelResource& model) {
        size_t changed = 0;
        const auto unique = [&](const std::string& name, uint32_t& index) {
            uint32_t found = 0;
            for (uint32_t clip = 0; clip < model.animations.size(); ++clip)
                if (model.animations[clip].name == name) { index = clip; ++found; }
            return found == 1;
        };
        const auto bind = [&](uint32_t& clip, std::string& clipName) {
            uint32_t index = InvalidModelIndex;
            if (!clipName.empty()) {
                if (unique(clipName, index) && clip != index) { clip = index; ++changed; }
            } else if (clip < model.animations.size() && !model.animations[clip].name.empty() &&
                       unique(model.animations[clip].name, index)) {
                clipName = model.animations[clip].name; ++changed;
            }
        };
        ForEachMachine(m_data.controller, [&](AnimatorController& machine) {   // every layer's too (step 6)
            for (auto& state : machine.states) {
                bind(state.clip, state.clipName);
                for (auto& motion : state.blend.motions) bind(motion.clip, motion.clipName);   // blend tree motions too (step 7b)
            }
        });
        return changed;
    }
    size_t AnimatorDocument::SyncBlendFallbacks() {
        size_t changed = 0;
        ForEachMachine(m_data.controller, [&](AnimatorController& machine) {
            for (auto& state : machine.states) {
                if (!state.IsBlendTree() || state.blend.motions.empty()) continue;
                const auto& first = state.blend.motions.front();
                if (state.clip != first.clip || state.clipName != first.clipName) { state.clip = first.clip; state.clipName = first.clipName; ++changed; }
            }
        });
        return changed;
    }
    size_t AnimatorDocument::AddMissingClips(const ModelResource& model, AnimatorGraphPoint origin) {
        if (!ValidPoint(origin)) return 0;
        std::vector<bool> present(model.animations.size(), false);
        for (const auto& state : Machine().states) {
            if (state.clip < present.size()) present[state.clip] = true;
            for (const auto& motion : state.blend.motions) if (motion.clip < present.size()) present[motion.clip] = true;
        }
        size_t added = 0;
        for (uint32_t clip = 0; clip < model.animations.size(); ++clip) {
            if (present[clip]) continue;
            AnimatorGraphPoint position{origin.x + float(added % 4) * 280, origin.y + float(added / 4) * 145};
            if (AddClipState(model, clip, position) == InvalidModelIndex) break;
            ++added;
        }
        return added;
    }
    void AnimatorDocument::RemoveState(uint32_t state) {
        auto& c = Machine();
        if (state >= c.states.size() || c.states.size() == 1) return;
        BeginEdit(); c.states.erase(c.states.begin() + state); Positions().erase(Positions().begin() + state);
        if (c.entryState == state) c.entryState = 0; else if (c.entryState > state) --c.entryState;
        std::erase_if(c.transitions, [&](const auto& t) { return t.from == state || t.to == state; });
        for (auto& t : c.transitions) { if (t.from != InvalidModelIndex && t.from > state) --t.from; if (t.to > state) --t.to; }
    }
    void AnimatorDocument::RemoveParameter(uint32_t parameter) {
        auto& base = m_data.controller;
        if (parameter >= base.parameters.size()) return;
        BeginEdit(); base.parameters.erase(base.parameters.begin() + parameter);
        ForEachMachine(base, [&](AnimatorController& c) {   // the base layer's and every layer's (step 6)
            for (auto& t : c.transitions) {
                std::erase_if(t.conditions, [&](const auto& condition) { return condition.parameter == parameter; });
                for (auto& condition : t.conditions) if (condition.parameter > parameter) --condition.parameter;
            }
            // Blend tree axes: the removed one is unset (Save then asks for another), later ones move down.
            // Stride matching's speed too: the removed one turns it off.
            // A state's speed parameter likewise (22 Dec 2026): the removed one is unset.
            for (auto& s : c.states)
                for (uint32_t* axis : {&s.blend.parameterX, &s.blend.parameterY, &s.blend.strideParameter, &s.speedParameter, &s.timeParameter}) {
                    if (*axis == parameter) *axis = InvalidModelIndex;
                    else if (*axis != InvalidModelIndex && *axis > parameter) --*axis;
                }
        });
        SyncLayers();
    }
    void AnimatorDocument::ChangeParameterType(uint32_t parameter, AnimatorParameterType type) {
        auto& base = m_data.controller;
        if (parameter >= base.parameters.size() || type > AnimatorParameterType::Trigger || type == base.parameters[parameter].type) return;
        BeginEdit(); base.parameters[parameter].type = type; base.parameters[parameter].initial = {};
        if (type != AnimatorParameterType::Trigger) base.parameters[parameter].resetOnStateChange = false;
        ForEachMachine(base, [&](AnimatorController& c) {
            for (auto& t : c.transitions) for (auto& condition : t.conditions) if (condition.parameter == parameter) {
                condition.mode = type == AnimatorParameterType::Bool || type == AnimatorParameterType::Trigger ? AnimatorConditionMode::If : AnimatorConditionMode::Greater;
                condition.threshold = {};
            }
            // A state's speed parameter must be a Float: one that no longer is, is unset.
            if (type != AnimatorParameterType::Float) for (auto& s : c.states) {
                if (s.speedParameter == parameter) s.speedParameter = InvalidModelIndex;
                if (s.timeParameter == parameter) s.timeParameter = InvalidModelIndex;   // likewise a time parameter
            }
        });
        SyncLayers();
    }
    uint32_t AnimatorDocument::AddTransition(uint32_t from, uint32_t to) {
        auto& c = Machine();
        if ((from != InvalidModelIndex && from >= c.states.size()) || to >= c.states.size() || c.transitions.size() >= 16384) return InvalidModelIndex;
        BeginEdit(); AnimatorTransition t; t.from = from; t.to = to; t.canTransitionToSelf = from == to;
        c.transitions.push_back(t); return static_cast<uint32_t>(c.transitions.size() - 1);
    }
    // ---- Layers (step 6) ----
    void AnimatorDocument::SelectLayer(int layer) {
        m_layer = std::clamp(layer, -1, static_cast<int>(m_data.controller.layers.size()) - 1);
    }
    AnimatorController& AnimatorDocument::Machine() {
        return m_layer < 0 ? m_data.controller : m_data.controller.layers[static_cast<size_t>(m_layer)].machine;
    }
    const AnimatorController& AnimatorDocument::Machine() const {
        return m_layer < 0 ? m_data.controller : m_data.controller.layers[static_cast<size_t>(m_layer)].machine;
    }
    std::vector<AnimatorGraphPoint>& AnimatorDocument::Positions() {
        return m_layer < 0 ? m_data.positions : m_data.layers[static_cast<size_t>(m_layer)].positions;
    }
    const std::vector<AnimatorGraphPoint>& AnimatorDocument::Positions() const {
        return m_layer < 0 ? m_data.positions : m_data.layers[static_cast<size_t>(m_layer)].positions;
    }
    AnimatorGraphPoint& AnimatorDocument::AnyState() {
        return m_layer < 0 ? m_data.anyState : m_data.layers[static_cast<size_t>(m_layer)].anyState;
    }
    int AnimatorDocument::AddLayer(AnimatorLayerBlend blend) {
        auto& c = m_data.controller;
        if (c.layers.size() >= 16) return -1;
        BeginEdit();
        AnimatorLayer layer;
        for (size_t index = c.layers.size() + 1; ; ++index) {
            layer.name = "Layer " + std::to_string(index);
            if (std::none_of(c.layers.begin(), c.layers.end(), [&](const auto& l) { return l.name == layer.name; })) break;
        }
        layer.blend = blend;
        layer.machine.parameters = c.parameters;
        AnimatorState empty; empty.name = "Empty"; empty.clip = InvalidModelIndex;
        layer.machine.states.push_back(empty);
        c.layers.push_back(std::move(layer));
        m_data.layers.push_back({{AnimatorGraphPoint{0, 0}}});
        m_layer = static_cast<int>(c.layers.size()) - 1;
        return m_layer;
    }
    void AnimatorDocument::RemoveLayer(int layer) {
        auto& c = m_data.controller;
        if (layer < 0 || layer >= static_cast<int>(c.layers.size())) return;
        BeginEdit();
        c.layers.erase(c.layers.begin() + layer);
        m_data.layers.erase(m_data.layers.begin() + layer);
        if (m_layer == layer) m_layer = -1; else if (m_layer > layer) --m_layer;
    }
    void AnimatorDocument::MoveLayer(int layer, int to) {
        auto& c = m_data.controller;
        const int count = static_cast<int>(c.layers.size());
        if (layer < 0 || layer >= count || to < 0 || to >= count || to == layer) return;
        BeginEdit();
        const auto move = [&](auto& list) {
            auto item = std::move(list[static_cast<size_t>(layer)]);
            list.erase(list.begin() + layer);
            list.insert(list.begin() + to, std::move(item));
        };
        move(c.layers); move(m_data.layers);
        if (m_layer == layer) m_layer = to;
        else if (m_layer >= 0) {   // the selected one keeps its layer: out from before it, in at or before it
            if (layer < m_layer) --m_layer;
            if (to <= m_layer) ++m_layer;
        }
    }
    void AnimatorDocument::SyncLayers() {
        auto& c = m_data.controller;
        const auto same = [](const std::vector<AnimatorParameter>& a, const std::vector<AnimatorParameter>& b) {
            return a.size() == b.size() && std::equal(a.begin(), a.end(), b.begin(), [](const auto& x, const auto& y) {
                return x.name == y.name && x.type == y.type && x.resetOnStateChange == y.resetOnStateChange &&
                    (x.initial.number == y.initial.number || (std::isnan(x.initial.number) && std::isnan(y.initial.number))) &&
                    x.initial.integer == y.initial.integer && x.initial.boolean == y.initial.boolean;
            });
        };
        for (auto& layer : c.layers)
            if (!same(c.parameters, layer.machine.parameters)) layer.machine.parameters = c.parameters;
        if (m_data.layers.size() != c.layers.size()) m_data.layers.resize(c.layers.size());
        for (size_t l = 0; l < c.layers.size(); ++l) {
            auto& positions = m_data.layers[l].positions;
            const size_t states = c.layers[l].machine.states.size();
            while (positions.size() < states) positions.push_back({float(positions.size() % 3) * 280, float(positions.size() / 3) * 150});
            if (positions.size() > states) positions.resize(states);
        }
        SelectLayer(m_layer);
    }
}
