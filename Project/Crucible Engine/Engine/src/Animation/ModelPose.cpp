#include "Animation/ModelPose.h"
#include <algorithm>
#include <cmath>
#include <glm/gtc/matrix_transform.hpp>
#include <glm/gtc/quaternion.hpp>

namespace Crucible {
    namespace {
        float ResolveTime(double next, float duration, bool loop) {
            if (!loop) return static_cast<float>(std::clamp(next, 0.0, double(duration)));
            double wrapped = std::fmod(next, double(duration));
            if (wrapped < 0.0) wrapped += duration;
            // Narrowing a value just below duration can round up to duration.
            // Preserve [0,duration), including the end of a reverse loop.
            return std::min(static_cast<float>(wrapped), std::nextafter(duration, 0.0f));
        }

        bool Finite(const glm::mat4& matrix) {
            for (int c = 0; c < 4; ++c) for (int r = 0; r < 4; ++r)
                if (!std::isfinite(matrix[c][r])) return false;
            return true;
        }

        bool ClearEvaluated(ModelPose& pose) {
            pose.global.clear();
            pose.palettes.clear();
            return false;
        }
    }

    float AdvanceModelTime(float time, float delta, float duration, bool loop) {
        if (!std::isfinite(duration) || !(duration > 0.0f)) return 0.0f;
        if (!std::isfinite(time)) time = 0.0f;
        if (!std::isfinite(delta)) delta = 0.0f;
        return ResolveTime(double(time) + delta, duration, loop);
    }

    ModelPlaybackStep StepModelPlayback(float time, double deltaSeconds, float speed,
                                       float duration, bool loop) {
        if (!std::isfinite(duration) || !(duration > 0.0f)) return {0.0f, true};
        if (!std::isfinite(time)) time = 0.0f;
        ModelPlaybackStep result{std::clamp(time, 0.0f, duration), false};
        // Preserve a scrubbed final key when no time actually advances.
        if (!std::isfinite(deltaSeconds) || deltaSeconds < 0.0 ||
            !std::isfinite(speed) || speed == 0.0f || deltaSeconds == 0.0) return result;
        const double delta = deltaSeconds * double(speed);
        const double next = double(result.time) + delta;
        if (!std::isfinite(next)) return result;
        result.time = ResolveTime(next, duration, loop);
        result.finished = !loop && ((delta > 0.0 && next >= duration) || (delta < 0.0 && next <= 0.0));
        return result;
    }

    bool SampleModelLocalPose(const ModelResource& model, uint32_t clipIndex, float time,
                              std::vector<ModelLocalTransform>& local) {
        local.resize(model.nodes.size());
        for (size_t i = 0; i < local.size(); ++i) local[i] = model.nodes[i].local;
        if (clipIndex == InvalidModelIndex) return true;
        if (clipIndex >= model.animations.size()) return false;
        const auto& clip = model.animations[clipIndex];
        // Preserve fractional times when original timestamps are very large.
        const double at = double(clip.startTime) +
            std::clamp(std::isfinite(time) ? double(time) : 0.0, 0.0, double(clip.duration));
        for (const auto& channel : clip.channels) {
            const auto& sampler = clip.samplers[channel.sampler];
            const auto upper = std::upper_bound(sampler.times.begin(), sampler.times.end(), at);
            const size_t a = upper == sampler.times.begin() ? 0 : size_t(upper - sampler.times.begin() - 1);
            const size_t b = std::min(a + 1, sampler.times.size() - 1);
            float t = 0.0f;
            if (sampler.interpolation == AnimationInterpolation::Linear && a != b)
                t = static_cast<float>(std::clamp((at - sampler.times[a]) /
                    (double(sampler.times[b]) - sampler.times[a]), 0.0, 1.0));
            auto& transform = local[channel.node];
            if (channel.target == AnimationTarget::Rotation) {
                const auto& va = sampler.values[a]; const auto& vb = sampler.values[b];
                // Import permits small quantization/export error in unit keys.
                // Normalize both endpoints before slerp, not just its result.
                const auto qa = glm::normalize(glm::quat(va.w, va.x, va.y, va.z));
                const auto qb = glm::normalize(glm::quat(vb.w, vb.x, vb.y, vb.z));
                transform.rotation = t == 0.0f ? qa : glm::normalize(glm::slerp(qa, qb, t));
            } else {
                const glm::vec3 value = glm::mix(glm::vec3(sampler.values[a]), glm::vec3(sampler.values[b]), t);
                if (channel.target == AnimationTarget::Translation) transform.translation = value;
                else transform.scale = value;
            }
        }
        return true;
    }

