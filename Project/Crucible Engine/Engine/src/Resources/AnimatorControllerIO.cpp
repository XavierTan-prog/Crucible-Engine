#include "Resources/AnimatorControllerIO.h"
#include <rapidjson/document.h>
#include <rapidjson/error/en.h>
#include <rapidjson/prettywriter.h>
#include <rapidjson/stringbuffer.h>
#include <cmath>
#include <stdexcept>
#include <algorithm>

namespace Crucible {
    namespace {
        bool SameNumber(float a, float b) { return a == b || (std::isnan(a) && std::isnan(b)); }
        bool SameValue(const AnimatorValue& a, const AnimatorValue& b) {
            return SameNumber(a.number, b.number) && a.integer == b.integer && a.boolean == b.boolean;
        }
        template<class T, class F> bool SameArray(const std::vector<T>& a, const std::vector<T>& b, F equal) {
            return a.size() == b.size() && std::equal(a.begin(), a.end(), b.begin(), equal);
        }
        using Value = rapidjson::Value;
        constexpr const char* types[] = {"Float", "Integer", "Bool", "Trigger"};
        constexpr const char* modes[] = {"If", "IfNot", "Greater", "Less", "Equals", "NotEqual"};
        constexpr const char* blendTypes[] = {"None", "1D", "2D"};
        constexpr const char* layerBlends[] = {"Override", "Additive"};
        const Value& Required(const Value& object, const char* name) {
            if (!object.IsObject() || !object.HasMember(name)) throw std::runtime_error(std::string("Missing field: ") + name);
            return object[name];
        }
        uint32_t UInt(const Value& value) {
            if (!value.IsUint()) throw std::runtime_error("Expected an unsigned 32-bit integer");
            return value.GetUint();
        }
        std::string Text(const Value& value) {
            if (!value.IsString()) throw std::runtime_error("Expected a string");
            return {value.GetString(), value.GetStringLength()};
        }
        bool Boolean(const Value& value) {
            if (!value.IsBool()) throw std::runtime_error("Expected a boolean");
            return value.GetBool();
        }
        float Number(const Value& value) {
            if (!value.IsNumber() || !std::isfinite(value.GetDouble()) || std::abs(value.GetDouble()) > std::numeric_limits<float>::max())
                throw std::runtime_error("Expected a finite float");
            return static_cast<float>(value.GetDouble());
        }
        const Value& Array(const Value& object, const char* name, size_t limit) {
            const auto& value = Required(object, name);
            if (!value.IsArray() || value.Size() > limit) throw std::runtime_error(std::string("Invalid/oversized array: ") + name);
            return value;
        }
        template<size_t N> uint8_t Enum(const Value& value, const char* const (&names)[N]) {
            const auto text = Text(value);
            for (uint8_t i = 0; i < N; ++i) if (text == names[i]) return i;
            throw std::runtime_error("Unknown enum: " + text);
        }
        AnimatorValue ReadValue(const Value& value, AnimatorParameterType type) {
            AnimatorValue out;
            switch (type) {
            case AnimatorParameterType::Float: out.number = Number(value); break;
            case AnimatorParameterType::Integer:
                if (!value.IsInt()) throw std::runtime_error("Expected a signed 32-bit integer");
                out.integer = value.GetInt(); break;
            default: out.boolean = Boolean(value); break;
            }
            return out;
        }
        void ReadMachine(const Value& object, AnimatorController& c);   // below
    }

