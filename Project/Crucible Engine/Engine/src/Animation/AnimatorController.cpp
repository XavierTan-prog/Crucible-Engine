#include "Animation/AnimatorController.h"
#include <algorithm>
#include <cmath>
#include <unordered_set>

namespace Crucible {
    bool ValidateAnimatorController(const AnimatorController& c, std::string& error, const ModelResource* model) {
        const auto fail = [&](const std::string& text) { error = text; return false; };
        error.clear();
        if (c.states.empty() || c.states.size() > 4096 || c.entryState >= c.states.size())
            return fail("Controller needs 1..4096 states and a valid entryState");
        if (c.parameters.size() > 4096 || c.transitions.size() > 16384)
            return fail("Controller parameter/transition limit exceeded");
        std::unordered_set<std::string> names;
        for (const auto& p : c.parameters) {
            if (p.name.empty() || !names.insert(p.name).second) return fail("Parameter names must be nonempty and unique");
            if (p.type > AnimatorParameterType::Trigger || !std::isfinite(p.initial.number)) return fail("Invalid parameter type/default");
            if (p.type == AnimatorParameterType::Trigger && p.initial.boolean) return fail("Triggers must default to false");
        }
        names.clear();
        for (const auto& s : c.states) {
            if (s.name.empty() || !names.insert(s.name).second) return fail("State names must be nonempty and unique");
            if (!std::isfinite(s.speed)) return fail("State speed must be finite");
            if (s.speedParameter != InvalidModelIndex && (s.speedParameter >= c.parameters.size() ||
                                                          c.parameters[s.speedParameter].type != AnimatorParameterType::Float))
                return fail("State '" + s.name + "': its speed parameter must be a Float parameter");
            if (s.timeParameter != InvalidModelIndex && (s.timeParameter >= c.parameters.size() ||
                                                         c.parameters[s.timeParameter].type != AnimatorParameterType::Float))
                return fail("State '" + s.name + "': its time parameter must be a Float parameter");
            if (s.clipName.size() > 1024) return fail("State '" + s.name + "' has a clip name over 1024 characters");
            if (s.blend.type > AnimatorBlendType::Freeform2D) return fail("State '" + s.name + "' has an unknown blend type");
            if (!s.IsBlendTree()) continue;
            const auto& b = s.blend;
            const std::string who = "Blend tree of state '" + s.name + "'";
            const auto numeric = [&](uint32_t p) {
                return p < c.parameters.size() && (c.parameters[p].type == AnimatorParameterType::Float ||
                                                   c.parameters[p].type == AnimatorParameterType::Integer);
            };
            if (b.motions.empty() || b.motions.size() > 64) return fail(who + " needs 1..64 motions");
            if (!numeric(b.parameterX) || (b.type == AnimatorBlendType::Freeform2D && !numeric(b.parameterY)))
                return fail(who + " needs a Float or Integer parameter" + (b.type == AnimatorBlendType::Freeform2D ? " for each axis" : ""));
            if (b.strideParameter != InvalidModelIndex && !numeric(b.strideParameter))
                return fail(who + ": stride matching needs a Float or Integer parameter (the ground speed)");
            if (!std::isfinite(b.cadenceMin) || !std::isfinite(b.cadenceMax) || !(b.cadenceMin > 0) || b.cadenceMin > 1 || b.cadenceMax < 1 || b.cadenceMax > 10)
                return fail(who + ": the cadence range must lie in 0..10 and include 1 (min above 0, at most 1; max at least 1)");
            for (size_t m = 0; m < b.motions.size(); ++m) {
                const auto& motion = b.motions[m];
                if (!std::isfinite(motion.threshold) || !std::isfinite(motion.position.x) || !std::isfinite(motion.position.y) ||
                    !std::isfinite(motion.speed) || !std::isfinite(motion.groundSpeed)) return fail(who + ": motion " + std::to_string(m) + " has a non-finite number");
                if (motion.groundSpeed < 0) return fail(who + ": motion " + std::to_string(m) + " has a negative ground speed");
                if (motion.clipName.size() > 1024) return fail(who + ": motion " + std::to_string(m) + " has a clip name over 1024 characters");
                if (m == 0) continue;
                if (b.type == AnimatorBlendType::Simple1D && !(motion.threshold > b.motions[m - 1].threshold))
                    return fail(who + ": thresholds must increase from one motion to the next");
                if (b.type == AnimatorBlendType::Freeform2D)
                    for (size_t k = 0; k < m; ++k)
                        if (b.motions[k].position == motion.position) return fail(who + ": two motions at the same point");
            }
        }
        if (model) {
            std::vector<uint32_t> clips;
            if (!ResolveAnimatorClips(c, *model, clips, error)) return false;
        }
        for (const auto& t : c.transitions) {
            if ((t.from != InvalidModelIndex && t.from >= c.states.size()) || t.to >= c.states.size())
                return fail("Transition state index out of range");
            if (!std::isfinite(t.duration) || t.duration < 0 || !std::isfinite(t.offset) || t.offset < 0 || t.offset > 1 ||
                !std::isfinite(t.exitTime) || t.exitTime < 0 || t.conditions.size() > 64)
                return fail("Invalid transition duration, offset, exitTime or condition count");
            if (t.from == t.to && !t.canTransitionToSelf) return fail("Self transition requires canTransitionToSelf");
            for (const auto& condition : t.conditions) {
                if (condition.parameter >= c.parameters.size() || condition.mode > AnimatorConditionMode::NotEqual ||
                    !std::isfinite(condition.threshold.number)) return fail("Invalid condition parameter/mode/threshold");
                const auto type = c.parameters[condition.parameter].type;
                const bool booleanMode = condition.mode == AnimatorConditionMode::If || condition.mode == AnimatorConditionMode::IfNot;
                if (booleanMode != (type == AnimatorParameterType::Bool || type == AnimatorParameterType::Trigger))
                    return fail("Boolean/trigger conditions require If or IfNot; numeric conditions require comparison modes");
                if (type == AnimatorParameterType::Trigger && condition.mode != AnimatorConditionMode::If)
                    return fail("Trigger conditions support If only");
            }
        }
        // Layers (step 6): each a state machine of its own on the controller's parameters.
        if (c.layers.size() > 16) return fail("A controller has at most 16 layers");
        names.clear();
        for (const auto& layer : c.layers) {
            const std::string who = "Layer '" + layer.name + "'";
            if (layer.name.empty() || layer.name.size() > 256 || layer.name == AnimatorBaseLayerName || !names.insert(layer.name).second)
                return fail("Layer names must be nonempty, unique, at most 256 characters and not '" + std::string(AnimatorBaseLayerName) + "'");
            if (layer.blend > AnimatorLayerBlend::Additive) return fail(who + " has an unknown blend mode");
            if (!std::isfinite(layer.weight) || layer.weight < 0 || layer.weight > 1) return fail(who + ": its weight must lie in 0..1");
            if (layer.mask.size() > 4096) return fail(who + ": its mask names more than 4096 bones");
            for (const auto& bone : layer.mask)
                if (bone.empty() || bone.size() > 1024) return fail(who + ": its mask has an empty or over-long bone name");
            if (!layer.machine.layers.empty()) return fail(who + " cannot have layers of its own");
            const auto& p = layer.machine.parameters;
            const bool sameParameters = p.size() == c.parameters.size() && std::equal(p.begin(), p.end(), c.parameters.begin(), [](const auto& x, const auto& y) {
                return x.name == y.name && x.type == y.type && x.resetOnStateChange == y.resetOnStateChange &&
                    (x.initial.number == y.initial.number || (std::isnan(x.initial.number) && std::isnan(y.initial.number))) &&
                    x.initial.integer == y.initial.integer && x.initial.boolean == y.initial.boolean;
            });
            if (!sameParameters) return fail(who + " must have the controller's parameters (SyncAnimatorLayerParameters)");
            std::string inner;
            if (!ValidateAnimatorController(layer.machine, inner, model)) return fail(who + ": " + inner);
        }
        return true;
    }