    bool BuildModelPose(const ModelResource& model, ModelPose& pose) {
        if (pose.local.size() != model.nodes.size()) return ClearEvaluated(pose);
        pose.global.resize(model.nodes.size());
        pose.palettes.resize(model.nodes.size());
        for (auto& palette : pose.palettes) palette.clear();
        for (uint32_t index : model.nodeOrder) {
            const auto& node = model.nodes[index]; const auto& transform = pose.local[index];
            const glm::mat4 matrix = transform.hasMatrix ? transform.matrix :
                glm::translate(glm::mat4(1), transform.translation) * glm::mat4_cast(transform.rotation) *
                glm::scale(glm::mat4(1), transform.scale);
            if (!Finite(matrix)) return ClearEvaluated(pose);
            pose.global[index] = node.parent == InvalidModelIndex ? matrix : pose.global[node.parent] * matrix;
            if (!Finite(pose.global[index])) return ClearEvaluated(pose);
        }
        for (size_t index = 0; index < model.nodes.size(); ++index) {
            auto& palette = pose.palettes[index];
            const auto& node = model.nodes[index];
            if (node.mesh == InvalidModelIndex || node.skin == InvalidModelIndex) continue;
            const auto& skin = model.skins[node.skin];
            // Test actual singularity in double precision. Small invertible
            // scales must not disappear because a float determinant is tiny.
            const glm::dmat4 meshGlobal(pose.global[index]);
            const double determinant = glm::determinant(meshGlobal);
            if (!std::isfinite(determinant) || determinant == 0.0) continue;
            const glm::dmat4 meshInverse = glm::inverse(meshGlobal);
            palette.resize(skin.jointNodes.size());
            for (size_t joint = 0; joint < palette.size(); ++joint) {
                palette[joint] = glm::mat4(meshInverse * glm::dmat4(pose.global[skin.jointNodes[joint]]) *
                                          glm::dmat4(skin.inverseBindMatrices[joint]));
                if (!Finite(palette[joint])) { palette.clear(); break; }
            }
        }
        return true;
    }

    bool IsModelNodeInSubtree(const ModelResource& model, uint32_t node, uint32_t root) {
        for (size_t guard = 0; node < model.nodes.size() && guard < model.nodes.size(); ++guard) {
            if (root == InvalidModelIndex || node == root) return true;
            node = model.nodes[node].parent;
        }
        return false;
    }

    bool ModelRootInverse(const ModelPose& pose, uint32_t root, glm::mat4& inverse) {
        inverse = glm::mat4(1);
        if (root == InvalidModelIndex) return true;
        if (root >= pose.global.size()) return false;
        const glm::dmat4 matrix(pose.global[root]);
        const double determinant = glm::determinant(matrix);
        if (!std::isfinite(determinant) || determinant == 0.0) return false;
        inverse = glm::mat4(glm::inverse(matrix));
        if (Finite(inverse)) return true;
        inverse = glm::mat4(1);
        return false;
    }

    bool ModelNodeTransform(const ModelResource& model, const ModelPose& pose,
                            uint32_t root, uint32_t node, glm::mat4& transform) {
        transform = glm::mat4(1);
        glm::mat4 inverse;
        if (node >= pose.global.size() || !IsModelNodeInSubtree(model, node, root) ||
            !ModelRootInverse(pose, root, inverse)) return false;
        const auto result = inverse * pose.global[node];
        if (!Finite(result)) return false;
        transform = result;
        return true;
    }

    namespace {
        // The rotation of a matrix with its (uniform) scale taken out.
        bool RotationOf(const glm::mat4& matrix, glm::quat& rotation) {
            glm::mat3 basis(matrix);
            for (int column = 0; column < 3; ++column) {
                const float length = glm::length(basis[column]);
                if (!std::isfinite(length) || length <= 1e-12f) return false;
                basis[column] /= length;
            }
            if (glm::determinant(basis) <= 0.0f) return false;   // mirrored: no rotation describes it
            rotation = glm::normalize(glm::quat_cast(basis));
            return std::isfinite(rotation.x) && std::isfinite(rotation.y) && std::isfinite(rotation.z) && std::isfinite(rotation.w);
        }
    }

