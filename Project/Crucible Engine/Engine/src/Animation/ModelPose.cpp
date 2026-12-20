#include "Animation/ModelPose.h"
#include <algorithm>
#include <array>
#include <cmath>
#include <limits>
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
        // The shortest rotation taking direction a to direction b (both non-zero). (Small turns are kept: below
        // 0.45 mrad they used to be dropped, leaving a held foot up to a millimetre off as the pose passed it.)
        glm::quat FromTo(const glm::vec3& a, const glm::vec3& b) {
            const glm::vec3 x = glm::normalize(a), y = glm::normalize(b);
            const float d = glm::dot(x, y);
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

    namespace {
        // The footfall spring (step 7e): damped at 0.75 of critical (it comes back about 3 % past rest), stepped
        // exactly, so a long frame cannot make it ring. From rest, a kick of rate k dips lowest at 1.0927 / w,
        // by 0.4406 x k / w.
        constexpr float SettleDamping = 0.75f, SettlePeakTime = 1.0927f, SettlePeakDepth = 0.4406f;
        void StepSpring(float& x, float& v, float w, float dt) {
            const float a = SettleDamping * w, b = w * std::sqrt(1.0f - SettleDamping * SettleDamping);
            const float e = std::exp(-a * dt), c = std::cos(b * dt), sn = std::sin(b * dt);
            const float x0 = x, v0 = v;
            x = e * (x0 * c + (v0 + a * x0) / b * sn);
            v = e * (v0 * c - (a * v0 + w * w * x0) / b * sn);
        }
    }

    glm::vec3 EaseFootVelocity(const glm::vec3& eased, float& sinceMove, const glm::vec3& moved, double dt) {
        const glm::vec3 was = FiniteVector(eased) ? eased : glm::vec3(0.0f);
        if (!(dt > 0) || !std::isfinite(dt) || !FiniteVector(moved)) return was;
        const float seconds = static_cast<float>(std::min(dt, 0.25));
        sinceMove = std::isfinite(sinceMove) ? std::min(sinceMove + seconds, 1.0f) : seconds;
        if (glm::dot(moved, moved) > 1e-12f) {   // moved: its speed over the time since it last moved
            const float over = std::max(sinceMove, seconds);
            sinceMove = 0.0f;
            return was + (moved / over - was) * (1.0f - std::exp(-over / 0.06f));
        }
        if (sinceMove < 0.05f) return was;          // between two physics steps: still moving
        return was * std::exp(-seconds / 0.06f);    // stopped
    }

    bool FootPlanter::Setup(const ModelResource& model, const std::vector<std::pair<uint32_t, uint32_t>>& legs, uint32_t pelvis,
                            std::string* error) {
        const auto fail = [&](const std::string& text) { if (error) *error = text; m_legs.clear(); return false; };
        m_legs.clear(); m_pelvis = InvalidModelIndex; m_stride = 1.0f; m_pelvisDrop = 0.0f; m_settle = m_settleRate = 0.0f;
        m_sinceFootfall = m_sinceStep = 1.0f; m_strideSet = false;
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
            leg.rest = T;
            if (!(leg.length > 1e-4f)) return fail("A leg has no length");
            m_legs.push_back(leg);
        }
        // Where each foot is on the body (from the middle of the feet at rest): its label, and which legs are its
        // neighbours (same side or same end), which never step at the same time. Two legs: always one at a time.
        glm::vec3 middle(0.0f);
        for (const auto& leg : m_legs) middle += leg.rest / float(m_legs.size());
        for (size_t i = 0; i < m_legs.size(); ++i) {
            auto& leg = m_legs[i];
            const bool left = leg.rest.x >= middle.x, front = leg.rest.z >= middle.z;
            leg.label = std::string(m_legs.size() > 2 ? (front ? "F" : "B") : "") + (left ? "L" : "R");
            for (size_t j = 0; j < m_legs.size(); ++j) {
                if (j == i) continue;
                const bool sameSide = (m_legs[j].rest.x >= middle.x) == left, sameEnd = (m_legs[j].rest.z >= middle.z) == front;
                if (m_legs.size() <= 2 || sameSide || sameEnd) leg.neighbours |= 1u << j;
            }
        }
        m_pelvis = pelvis < count ? pelvis : InvalidModelIndex;
        if (error) error->clear();
        return true;
    }

    void FootPlanter::Release() {
        for (auto& leg : m_legs) {
            leg.planted = leg.stepping = leg.still = leg.hasLast = leg.landed = leg.stepped = false;
            leg.weight = leg.wait = leg.release = leg.stepTime = 0.0f;
            leg.correction = leg.releaseOffset = glm::vec3(0.0f);
        }
        m_stride = 1.0f; m_pelvisDrop = 0.0f; m_settle = m_settleRate = 0.0f; m_sinceFootfall = 1.0f; m_sinceStep = 1.0f;
        m_strideSet = false;
    }

    int FootPlanter::FindLeg(const std::string& label) const {
        for (size_t i = 0; i < m_legs.size(); ++i) if (m_legs[i].label == label) return int(i);
        return -1;
    }

    bool FootPlanter::FootWorld(const ModelPose& pose, const glm::mat4& modelToWorld, size_t leg, glm::vec3& position) const {
        if (leg >= m_legs.size() || m_legs[leg].lower >= pose.global.size()) return false;
        const glm::vec3 at = Point(modelToWorld, Point(pose.global[m_legs[leg].lower], m_legs[leg].tip));
        if (!FiniteVector(at)) return false;
        position = at;
        return true;
    }

    bool FootPlanter::Update(const ModelResource& model, ModelPose& pose, const glm::mat4& modelToWorld, const glm::vec3& bodyVelocity,
                             float footSpeed, float groundScale, double deltaSeconds, const FootPlantingSettings& s,
                             FootGroundProbe probe, void* user) {
        for (auto& leg : m_legs) leg.landed = leg.stepped = false;
        if (m_legs.empty() || pose.global.size() != model.nodes.size()) return true;
        const float dt = std::isfinite(deltaSeconds) && deltaSeconds > 0 ? static_cast<float>(std::min(deltaSeconds, 0.25)) : 0.0f;
        const glm::mat4 toModel = glm::inverse(modelToWorld);
        if (!Finite(modelToWorld) || !Finite(toModel) || !(groundScale > 0) || !std::isfinite(groundScale)) return true;
        const glm::vec3 up = glm::normalize(glm::mat3(modelToWorld) * glm::vec3(0.0f, 1.0f, 0.0f));
        if (!FiniteVector(up)) return true;
        const glm::mat3 basis(modelToWorld), unbasis(toModel);   // directions model -> world and back (with the scale)
        // The body's travel over the ground, and how much longer than the clip's the stride must be.
        const glm::vec3 velocity = FiniteVector(bodyVelocity) ? bodyVelocity - up * glm::dot(bodyVelocity, up) : glm::vec3(0.0f);
        const float speed = glm::length(velocity);
        const bool moving = speed > 0.05f * groundScale;
        const float feet = std::isfinite(footSpeed) && footSpeed > 0 ? footSpeed * groundScale : 0.0f;
        const float maxStride = std::max(1.0f, s.maxStride);
        float ratio = moving ? (feet > 0 ? speed / feet : std::numeric_limits<float>::infinity()) : 1.0f;
        // Too fast for the legs (or moving while the animation's feet stand still): no planting.
        const bool active = !(ratio > maxStride * std::max(1.0f, s.maxSlide));
        const float strideGoal = active ? std::clamp(ratio, 1.0f / maxStride, maxStride) : 1.0f;
        m_stride = m_strideSet ? m_stride + (strideGoal - m_stride) * (1.0f - std::exp(-dt / 0.08f)) : strideGoal;
        m_strideSet = true;
        const glm::vec3 direction = moving ? velocity / speed : glm::vec3(0.0f);
        const auto toward = [&](float value, float goal, float seconds) {
            if (!(seconds > 0)) return goal;
            const float step = dt / seconds;
            return value < goal ? std::min(goal, value + step) : std::max(goal, value - step);
        };
        // Whether the clip has each foot on the ground: low, and still (over the ground, lifting included: the body's
        // speed plus how the animation moves the foot relative to the body, the body's own turning left out, so
        // turning on the spot counts as standing). Read before the pelvis is moved here, as the clip has it.
        const size_t n = m_legs.size();
        std::array<bool, 8> low{};
        for (size_t i = 0; i < n; ++i) {
            auto& leg = m_legs[i];
            const glm::vec3 footModel = Point(pose.global[leg.lower], leg.tip);
            low[i] = active && footModel.y < s.plantHeight;
            const glm::vec3 hipAt = Point(modelToWorld, glm::vec3(pose.global[leg.upper][3])), at = Point(modelToWorld, footModel);
            const glm::vec3 scaled = Point(toModel, at + direction * (glm::dot(at - hipAt, direction) * (m_stride - 1.0f)));
            if (dt > 0.0f && FiniteVector(scaled)) {
                float ground = speed;   // no last frame: as fast as the body
                if (leg.hasLast) ground = glm::length(velocity + basis * ((scaled - leg.lastScaled) / dt));
                leg.still = ground <= std::max(0.0f, s.stillSpeed) * speed + std::max(0.0f, s.stillFloor) * leg.length * groundScale;
                leg.lastScaled = scaled; leg.hasLast = true;
            }
        }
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

        // Where the animation puts each foot now (with the longer or shorter stride).
        std::array<glm::vec3, 8> foot{}, hip{}, target{};
        std::array<float, 8> lift{}, reach{}, out{};
        for (size_t i = 0; i < n; ++i) {
            const auto& leg = m_legs[i];
            const glm::vec3 footModel = Point(pose.global[leg.lower], leg.tip);
            hip[i] = Point(modelToWorld, glm::vec3(pose.global[leg.upper][3]));
            const glm::vec3 animated = Point(modelToWorld, footModel);
            // The longer (or shorter) stride: the foot's offset along the travel, scaled.
            foot[i] = animated + direction * (glm::dot(animated - hip[i], direction) * (m_stride - 1.0f));
            lift[i] = footModel.y;
            // Held too far: let go (never stricter than the animation itself, which may stretch the leg further than maxReach).
            reach[i] = std::max(s.maxReach * leg.length * groundScale, glm::length(animated - hip[i]) * 1.02f);
        }
        const auto onGround = [&](const glm::vec3& at, float lifted) {   // on the ground the probe finds there, keeping the animated lift
            if (probe) {
                glm::vec3 hit;
                const glm::vec3 from = at + up * (s.probeUp * groundScale), to = at - up * (s.probeDown * groundScale);
                if (probe(user, from, to, hit) && FiniteVector(hit)) return hit + up * (std::max(0.0f, lifted) * groundScale);
            }
            return at;
        };
        const auto drawn = [&](const FootPlantingLeg& leg, size_t i) {   // where the foot is put now, as things stand
            if (leg.stepping) return leg.lastTarget;
            if (leg.planted) return leg.plant + up * (glm::dot(foot[i] - leg.plant, up) * (1.0f - leg.weight));
            return foot[i] + basis * (leg.releaseOffset * leg.release);
        };
        // Let go: blend back to the animation from where it was put last frame, relative to the body, so it moves
        // on with the animation at once (not held a frame longer, nor pulled back to a place the body has left:
        // at a run that dragged the foot behind and then snapped it forward).
        const auto letGo = [&](FootPlantingLeg& leg) {
            leg.releaseOffset = leg.correction;
            leg.release = glm::dot(leg.releaseOffset, leg.releaseOffset) > 0.0f ? 1.0f : 0.0f;
            leg.planted = leg.stepping = false;
        };

        // Steps of its own only while the clip's feet stand (an idle, an attack): walking, the clip's steps do it.
        // A while after the last one, a foot nearer its place steps home too (a turn's last, tidying step).
        const bool steps = s.stepDistance > 0.0f && !(feet > 0.0f);
        m_sinceStep = std::min(m_sinceStep + dt, 1.0f);
        const float stepAt = s.stepDistance * (m_sinceStep >= 0.3f ? 0.4f : 1.0f);
        for (size_t i = 0; i < n; ++i) {
            auto& leg = m_legs[i];
            leg.wait = std::max(0.0f, leg.wait - dt);
            const bool stance = low[i] && leg.still;
            if (leg.stepping) { if (!low[i]) letGo(leg); }   // the clip lifts it (a walk begins): the animation takes it
            else if (leg.planted) { if (!stance) letGo(leg); }   // it lifts or moves on in the animation
            else if (stance && leg.wait <= 0.0f) {
                if (leg.release > 0.0f) { leg.plant = drawn(leg, i); leg.weight = 1.0f; }   // still blending back: held where it is
                else leg.plant = onGround(foot[i], lift[i]);
                leg.release = 0.0f; leg.planted = true; leg.landed = true;
            }
            if (!leg.planted) continue;
            const bool tooFar = glm::length(leg.plant - hip[i]) > reach[i];
            glm::vec3 off = leg.plant - foot[i];
            off -= up * glm::dot(off, up);
            const float away = glm::length(off) / (leg.length * groundScale);
            if (steps && away > stepAt) out[i] = away + (tooFar ? 1000.0f : 0.0f);          // it steps (held past its reach: soon)
            else if (tooFar) { letGo(leg); leg.wait = s.releaseSeconds; }                // it plants again further on
        }
        // Steps of their own: the foot furthest out first; a foot whose neighbour is stepping waits (or, held past
        // its reach, lets go as above).
        if (steps) {
            uint32_t busy = 0;
            for (size_t i = 0; i < n; ++i) if (m_legs[i].stepping) busy |= 1u << i;
            for (;;) {
                size_t best = n; float most = 0.0f;
                for (size_t i = 0; i < n; ++i) if (out[i] > most) { most = out[i]; best = i; }
                if (best == n) break;
                out[best] = 0.0f;
                auto& leg = m_legs[best];
                if (busy & leg.neighbours) {
                    if (most >= 1000.0f) { letGo(leg); leg.wait = s.releaseSeconds; }
                    continue;
                }
                leg.stepFrom = drawn(leg, best);
                leg.lastTarget = leg.stepFrom;
                leg.stepTime = 0.0f; leg.stepping = true; leg.planted = false; leg.weight = 1.0f;
                busy |= 1u << best;
            }
        }
        for (size_t i = 0; i < n; ++i) {
            auto& leg = m_legs[i];
            if (leg.stepping) {
                m_sinceStep = 0.0f;
                leg.stepTime += dt;
                const float p = s.stepSeconds > 0.0f ? std::clamp(leg.stepTime / s.stepSeconds, 0.0f, 1.0f) : 1.0f;
                const glm::vec3 end = onGround(foot[i], lift[i]);
                if (p >= 1.0f) {   // landed: a new plant
                    leg.stepping = false; leg.planted = true; leg.plant = end;
                    leg.landed = leg.stepped = true;
                    target[i] = end;
                } else {
                    const float e = p * p * (3.0f - 2.0f * p);
                    target[i] = leg.stepFrom + (end - leg.stepFrom) * e +
                                up * (std::max(0.0f, s.stepHeight) * leg.length * groundScale * std::sin(3.14159265f * p));
                }
                leg.weight = 1.0f;
            } else if (leg.planted) {
                // Held where it came down from the first frame; only its height eases onto the plant's (the ground the
                // probe found) over plantSeconds.
                leg.weight = toward(leg.weight, 1.0f, s.plantSeconds);
                target[i] = leg.plant + up * (glm::dot(foot[i] - leg.plant, up) * (1.0f - leg.weight));
            } else {
                leg.release = toward(leg.release, 0.0f, s.releaseSeconds);
                leg.weight = leg.release;
                target[i] = foot[i] + basis * (leg.releaseOffset * leg.release);
            }
            leg.lastTarget = target[i];
            leg.correction = unbasis * (target[i] - foot[i]);
        }

        // Weight: the pelvis dips at a footfall and springs back; feet landing together (within 0.06 s: a trot's
        // diagonal pair) kick it once. Applied after the feet were read, so a swinging foot keeps its animated
        // height (the leg bends instead).
        bool fell = false;
        for (const auto& leg : m_legs) fell = fell || leg.landed;
        m_sinceFootfall = std::min(m_sinceFootfall + dt, 1.0f);
        if (m_pelvis != InvalidModelIndex && s.settleDepth > 0.0f && s.settleSeconds > 0.0f) {
            const float w = SettlePeakTime / s.settleSeconds;
            // A kick dips a pelvis at rest by settleDepth; one already that low is not pushed further (quick
            // footfalls keep it down, dipping a little at each, instead of sinking deeper and deeper).
            if (fell && m_sinceFootfall > 0.06f) {
                m_settleRate += s.settleDepth * w / SettlePeakDepth * std::clamp(1.0f - m_settle / s.settleDepth, 0.0f, 1.0f);
                m_sinceFootfall = 0.0f;
            }
            if (dt > 0.0f) StepSpring(m_settle, m_settleRate, w, dt);
            if (!std::isfinite(m_settle) || !std::isfinite(m_settleRate)) m_settle = m_settleRate = 0.0f;
        } else m_settle = m_settleRate = 0.0f;
        const bool dipping = std::abs(m_settle) > 1e-6f;
        if (dipping && !OffsetModelNode(model, pose, m_pelvis, glm::vec3(0.0f, -m_settle, 0.0f))) return false;

        for (size_t i = 0; i < n; ++i) {
            const auto& leg = m_legs[i];
            const bool held = leg.stepping || leg.planted || leg.release > 0.0f;
            if (!active && !held && !dipping) continue;   // the animation as it is
            if (!SolveTwoBoneIK(model, pose, leg.upper, leg.lower, leg.tip, Point(toModel, target[i]), 1.0f, leg.bendAxis)) return false;
        }
        return true;
    }

    bool EvaluateModelPose(const ModelResource& model, uint32_t clipIndex, float time, ModelPose& pose) {
        if (!SampleModelLocalPose(model, clipIndex, time, pose.local)) return ClearEvaluated(pose);
        return BuildModelPose(model, pose);
    }
}