    void SyncAnimatorLayerParameters(AnimatorController& c) {
        for (auto& layer : c.layers) layer.machine.parameters = c.parameters;
    }

    bool ResolveAnimatorClips(const AnimatorController& c, const ModelResource& model, std::vector<uint32_t>& clips,
                              std::string& error, std::vector<std::string>* warnings,
                              std::vector<std::vector<uint32_t>>* motionClips) {
        error.clear();
        clips.assign(c.states.size(), InvalidModelIndex);
        if (motionClips) motionClips->assign(c.states.size(), {});
        const auto count = static_cast<uint32_t>(model.animations.size());
        const auto named = [&](uint32_t clip) {
            return clip < count ? std::to_string(clip) + " ('" + model.animations[clip].name + "')" : std::to_string(clip);
        };
        const auto warn = [&](const std::string& text) { if (warnings) warnings->push_back(text); };
        // One clip reference (a state's, or a blend tree motion's): by name if it names exactly one clip, else by number.
        const auto resolve = [&](const std::string& who, uint32_t number, const std::string& name, uint32_t& out) {
            if (name.empty()) {
                if (number != InvalidModelIndex && number >= count) {
                    error = who + " references clip " + std::to_string(number) + ", outside this model (" + std::to_string(count) + " clips)";
                    return false;
                }
                out = number;
                return true;
            }
            std::vector<uint32_t> matches;
            for (uint32_t clip = 0; clip < count; ++clip)
                if (model.animations[clip].name == name) matches.push_back(clip);
            if (matches.size() == 1) {
                out = matches[0];
                if (number != matches[0])
                    warn(who + ": clip '" + name + "' is number " + std::to_string(matches[0]) + " in this model, the controller says " +
                         (number == InvalidModelIndex ? std::string("none") : std::to_string(number)) + "; playing it by name (save the controller to update the number)");
            } else if (matches.empty()) {
                if (number == InvalidModelIndex || number >= count) {
                    error = who + ": this model has no clip named '" + name + "', and clip " +
                        (number == InvalidModelIndex ? std::string("none") : std::to_string(number)) + " is not in it either";
                    return false;
                }
                out = number;
                warn(who + ": this model has no clip named '" + name + "'; playing clip " + named(number) + " by number");
            } else {
                const bool numberIsOne = std::find(matches.begin(), matches.end(), number) != matches.end();
                out = numberIsOne ? number : matches[0];
                warn(who + ": this model has " + std::to_string(matches.size()) + " clips named '" + name + "'; playing clip " +
                     std::to_string(out) + (numberIsOne ? " (its number)" : " (the first)"));
            }
            return true;
        };
        for (size_t i = 0; i < c.states.size(); ++i) {
            const auto& s = c.states[i];
            if (!s.IsBlendTree()) {
                if (!resolve("State '" + s.name + "'", s.clip, s.clipName, clips[i])) return false;
                continue;
            }
            // A blend tree plays its motions; the state's own clip is only an older reader's fallback.
            std::vector<uint32_t> motions(s.blend.motions.size(), InvalidModelIndex);
            for (size_t m = 0; m < motions.size(); ++m)
                if (!resolve("State '" + s.name + "' motion " + std::to_string(m), s.blend.motions[m].clip, s.blend.motions[m].clipName, motions[m]))
                    return false;
            clips[i] = motions.empty() ? InvalidModelIndex : motions[0];
            if (motionClips) (*motionClips)[i] = std::move(motions);
        }
        return true;
    }

    void AnimatorBlendWeights(const AnimatorBlendTree& b, float x, float y, std::vector<float>& weights) {
        weights.assign(b.type == AnimatorBlendType::None ? 0 : b.motions.size(), 0.0f);
        const size_t n = weights.size();
        if (n == 0) return;
        if (n == 1) { weights[0] = 1.0f; return; }
        if (b.type == AnimatorBlendType::Simple1D) {
            if (!(x > b.motions.front().threshold)) { weights.front() = 1.0f; return; } // below the first, or NaN
            if (x >= b.motions.back().threshold) { weights.back() = 1.0f; return; }
            for (size_t i = 0; i + 1 < n; ++i) {
                const float a = b.motions[i].threshold, c = b.motions[i + 1].threshold;
                if (x >= a && x < c) {
                    const float t = (x - a) / (c - a);
                    weights[i] = 1.0f - t; weights[i + 1] = t;
                    return;
                }
            }
            weights.back() = 1.0f;
            return;
        }
        if (!std::isfinite(x) || !std::isfinite(y)) { weights[0] = 1.0f; return; }   // as 1D: never NaN weights
        // Gradient bands: each motion's weight is the least, over the others, of how far the point is
        // from it toward that other (1 at the motion, 0 at or past the other); then normalised.
        const glm::vec2 p{x, y};
        double sum = 0.0;
        for (size_t i = 0; i < n; ++i) {
            const glm::vec2 pi = b.motions[i].position;
            float w = 1.0f;
            for (size_t j = 0; j < n && w > 0.0f; ++j) {
                if (j == i) continue;
                const glm::vec2 d = b.motions[j].position - pi;
                const float h = 1.0f - glm::dot(p - pi, d) / glm::dot(d, d);
                w = std::min(w, std::clamp(h, 0.0f, 1.0f));
            }
            weights[i] = std::isfinite(w) ? w : 0.0f;
            sum += weights[i];
        }
        if (sum > 1e-9) { for (auto& w : weights) w = static_cast<float>(w / sum); return; }
        // Nowhere near any band (or a NaN point): the nearest motion alone.
        size_t nearest = 0; float best = std::numeric_limits<float>::max();
        for (size_t i = 0; i < n; ++i) {
            const glm::vec2 d = b.motions[i].position - p;
            const float distance = glm::dot(d, d);
            if (distance < best) { best = distance; nearest = i; }
        }
        std::fill(weights.begin(), weights.end(), 0.0f);
        weights[nearest] = 1.0f;
    }