    bool ApplyWorldBoneRotations(const ModelResource& model, ModelPose& pose, const glm::mat4& modelToWorld,
                                 const std::vector<WorldBoneRotation>& rotations) {
        if (rotations.empty()) return true;
        const size_t count = model.nodes.size();
        if (pose.local.size() != count || pose.global.size() != count) return false;
        glm::quat worldOfModel;
        if (!Finite(modelToWorld) || !RotationOf(modelToWorld, worldOfModel)) return true;   // nothing sensible to do
        const glm::quat modelOfWorld = glm::inverse(worldOfModel);
        bool changed = false;
        for (const uint32_t node : model.nodeOrder) {   // parent first: a turned parent is in place for its child
            for (const auto& request : rotations) {
                if (request.node != node || node >= count || pose.local[node].hasMatrix) continue;
                const glm::quat& q = request.rotation;
                if (!std::isfinite(q.x) || !std::isfinite(q.y) || !std::isfinite(q.z) || !std::isfinite(q.w) ||
                    glm::length(q) < 1e-6f) continue;
                if (changed && !BuildModelPose(model, pose)) return false;   // the parents' globals as turned so far
                glm::quat parent{1.0f, 0.0f, 0.0f, 0.0f};
                const uint32_t p = model.nodes[node].parent;
                if (p != InvalidModelIndex && p < count && !RotationOf(pose.global[p], parent)) continue;
                pose.local[node].rotation = glm::normalize(glm::inverse(parent) * (modelOfWorld * glm::normalize(q)));
                changed = true;
            }
        }
        return !changed || BuildModelPose(model, pose);
    }

    bool ModelNodeWorld(const ModelPose& pose, const glm::mat4& modelToWorld, uint32_t node,
                        glm::vec3& position, glm::quat& rotation) {
        if (node >= pose.global.size()) return false;
        const glm::mat4 world = modelToWorld * pose.global[node];
        if (!Finite(world) || !RotationOf(world, rotation)) return false;
        position = glm::vec3(world[3]);
        return true;
    }

    // ---- Legs: two-bone IK and foot planting (step 7d) ----
    namespace {
        bool FiniteVector(const glm::vec3& v) { return std::isfinite(v.x) && std::isfinite(v.y) && std::isfinite(v.z); }
        // The shortest rotation taking direction a to direction b (both non-zero).
        glm::quat FromTo(const glm::vec3& a, const glm::vec3& b) {
            const glm::vec3 x = glm::normalize(a), y = glm::normalize(b);
            const float d = glm::dot(x, y);
            if (d >= 1.0f - 1e-7f) return glm::quat(1.0f, 0.0f, 0.0f, 0.0f);
            if (d <= -1.0f + 1e-7f) {   // opposite: half a turn about any axis across a
                glm::vec3 axis = glm::cross(x, glm::vec3(1.0f, 0.0f, 0.0f));
                if (glm::dot(axis, axis) < 1e-6f) axis = glm::cross(x, glm::vec3(0.0f, 1.0f, 0.0f));
                return glm::angleAxis(3.14159265358979f, glm::normalize(axis));
            }
            const glm::vec3 c = glm::cross(x, y);
            return glm::normalize(glm::quat(1.0f + d, c.x, c.y, c.z));
        }
        glm::vec3 Point(const glm::mat4& m, const glm::vec3& p) { return glm::vec3(m * glm::vec4(p, 1.0f)); }
    }