    bool SameAnimatorControllerDefinition(const AnimatorController& a, const AnimatorController& b) {
        return a.entryState == b.entryState &&
            SameArray(a.parameters, b.parameters, [](const auto& x, const auto& y) { return x.name == y.name && x.type == y.type && SameValue(x.initial, y.initial) && x.resetOnStateChange == y.resetOnStateChange; }) &&
            SameArray(a.states, b.states, [](const auto& x, const auto& y) {
                return x.name == y.name && x.clip == y.clip && x.clipName == y.clipName && SameNumber(x.speed, y.speed) && x.loop == y.loop &&
                    x.speedParameter == y.speedParameter && x.timeParameter == y.timeParameter &&
                    x.blend.type == y.blend.type && (x.blend.type == AnimatorBlendType::None || (x.blend.parameterX == y.blend.parameterX &&
                    (x.blend.type != AnimatorBlendType::Freeform2D || x.blend.parameterY == y.blend.parameterY) &&
                    x.blend.strideParameter == y.blend.strideParameter &&
                    (x.blend.strideParameter == InvalidModelIndex ||
                     (SameNumber(x.blend.cadenceMin, y.blend.cadenceMin) && SameNumber(x.blend.cadenceMax, y.blend.cadenceMax))) &&
                    SameArray(x.blend.motions, y.blend.motions, [twoD = x.blend.type == AnimatorBlendType::Freeform2D](const auto& p, const auto& q) {
                        // Only what the file keeps: a 1D motion's threshold, a 2D motion's position.
                        return p.clip == q.clip && p.clipName == q.clipName && SameNumber(p.speed, q.speed) && SameNumber(p.groundSpeed, q.groundSpeed) &&
                            (twoD ? SameNumber(p.position.x, q.position.x) && SameNumber(p.position.y, q.position.y)
                                  : SameNumber(p.threshold, q.threshold));
                    })));
            }) &&
            SameArray(a.transitions, b.transitions, [](const auto& x, const auto& y) {
                return x.from == y.from && x.to == y.to && SameNumber(x.duration, y.duration) && SameNumber(x.offset, y.offset) &&
                    x.hasExitTime == y.hasExitTime && SameNumber(x.exitTime, y.exitTime) && x.canTransitionToSelf == y.canTransitionToSelf &&
                    x.interruptible == y.interruptible && x.keepPhase == y.keepPhase &&
                    SameArray(x.conditions, y.conditions, [](const auto& p, const auto& q) { return p.parameter == q.parameter && p.mode == q.mode && SameValue(p.threshold, q.threshold); });
            }) &&
            SameArray(a.layers, b.layers, [](const AnimatorLayer& x, const AnimatorLayer& y) {   // step 6
                return x.name == y.name && x.blend == y.blend && SameNumber(x.weight, y.weight) && x.mask == y.mask &&
                    SameAnimatorControllerDefinition(x.machine, y.machine);
            });
    }

    AnimatorControllerResult DecodeAnimatorController(std::span<const unsigned char> bytes) {
        AnimatorControllerResult result;
        try {
            if (bytes.empty() || bytes.size() > MaxAnimatorControllerBytes) throw std::runtime_error("Controller file is empty or exceeds 4 MiB");
            rapidjson::Document doc;
            doc.Parse<rapidjson::kParseValidateEncodingFlag>(reinterpret_cast<const char*>(bytes.data()), bytes.size());
            if (doc.HasParseError()) throw std::runtime_error(std::string("Invalid controller JSON: ") + rapidjson::GetParseError_En(doc.GetParseError()));
            if (UInt(Required(doc, "version")) != 1) throw std::runtime_error("Unsupported controller version");
            AnimatorController c;
            for (const auto& p : Array(doc, "parameters", 4096).GetArray()) {
                AnimatorParameter parameter;
                parameter.name = Text(Required(p, "name"));
                parameter.type = static_cast<AnimatorParameterType>(Enum(Required(p, "type"), types));
                if (p.HasMember("default")) parameter.initial = ReadValue(p["default"], parameter.type);
                if (p.HasMember("resetOnStateChange")) parameter.resetOnStateChange = Boolean(p["resetOnStateChange"]);
                c.parameters.push_back(std::move(parameter));
            }
            ReadMachine(doc, c);
            if (doc.HasMember("layers")) {   // step 6; an older reader ignores them and plays the base layer alone
                for (const auto& l : Array(doc, "layers", 16).GetArray()) {
                    AnimatorLayer layer;
                    layer.name = Text(Required(l, "name"));
                    if (l.HasMember("blend")) layer.blend = static_cast<AnimatorLayerBlend>(Enum(l["blend"], layerBlends));
                    if (l.HasMember("weight")) layer.weight = Number(l["weight"]);
                    if (l.HasMember("mask"))
                        for (const auto& bone : Array(l, "mask", 4096).GetArray()) layer.mask.push_back(Text(bone));
                    layer.machine.parameters = c.parameters;   // the controller's (SyncAnimatorLayerParameters)
                    ReadMachine(l, layer.machine);
                    c.layers.push_back(std::move(layer));
                }
            }
            if (!ValidateAnimatorController(c, result.error)) return result;
            result.controller = std::move(c); result.ok = true;
        } catch (const std::exception& e) { result.error = e.what(); }
        return result;
    }