    bool AnimatorInstance::Reset(const AnimatorController& definition, const ModelResource& model,
                                 std::string* error, float speed, std::vector<std::string>* warnings) {
        *this = AnimatorInstance{};
        std::string reason;
        if (!ValidateAnimatorController(definition, reason) ||
            !ResolveAnimatorClips(definition, model, m_clips, reason, warnings, &m_motionClips)) {
            m_clips.clear(); m_motionClips.clear(); if (error) *error = reason; return false;
        }
        if (error) error->clear();
        m_definition = &definition; m_model = &model;
        for (const auto& p : definition.parameters) m_parameters.push_back(p.initial);
        m_current = definition.entryState;
        m_clock = EntryClock(m_current, 0.0f, speed);
        m_cursor.Start(0.0, Direction(m_current, speed));   // events: the entry state's first playing
        if (definition.layers.empty()) return true;
        // Layers (step 6): each runs as a state machine of its own on the controller's parameters.
        for (const auto& layer : definition.layers) {
            AnimatorInstance machine;
            std::vector<std::string> notes;
            if (!machine.Reset(layer.machine, model, &reason, speed, warnings ? &notes : nullptr)) {
                *this = AnimatorInstance{};
                if (error) *error = "Layer '" + layer.name + "': " + reason;
                return false;
            }
            for (auto& note : notes) warnings->push_back("Layer '" + layer.name + "': " + note);
            machine.m_additive = layer.blend == AnimatorLayerBlend::Additive;
            if (machine.m_additive) machine.m_references.assign(layer.machine.states.size(), {});
            std::vector<uint8_t> mask;
            if (!layer.mask.empty()) {
                mask.assign(model.nodes.size(), 0);
                for (const auto& bone : layer.mask) {
                    bool found = false;
                    for (size_t node = 0; node < model.nodes.size(); ++node)
                        if (model.nodes[node].name == bone) { mask[node] = 1; found = true; }
                    if (!found && warnings) warnings->push_back("Layer '" + layer.name + "': its mask names bone '" + bone + "', which this model does not have");
                }
            }
            m_layers.push_back(std::move(machine));
            m_layerWeights.push_back(std::clamp(layer.weight, 0.0f, 1.0f));
            m_layerMasks.push_back(std::move(mask));
        }
        // Which machine resets which "reset when the state changes" trigger: a trigger that only layers test
        // belongs to them (each resets those its own transitions test); the base layer has all the rest.
        const size_t count = definition.parameters.size();
        const auto tested = [count](const AnimatorController& machine) {
            std::vector<uint8_t> used(count, 0);
            for (const auto& t : machine.transitions)
                for (const auto& c : t.conditions) if (c.parameter < count) used[c.parameter] = 1;
            return used;
        };
        const auto byBase = tested(definition);
        std::vector<uint8_t> byLayers(count, 0);
        for (size_t l = 0; l < m_layers.size(); ++l) {
            m_layers[l].m_resetOwned = tested(definition.layers[l].machine);
            for (size_t p = 0; p < count; ++p) byLayers[p] |= m_layers[l].m_resetOwned[p];
        }
        m_resetOwned.assign(count, 1);
        for (size_t p = 0; p < count; ++p) if (byLayers[p] && !byBase[p]) m_resetOwned[p] = 0;
        return true;
    }

    float AnimatorInstance::ClipDuration(uint32_t index) const {
        const uint32_t clip = index < m_clips.size() ? m_clips[index] : InvalidModelIndex;
        return clip < m_model->animations.size() ? m_model->animations[clip].duration : 0.0f;
    }

    float AnimatorInstance::ParameterNumber(uint32_t parameter) const {
        if (parameter >= m_parameters.size()) return 0.0f;
        const auto type = m_definition->parameters[parameter].type;
        return type == AnimatorParameterType::Integer ? static_cast<float>(m_parameters[parameter].integer)
             : type == AnimatorParameterType::Float ? m_parameters[parameter].number : 0.0f;
    }

    void AnimatorInstance::TreeWeights(uint32_t index, std::vector<float>& weights) const {
        const auto& b = m_definition->states[index].blend;
        AnimatorBlendWeights(b, ParameterNumber(b.parameterX),
                             b.type == AnimatorBlendType::Freeform2D ? ParameterNumber(b.parameterY) : 0.0f, weights);
    }

    float AnimatorInstance::MotionLength(uint32_t index, size_t motion) const {
        const uint32_t clip = index < m_motionClips.size() && motion < m_motionClips[index].size() ? m_motionClips[index][motion] : InvalidModelIndex;
        const float duration = clip < m_model->animations.size() ? m_model->animations[clip].duration : 0.0f;
        const float speed = std::abs(m_definition->states[index].blend.motions[motion].speed);
        return duration > 0 && speed > 0 ? duration / speed : 0.0f;
    }

    // The weighted mix of the motions' lengths (motions with no length, such as the rest pose, left out).
    float AnimatorInstance::TreeLength(uint32_t index) const {
        std::vector<float> weights; TreeWeights(index, weights);
        double length = 0.0, sum = 0.0;
        for (size_t m = 0; m < weights.size(); ++m) {
            const float l = MotionLength(index, m);
            if (l > 0 && weights[m] > 0) { length += double(weights[m]) * l; sum += weights[m]; }
        }
        return sum > 0 ? static_cast<float>(length / sum) : 0.0f;
    }