    bool SolveTwoBoneIK(const ModelResource& model, ModelPose& pose, uint32_t upper, uint32_t lower,
                        const glm::vec3& tip, const glm::vec3& target, float weight, const glm::vec3& bendAxis) {
        const size_t count = model.nodes.size();
        if (upper >= count || lower >= count || pose.global.size() != count || pose.local.size() != count ||
            pose.local[upper].hasMatrix || pose.local[lower].hasMatrix || !FiniteVector(target) || !FiniteVector(tip)) return true;
        weight = std::isfinite(weight) ? std::clamp(weight, 0.0f, 1.0f) : 0.0f;
        if (weight <= 0.0f) return true;
        const glm::vec3 H(pose.global[upper][3]), K(pose.global[lower][3]), T = Point(pose.global[lower], tip);
        const float a = glm::length(K - H), b = glm::length(T - K);
        if (!(a > 1e-6f) || !(b > 1e-6f)) return true;
        const float c = std::clamp(glm::length(target - H), std::abs(a - b) + 1e-4f, (a + b) * 0.9999f);
        // The knee: open or close it about the leg's own bend axis until hip to foot is c long.
        const glm::vec3 u = (H - K) / a, v = (T - K) / b;
        glm::vec3 axis = glm::cross(u, v);
        if (glm::dot(axis, axis) < 1e-10f) axis = bendAxis;                   // straight: the rest pose's plane
        if (glm::dot(axis, axis) < 1e-10f) axis = glm::cross(u, std::abs(u.x) < 0.9f ? glm::vec3(1, 0, 0) : glm::vec3(0, 1, 0));
        axis = glm::normalize(axis);
        const float now = std::acos(std::clamp(glm::dot(u, v), -1.0f, 1.0f));
        const float want = std::acos(std::clamp((a * a + b * b - c * c) / (2.0f * a * b), -1.0f, 1.0f));
        const glm::quat knee = glm::angleAxis(want - now, axis);   // about axis = u x v: a positive turn opens the knee
        const glm::vec3 foot = K + knee * (T - K);
        // The hip: swing the whole leg so the foot points at the target.
        const glm::vec3 toFoot = foot - H, toTarget = target - H;
        const glm::quat hip = glm::dot(toTarget, toTarget) > 1e-12f && glm::dot(toFoot, toFoot) > 1e-12f ? FromTo(toFoot, toTarget)
                                                                                                         : glm::quat(1.0f, 0.0f, 0.0f, 0.0f);
        glm::quat upperNow, lowerNow;
        if (!RotationOf(pose.global[upper], upperNow) || !RotationOf(pose.global[lower], lowerNow)) return true;
        const glm::quat upperNew = glm::normalize(hip * upperNow), lowerNew = glm::normalize(hip * knee * lowerNow);
        std::vector<WorldBoneRotation> turns{{upper, glm::slerp(upperNow, upperNew, weight)}, {lower, glm::slerp(lowerNow, lowerNew, weight)}};
        return ApplyWorldBoneRotations(model, pose, glm::mat4(1.0f), turns);   // model space as "world"
    }

    bool OffsetModelNode(const ModelResource& model, ModelPose& pose, uint32_t node, const glm::vec3& offset) {
        const size_t count = model.nodes.size();
        if (node >= count || pose.local.size() != count || pose.global.size() != count || pose.local[node].hasMatrix ||
            !FiniteVector(offset) || glm::dot(offset, offset) == 0.0f) return true;
        const uint32_t parent = model.nodes[node].parent;
        glm::vec3 local = offset;
        if (parent != InvalidModelIndex && parent < count) {
            const glm::mat3 basis(pose.global[parent]);
            if (!(std::abs(glm::determinant(basis)) > 1e-12f)) return true;
            local = glm::inverse(basis) * offset;
        }
        pose.local[node].translation += local;
        return BuildModelPose(model, pose);
    }