    namespace {
        // A state machine's entry state, states and transitions, from `object` (the file, or one of its layers).
        // Its parameters must already be in `c`.
        void ReadMachine(const Value& object, AnimatorController& c) {
            c.entryState = UInt(Required(object, "entryState"));
            for (const auto& s : Array(object, "states", 4096).GetArray()) {
                AnimatorState state;
                state.name = Text(Required(s, "name")); state.clip = UInt(Required(s, "clip"));
                if (s.HasMember("clipName")) state.clipName = Text(s["clipName"]);
                if (s.HasMember("speed")) state.speed = Number(s["speed"]);
                if (s.HasMember("speedParameter")) state.speedParameter = UInt(s["speedParameter"]);   // 22 Dec 2026; an older reader plays at `speed`
                if (s.HasMember("timeParameter")) state.timeParameter = UInt(s["timeParameter"]);   // 22 Dec 2026; an older reader plays the state by its clock
                if (s.HasMember("loop")) state.loop = Boolean(s["loop"]);
                if (s.HasMember("blend")) {   // a blend tree (step 7b); an older reader ignores it and plays "clip"
                    const auto& b = s["blend"];
                    if (!b.IsObject()) throw std::runtime_error("State blend must be an object");
                    state.blend.type = static_cast<AnimatorBlendType>(Enum(Required(b, "type"), blendTypes));
                    state.blend.parameterX = UInt(Required(b, "parameter"));
                    if (b.HasMember("parameterY")) state.blend.parameterY = UInt(b["parameterY"]);
                    if (b.HasMember("stride")) {   // stride matching (step 7c)
                        const auto& stride = b["stride"];
                        if (!stride.IsObject()) throw std::runtime_error("Blend stride must be an object");
                        state.blend.strideParameter = UInt(Required(stride, "parameter"));
                        if (stride.HasMember("cadence")) {
                            const auto& cadence = stride["cadence"];
                            if (!cadence.IsArray() || cadence.Size() != 2) throw std::runtime_error("Stride cadence must be [min, max]");
                            state.blend.cadenceMin = Number(cadence[0]); state.blend.cadenceMax = Number(cadence[1]);
                        }
                    }
                    for (const auto& m : Array(b, "motions", 64).GetArray()) {
                        AnimatorMotion motion;
                        motion.clip = UInt(Required(m, "clip"));
                        if (m.HasMember("clipName")) motion.clipName = Text(m["clipName"]);
                        if (m.HasMember("threshold")) motion.threshold = Number(m["threshold"]);
                        if (m.HasMember("position")) {
                            const auto& position = m["position"];
                            if (!position.IsArray() || position.Size() != 2) throw std::runtime_error("Motion position must be [x, y]");
                            motion.position = {Number(position[0]), Number(position[1])};
                        }
                        if (m.HasMember("speed")) motion.speed = Number(m["speed"]);
                        if (m.HasMember("groundSpeed")) motion.groundSpeed = Number(m["groundSpeed"]);
                        state.blend.motions.push_back(std::move(motion));
                    }
                }
                c.states.push_back(std::move(state));
            }
            for (const auto& t : Array(object, "transitions", 16384).GetArray()) {
                AnimatorTransition transition;
                const auto& from = Required(t, "from");
                if (from.IsString()) {
                    if (Text(from) != "Any") throw std::runtime_error("Transition from string must be Any");
                } else transition.from = UInt(from);
                transition.to = UInt(Required(t, "to"));
                if (t.HasMember("duration")) transition.duration = Number(t["duration"]);
                if (t.HasMember("offset")) transition.offset = Number(t["offset"]);
                if (t.HasMember("hasExitTime")) transition.hasExitTime = Boolean(t["hasExitTime"]);
                if (t.HasMember("exitTime")) transition.exitTime = Number(t["exitTime"]);
                if (t.HasMember("canTransitionToSelf")) transition.canTransitionToSelf = Boolean(t["canTransitionToSelf"]);
                if (t.HasMember("interruptible")) transition.interruptible = Boolean(t["interruptible"]);
                if (t.HasMember("keepPhase")) transition.keepPhase = Boolean(t["keepPhase"]);
                for (const auto& entry : Array(t, "conditions", 64).GetArray()) {
                    AnimatorCondition condition;
                    condition.parameter = UInt(Required(entry, "parameter"));
                    if (condition.parameter >= c.parameters.size()) throw std::runtime_error("Condition parameter out of range");
                    condition.mode = static_cast<AnimatorConditionMode>(Enum(Required(entry, "mode"), modes));
                    const auto type = c.parameters[condition.parameter].type;
                    if (type == AnimatorParameterType::Float || type == AnimatorParameterType::Integer)
                        condition.threshold = ReadValue(Required(entry, "value"), type);
                    transition.conditions.push_back(condition);
                }
                c.transitions.push_back(std::move(transition));
            }
        }