    // A state's own speed now. Without a speed parameter it is exactly the state's `speed` (so nothing changes for
    // controllers without one); with one, that times the parameter's value (not a number, or too big to hold: as 1).
    float AnimatorInstance::StateSpeed(uint32_t index) const {
        if (!m_definition || index >= m_definition->states.size()) return 0.0f;
        const auto& state = m_definition->states[index];
        if (state.speedParameter >= m_parameters.size()) return state.speed;
        const float scaled = state.speed * m_parameters[state.speedParameter].number;
        return std::isfinite(scaled) ? scaled : state.speed;
    }

    // A state with a time parameter is where the parameter says: its fraction for a looping state, held to 0..1
    // for one that is not (not a number: the start).
    double AnimatorInstance::DrivenPlace(uint32_t index) const {
        const auto& state = m_definition->states[index];
        if (state.timeParameter >= m_parameters.size()) return -1.0;
        const double value = m_parameters[state.timeParameter].number;
        if (!std::isfinite(value)) return 0.0;
        return state.loop ? value - std::floor(value) : std::clamp(value, 0.0, 1.0);
    }

    AnimatorInstance::Clock AnimatorInstance::EntryClock(uint32_t index, float offset, float speed) const {
        const auto& state = m_definition->states[index];
        const float duration = state.IsBlendTree() ? 1.0f : ClipDuration(index);   // a tree's clock is a fraction of its cycle
        if (const double place = DrivenPlace(index); place >= 0.0) return {static_cast<float>(duration * place), place};   // entered where the parameter says
        return {duration * (double(StateSpeed(index)) * speed < 0 ? 1.0f - offset : offset), double(offset)};
    }

    void AnimatorInstance::StepClock(uint32_t index, Clock& clock, double elapsed, float speed) const {
        const auto& state = m_definition->states[index];
        // A blend tree's clock runs over one cycle (0..1) at 1 / its length per second; a clip's in seconds.
        const bool tree = state.IsBlendTree();
        const float length = tree ? TreeLength(index) : 0.0f;
        const float duration = tree ? (length > 0 ? 1.0f : 0.0f) : ClipDuration(index);
        // Stride matching: a tree's cycle runs at its cadence (1 when it does not match strides).
        const double scale = tree && length > 0 ? double(Cadence(index)) / double(length) : 1.0;
        const float own = StateSpeed(index);   // the state's speed, times its speed parameter if it has one
        const double rate = double(own) * speed;
        if (duration <= 0) { clock.time = 0; clock.progress = 1.0; return; }
        if (const double place = DrivenPlace(index); place >= 0.0) {
            // The parameter gives the place (timeParameter). A playback speed of 0 (a hit stop) still holds it.
            // The exit clock only ever grows, as for any state: by how far the place moved forward (a looping
            // state: the short way round), so its events fire as it passes them and none fires going back.
            if (speed == 0.0f) return;
            double moved = place - double(clock.time) / double(duration);
            if (state.loop) moved -= std::ceil(moved - 0.5);   // within half a cycle either way; exactly half counts as forward
            clock.time = static_cast<float>(place * double(duration));
            clock.progress += std::max(moved, 0.0);
            if (!state.loop && place >= 1.0) clock.progress = std::max(clock.progress, 1.0);
            return;
        }
        const double travel = elapsed * std::abs(rate) * scale;
        if (!std::isfinite(travel)) return;
        double distance = travel;
        if (!state.loop) distance = std::min(distance, rate < 0 ? double(clock.time) : double(duration - clock.time));
        // Separate the unwrapped exit clock from the wrapped sample clock.
        // Avoid narrowing a finite combined rate that exceeds float range.
        clock.time = StepModelPlayback(clock.time, elapsed * std::abs(double(speed)) * scale,
                                       speed < 0 ? -own : own, duration, state.loop).time;
        const double progress = clock.progress + distance / duration;
        clock.progress = std::isfinite(progress) ? progress : std::numeric_limits<double>::max();
        // The sample clock clamps in float precision; accumulated double progress
        // can otherwise stop just below one and never satisfy a 100% exit time.
        // Preserve any extra travel accumulated by direction changes mid-clip.
        if (!state.loop && ((rate > 0 && clock.time >= duration) || (rate < 0 && clock.time <= 0)))
            clock.progress = std::max(clock.progress, 1.0);
    }

    bool AnimatorInstance::Conditions(const AnimatorTransition& transition) const {
        for (const auto& c : transition.conditions) {
            const auto& value = m_parameters[c.parameter];
            const auto type = m_definition->parameters[c.parameter].type;
            if (c.mode == AnimatorConditionMode::If) { if (!value.boolean) return false; continue; }
            if (c.mode == AnimatorConditionMode::IfNot) { if (value.boolean) return false; continue; }
            const double a = type == AnimatorParameterType::Integer ? double(value.integer) : value.number;
            const double b = type == AnimatorParameterType::Integer ? double(c.threshold.integer) : c.threshold.number;
            switch (c.mode) {
            case AnimatorConditionMode::Greater: if (!(a > b)) return false; break;
            case AnimatorConditionMode::Less: if (!(a < b)) return false; break;
            case AnimatorConditionMode::Equals: if (a != b) return false; break;
            case AnimatorConditionMode::NotEqual: if (a == b) return false; break;
            default: return false;
            }
        }
        return true;
    }

    bool AnimatorInstance::ExitReady(const AnimatorTransition& t, uint32_t index, const Clock& clock,
                                     double previous, bool firstUpdate) const {
        if (!t.hasExitTime) return true;
        const auto& state = m_definition->states[index];
        if (!state.loop || t.exitTime >= 1.0f) return clock.progress >= t.exitTime;
        // Loop exits below one are checked at that phase on every cycle, even
        // when a long frame crosses several complete cycles.
        return (firstUpdate && t.exitTime == 0) ||
            std::floor(clock.progress - t.exitTime) > std::floor(previous - t.exitTime);
    }

    // An automatic transition starts: crossfade, then the triggers it tested are used up.
    void AnimatorInstance::Begin(const AnimatorTransition& transition, float speed) {
        float offset = transition.offset;
        if (transition.keepPhase) {
            // The place in the cycle of what is on screen: the state being faded to if a blend runs.
            const Clock& from = m_next != InvalidModelIndex ? m_nextClock : m_clock;
            const double phase = from.progress - std::floor(from.progress);
            if (std::isfinite(phase)) offset = std::clamp(static_cast<float>(phase), 0.0f, 1.0f);
        }
        // Events: a destination that carries on the cycle of the state being left does not fire what is
        // exactly at its starting place (the state left has just passed that place and fired its own).
        if (CrossFade(transition.to, transition.duration, offset, speed) && transition.keepPhase)
            (m_next != InvalidModelIndex ? m_nextCursor : m_cursor).fresh = false;
        for (const auto& c : transition.conditions)
            if (m_definition->parameters[c.parameter].type == AnimatorParameterType::Trigger)
                m_parameters[c.parameter].boolean = false;
    }