    bool FootPlanter::Setup(const ModelResource& model, const std::vector<std::pair<uint32_t, uint32_t>>& legs, uint32_t pelvis,
                            std::string* error) {
        const auto fail = [&](const std::string& text) { if (error) *error = text; m_legs.clear(); return false; };
        m_legs.clear(); m_pelvis = InvalidModelIndex; m_stride = 1.0f; m_pelvisDrop = 0.0f;
        if (legs.empty() || legs.size() > 8) return fail("Foot planting needs 1..8 legs");
        ModelPose rest;
        if (!EvaluateModelPose(model, InvalidModelIndex, 0.0f, rest)) return fail("The model's rest pose is invalid");
        const size_t count = model.nodes.size();
        for (const auto& [upper, lower] : legs) {
            if (upper >= count || lower >= count) return fail("A leg names a bone the model does not have");
            if (model.nodes[lower].parent != upper)
                return fail("'" + model.nodes[lower].name + "' is not a child of '" + model.nodes[upper].name + "'");
            if (rest.local[upper].hasMatrix || rest.local[lower].hasMatrix) return fail("A leg bone has an authored matrix and cannot be turned");
            // The foot: the furthest the lower bone's own meshes reach along its +Y (Blender's bone axis).
            const glm::mat4 toLower = glm::inverse(rest.global[lower]);
            float reach = 0.0f; bool found = false;
            for (const uint32_t child : model.nodes[lower].children) {
                if (child >= count || model.nodes[child].mesh >= model.meshes.size()) continue;
                const glm::mat4 m = toLower * rest.global[child];
                for (const auto& primitive : model.meshes[model.nodes[child].mesh].primitives)
                    for (const auto& vertex : primitive.vertices) { reach = std::max(reach, Point(m, vertex.position).y); found = true; }
            }
            if (model.nodes[lower].mesh < model.meshes.size())
                for (const auto& primitive : model.meshes[model.nodes[lower].mesh].primitives)
                    for (const auto& vertex : primitive.vertices) { reach = std::max(reach, vertex.position.y); found = true; }
            if (!found || !(reach > 1e-4f)) return fail("'" + model.nodes[lower].name + "' has no mesh to find its foot from");
            FootPlantingLeg leg;
            leg.upper = upper; leg.lower = lower; leg.tip = {0.0f, reach, 0.0f};
            const glm::vec3 H(rest.global[upper][3]), K(rest.global[lower][3]), T = Point(rest.global[lower], leg.tip);
            leg.length = glm::length(K - H) + glm::length(T - K);
            const glm::vec3 axis = glm::cross(H - K, T - K);
            leg.bendAxis = glm::dot(axis, axis) > 1e-10f ? glm::normalize(axis) : glm::vec3(0.0f);
            if (!(leg.length > 1e-4f)) return fail("A leg has no length");
            m_legs.push_back(leg);
        }
        m_pelvis = pelvis < count ? pelvis : InvalidModelIndex;
        if (error) error->clear();
        return true;
    }

    void FootPlanter::Release() {
        for (auto& leg : m_legs) { leg.planted = false; leg.weight = 0.0f; leg.wait = 0.0f; }
        m_stride = 1.0f; m_pelvisDrop = 0.0f;
    }