        using Writer = rapidjson::PrettyWriter<rapidjson::StringBuffer>;
        void WriteValue(Writer& w, const AnimatorValue& v, AnimatorParameterType type) {
            switch (type) {
            case AnimatorParameterType::Float: w.Double(v.number); break;
            case AnimatorParameterType::Integer: w.Int(v.integer); break;
            default: w.Bool(v.boolean); break;
            }
        }
        // A state machine's "states" and "transitions" (the file's, or one of its layers').
        void WriteMachine(Writer& w, const AnimatorController& c) {
            w.Key("states"); w.StartArray();
            for (const auto& s : c.states) {
                w.StartObject(); w.Key("name"); w.String(s.name.c_str(), static_cast<rapidjson::SizeType>(s.name.size()));
                w.Key("clip"); w.Uint(s.clip);
                if (!s.clipName.empty()) { w.Key("clipName"); w.String(s.clipName.c_str(), static_cast<rapidjson::SizeType>(s.clipName.size())); }
                w.Key("speed"); w.Double(s.speed);
                if (s.speedParameter != InvalidModelIndex) { w.Key("speedParameter"); w.Uint(s.speedParameter); }   // only when set: other files stay as before
                if (s.timeParameter != InvalidModelIndex) { w.Key("timeParameter"); w.Uint(s.timeParameter); }   // only when set
                w.Key("loop"); w.Bool(s.loop);
                if (s.IsBlendTree()) {   // written only when there is one, so other files stay byte-for-byte as before
                    const auto& b = s.blend;
                    const bool twoD = b.type == AnimatorBlendType::Freeform2D;
                    w.Key("blend"); w.StartObject();
                    w.Key("type"); w.String(blendTypes[static_cast<uint8_t>(b.type)]);
                    w.Key("parameter"); w.Uint(b.parameterX);
                    if (twoD) { w.Key("parameterY"); w.Uint(b.parameterY); }
                    if (b.strideParameter != InvalidModelIndex) {
                        w.Key("stride"); w.StartObject(); w.Key("parameter"); w.Uint(b.strideParameter);
                        w.Key("cadence"); w.StartArray(); w.Double(b.cadenceMin); w.Double(b.cadenceMax); w.EndArray(); w.EndObject();
                    }
                    w.Key("motions"); w.StartArray();
                    for (const auto& m : b.motions) {
                        w.StartObject(); w.Key("clip"); w.Uint(m.clip);
                        if (!m.clipName.empty()) { w.Key("clipName"); w.String(m.clipName.c_str(), static_cast<rapidjson::SizeType>(m.clipName.size())); }
                        if (twoD) { w.Key("position"); w.StartArray(); w.Double(m.position.x); w.Double(m.position.y); w.EndArray(); }
                        else { w.Key("threshold"); w.Double(m.threshold); }
                        w.Key("speed"); w.Double(m.speed);
                        if (m.groundSpeed != 0.0f) { w.Key("groundSpeed"); w.Double(m.groundSpeed); }
                        w.EndObject();
                    }
                    w.EndArray(); w.EndObject();
                }
                w.EndObject();
            }
            w.EndArray(); w.Key("transitions"); w.StartArray();
            for (const auto& t : c.transitions) {
                w.StartObject(); w.Key("from"); if (t.from == InvalidModelIndex) w.String("Any"); else w.Uint(t.from);
                w.Key("to"); w.Uint(t.to); w.Key("duration"); w.Double(t.duration); w.Key("offset"); w.Double(t.offset);
                w.Key("hasExitTime"); w.Bool(t.hasExitTime); w.Key("exitTime"); w.Double(t.exitTime);
                w.Key("canTransitionToSelf"); w.Bool(t.canTransitionToSelf);
                if (t.interruptible) { w.Key("interruptible"); w.Bool(true); }
                if (t.keepPhase) { w.Key("keepPhase"); w.Bool(true); }
                w.Key("conditions"); w.StartArray();
                for (const auto& condition : t.conditions) {
                    w.StartObject(); w.Key("parameter"); w.Uint(condition.parameter); w.Key("mode"); w.String(modes[static_cast<uint8_t>(condition.mode)]);
                    const auto type = c.parameters[condition.parameter].type;
                    if (type == AnimatorParameterType::Float || type == AnimatorParameterType::Integer) {
                        w.Key("value"); WriteValue(w, condition.threshold, type);
                    }
                    w.EndObject();
                }
                w.EndArray(); w.EndObject();
            }
            w.EndArray();
        }
    }