    int AnimatorInstance::Direction(uint32_t index, float speed) const {
        const double rate = double(StateSpeed(index)) * double(speed);
        return rate > 0 ? 1 : rate < 0 ? -1 : 0;
    }

    // One update of the newest state, for its events: its cursor moves as its clock did (StepClock's
    // progress, which only grows) and the span names the clip on screen: the state's own, or a blend
    // tree's heaviest motion's (as SampleState picks it), backwards if that motion's speed is negative.
    void AnimatorInstance::NoteSpan(uint32_t index, ClipEventCursor& cursor, double travel, float speed) {
        if (!cursor.serial || index >= m_definition->states.size()) return;
        const auto& state = m_definition->states[index];
        ClipEventSpan span;
        span.from = cursor.Move(std::isfinite(travel) ? std::max(travel, 0.0) : 0.0, Direction(index, speed), state.loop);
        span.to = cursor.position;
        span.serial = cursor.serial; span.state = index; span.stateName = state.name; span.loop = state.loop;
        span.fresh = cursor.fresh; span.reverse = cursor.direction < 0;
        span.clip = InvalidModelIndex;
        if (state.IsBlendTree()) {
            TreeWeights(index, m_weights);   // the scratch SampleState refills for itself
            size_t heaviest = 0;
            for (size_t m = 1; m < m_weights.size(); ++m) if (m_weights[m] > m_weights[heaviest]) heaviest = m;
            if (index < m_motionClips.size() && heaviest < m_motionClips[index].size()) {
                span.clip = m_motionClips[index][heaviest];
                if (state.blend.motions[heaviest].speed < 0) span.reverse = !span.reverse;
            }
        } else if (index < m_clips.size()) span.clip = m_clips[index];
        span.duration = span.clip < m_model->animations.size() ? m_model->animations[span.clip].duration : 0.0f;
        cursor.pending = false; cursor.fresh = false;
        m_spans.push_back(span);
    }

    float AnimatorInstance::TransitionWeight() const {
        return m_next == InvalidModelIndex ? 0.0f :
            static_cast<float>(std::clamp(m_fadeTime / m_fadeDuration, 0.0, 1.0));
    }

    bool AnimatorInstance::CrossFade(uint32_t state, float duration, float offset, float speed) {
        if (!m_definition || state >= m_definition->states.size() || !std::isfinite(duration) || duration < 0 ||
            !std::isfinite(offset) || offset < 0 || offset > 1 || !std::isfinite(speed)) return false;
        const auto nextClock = EntryClock(state, offset, speed);
        // Every state change starts here. Triggers marked to, that were set before it and not
        // used by it, are dropped, so they cannot go off later in a state they were not meant for.
        for (size_t i = 0; i < m_parameters.size(); ++i)
            if (m_definition->parameters[i].resetOnStateChange && m_definition->parameters[i].type == AnimatorParameterType::Trigger &&
                (m_resetOwned.empty() || m_resetOwned[i]))
                m_parameters[i].boolean = false;
        if (duration == 0) {
            m_current = state; m_clock = nextClock; m_next = InvalidModelIndex;
            m_frozen = false; m_firstUpdate = true;
            m_cursor.Start(offset, Direction(state, speed)); m_nextCursor = {};   // events: a new playing
        } else {
            // Explicit gameplay interruption begins from the last displayed
            // blended local pose. This prevents a jump back to a source clip.
            if (m_next != InvalidModelIndex && !m_lastLocal.empty()) { m_source = m_lastLocal; m_frozen = true; m_frozenAmount = m_lastAmount; }
            else m_frozen = false;
            m_next = state; m_nextClock = nextClock; m_fadeDuration = duration; m_fadeTime = 0;
            m_nextCursor.Start(offset, Direction(state, speed));   // events: the newest playing from now
        }
        return true;
    }

    void AnimatorInstance::Step(double elapsed, float speed, bool& advance) {
        m_spans.clear();
        if (std::isfinite(speed)) m_lastSpeed = speed;
        if (!std::isfinite(elapsed) || elapsed < 0 || !std::isfinite(speed) ||
            !std::isfinite(elapsed * std::abs(double(speed)))) advance = false;
        const double previous = m_clock.progress;
        const bool wasTransitioning = m_next != InvalidModelIndex;
        if (advance) {
            if (!m_frozen) StepClock(m_current, m_clock, elapsed, speed);
            if (wasTransitioning) {
                const double previousNext = m_nextClock.progress;
                StepClock(m_next, m_nextClock, elapsed, speed);
                NoteSpan(m_next, m_nextCursor, m_nextClock.progress - previousNext, speed);   // events: the newest moved
                m_fadeTime += elapsed * std::abs(double(speed));
                if (m_fadeTime >= m_fadeDuration) {
                    m_current = m_next; m_clock = m_nextClock; m_next = InvalidModelIndex;
                    m_frozen = false; m_firstUpdate = true;
                    m_cursor = m_nextCursor; m_nextCursor = {};
                } else {
                    // Only transitions marked interruptible may cut into a running crossfade:
                    // from Any State, or from the state being faded to (on that state's clock).
                    for (const auto& transition : m_definition->transitions) {
                        if (!transition.interruptible) continue;
                        if (transition.from != InvalidModelIndex && transition.from != m_next) continue;
                        if (transition.to == m_next && !transition.canTransitionToSelf) continue;
                        if (!ExitReady(transition, m_next, m_nextClock, previousNext, false) || !Conditions(transition)) continue;
                        Begin(transition, speed);
                        break;
                    }
                }
            } else {
                NoteSpan(m_current, m_cursor, m_clock.progress - previous, speed);   // events: the newest moved
                const bool firstUpdate = m_firstUpdate;
                m_firstUpdate = false;
                for (const auto& transition : m_definition->transitions) {
                    if (transition.from != InvalidModelIndex && transition.from != m_current) continue;
                    if (transition.to == m_current && !transition.canTransitionToSelf) continue;
                    if (!ExitReady(transition, m_current, m_clock, previous, firstUpdate) || !Conditions(transition)) continue;
                    Begin(transition, speed);
                    break; // deterministic priority; at most one automatic transition per update
                }
            }
            // Events: a state entered during this update, at its start.
            const bool blending = m_next != InvalidModelIndex;
            if ((blending ? m_nextCursor : m_cursor).pending)
                NoteSpan(blending ? m_next : m_current, blending ? m_nextCursor : m_cursor, 0.0, speed);
        }
    }