    bool FootPlanter::Update(const ModelResource& model, ModelPose& pose, const glm::mat4& modelToWorld, const glm::vec3& bodyVelocity,
                             float footSpeed, float groundScale, double deltaSeconds, const FootPlantingSettings& s,
                             FootGroundProbe probe, void* user) {
        if (m_legs.empty() || pose.global.size() != model.nodes.size()) return true;
        const float dt = std::isfinite(deltaSeconds) && deltaSeconds > 0 ? static_cast<float>(std::min(deltaSeconds, 0.25)) : 0.0f;
        const glm::mat4 toModel = glm::inverse(modelToWorld);
        if (!Finite(modelToWorld) || !Finite(toModel) || !(groundScale > 0) || !std::isfinite(groundScale)) return true;
        const glm::vec3 up = glm::normalize(glm::mat3(modelToWorld) * glm::vec3(0.0f, 1.0f, 0.0f));
        if (!FiniteVector(up)) return true;
        // The body's travel over the ground, and how much longer than the clip's the stride must be.
        const glm::vec3 velocity = FiniteVector(bodyVelocity) ? bodyVelocity - up * glm::dot(bodyVelocity, up) : glm::vec3(0.0f);
        const float speed = glm::length(velocity);
        const bool moving = speed > 0.05f * groundScale;
        const float feet = std::isfinite(footSpeed) && footSpeed > 0 ? footSpeed * groundScale : 0.0f;
        const float maxStride = std::max(1.0f, s.maxStride);
        float ratio = moving ? (feet > 0 ? speed / feet : std::numeric_limits<float>::infinity()) : 1.0f;
        // Too fast for the legs (or moving while the animation's feet stand still): no planting.
        const bool active = !(ratio > maxStride * std::max(1.0f, s.maxSlide));
        m_stride = active ? std::clamp(ratio, 1.0f / maxStride, maxStride) : 1.0f;
        const glm::vec3 direction = moving ? velocity / speed : glm::vec3(0.0f);
        const auto toward = [&](float value, float goal, float seconds) {
            if (!(seconds > 0)) return goal;
            const float step = dt / seconds;
            return value < goal ? std::min(goal, value + step) : std::max(goal, value - step);
        };
        // Pelvis: sink so the planted feet stay within reach (from where they would be now).
        if (m_pelvis != InvalidModelIndex && s.maxPelvisDrop > 0) {
            float need = 0.0f;
            for (const auto& leg : m_legs) {
                if (!leg.planted) continue;
                const glm::vec3 hip = Point(modelToWorld, glm::vec3(pose.global[leg.upper][3]));
                const float reach = std::max(s.maxReach * leg.length * groundScale,
                                             glm::length(Point(modelToWorld, Point(pose.global[leg.lower], leg.tip)) - hip));
                need = std::max(need, (glm::length(leg.plant - hip) - reach) / groundScale);
            }
            const float goal = std::clamp(need, 0.0f, s.maxPelvisDrop);
            const float rate = s.pelvisSeconds > 0 ? std::min(1.0f, dt / s.pelvisSeconds) : 1.0f;
            m_pelvisDrop += (goal - m_pelvisDrop) * rate;
        } else m_pelvisDrop = 0.0f;
        if (m_pelvisDrop > 1e-5f && !OffsetModelNode(model, pose, m_pelvis, glm::vec3(0.0f, -m_pelvisDrop, 0.0f))) return false;

        for (auto& leg : m_legs) {
            const glm::vec3 footModel = Point(pose.global[leg.lower], leg.tip);
            const glm::vec3 hip = Point(modelToWorld, glm::vec3(pose.global[leg.upper][3]));
            glm::vec3 foot = Point(modelToWorld, footModel);
            // The longer (or shorter) stride: the foot's offset along the travel, scaled.
            foot += direction * (glm::dot(foot - hip, direction) * (m_stride - 1.0f));
            const bool down = active && footModel.y < s.plantHeight;
            leg.wait = std::max(0.0f, leg.wait - dt);
            if (down && !leg.planted && leg.wait <= 0.0f) {
                leg.plant = foot;
                if (probe) {
                    glm::vec3 hit;
                    const glm::vec3 from = foot + up * (s.probeUp * groundScale), to = foot - up * (s.probeDown * groundScale);
                    if (probe(user, from, to, hit) && FiniteVector(hit)) leg.plant = hit + up * (std::max(0.0f, footModel.y) * groundScale);
                }
                leg.planted = true;
            } else if (!down) leg.planted = false;
            // Held too far: let go, and the animation brings the foot back under the hip (a step).
            // (never stricter than the animation itself, which may stretch the leg further than maxReach)
            const float reach = std::max(s.maxReach * leg.length * groundScale, glm::length(Point(modelToWorld, footModel) - hip) * 1.02f);
            if (leg.planted && glm::length(leg.plant - hip) > reach) {
                leg.planted = false; leg.wait = s.releaseSeconds;   // blend to the animation before planting again
            }
            if (leg.planted) leg.weight = toward(leg.weight, 1.0f, s.plantSeconds);
            else leg.weight = toward(leg.weight, 0.0f, s.releaseSeconds);
            const glm::vec3 held = leg.planted ? leg.plant : leg.lastTarget;
            const glm::vec3 target = foot + (held - foot) * leg.weight;
            leg.lastTarget = leg.planted ? leg.plant : (leg.weight > 0 ? leg.lastTarget : target);
            if (!active && leg.weight <= 0.0f) continue;   // the animation as it is
            if (!SolveTwoBoneIK(model, pose, leg.upper, leg.lower, leg.tip, Point(toModel, target), 1.0f, leg.bendAxis)) return false;
        }
        return true;
    }

    bool EvaluateModelPose(const ModelResource& model, uint32_t clipIndex, float time, ModelPose& pose) {
        if (!SampleModelLocalPose(model, clipIndex, time, pose.local)) return ClearEvaluated(pose);
        return BuildModelPose(model, pose);
    }
}