    std::string EncodeAnimatorController(const AnimatorController& c) {
        std::string reason;
        if (!ValidateAnimatorController(c, reason)) throw std::runtime_error(reason);
        rapidjson::StringBuffer buffer;
        Writer w(buffer);
        w.StartObject(); w.Key("version"); w.Uint(1); w.Key("entryState"); w.Uint(c.entryState);
        w.Key("parameters"); w.StartArray();
        for (const auto& p : c.parameters) {
            w.StartObject(); w.Key("name"); w.String(p.name.c_str(), static_cast<rapidjson::SizeType>(p.name.size()));
            w.Key("type"); w.String(types[static_cast<uint8_t>(p.type)]);
            w.Key("default"); WriteValue(w, p.initial, p.type);
            if (p.resetOnStateChange && p.type == AnimatorParameterType::Trigger) { w.Key("resetOnStateChange"); w.Bool(true); }
            w.EndObject();
        }
        w.EndArray();
        WriteMachine(w, c);
        if (!c.layers.empty()) {   // written only when there are some, so other files stay byte-for-byte as before
            w.Key("layers"); w.StartArray();
            for (const auto& l : c.layers) {
                w.StartObject(); w.Key("name"); w.String(l.name.c_str(), static_cast<rapidjson::SizeType>(l.name.size()));
                w.Key("blend"); w.String(layerBlends[static_cast<uint8_t>(l.blend)]);
                w.Key("weight"); w.Double(l.weight);
                w.Key("mask"); w.StartArray();
                for (const auto& bone : l.mask) w.String(bone.c_str(), static_cast<rapidjson::SizeType>(bone.size()));
                w.EndArray();
                w.Key("entryState"); w.Uint(l.machine.entryState);
                WriteMachine(w, l.machine);
                w.EndObject();
            }
            w.EndArray();
        }
        w.EndObject();
        if (buffer.GetSize() > MaxAnimatorControllerBytes) throw std::runtime_error("Encoded controller exceeds 4 MiB");
        return {buffer.GetString(), buffer.GetSize()};
    }
}