    bool AnimatorInstance::Update(double elapsed, float speed, bool advance, ModelPose& output) {
        if (!m_definition) { output = {}; return false; }
        Step(elapsed, speed, advance);
        const auto sample = [&](uint32_t state, const Clock& clock, auto& local) { return SampleState(state, clock, local); };
        if (m_next == InvalidModelIndex) {
            if (!sample(m_current, m_clock, output.local)) { output = {}; return false; }
        } else {
            if ((!m_frozen && !sample(m_current, m_clock, m_source)) || !sample(m_next, m_nextClock, m_target)) {
                output = {}; return false;
            }
            output.local.resize(m_model->nodes.size());
            const float alpha = TransitionWeight();
            for (size_t i = 0; i < output.local.size(); ++i) {
                auto& local = output.local[i];
                const auto& a = m_source[i]; const auto& b = m_target[i];
                local = a; // exact authored matrices survive unchanged
                if (local.hasMatrix) continue;
                local.translation = glm::mix(a.translation, b.translation, alpha);
                local.scale = glm::mix(a.scale, b.scale, alpha);
                local.rotation = glm::normalize(glm::slerp(glm::normalize(a.rotation), glm::normalize(b.rotation), alpha));
            }
        }
        m_lastLocal = output.local;
        if (!m_layers.empty()) ApplyLayers(elapsed, speed, advance, output.local);   // step 6
        return BuildModelPose(*m_model, output);
    }

    // ---- Layers (animation plan step 6) ----
    namespace {
        // A pose as what it does since `reference`, node by node: an additive layer's. Rotations as reference^-1 x
        // pose (so a layer puts it on top as below x delta, in the node's own frame), positions as the difference,
        // scales as the ratio. Nodes with authored matrices never animate: marked to be left alone.
        void ToDelta(std::vector<ModelLocalTransform>& pose, const std::vector<ModelLocalTransform>& reference) {
            for (size_t i = 0; i < pose.size(); ++i) {
                auto& node = pose[i];
                if (node.hasMatrix || i >= reference.size() || reference[i].hasMatrix) { node.hasMatrix = true; continue; }
                const auto& r = reference[i];
                node.translation -= r.translation;
                node.rotation = glm::normalize(glm::conjugate(glm::normalize(r.rotation)) * glm::normalize(node.rotation));
                for (int k = 0; k < 3; ++k) node.scale[k] = std::abs(r.scale[k]) > 1e-6f ? node.scale[k] / r.scale[k] : 1.0f;
            }
        }
        // Two poses (or two deltas) mixed, `alpha` of the way from a to b: as a crossfade mixes them.
        void MixPoses(const std::vector<ModelLocalTransform>& a, const std::vector<ModelLocalTransform>& b, float alpha,
                      std::vector<ModelLocalTransform>& out) {
            out.resize(std::min(a.size(), b.size()));
            for (size_t i = 0; i < out.size(); ++i) {
                auto& local = out[i];
                local = a[i];
                if (local.hasMatrix || b[i].hasMatrix) continue;
                local.translation = glm::mix(a[i].translation, b[i].translation, alpha);
                local.scale = glm::mix(a[i].scale, b[i].scale, alpha);
                local.rotation = glm::normalize(glm::slerp(glm::normalize(a[i].rotation), glm::normalize(b[i].rotation), alpha));
            }
        }
    }

    int AnimatorInstance::FindLayer(std::string_view name) const {
        if (!m_definition) return -1;
        for (size_t l = 0; l < m_definition->layers.size() && l < m_layers.size(); ++l)
            if (m_definition->layers[l].name == name) return static_cast<int>(l);
        return -1;
    }

    bool AnimatorInstance::SetLayerWeight(size_t layer, float weight) {
        if (layer >= m_layerWeights.size() || std::isnan(weight)) return false;
        m_layerWeights[layer] = std::clamp(weight, 0.0f, 1.0f);
        return true;
    }

    void AnimatorInstance::ApplyLayers(double elapsed, float speed, bool advance, std::vector<ModelLocalTransform>& local) {
        const auto& parameters = m_definition->parameters;
        for (size_t l = 0; l < m_layers.size(); ++l) {
            AnimatorInstance& layer = m_layers[l];
            // The parameters are shared, bottom layer first: a layer sees what the scripts set and the layers below
            // left, and a trigger it uses up (or resets as its state changes) is gone for the layers above too.
            layer.m_parameters = m_parameters;
            // Stride matching's setting-up is the base layer's (AnimatedModelSystem sets it there): a layer's blend
            // trees match the same ground.
            layer.m_groundScale = m_groundScale; layer.m_cadenceCap = m_cadenceCap; layer.m_strideAllowance = m_strideAllowance;
            bool stepping = advance;
            layer.Step(elapsed, speed, stepping);
            for (size_t p = 0; p < m_parameters.size() && p < layer.m_parameters.size(); ++p)
                if (parameters[p].type == AnimatorParameterType::Trigger) m_parameters[p].boolean = layer.m_parameters[p].boolean;
            const float weight = m_layerWeights[l];
            float amount = 0.0f;
            if (!(weight > 0.0f) || !layer.SampleLayer(m_layerPose, amount) || !(amount > 0.0f)) continue;
            const float a = std::clamp(weight * amount, 0.0f, 1.0f);
            const auto& mask = m_layerMasks[l];
            const bool additive = layer.m_additive;
            for (size_t i = 0; i < local.size() && i < m_layerPose.size(); ++i) {
                if (!mask.empty() && !mask[i]) continue;
                auto& node = local[i];
                const auto& top = m_layerPose[i];
                if (node.hasMatrix || top.hasMatrix) continue;
                if (additive) {
                    node.translation += top.translation * a;
                    node.scale *= glm::mix(glm::vec3(1.0f), top.scale, a);
                    node.rotation = glm::normalize(glm::normalize(node.rotation) *
                                                   glm::slerp(glm::quat(1.0f, 0.0f, 0.0f, 0.0f), glm::normalize(top.rotation), a));
                } else {
                    node.translation = glm::mix(node.translation, top.translation, a);
                    node.scale = glm::mix(node.scale, top.scale, a);
                    node.rotation = glm::normalize(glm::slerp(glm::normalize(node.rotation), glm::normalize(top.rotation), a));
                }
            }
        }
    }

    bool AnimatorInstance::SampleFor(uint32_t state, const Clock& clock, std::vector<ModelLocalTransform>& out) {
        if (!SampleState(state, clock, out)) return false;
        if (!m_additive) return true;
        // What the clip does since its first frame (a blend tree: its motions' first frames, at today's weights).
        const bool tree = m_definition->states[state].IsBlendTree();
        if (!tree && state < m_references.size()) {
            auto& reference = m_references[state];
            if (reference.empty() && !SampleState(state, Clock{}, reference)) return false;
            ToDelta(out, reference);
        } else {
            if (!SampleState(state, Clock{}, m_reference)) return false;
            ToDelta(out, m_reference);
        }
        return true;
    }

    bool AnimatorInstance::SampleLayer(std::vector<ModelLocalTransform>& out, float& amount) {
        // On a layer, a state with no clip shows nothing: the layers below show through.
        const auto shows = [&](uint32_t s) {
            return s < m_definition->states.size() &&
                (m_definition->states[s].IsBlendTree() || (s < m_clips.size() && m_clips[s] != InvalidModelIndex));
        };
        amount = 0.0f;
        if (m_next == InvalidModelIndex) {
            if (shows(m_current)) {
                if (!SampleFor(m_current, m_clock, out)) return false;
                amount = 1.0f;
            }
        } else {
            const float alpha = TransitionWeight();
            const float from = m_frozen ? m_frozenAmount : (shows(m_current) ? 1.0f : 0.0f);   // frozen: as much as showed then
            const float to = shows(m_next) ? 1.0f : 0.0f;
            if (!m_frozen && from > 0.0f && !SampleFor(m_current, m_clock, m_source)) return false;
            if (to > 0.0f && !SampleFor(m_next, m_nextClock, m_target)) return false;
            amount = from * (1.0f - alpha) + to * alpha;
            if (from > 0.0f && to > 0.0f) MixPoses(m_source, m_target, amount > 0.0f ? to * alpha / amount : 0.0f, out);
            else if (from > 0.0f) out = m_source;
            else if (to > 0.0f) out = m_target;
        }
        if (amount > 0.0f) m_lastLocal = out;
        m_lastAmount = amount;
        return true;
    }

    // One state's local pose at its clock. A blend tree samples each motion that has weight at the
    // same fraction of its own clip and mixes them: positions and scales by weight, rotations as a
    // weighted sum turned to the same hemisphere, then normalised. A node with an authored matrix
    // keeps the heaviest motion's.
    bool AnimatorInstance::SampleState(uint32_t index, const Clock& clock, std::vector<ModelLocalTransform>& local) {
        const auto& state = m_definition->states[index];
        if (!state.IsBlendTree()) return SampleModelLocalPose(*m_model, m_clips[index], clock.time, local);
        TreeWeights(index, m_weights);
        const auto& motions = state.blend.motions;
        const auto& clips = m_motionClips[index];
        size_t heaviest = 0;
        for (size_t m = 1; m < m_weights.size(); ++m) if (m_weights[m] > m_weights[heaviest]) heaviest = m;
        const auto motionTime = [&](size_t m) {
            const uint32_t clip = clips[m];
            const float duration = clip < m_model->animations.size() ? m_model->animations[clip].duration : 0.0f;
            const float phase = std::clamp(clock.time, 0.0f, 1.0f);
            return duration * (motions[m].speed < 0 ? 1.0f - phase : phase);
        };
        if (!SampleModelLocalPose(*m_model, clips[heaviest], motionTime(heaviest), local)) return false;
        const float first = m_weights[heaviest];
        if (first >= 1.0f) return true;   // one motion alone: exactly its pose
        for (auto& node : local) {
            if (node.hasMatrix) continue;
            node.translation *= first; node.scale *= first;
            node.rotation = glm::normalize(node.rotation) * first;
        }
        for (size_t m = 0; m < m_weights.size(); ++m) {
            const float w = m_weights[m];
            if (m == heaviest || !(w > 0.0f)) continue;
            if (!SampleModelLocalPose(*m_model, clips[m], motionTime(m), m_motionLocal)) return false;
            for (size_t i = 0; i < local.size() && i < m_motionLocal.size(); ++i) {
                auto& node = local[i];
                if (node.hasMatrix) continue;
                const auto& other = m_motionLocal[i];
                node.translation += other.translation * w;
                node.scale += other.scale * w;
                glm::quat q = glm::normalize(other.rotation);
                if (glm::dot(q, node.rotation) < 0.0f) q = -q;
                node.rotation += q * w;
            }
        }
        for (auto& node : local) {
            if (node.hasMatrix) continue;
            const float length = glm::length(node.rotation);
            node.rotation = length > 1e-6f && std::isfinite(length) ? node.rotation / length : glm::quat(1.0f, 0.0f, 0.0f, 0.0f);
        }
        return true;
    }

    // A tree's feet at rate 1 and state speed 1: the distance the mixed cycle covers / its length.
    // Each motion covers groundSpeed x its clip's length per cycle, whatever its own speed.
    float AnimatorInstance::NaturalGroundSpeed(uint32_t index) const {
        const auto& state = m_definition->states[index];
        if (!state.IsBlendTree()) return 0.0f;
        std::vector<float> weights; TreeWeights(index, weights);
        double distance = 0.0, length = 0.0, sum = 0.0;
        for (size_t m = 0; m < weights.size(); ++m) {
            const float l = MotionLength(index, m);
            if (!(l > 0 && weights[m] > 0)) continue;
            const uint32_t clip = m_motionClips[index][m];
            const float duration = clip < m_model->animations.size() ? m_model->animations[clip].duration : 0.0f;
            distance += double(weights[m]) * double(state.blend.motions[m].groundSpeed) * duration;
            length += double(weights[m]) * l; sum += weights[m];
        }
        return length > 0 && sum > 0 ? static_cast<float>(distance / length) : 0.0f;
    }

    float AnimatorInstance::Cadence(uint32_t index) const {
        if (!m_definition || index >= m_definition->states.size()) return 1.0f;
        const auto& state = m_definition->states[index];
        const auto& b = state.blend;
        if (!state.IsBlendTree() || b.strideParameter == InvalidModelIndex || !(m_groundScale > 0)) return 1.0f;
        const double natural = double(NaturalGroundSpeed(index)) * std::abs(double(StateSpeed(index))) * m_groundScale;   // m/s at cadence 1
        if (!(natural > 0) || !std::isfinite(natural)) return 1.0f;
        const double wanted = std::abs(double(ParameterNumber(b.strideParameter))) / (natural * double(m_strideAllowance));
        const double most = m_cadenceCap > 0 ? std::min(double(b.cadenceMax), double(m_cadenceCap)) : double(b.cadenceMax);
        return static_cast<float>(std::clamp(std::isfinite(wanted) ? wanted : 1.0, double(b.cadenceMin), std::max(most, double(b.cadenceMin))));
    }

    float AnimatorInstance::StateGroundSpeed(uint32_t index) const {
        return NaturalGroundSpeed(index) * std::abs(StateSpeed(index)) * Cadence(index);
    }

    float AnimatorInstance::GroundSpeed() const {
        if (!m_definition || m_current >= m_definition->states.size()) return 0.0f;
        float speed = StateGroundSpeed(m_current);
        if (m_next != InvalidModelIndex) {
            const float w = TransitionWeight();
            speed = (m_frozen ? 0.0f : speed) * (1.0f - w) + StateGroundSpeed(m_next) * w;
        }
        return speed * std::abs(m_lastSpeed);
    }

    bool AnimatorInstance::MotionWeights(uint32_t state, std::vector<float>& weights) const {
        weights.clear();
        if (!m_definition || state >= m_definition->states.size() || !m_definition->states[state].IsBlendTree()) return false;
        TreeWeights(state, weights);
        return true;
    }

    AnimatorValue* AnimatorInstance::Find(std::string_view name, AnimatorParameterType type) {
        if (!m_definition) return nullptr;
        for (size_t i = 0; i < m_definition->parameters.size(); ++i)
            if (m_definition->parameters[i].name == name && m_definition->parameters[i].type == type) return &m_parameters[i];
        return nullptr;
    }
    uint32_t AnimatorInstance::FindState(std::string_view name) const {
        if (!m_definition) return InvalidModelIndex;
        for (size_t i = 0; i < m_definition->states.size(); ++i)
            if (m_definition->states[i].name == name) return static_cast<uint32_t>(i);
        return InvalidModelIndex;
    }
    uint32_t AnimatorInstance::StateClip(uint32_t state) const {
        if (!m_definition || state >= m_clips.size()) return InvalidModelIndex;
        if (!m_definition->states[state].IsBlendTree()) return m_clips[state];
        std::vector<float> weights; TreeWeights(state, weights);
        size_t heaviest = 0;
        for (size_t m = 1; m < weights.size(); ++m) if (weights[m] > weights[heaviest]) heaviest = m;
        return heaviest < m_motionClips[state].size() ? m_motionClips[state][heaviest] : InvalidModelIndex;
    }
    float AnimatorInstance::StateLength(uint32_t state) const {
        if (!m_definition || state >= m_definition->states.size()) return -1.0f;
        const float speed = std::abs(StateSpeed(state));
        const float duration = m_definition->states[state].IsBlendTree() ? TreeLength(state) : ClipDuration(state);
        return speed > 0 && duration > 0 ? duration / speed : 0.0f;
    }
    float AnimatorInstance::EventTime(uint32_t state, const ClipEventTable* table, std::string_view name, bool end) const {
        if (!m_definition || !m_model || !table || state >= m_definition->states.size()) return -1.0f;
        const auto& s = m_definition->states[state];
        bool reverse = StateSpeed(state) < 0;
        uint32_t clip = InvalidModelIndex;
        if (s.IsBlendTree()) {
            // The clip whose events the tree fires (NoteSpan): its heaviest motion's, turned round with it.
            std::vector<float> weights; TreeWeights(state, weights);
            size_t heaviest = 0;
            for (size_t m = 1; m < weights.size(); ++m) if (weights[m] > weights[heaviest]) heaviest = m;
            if (state < m_motionClips.size() && heaviest < m_motionClips[state].size()) {
                clip = m_motionClips[state][heaviest];
                if (heaviest < s.blend.motions.size() && s.blend.motions[heaviest].speed < 0) reverse = !reverse;
            }
        } else if (state < m_clips.size()) clip = m_clips[state];
        if (clip >= m_model->animations.size() || clip >= table->byClip.size()) return -1.0f;
        const float duration = m_model->animations[clip].duration;
        const float pass = StateLength(state);
        if (!(duration > 0) || !(pass > 0)) return -1.0f;
        float firstBegin = -1.0f, firstFinish = -1.0f;   // the one met first this way round
        for (const auto& e : table->byClip[clip]) {
            if (e.name != name) continue;
            float begin = std::clamp(e.time, 0.0f, duration);
            float finish = std::clamp(e.time + std::max(0.0f, e.duration), begin, duration);
            if (reverse) { const float b = duration - finish; finish = duration - begin; begin = b; }
            if (firstBegin < 0 || begin < firstBegin) { firstBegin = begin; firstFinish = finish; }
        }
        if (firstBegin < 0) return -1.0f;
        return (end ? firstFinish : firstBegin) / duration * pass;
    }
    const AnimatorValue* AnimatorInstance::Parameter(uint32_t index) const {
        return index < m_parameters.size() ? &m_parameters[index] : nullptr;
    }
    bool AnimatorInstance::SetFloat(std::string_view name, float value) {
        auto* p = Find(name, AnimatorParameterType::Float); if (!p || !std::isfinite(value)) return false;
        p->number = value; return true;
    }
    bool AnimatorInstance::SetInteger(std::string_view name, int32_t value) {
        auto* p = Find(name, AnimatorParameterType::Integer); if (!p) return false; p->integer = value; return true;
    }
    bool AnimatorInstance::SetBool(std::string_view name, bool value) {
        auto* p = Find(name, AnimatorParameterType::Bool); if (!p) return false; p->boolean = value; return true;
    }
    bool AnimatorInstance::SetTrigger(std::string_view name) {
        auto* p = Find(name, AnimatorParameterType::Trigger); if (!p) return false; p->boolean = true; return true;
    }
    bool AnimatorInstance::ResetTrigger(std::string_view name) {
        auto* p = Find(name, AnimatorParameterType::Trigger); if (!p) return false; p->boolean = false; return true;
    }
}
