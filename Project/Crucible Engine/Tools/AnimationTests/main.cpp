// AnimationTests: the animator (Engine/src/Animation/AnimatorController), the clips' events
// (Engine/src/Animation/AnimationEvents, step 3) and the controller file
// (Engine/src/Resources/AnimatorControllerIO), run on small models made here, with no engine,
// window or GPU. Animation plan, step 1 (18 Dec 2026).
//
//     AnimationTests                      the tests below
//     AnimationTests <Assets folder>      also reads every .animcontroller under it and checks that
//                                         writing it back changes nothing but what step 1 added,
//                                         and every .animevents (each loads and writes back the same)
//
// Each clip of the test model moves its one node to x = 10 x (clip number + 1) and holds it there,
// so the pose's x says which clip is playing, and a blend shows as a value in between.
// Prints what failed; returns 1 if anything did.
#include "Animation/AnimatorController.h"
#include "Animation/AnimationEvents.h"
#include "Animation/ModelPose.h"
#include <glm/gtc/matrix_transform.hpp>
#include <glm/gtc/quaternion.hpp>
#include "Resources/AnimatorControllerIO.h"
#include "Animation/AnimatorPreviewSetup.h"   // Editor/src: the Animator panel preview's sums (step 4b)
#include "Graphics/Camera.h"

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <filesystem>
#include <fstream>
#include <functional>
#include <sstream>
#include <string>
#include <tuple>
#include <vector>

using namespace Crucible;

static int g_checks = 0, g_failed = 0;
static void Check(bool ok, const std::string& what)
{
    ++g_checks;
    if (!ok) { ++g_failed; std::printf("FAILED: %s\n", what.c_str()); }
}
static bool Near(double a, double b, double tolerance = 1e-4) { return std::abs(a - b) <= tolerance; }

// ------------------------------------------------------------------------------------------ the model
static float Marker(uint32_t clip) { return 10.0f * float(clip + 1); }

static ModelResource MakeModel(const std::vector<std::string>& names, float duration = 1.0f)
{
    ModelResource model;
    ModelNode root; root.name = "Root";
    model.nodes.push_back(root);
    model.nodeOrder = {0};
    model.sceneRoots = {0};
    for (uint32_t i = 0; i < names.size(); ++i)
    {
        ModelAnimationClip clip;
        clip.name = names[i];
        clip.startTime = 0; clip.endTime = duration; clip.duration = duration;
        ModelAnimationSampler sampler;
        sampler.times = {0.0f, duration};
        sampler.values = {glm::vec4(Marker(i), 0, 0, 0), glm::vec4(Marker(i), 0, 0, 0)};
        sampler.components = 3;
        clip.samplers.push_back(sampler);
        ModelAnimationChannel channel; channel.sampler = 0; channel.node = 0; channel.target = AnimationTarget::Translation;
        clip.channels.push_back(channel);
        model.animations.push_back(clip);
    }
    return model;
}

static AnimatorState State(const std::string& name, uint32_t clip, const std::string& clipName = "", float speed = 1, bool loop = true)
{
    AnimatorState s; s.name = name; s.clip = clip; s.clipName = clipName; s.speed = speed; s.loop = loop; return s;
}
static AnimatorParameter Param(const std::string& name, AnimatorParameterType type, bool reset = false)
{
    AnimatorParameter p; p.name = name; p.type = type; p.resetOnStateChange = reset; return p;
}
static AnimatorTransition Go(uint32_t from, uint32_t to, uint32_t trigger, float duration, bool interruptible = false)
{
    AnimatorTransition t; t.from = from; t.to = to; t.duration = duration; t.interruptible = interruptible;
    if (trigger != InvalidModelIndex) { AnimatorCondition c; c.parameter = trigger; c.mode = AnimatorConditionMode::If; t.conditions.push_back(c); }
    return t;
}

static float X(const ModelPose& pose) { return pose.local.empty() ? -1.0f : pose.local[0].translation.x; }

// ------------------------------------------------------------------------------------------ binding by name
static void TestNames()
{
    const auto model = MakeModel({"Idle", "Run", "Walk"});
    std::string error; std::vector<uint32_t> clips; std::vector<std::string> warnings;

    AnimatorController c;
    c.states = {State("A", 1, "Walk"), State("B", 2, "Walk"), State("C", 0), State("Rest", InvalidModelIndex)};
    Check(ResolveAnimatorClips(c, model, clips, error, &warnings), "names: resolves");
    Check(clips == std::vector<uint32_t>{2, 2, 0, InvalidModelIndex}, "names: the name wins over a stale number; no name = the number");
    Check(warnings.size() == 1 && warnings[0].find("'A'") != std::string::npos && warnings[0].find("number 2") != std::string::npos,
          "names: one note, for the state whose number disagrees");

    AnimatorInstance instance; ModelPose pose;
    Check(instance.Reset(c, model), "names: Reset");
    instance.Update(0.1, 1, true, pose);
    Check(Near(X(pose), Marker(2)), "names: state A plays Walk, not clip 1");
    Check(instance.StateClip(0) == 2 && instance.StateClip(2) == 0 && instance.StateClip(3) == InvalidModelIndex && instance.StateClip(9) == InvalidModelIndex,
          "names: StateClip");

    // A model re-exported with a clip added in front: the names keep the right clips.
    const auto reexported = MakeModel({"AxeThrow", "Idle", "Run", "Walk"});
    c.states = {State("Idle", 0, "Idle"), State("Walk", 2, "Walk")};
    warnings.clear();
    Check(ResolveAnimatorClips(c, reexported, clips, error, &warnings) && clips == std::vector<uint32_t>{1, 3} && warnings.size() == 2,
          "names: a clip added in front moves every number; the names follow");
    Check(ValidateAnimatorController(c, error, &reexported), "names: Validate with the model accepts what the names resolve");

    // A name the model does not have: the number, with a note; and failure if the number is not in it either.
    c.states = {State("S", 1, "Jump")};
    warnings.clear();
    Check(ResolveAnimatorClips(c, model, clips, error, &warnings) && clips[0] == 1 && warnings.size() == 1 &&
          warnings[0].find("no clip named 'Jump'") != std::string::npos, "names: missing name falls back to the number, with a note");
    c.states = {State("S", 7, "Jump")};
    Check(!ResolveAnimatorClips(c, model, clips, error) && error.find("'Jump'") != std::string::npos, "names: missing name and number: fails");
    Check(!instance.Reset(c, model, &error), "names: Reset refuses it too");
    Check(!ValidateAnimatorController(c, error, &model), "names: and so does Validate with the model");
    Check(ValidateAnimatorController(c, error), "names: but not Validate without a model");

    // Two clips of one name: the number if it is one of them, else the first.
    const auto twice = MakeModel({"Hit", "Idle", "Hit"});
    c.states = {State("S", 2, "Hit"), State("T", 1, "Hit")};
    warnings.clear();
    Check(ResolveAnimatorClips(c, twice, clips, error, &warnings) && clips == std::vector<uint32_t>{2, 0} && warnings.size() == 2,
          "names: duplicate names use the number when it is one of them, otherwise the first");

    // By number only (every file written before step 1): exactly as before.
    c.states = {State("S", 3)};
    Check(!ResolveAnimatorClips(c, model, clips, error), "names: a number outside the model still fails without a name");
    c.states = {State("S", 1)};
    warnings.clear();
    Check(ResolveAnimatorClips(c, model, clips, error, &warnings) && clips[0] == 1 && warnings.empty(), "names: by number, no notes");
}

// ------------------------------------------------------------------------------------------ questions
static void TestQuestions()
{
    const auto model = MakeModel({"Idle", "Run"}, 2.0f);
    AnimatorController c;
    c.states = {State("Idle", 0, "", 1), State("Run", 1, "", 0.5f), State("Frozen", 1, "", 0), State("Rest", InvalidModelIndex),
                State("Back", 1, "", -4)};
    AnimatorInstance a; ModelPose pose;
    Check(a.FindState("Run") == InvalidModelIndex && a.StateLength(0) == -1 && a.StateClip(0) == InvalidModelIndex, "questions: before Reset every question answers none");
    a.Reset(c, model);
    Check(a.FindState("Run") == 1 && a.FindState("Nope") == InvalidModelIndex && a.FindState("") == InvalidModelIndex, "questions: FindState");
    Check(Near(a.StateLength(0), 2) && Near(a.StateLength(1), 4) && a.StateLength(2) == 0 && a.StateLength(3) == 0 &&
          Near(a.StateLength(4), 0.5) && a.StateLength(5) == -1, "questions: StateLength = clip / |speed|; 0 for rest or speed 0; -1 for none");
    Check(a.Definition() == &c, "questions: Definition");
    a.Update(0.5, 1, true, pose);
    Check(Near(a.NormalizedProgress(), 0.25), "questions: NormalizedProgress");
}

// ------------------------------------------------------------------------------------------ interruption
// A -> B (trigger 0, 1 s blend); B -> C (trigger 1, 1 s blend); Any -> D (trigger 2).
static AnimatorController Chain(bool bToCInterrupts, bool anyInterrupts, bool reset = false)
{
    AnimatorController c;
    c.parameters = {Param("GoB", AnimatorParameterType::Trigger, reset), Param("GoC", AnimatorParameterType::Trigger, reset),
                    Param("GoD", AnimatorParameterType::Trigger, reset)};
    c.states = {State("A", 0), State("B", 1), State("C", 2), State("D", 3)};
    c.transitions = {Go(0, 1, 0, 1.0f), Go(1, 2, 1, 1.0f, bToCInterrupts), Go(InvalidModelIndex, 3, 2, 0.5f, anyInterrupts)};
    return c;
}

static void TestInterruption()
{
    const auto model = MakeModel({"A", "B", "C", "D"});
    ModelPose pose;
    for (int interrupts = 0; interrupts < 2; ++interrupts)
    {
        const auto c = Chain(interrupts != 0, false);
        AnimatorInstance a; a.Reset(c, model);
        a.Update(0.1, 1, true, pose);
        a.SetTrigger("GoB"); a.Update(0.1, 1, true, pose);
        Check(a.CurrentState() == 0 && a.NextState() == 1, "interrupt: A fading to B");
        a.Update(0.3, 1, true, pose);
        const float beforeX = X(pose);
        a.SetTrigger("GoC"); a.Update(0.01, 1, true, pose);
        if (interrupts)
        {
            Check(a.NextState() == 2, "interrupt: marked B -> C cuts into the A -> B blend");
            Check(std::abs(X(pose) - beforeX) < 1.0f, "interrupt: the new blend starts from the pose shown, with no jump");
            a.Update(1.0, 1, true, pose);
            Check(a.CurrentState() == 2 && a.NextState() == InvalidModelIndex && Near(X(pose), Marker(2)), "interrupt: arrives at C");
        }
        else
        {
            Check(a.CurrentState() == 0 && a.NextState() == 1, "interrupt: unmarked B -> C waits for the blend (as before)");
            a.Update(0.7, 1, true, pose);
            Check(a.CurrentState() == 1, "interrupt: blend to B done");
            a.Update(0.01, 1, true, pose);
            Check(a.NextState() == 2, "interrupt: the waiting trigger then takes B -> C (as before)");
        }
    }
    // Any State: only when marked.
    for (int marked = 0; marked < 2; ++marked)
    {
        const auto c = Chain(false, marked != 0);
        AnimatorInstance a; a.Reset(c, model);
        a.SetTrigger("GoB"); a.Update(0.1, 1, true, pose);
        a.SetTrigger("GoD"); a.Update(0.1, 1, true, pose);
        Check((a.NextState() == 3) == (marked != 0), marked ? "interrupt: marked Any -> D cuts in" : "interrupt: unmarked Any -> D waits");
    }
    // A transition from the state being LEFT may not interrupt (only Any or the destination).
    {
        auto c = Chain(false, false);
        c.transitions.push_back(Go(0, 2, 1, 0.5f, true));   // A -> C, marked
        AnimatorInstance a; a.Reset(c, model);
        a.SetTrigger("GoB"); a.Update(0.1, 1, true, pose);
        a.SetTrigger("GoC"); a.Update(0.1, 1, true, pose);
        Check(a.NextState() == 1, "interrupt: a marked transition from the state being left does not fire");
    }
    // Exit time of an interrupting transition is on the destination's clock.
    {
        auto c = Chain(false, false);
        c.transitions[1].interruptible = true; c.transitions[1].hasExitTime = true; c.transitions[1].exitTime = 0.5f;
        c.transitions[1].conditions.clear();
        AnimatorInstance a; a.Reset(c, model);
        a.Update(0.05, 1, true, pose);
        a.SetTrigger("GoB"); a.Update(0.01, 1, true, pose);   // B's clock starts at 0
        a.Update(0.4, 1, true, pose);
        Check(a.NextState() == 1, "interrupt: B -> C waits for B's exit time");
        a.Update(0.15, 1, true, pose);
        Check(a.NextState() == 2, "interrupt: and fires once B's own clock passes it");
    }
}

// ------------------------------------------------------------------------------------------ triggers
static void TestTriggerReset()
{
    const auto model = MakeModel({"A", "B", "C", "D"});
    ModelPose pose;
    for (int reset = 0; reset < 2; ++reset)
    {
        const auto c = Chain(false, false, reset != 0);
        AnimatorInstance a; a.Reset(c, model);
        // In A, GoC is set too early: nothing in A uses it.
        a.SetTrigger("GoC"); a.SetTrigger("GoB");
        a.Update(0.1, 1, true, pose);
        Check(a.NextState() == 1, "triggers: A -> B");
        Check(a.Parameter(1)->boolean == (reset == 0), reset ? "triggers: a stale marked trigger is cleared when the change starts"
                                                              : "triggers: an unmarked one stays set (as before)");
        a.Update(1.0, 1, true, pose);
        a.Update(0.01, 1, true, pose);
        Check((a.NextState() == 2) == (reset == 0), reset ? "triggers: so it does not go off later in B"
                                                          : "triggers: and goes off later in B (the old behaviour)");
    }
    // A marked trigger set DURING the blend (after the change started) survives it.
    {
        const auto c = Chain(false, false, true);
        AnimatorInstance a; a.Reset(c, model);
        a.SetTrigger("GoB"); a.Update(0.1, 1, true, pose);
        a.SetTrigger("GoC"); a.Update(0.5, 1, true, pose);
        Check(a.Parameter(1)->boolean, "triggers: one set during the blend survives it");
        a.Update(0.6, 1, true, pose); a.Update(0.01, 1, true, pose);
        Check(a.NextState() == 2, "triggers: and is used by B");
    }
    // An explicit CrossFade is a state change too.
    {
        const auto c = Chain(false, false, true);
        AnimatorInstance a; a.Reset(c, model);
        a.SetTrigger("GoC");
        a.CrossFade(3, 0.2f);
        Check(!a.Parameter(1)->boolean, "triggers: a script's CrossFade clears marked triggers set before it");
        a.SetTrigger("GoC");
        Check(a.Parameter(1)->boolean, "triggers: and ones set after it stand");
    }
}

// ------------------------------------------------------------------------------------------ keep phase
// Walk -> Run on Speed, with and without keepPhase: the run starts at the walk's place in its cycle.
static void TestKeepPhase()
{
    const auto model = MakeModel({"Walk", "Run"}, 1.0f);
    ModelPose pose;
    for (int keep = 0; keep < 2; ++keep)
    {
        AnimatorController c;
        c.parameters = {Param("Speed", AnimatorParameterType::Float)};
        c.states = {State("Walk", 0), State("Run", 1, "", 2.0f)};
        AnimatorTransition t = Go(0, 1, InvalidModelIndex, 0.0f);
        AnimatorCondition fast; fast.parameter = 0; fast.mode = AnimatorConditionMode::Greater; fast.threshold.number = 3;
        t.conditions = {fast}; t.offset = 0.1f; t.keepPhase = keep != 0;
        c.transitions = {t};
        AnimatorInstance a; a.Reset(c, model);
        a.Update(2.35, 1, true, pose);                  // 2.35 loops of the walk: 0.35 into the third
        a.SetFloat("Speed", 5); a.Update(0.0, 1, true, pose);
        Check(a.CurrentState() == 1, "keep phase: switched to Run");
        Check(Near(a.NormalizedProgress(), keep ? 0.35 : 0.1, 1e-3) && Near(a.Time(), keep ? 0.35 : 0.1, 1e-3),
              keep ? "keep phase: Run starts 0.35 into its cycle, where the walk was" : "keep phase: off, Run starts at the transition's offset (as before)");
    }
    // During a blend it keeps the place of the state being faded to.
    {
        AnimatorController c;
        c.parameters = {Param("Speed", AnimatorParameterType::Float)};
        c.states = {State("Idle", 0), State("Walk", 0), State("Run", 1)};
        AnimatorTransition iw = Go(0, 1, InvalidModelIndex, 1.0f); AnimatorCondition s1; s1.parameter = 0; s1.mode = AnimatorConditionMode::Greater; s1.threshold.number = 1; iw.conditions = {s1};
        AnimatorTransition wr = Go(1, 2, InvalidModelIndex, 0.2f, true); AnimatorCondition s2; s2.parameter = 0; s2.mode = AnimatorConditionMode::Greater; s2.threshold.number = 3; wr.conditions = {s2}; wr.keepPhase = true;
        c.transitions = {iw, wr};
        AnimatorInstance a; a.Reset(c, model);
        a.SetFloat("Speed", 2); a.Update(0.01, 1, true, pose);   // Idle -> Walk, a 1 s blend
        a.Update(0.4, 1, true, pose);                            // Walk is 0.4 into its cycle
        a.SetFloat("Speed", 5); a.Update(0.0, 1, true, pose);    // interrupts the blend
        Check(a.NextState() == 2, "keep phase: an interrupting walk -> run fires");
        a.Update(0.25, 1, true, pose);                           // past the end of its 0.2 s blend
        Check(a.CurrentState() == 2 && Near(a.NormalizedProgress(), 0.4 + 0.25, 1e-3),
              "keep phase: from a blend, the run takes the walk's place (0.4), not Idle's");
    }
}

// ------------------------------------------------------------------------------------------ the pose hook
// ApplyWorldBoneRotations / ModelNodeWorld (step 7a): Root (turned -90 about X, scale 2) -> Ball (1.45 up)
// -> Cap (one along +Y). The model stands in the world turned 30 degrees about Y, scaled 0.55, moved.
static void TestPoseHook()
{
    ModelResource m;
    m.nodes.resize(4);
    m.nodes[0].name = "Root"; m.nodes[0].local.rotation = glm::angleAxis(glm::radians(-90.0f), glm::vec3(1, 0, 0)); m.nodes[0].local.scale = glm::vec3(2);
    m.nodes[1].name = "Ball_Roll"; m.nodes[1].parent = 0; m.nodes[1].local.translation = glm::vec3(0, 0, 1.45f);
    m.nodes[1].local.rotation = glm::angleAxis(glm::radians(90.0f), glm::vec3(1, 0, 0));
    m.nodes[2].name = "Cap"; m.nodes[2].parent = 1; m.nodes[2].local.translation = glm::vec3(0, 1, 0);
    m.nodes[3].name = "Fixed"; m.nodes[3].parent = 0; m.nodes[3].local.hasMatrix = true;
    m.nodes[0].children = {1, 3}; m.nodes[1].children = {2};
    m.nodeOrder = {0, 1, 2, 3}; m.sceneRoots = {0};
    ModelPose pose;
    pose.local = {m.nodes[0].local, m.nodes[1].local, m.nodes[2].local, m.nodes[3].local};
    Check(BuildModelPose(m, pose), "pose hook: rest pose builds");
    const glm::mat4 toWorld = glm::translate(glm::mat4(1), glm::vec3(3, 1, -2)) *
                              glm::mat4_cast(glm::angleAxis(glm::radians(30.0f), glm::vec3(0, 1, 0))) * glm::scale(glm::mat4(1), glm::vec3(0.55f));
    glm::vec3 ballAt, capAt; glm::quat ballWas, capWas;
    Check(ModelNodeWorld(pose, toWorld, 1, ballAt, ballWas) && ModelNodeWorld(pose, toWorld, 2, capAt, capWas), "pose hook: ModelNodeWorld");
    Check(Near(ballAt.y, 1 + 0.55 * 2 * 1.45, 1e-4), "pose hook: the ball is 1.45 x 2 x 0.55 above the model's origin");

    const glm::quat want = glm::normalize(glm::angleAxis(glm::radians(57.0f), glm::normalize(glm::vec3(0.3f, 0.2f, -1.0f))) * ballWas);
    Check(ApplyWorldBoneRotations(m, pose, toWorld, {{1, want}}), "pose hook: applies");
    glm::vec3 ballNow, capNow; glm::quat ballRot, capRot;
    ModelNodeWorld(pose, toWorld, 1, ballNow, ballRot); ModelNodeWorld(pose, toWorld, 2, capNow, capRot);
    Check(std::abs(glm::dot(ballRot, want)) > 1 - 1e-5f, "pose hook: the bone has exactly the world rotation asked for");
    Check(glm::length(ballNow - ballAt) < 1e-4f, "pose hook: and stays where it was");
    const glm::vec3 expectedCap = ballNow + want * (glm::inverse(ballWas) * (capAt - ballAt));
    Check(glm::length(capNow - expectedCap) < 1e-4f, "pose hook: its child turns with it");
    Check(std::abs(glm::dot(capRot, want * glm::inverse(ballWas) * capWas)) > 1 - 1e-5f, "pose hook: and so does the child's rotation");

    // Several, parent and child both asked for: each ends with its own.
    const glm::quat capWant = glm::angleAxis(glm::radians(-20.0f), glm::vec3(0, 0, 1));
    Check(ApplyWorldBoneRotations(m, pose, toWorld, {{2, capWant}, {1, ballWas}}), "pose hook: two bones");
    ModelNodeWorld(pose, toWorld, 1, ballNow, ballRot); ModelNodeWorld(pose, toWorld, 2, capNow, capRot);
    Check(std::abs(glm::dot(ballRot, ballWas)) > 1 - 1e-5f && std::abs(glm::dot(capRot, capWant)) > 1 - 1e-5f,
          "pose hook: parent and child, given in either order, each get their own world rotation");

    // What is refused or ignored.
    const auto before = pose.local;
    Check(ApplyWorldBoneRotations(m, pose, toWorld, {}) && pose.local[1].rotation == before[1].rotation, "pose hook: an empty list changes nothing");
    Check(ApplyWorldBoneRotations(m, pose, toWorld, {{3, want}, {9, want}, {1, glm::quat(0, 0, 0, 0)}}) &&
          pose.local[3].rotation == before[3].rotation && pose.local[1].rotation == before[1].rotation,
          "pose hook: a matrix node, an unknown node and a zero rotation are skipped");
    glm::vec3 p; glm::quat q;
    Check(!ModelNodeWorld(pose, toWorld, 9, p, q), "pose hook: ModelNodeWorld refuses an unknown node");
    const glm::mat4 mirrored = glm::scale(glm::mat4(1), glm::vec3(-1, 1, 1));
    Check(ApplyWorldBoneRotations(m, pose, mirrored, {{1, want}}) && pose.local[1].rotation == before[1].rotation,
          "pose hook: a mirrored model is left as the clip has it");
}

// ------------------------------------------------------------------------------------------ frame rate
// The same second of play at 24 to 240 frames a second visits the same states.
static void TestFrameRate()
{
    const auto model = MakeModel({"A", "B", "C"}, 0.4f);
    AnimatorController c;
    c.parameters = {Param("Go", AnimatorParameterType::Trigger)};
    c.states = {State("A", 0, "", 1, false), State("B", 1, "", 1, true), State("C", 2)};
    AnimatorTransition ab = Go(0, 1, InvalidModelIndex, 0.1f); ab.hasExitTime = true; ab.exitTime = 1.0f;
    AnimatorTransition bc = Go(1, 2, InvalidModelIndex, 0.1f); bc.hasExitTime = true; bc.exitTime = 2.5f;
    c.transitions = {ab, bc};
    std::vector<std::vector<uint32_t>> runs;
    for (double fps : {24.0, 30.0, 60.0, 144.0, 240.0})
    {
        AnimatorInstance a; a.Reset(c, model); ModelPose pose;
        std::vector<uint32_t> seen;
        const int frames = int(std::lround(3.0 * fps));
        for (int i = 0; i < frames; ++i)
        {
            a.Update(1.0 / fps, 1, true, pose);
            const uint32_t s = a.NextState() != InvalidModelIndex ? a.NextState() : a.CurrentState();
            if (seen.empty() || seen.back() != s) seen.push_back(s);
        }
        runs.push_back(seen);
    }
    bool same = true;
    for (const auto& r : runs) same = same && r == runs[0];
    Check(same && runs[0] == std::vector<uint32_t>{0, 1, 2}, "frame rate: A, B, C at every frame rate");
}

// ------------------------------------------------------------------------------------------ the file
static AnimatorController FromText(const std::string& text, bool& ok, std::string& error)
{
    auto r = DecodeAnimatorController({reinterpret_cast<const unsigned char*>(text.data()), text.size()});
    ok = r.ok; error = r.error;
    return r.controller;
}

static void TestFile()
{
    const std::string old = R"({"version": 1, "entryState": 0,
        "parameters": [{"name": "Go", "type": "Trigger", "default": false}, {"name": "Speed", "type": "Float", "default": 1.5}],
        "states": [{"name": "A", "clip": 0, "speed": 1.0, "loop": true}, {"name": "B", "clip": 4294967295}],
        "transitions": [{"from": "Any", "to": 1, "duration": 0.2, "conditions": [{"parameter": 0, "mode": "If"}]}]})";
    bool ok; std::string error;
    auto c = FromText(old, ok, error);
    Check(ok, "file: a file from before step 1 loads: " + error);
    Check(c.states[0].clipName.empty() && !c.parameters[0].resetOnStateChange && !c.transitions[0].interruptible,
          "file: and has none of the new settings");
    const auto text = EncodeAnimatorController(c);
    Check(text.find("clipName") == std::string::npos && text.find("interruptible") == std::string::npos &&
          text.find("resetOnStateChange") == std::string::npos && text.find("keepPhase") == std::string::npos &&
          text.find("\"version\": 1") != std::string::npos,
          "file: written back, it carries no new keys and stays version 1 (older Editors read it)");

    c.states[0].clipName = "Walk \"fast\""; c.parameters[0].resetOnStateChange = true; c.transitions[0].interruptible = true;
    c.transitions[0].keepPhase = true;
    c.parameters[1].resetOnStateChange = true;   // not a trigger: not written
    const auto again = EncodeAnimatorController(c);
    auto back = FromText(again, ok, error);
    Check(ok && back.states[0].clipName == "Walk \"fast\"" && back.parameters[0].resetOnStateChange && back.transitions[0].interruptible &&
          back.transitions[0].keepPhase,
          "file: the new settings survive a save and load");
    Check(!back.parameters[1].resetOnStateChange, "file: resetOnStateChange is only written for a trigger");

    AnimatorController d = back;
    Check(SameAnimatorControllerDefinition(d, back), "file: same");
    d.states[0].clipName = "Walk"; Check(!SameAnimatorControllerDefinition(d, back), "file: a changed clipName counts as a change");
    d = back; d.transitions[0].interruptible = false; Check(!SameAnimatorControllerDefinition(d, back), "file: interruptible counts");
    d = back; d.parameters[0].resetOnStateChange = false; Check(!SameAnimatorControllerDefinition(d, back), "file: resetOnStateChange counts");
    d = back; d.transitions[0].keepPhase = false; Check(!SameAnimatorControllerDefinition(d, back), "file: keepPhase counts");

    FromText(R"({"version": 1, "entryState": 0, "parameters": [], "states": [{"name": "A", "clip": 0, "clipName": 5}], "transitions": []})", ok, error);
    Check(!ok, "file: a clipName that is not text is refused");
    std::string longName(1100, 'x');
    FromText(R"({"version": 1, "entryState": 0, "parameters": [], "states": [{"name": "A", "clip": 0, "clipName": ")" + longName + R"("}], "transitions": []})", ok, error);
    Check(!ok, "file: a clipName over 1024 characters is refused");
}

// ------------------------------------------------------------------------------------------ blend trees (step 7b)
// A model whose clip i moves the node along x from 0 to 100 over the clip (so x / 100 is how far
// through it is), holds y at 10 x (i + 1) (so y shows the weights), and turns it about z by
// `turns[i]` degrees, held.
static ModelResource MakeRampModel(const std::vector<std::string>& names, const std::vector<float>& durations,
                                   const std::vector<float>& turns = {})
{
    ModelResource model;
    ModelNode root; root.name = "Root";
    model.nodes.push_back(root);
    model.nodeOrder = {0};
    model.sceneRoots = {0};
    for (uint32_t i = 0; i < names.size(); ++i)
    {
        const float d = durations[i];
        ModelAnimationClip clip;
        clip.name = names[i];
        clip.startTime = 0; clip.endTime = d; clip.duration = d;
        ModelAnimationSampler move;
        move.times = {0.0f, d};
        move.values = {glm::vec4(0, Marker(i), 0, 0), glm::vec4(100, Marker(i), 0, 0)};
        move.components = 3;
        clip.samplers.push_back(move);
        ModelAnimationChannel channel; channel.sampler = 0; channel.node = 0; channel.target = AnimationTarget::Translation;
        clip.channels.push_back(channel);
        if (i < turns.size())
        {
            const glm::quat q = glm::angleAxis(glm::radians(turns[i]), glm::vec3(0, 0, 1));
            ModelAnimationSampler turn;
            turn.times = {0.0f, d};
            turn.values = {glm::vec4(q.x, q.y, q.z, q.w), glm::vec4(q.x, q.y, q.z, q.w)};
            turn.components = 4;
            clip.samplers.push_back(turn);
            ModelAnimationChannel spin; spin.sampler = 1; spin.node = 0; spin.target = AnimationTarget::Rotation;
            clip.channels.push_back(spin);
        }
        model.animations.push_back(clip);
    }
    return model;
}
static AnimatorMotion Motion(uint32_t clip, const std::string& name, float threshold, float speed = 1.0f)
{
    AnimatorMotion m; m.clip = clip; m.clipName = name; m.threshold = threshold; m.speed = speed; return m;
}
static AnimatorMotion Motion2(uint32_t clip, float x, float y)
{
    AnimatorMotion m; m.clip = clip; m.position = {x, y}; return m;
}
static float Y(const ModelPose& pose) { return pose.local.empty() ? -1.0f : pose.local[0].translation.y; }
static float SumOf(const std::vector<float>& w) { float s = 0; for (float x : w) s += x; return s; }

static void TestBlendWeights()
{
    AnimatorBlendTree b; b.type = AnimatorBlendType::Simple1D;
    b.motions = {Motion(0, "", 0), Motion(1, "", 2), Motion(2, "", 6)};
    std::vector<float> w;
    AnimatorBlendWeights(b, -5, 0, w); Check(w == std::vector<float>{1, 0, 0}, "blend 1D: below the first threshold: the first alone");
    AnimatorBlendWeights(b, 2, 0, w);  Check(w == std::vector<float>{0, 1, 0}, "blend 1D: at a threshold: that motion alone");
    AnimatorBlendWeights(b, 3, 0, w);  Check(Near(w[1], 0.75) && Near(w[2], 0.25) && w[0] == 0, "blend 1D: between two: linear (3 of 2..6 = 0.75 / 0.25)");
    AnimatorBlendWeights(b, 99, 0, w); Check(w == std::vector<float>{0, 0, 1}, "blend 1D: past the last: the last alone");
    AnimatorBlendWeights(b, std::nanf(""), 0, w); Check(w == std::vector<float>{1, 0, 0}, "blend 1D: NaN: the first, never NaN weights");
    b.type = AnimatorBlendType::None; AnimatorBlendWeights(b, 1, 0, w); Check(w.empty(), "blend: no tree, no weights");

    // A plus: still in the middle, ahead, back, left, right (as locomotion would be laid out).
    AnimatorBlendTree p; p.type = AnimatorBlendType::Freeform2D;
    p.motions = {Motion2(0, 0, 0), Motion2(1, 0, 4), Motion2(2, 0, -4), Motion2(3, 3, 0), Motion2(4, -3, 0)};
    bool alone = true, sums = true, positive = true;
    for (size_t i = 0; i < p.motions.size(); ++i)
    {
        AnimatorBlendWeights(p, p.motions[i].position.x, p.motions[i].position.y, w);
        for (size_t j = 0; j < w.size(); ++j) alone = alone && Near(w[j], i == j ? 1.0 : 0.0);
    }
    Check(alone, "blend 2D: at each motion's point, that motion alone");
    for (float x = -5; x <= 5; x += 0.37f)
        for (float y = -6; y <= 6; y += 0.41f)
        {
            AnimatorBlendWeights(p, x, y, w);
            sums = sums && Near(SumOf(w), 1.0, 1e-5);
            for (float v : w) positive = positive && v >= 0 && std::isfinite(v);
        }
    Check(sums && positive, "blend 2D: over a grid around (and outside) the motions: weights >= 0 and sum to 1");
    AnimatorBlendWeights(p, 0, 2, w);
    Check(Near(w[0], 0.5) && Near(w[1], 0.5) && w[2] == 0 && Near(w[3], 0) && Near(w[4], 0), "blend 2D: halfway from still to ahead: half each");
    AnimatorBlendWeights(p, 0, 9, w);
    Check(Near(w[1], 1.0), "blend 2D: far past ahead: ahead alone");
    AnimatorBlendWeights(p, 1.5f, 2, w);
    Check(w[2] == 0 && w[4] == 0 && w[0] > 0 && w[1] > 0 && w[3] > 0, "blend 2D: ahead-right: still, ahead and right only");
    AnimatorBlendWeights(p, std::nanf(""), 0, w);
    Check(Near(SumOf(w), 1.0) && std::count(w.begin(), w.end(), 1.0f) == 1, "blend 2D: NaN: one motion, never NaN weights");
}

static void TestBlendTrees()
{
    // Walk (1 s) and Jog (0.5 s) by Speed: walk alone at 0, jog alone at 1.
    const auto model = MakeRampModel({"Idle", "Walk", "Jog"}, {2.0f, 1.0f, 0.5f}, {0.0f, 0.0f, 90.0f});
    AnimatorController c;
    c.parameters = {Param("Speed", AnimatorParameterType::Float), Param("Go", AnimatorParameterType::Trigger),
                    Param("Gear", AnimatorParameterType::Integer), Param("On", AnimatorParameterType::Bool)};
    AnimatorState move = State("Move", 1, "Walk");
    move.blend.type = AnimatorBlendType::Simple1D; move.blend.parameterX = 0;
    move.blend.motions = {Motion(1, "Walk", 0), Motion(2, "Jog", 1)};
    c.states = {move, State("Idle", 0, "Idle")};
    std::string error;
    Check(ValidateAnimatorController(c, error, &model), "tree: valid: " + error);

    AnimatorInstance a; ModelPose pose;
    Check(a.Reset(c, model, &error), "tree: Reset: " + error);
    a.Update(0, 1, true, pose);
    Check(Near(Y(pose), Marker(1)) && Near(X(pose), 0), "tree: Speed 0: walk alone, at its start");
    Check(Near(a.StateLength(0), 1.0) && a.StateClip(0) == 1, "tree: Speed 0: one cycle = the walk's 1 s; StateClip = walk");

    a.SetFloat("Speed", 0.5f);
    std::vector<float> w; Check(a.MotionWeights(0, w) && Near(w[0], 0.5) && Near(w[1], 0.5), "tree: MotionWeights follow the parameter");
    Check(Near(a.StateLength(0), 0.75), "tree: half and half: one cycle = (1 + 0.5) / 2 = 0.75 s");
    a.Update(0.375, 1, true, pose);
    Check(Near(a.Time(), 0.5) && Near(X(pose), 50.0, 1e-3), "tree: 0.375 s at a 0.75 s cycle = half way; both clips sampled half way (x = 50)");
    Check(Near(Y(pose), (Marker(1) + Marker(2)) / 2, 1e-3), "tree: the pose is the mix of the two");
    const float angle = glm::degrees(glm::angle(pose.local[0].rotation));
    Check(Near(angle, 45.0, 1e-2), "tree: rotations mix too: 0 and 90 degrees at half each = 45");

    a.SetFloat("Speed", 0.25f);
    Check(Near(a.StateLength(0), 0.875), "tree: three quarters walk: one cycle = 0.75 x 1 + 0.25 x 0.5 = 0.875 s (weighted)");
    a.SetFloat("Speed", 0.5f);

    // A weight change mid-cycle keeps the place in the cycle: no jump.
    const float before = a.Time();
    a.SetFloat("Speed", 1.0f);
    a.Update(0, 1, true, pose);
    Check(Near(a.Time(), before) && Near(X(pose), 50.0, 1e-3) && Near(Y(pose), Marker(2)), "tree: Speed changed: same place in the cycle, now jog alone");
    a.Update(0.125, 1, true, pose);
    Check(Near(a.Time(), 0.75), "tree: and the cycle runs at the jog's rate (0.125 s of 0.5 s = a quarter)");
    a.Update(0.25, 1, true, pose);
    Check(Near(a.Time(), 0.25) && Near(a.NormalizedProgress(), 1.25), "tree: it loops, and progress counts cycles");

    // Each motion's own speed: the jog at 2 x counts as 0.25 s.
    AnimatorController fast = c;
    fast.states[0].blend.motions[1].speed = 2.0f;
    Check(a.Reset(fast, model) && a.SetFloat("Speed", 1.0f), "tree: Reset with a fast jog");
    Check(Near(a.StateLength(0), 0.25), "tree: a motion's speed shortens its share of the cycle");
    fast.states[0].speed = 0.5f;
    Check(a.Reset(fast, model) && a.SetFloat("Speed", 1.0f) && Near(a.StateLength(0), 0.5), "tree: and the state's own speed applies on top");

    // Rotations on either side of 180 degrees mix the short way round (170 and -170 -> 180, not 0).
    {
        const auto wrap = MakeRampModel({"A", "B"}, {1.0f, 1.0f}, {170.0f, -170.0f});
        AnimatorController turned = c;
        turned.states[0].blend.motions = {Motion(0, "A", 0), Motion(1, "B", 1)};
        turned.states[1] = State("Idle", 0);
        AnimatorInstance i; ModelPose p;
        Check(i.Reset(turned, wrap, &error) && i.SetFloat("Speed", 0.5f), "tree: Reset for the wrap test: " + error);
        i.Update(0, 1, true, p);
        Check(Near(glm::degrees(glm::angle(p.local[0].rotation)), 180.0, 0.05), "tree: 170 and -170 degrees at half each = 180");
    }

    // A motion played backwards (speed -1) is sampled from its end.
    AnimatorController back = c;
    back.states[0].blend.motions[0].speed = -1.0f;
    a.Reset(back, model);
    a.Update(0.25, 1, true, pose);
    Check(Near(a.Time(), 0.25) && Near(X(pose), 75.0, 1e-3), "tree: a reversed motion is sampled from its end (a quarter in = 3 quarters of the clip)");

    // An Integer parameter can drive it too; a Bool or Trigger cannot.
    AnimatorController gear = c;
    gear.states[0].blend.parameterX = 2;
    Check(a.Reset(gear, model) && a.SetInteger("Gear", 1), "tree: an Integer axis");
    a.Update(0, 1, true, pose);
    Check(Near(Y(pose), Marker(2)), "tree: Gear 1 = jog");
    gear.states[0].blend.parameterX = 3;
    Check(!ValidateAnimatorController(gear, error) && error.find("Float or Integer") != std::string::npos, "tree: a Bool axis is refused");
    gear.states[0].blend.parameterX = 1;
    Check(!ValidateAnimatorController(gear, error), "tree: a Trigger axis is refused");
    gear.states[0].blend.parameterX = 9;
    Check(!ValidateAnimatorController(gear, error), "tree: a missing parameter is refused");

    AnimatorController bad = c;
    bad.states[0].blend.motions[1].threshold = 0;
    Check(!ValidateAnimatorController(bad, error) && error.find("increase") != std::string::npos, "tree: thresholds that do not increase are refused");
    bad = c; bad.states[0].blend.motions.clear();
    Check(!ValidateAnimatorController(bad, error), "tree: no motions is refused");
    bad = c; bad.states[0].blend.motions.resize(65, Motion(1, "", 0));
    for (size_t i = 0; i < bad.states[0].blend.motions.size(); ++i) bad.states[0].blend.motions[i].threshold = float(i);
    Check(!ValidateAnimatorController(bad, error), "tree: more than 64 motions is refused");
    bad = c; bad.states[0].blend.motions[0].speed = std::nanf("");
    Check(!ValidateAnimatorController(bad, error), "tree: a NaN speed is refused");
    bad = c; bad.states[0].blend.type = static_cast<AnimatorBlendType>(7);
    Check(!ValidateAnimatorController(bad, error), "tree: an unknown blend type is refused");
    bad = c; bad.states[0].blend.type = AnimatorBlendType::Freeform2D; bad.states[0].blend.parameterY = 0;
    bad.states[0].blend.motions = {Motion2(1, 0, 0), Motion2(2, 0, 0)};
    Check(!ValidateAnimatorController(bad, error) && error.find("same point") != std::string::npos, "tree: two 2D motions at one point are refused");
    bad.states[0].blend.parameterY = InvalidModelIndex; bad.states[0].blend.motions[1].position = {1, 0};
    Check(!ValidateAnimatorController(bad, error), "tree: a 2D tree without a second axis is refused");

    // Motions are bound by name like states: a clip added in front moves the numbers, the names follow.
    const auto reexported = MakeRampModel({"Dash", "Idle", "Walk", "Jog"}, {1.0f, 2.0f, 1.0f, 0.5f});
    std::vector<uint32_t> clips; std::vector<std::vector<uint32_t>> motionClips; std::vector<std::string> warnings;
    Check(ResolveAnimatorClips(c, reexported, clips, error, &warnings, &motionClips) &&
          motionClips.size() == 2 && motionClips[0] == std::vector<uint32_t>{2, 3} && motionClips[1].empty() && clips[0] == 2,
          "tree: motions bound by name after a re-export; the state's entry is its first motion");
    Check(warnings.size() == 3 && warnings[0].find("motion 0") != std::string::npos, "tree: each moved motion is noted, naming it");
    AnimatorController lost = c; lost.states[0].blend.motions[1].clipName = "Sprint"; lost.states[0].blend.motions[1].clip = 9;
    Check(!ResolveAnimatorClips(lost, model, clips, error) && error.find("motion 1") != std::string::npos && error.find("'Sprint'") != std::string::npos,
          "tree: a motion with neither its name nor its number in the model fails, naming it");
    // A blend tree's own state clip does not need to exist (it is only an older reader's fallback).
    AnimatorController fallback = c; fallback.states[0].clip = 77; fallback.states[0].clipName = "Gone";
    Check(ResolveAnimatorClips(fallback, model, clips, error), "tree: the state's own clip is not looked at for a tree");

    // Exit time on a tree that does not loop: after one cycle at the current weights.
    AnimatorController once = c;
    once.states[0].loop = false;
    AnimatorTransition done; done.from = 0; done.to = 1; done.duration = 0; done.hasExitTime = true; done.exitTime = 1.0f;
    once.transitions = {done};
    a.Reset(once, model); a.SetFloat("Speed", 1.0f);
    a.Update(0.4, 1, true, pose);
    Check(a.CurrentState() == 0 && Near(X(pose), 80.0, 1e-3), "tree: no loop: 0.4 s of a 0.5 s cycle, still in it");
    a.Update(0.09, 1, true, pose);
    Check(a.CurrentState() == 0 && Near(X(pose), 98.0, 1e-3), "tree: no loop: 0.49 s, still in it");
    a.Update(0.02, 1, true, pose);
    Check(a.CurrentState() == 1, "tree: and the exit at 1 cycle leaves it, the frame the cycle ends");

    // Keep the cycle's place, from a clip state into a tree and out of it.
    AnimatorController keep = c;
    keep.states[1] = State("Walk", 1, "Walk");
    AnimatorTransition in = Go(1, 0, 1, 0.0f); in.keepPhase = true;
    AnimatorTransition outOf = Go(0, 1, 1, 0.0f); outOf.keepPhase = true;
    keep.transitions = {in, outOf}; keep.entryState = 1;
    a.Reset(keep, model);
    a.Update(0.3, 1, true, pose);
    a.SetTrigger("Go");
    a.Update(0, 1, true, pose);
    Check(a.CurrentState() == 0 && Near(a.Time(), 0.3, 1e-4), "tree: into a tree keeping the place: 0.3 of the walk = 0.3 of the cycle");
    a.SetFloat("Speed", 1.0f);
    a.Update(0.1, 1, true, pose);   // 0.3 + 0.1 / 0.5 = 0.5
    a.SetTrigger("Go");
    a.Update(0, 1, true, pose);
    Check(a.CurrentState() == 1 && Near(X(pose), 50.0, 1e-3), "tree: and out of it, the walk starts half way");

    // Crossfading from a tree to a clip blends the tree's mix with the clip.
    AnimatorController fade = c;
    fade.transitions = {Go(0, 1, 1, 1.0f)};
    a.Reset(fade, model); a.SetFloat("Speed", 1.0f);
    a.Update(0, 1, true, pose);
    a.SetTrigger("Go");
    a.Update(0.5, 1, true, pose);
    a.Update(0.5, 1, true, pose);
    Check(a.NextState() == 1 && Near(Y(pose), (Marker(2) + Marker(0)) / 2, 1e-3), "tree: a crossfade to a clip blends from the tree's pose");

    // A 2D tree drives the pose from two parameters.
    AnimatorController two = c;
    two.parameters.push_back(Param("Side", AnimatorParameterType::Float));
    two.states[0].blend.type = AnimatorBlendType::Freeform2D; two.states[0].blend.parameterY = 4;
    two.states[0].blend.motions = {Motion2(0, 0, 0), Motion2(1, 0, 1), Motion2(2, 1, 0)};
    Check(ValidateAnimatorController(two, error, &model), "tree 2D: valid: " + error);
    a.Reset(two, model);
    a.SetFloat("Speed", 1.0f); a.SetFloat("Side", 0.0f);   // x = Speed, y = Side
    a.Update(0, 1, true, pose);
    Check(Near(Y(pose), Marker(2)), "tree 2D: (Speed 1, Side 0) is the motion at (1, 0)");
    a.SetFloat("Speed", 0.0f); a.SetFloat("Side", 1.0f);
    a.Update(0, 1, true, pose);
    Check(Near(Y(pose), Marker(1)), "tree 2D: (0, 1) is the motion there");

    // Without trees, nothing changed: the controllers of the earlier tests play as before (see the
    // other tests, which all run through the same code).
}

static void TestBlendFile()
{
    const std::string text = R"({"version": 1, "entryState": 0,
        "parameters": [{"name": "Speed", "type": "Float", "default": 0.0}, {"name": "Side", "type": "Float", "default": 0.0}],
        "states": [{"name": "Move", "clip": 1, "clipName": "Walk", "speed": 1.0, "loop": true,
                    "blend": {"type": "1D", "parameter": 0, "motions": [{"clip": 1, "clipName": "Walk", "threshold": 0.0},
                                                                       {"clip": 2, "clipName": "Jog", "threshold": 3.5, "speed": 1.25}]}},
                   {"name": "Strafe", "clip": 0, "speed": 1.0, "loop": true,
                    "blend": {"type": "2D", "parameter": 1, "parameterY": 0, "motions": [{"clip": 0, "position": [0, 0]}, {"clip": 1, "position": [1.5, -2]}]}}],
        "transitions": []})";
    bool ok; std::string error;
    auto c = FromText(text, ok, error);
    Check(ok, "tree file: loads: " + error);
    if (!ok) return;
    const auto& m = c.states[0].blend;
    Check(m.type == AnimatorBlendType::Simple1D && m.parameterX == 0 && m.motions.size() == 2 && m.motions[1].clipName == "Jog" &&
          m.motions[1].threshold == 3.5f && m.motions[1].speed == 1.25f && m.motions[0].speed == 1.0f, "tree file: 1D read");
    const auto& s = c.states[1].blend;
    Check(s.type == AnimatorBlendType::Freeform2D && s.parameterY == 0 && s.motions[1].position == glm::vec2(1.5f, -2.0f), "tree file: 2D read");
    const auto written = EncodeAnimatorController(c);
    auto back = FromText(written, ok, error);
    Check(ok && SameAnimatorControllerDefinition(back, c), "tree file: survives a save and load");
    Check(written.find("\"position\"") != std::string::npos && written.find("\"threshold\"") != std::string::npos, "tree file: 1D writes thresholds, 2D positions");
    AnimatorController d = back; d.states[0].blend.motions[1].threshold = 4; Check(!SameAnimatorControllerDefinition(d, back), "tree file: a threshold counts as a change");
    d = back; d.states[0].blend.motions[0].clipName = "Run"; Check(!SameAnimatorControllerDefinition(d, back), "tree file: a motion's clipName counts");
    d = back; d.states[1].blend.motions[1].position.y = 3; Check(!SameAnimatorControllerDefinition(d, back), "tree file: a position counts");
    d = back; d.states[0].blend.type = AnimatorBlendType::None; Check(!SameAnimatorControllerDefinition(d, back), "tree file: removing the tree counts");
    d = back; d.states[0].blend.motions[0].position = {7, 7}; Check(SameAnimatorControllerDefinition(d, back), "tree file: a 1D motion's (unsaved) position does not count");
    d = back; d.states[0].blend.type = AnimatorBlendType::None; d.states[0].blend.motions.clear();
    Check(EncodeAnimatorController(d).find("Walk") != std::string::npos && EncodeAnimatorController(d).find("\"blend\"") != std::string::npos,
          "tree file: (the other state still has its tree)");
    d.states[1].blend.type = AnimatorBlendType::None;
    Check(EncodeAnimatorController(d).find("\"blend\"") == std::string::npos, "tree file: no tree, no \"blend\" key (other files stay as they were)");

    FromText(R"({"version": 1, "entryState": 0, "parameters": [{"name": "S", "type": "Float"}], "states": [{"name": "A", "clip": 0, "blend": {"type": "3D", "parameter": 0, "motions": [{"clip": 0}]}}], "transitions": []})", ok, error);
    Check(!ok, "tree file: an unknown blend type is refused");
    FromText(R"({"version": 1, "entryState": 0, "parameters": [{"name": "S", "type": "Float"}], "states": [{"name": "A", "clip": 0, "blend": {"type": "2D", "parameter": 0, "parameterY": 0, "motions": [{"clip": 0, "position": [1]}]}}], "transitions": []})", ok, error);
    Check(!ok, "tree file: a position that is not [x, y] is refused");
    FromText(R"({"version": 1, "entryState": 0, "parameters": [{"name": "S", "type": "Float"}], "states": [{"name": "A", "clip": 0, "blend": {"type": "1D", "parameter": 0, "motions": [{"clip": 0, "threshold": 1}, {"clip": 0, "threshold": 1}]}}], "transitions": []})", ok, error);
    Check(!ok, "tree file: thresholds that do not increase are refused on load");
}

// ------------------------------------------------------------------------------------------ stride matching (step 7c)
static void TestStride()
{
    // Walk: 1 s, its feet cover 2 model units (2 / s); Jog: 0.5 s, 2 units (4 / s). Ground scale 0.5 m per unit.
    const auto model = MakeRampModel({"Walk", "Jog"}, {1.0f, 0.5f});
    AnimatorController c;
    c.parameters = {Param("Speed", AnimatorParameterType::Float), Param("Ground", AnimatorParameterType::Float),
                    Param("On", AnimatorParameterType::Bool), Param("Go", AnimatorParameterType::Trigger)};
    AnimatorState move = State("Move", 0, "Walk");
    move.blend.type = AnimatorBlendType::Simple1D; move.blend.parameterX = 0;
    AnimatorMotion walk = Motion(0, "Walk", 0); walk.groundSpeed = 2;
    AnimatorMotion jog = Motion(1, "Jog", 1); jog.groundSpeed = 4;
    move.blend.motions = {walk, jog};
    move.blend.strideParameter = 1; move.blend.cadenceMin = 0.8f; move.blend.cadenceMax = 1.25f;
    c.states = {move, State("Idle", 0, "Walk")};
    std::string error;
    Check(ValidateAnimatorController(c, error, &model), "stride: valid: " + error);

    AnimatorInstance a; ModelPose pose;
    a.Reset(c, model);
    a.SetFloat("Ground", 1.5f);
    Check(Near(a.Cadence(0), 1.0), "stride: no ground scale: cadence 1 (off)");
    a.SetGroundScale(0.5f);
    Check(Near(a.Cadence(0), 1.25), "stride: walk covers 1 m/s at scale 0.5; 1.5 m/s wanted -> 1.5, held to the 1.25 most");
    a.Update(0.4, 1, true, pose);
    Check(Near(a.Time(), 0.5), "stride: the cycle runs at the cadence (0.4 s x 1.25 / 1 s = 0.5)");
    Check(Near(a.GroundSpeed(), 2.5), "stride: GroundSpeed = the feet now: 2 units/s x 1.25");
    a.SetFloat("Ground", 0.9f);
    Check(Near(a.Cadence(0), 0.9), "stride: 0.9 m/s of 1 m/s: cadence 0.9 (inside the range)");
    a.SetFloat("Ground", 0.2f);
    Check(Near(a.Cadence(0), 0.8), "stride: very slow: held to the 0.8 least");
    a.SetFloat("Ground", -0.9f);
    Check(Near(a.Cadence(0), 0.9), "stride: backwards counts by its size");
    a.SetFloat("Speed", 0.5f); a.SetFloat("Ground", 1.0f);
    // Half walk, half jog: covers 2 units per 0.75 s = 2.667 units/s = 1.333 m/s; 1 m/s -> 0.75, held at 0.8.
    Check(Near(a.Cadence(0), 0.8) && Near(a.GroundSpeed(), 2.6667 * 0.8, 1e-3), "stride: a mix: its distance per cycle over its cycle");
    a.SetFloat("Ground", 1.5f);
    Check(Near(a.Cadence(0), 1.125, 1e-4), "stride: 1.5 m/s on that mix: 1.125");
    a.Update(0.1, 0.5f, true, pose);
    Check(Near(a.GroundSpeed(), 2.6667 * 1.125 * 0.5, 1e-3), "stride: GroundSpeed follows the playback speed (0.5)");
    a.Update(0.1, 0.0f, true, pose);
    Check(a.GroundSpeed() == 0.0f, "stride: a hit stop (speed 0): the feet stand still");

    // A per-character cap: no more than it, whatever the range allows; below 1 counts as 1; 0 = off.
    a.SetFloat("Speed", 0.0f); a.SetFloat("Ground", 1.5f);
    a.SetCadenceCap(1.1f);
    Check(Near(a.Cadence(0), 1.1), "stride: a character's cap of 1.1 holds the 1.5 wanted to 1.1");
    a.SetCadenceCap(3.0f);
    Check(Near(a.Cadence(0), 1.25), "stride: a cap above the range: the range's 1.25");
    a.SetCadenceCap(0.4f);
    Check(Near(a.Cadence(0), 1.0), "stride: a cap below 1 counts as 1");
    a.SetCadenceCap(0.0f);
    Check(Near(a.Cadence(0), 1.25), "stride: cap 0 = the controller's range");
    // Stride first: with 1.2 x steps allowed, 1.5 m/s on feet of 1 m/s wants 1.25 x the pace, not 1.5 x.
    a.SetStrideAllowance(1.2f);
    Check(Near(a.Cadence(0), 1.25), "stride: steps widen 1.2 x first, the pace takes the rest (1.5 / 1.2)");
    a.SetFloat("Ground", 1.1f);
    Check(Near(a.Cadence(0), 0.9166667, 1e-4), "stride: ... and below that the pace may even slow");
    a.SetStrideAllowance(0.5f);
    Check(Near(a.Cadence(0), 1.1), "stride: an allowance below 1 counts as 1");
    a.SetStrideAllowance(1.0f); a.SetFloat("Ground", 1.5f);
    a.SetFloat("Ground", 0.2f); a.SetCadenceCap(1.1f);
    Check(Near(a.Cadence(0), 0.8), "stride: the cap does not touch the slow end");
    a.SetCadenceCap(0.0f);

    AnimatorController noGround = c; noGround.states[0].blend.motions[0].groundSpeed = 0; noGround.states[0].blend.motions[1].groundSpeed = 0;
    a.Reset(noGround, model); a.SetGroundScale(0.5f); a.SetFloat("Ground", 3.0f);
    Check(Near(a.Cadence(0), 1.0) && a.GroundSpeed() == 0.0f, "stride: motions without a ground speed: cadence 1, GroundSpeed 0");
    AnimatorController off = c; off.states[0].blend.strideParameter = InvalidModelIndex;
    a.Reset(off, model); a.SetGroundScale(0.5f); a.SetFloat("Ground", 3.0f);
    a.Update(0, 1, true, pose);
    Check(Near(a.Cadence(0), 1.0) && Near(a.GroundSpeed(), 2.0), "stride: matching off: cadence 1, but GroundSpeed still says what the feet do");
    AnimatorController fast = c; fast.states[0].speed = 2.0f;
    a.Reset(fast, model); a.SetGroundScale(0.5f); a.SetFloat("Ground", 2.0f);
    Check(Near(a.Cadence(0), 1.0), "stride: the state's own speed counts (walk at 2 x covers 2 m/s)");

    AnimatorController bad = c;
    bad.states[0].blend.strideParameter = 2;
    Check(!ValidateAnimatorController(bad, error) && error.find("stride") != std::string::npos, "stride: a Bool ground speed is refused");
    bad = c; bad.states[0].blend.cadenceMin = 1.2f;
    Check(!ValidateAnimatorController(bad, error) && error.find("cadence") != std::string::npos, "stride: a range that leaves out 1 is refused");
    bad = c; bad.states[0].blend.cadenceMax = 11.0f;
    Check(!ValidateAnimatorController(bad, error), "stride: a range past 10 is refused");
    bad = c; bad.states[0].blend.cadenceMin = 0.0f;
    Check(!ValidateAnimatorController(bad, error), "stride: a range down to 0 is refused");
    bad = c; bad.states[0].blend.motions[0].groundSpeed = -1;
    Check(!ValidateAnimatorController(bad, error), "stride: a negative ground speed is refused");

    // The file.
    const auto text = EncodeAnimatorController(c);
    bool ok; auto back = FromText(text, ok, error);
    Check(ok && SameAnimatorControllerDefinition(back, c), "stride file: survives a save and load: " + error);
    Check(text.find("\"stride\"") != std::string::npos && text.find("\"groundSpeed\"") != std::string::npos &&
          back.states[0].blend.cadenceMax == 1.25f && back.states[0].blend.motions[1].groundSpeed == 4.0f, "stride file: written and read");
    Check(EncodeAnimatorController(off).find("\"stride\"") == std::string::npos &&
          EncodeAnimatorController(noGround).find("\"groundSpeed\"") == std::string::npos, "stride file: nothing written when unused");
    AnimatorController d = back; d.states[0].blend.cadenceMin = 0.9f; Check(!SameAnimatorControllerDefinition(d, back), "stride file: the cadence counts");
    d = back; d.states[0].blend.motions[0].groundSpeed = 3; Check(!SameAnimatorControllerDefinition(d, back), "stride file: a ground speed counts");
    d = back; d.states[0].blend.strideParameter = 0; Check(!SameAnimatorControllerDefinition(d, back), "stride file: the parameter counts");
    FromText(R"({"version": 1, "entryState": 0, "parameters": [{"name": "S", "type": "Float"}], "states": [{"name": "A", "clip": 0, "blend": {"type": "1D", "parameter": 0, "stride": {"parameter": 0, "cadence": [1]}, "motions": [{"clip": 0, "threshold": 0}]}}], "transitions": []})", ok, error);
    Check(!ok, "stride file: a cadence that is not [min, max] is refused");
}

// ------------------------------------------------------------------------------------------ legs (step 7d)
// A leg made in code: Root, Upper at (0, 2, 0) turned so its +Y points down, Lower 1 further down its
// +Y, and a mesh under Lower reaching 1 more along its +Y: the foot rests at the origin. `bend` turns
// Lower about X (degrees) so the leg is not straight.
static ModelResource MakeLeg(float bend = 20.0f, float upperScale = 1.0f)
{
    ModelResource model;
    ModelNode root; root.name = "Root"; root.children = {1};
    ModelNode upper; upper.name = "Upper"; upper.parent = 0; upper.children = {2};
    upper.local.translation = {0, 2, 0};
    upper.local.rotation = glm::angleAxis(glm::radians(180.0f), glm::vec3(0, 0, 1)) * glm::angleAxis(glm::radians(-bend * 0.5f), glm::vec3(1, 0, 0));
    upper.local.scale = glm::vec3(upperScale);
    ModelNode lower; lower.name = "Lower"; lower.parent = 1; lower.children = {3};
    lower.local.translation = {0, 1.0f / upperScale, 0};
    lower.local.rotation = glm::angleAxis(glm::radians(bend), glm::vec3(1, 0, 0));
    lower.local.scale = glm::vec3(1.0f / upperScale);
    ModelNode foot; foot.name = "FootMesh"; foot.parent = 2; foot.mesh = 0;
    model.nodes = {root, upper, lower, foot};
    ModelMesh mesh; ModelPrimitive prim;
    for (float y : {0.0f, 0.5f, 1.0f}) { ModelVertex v; v.position = {0.05f, y, 0}; prim.vertices.push_back(v); }
    prim.indices = {0, 1, 2};
    mesh.primitives.push_back(prim); model.meshes.push_back(mesh);
    model.nodeOrder = {0, 1, 2, 3}; model.sceneRoots = {0};
    return model;
}
static glm::vec3 Pos(const ModelPose& p, uint32_t node) { return glm::vec3(p.global[node][3]); }
static glm::vec3 FootOf(const ModelPose& p, const glm::vec3& tip) { return glm::vec3(p.global[2] * glm::vec4(tip, 1)); }
static bool NearV(const glm::vec3& a, const glm::vec3& b, double tolerance = 1e-3) { return glm::length(a - b) <= tolerance; }

static void TestTwoBoneIK()
{
    const auto model = MakeLeg();
    ModelPose pose; EvaluateModelPose(model, InvalidModelIndex, 0, pose);
    const glm::vec3 tip(0, 1, 0);
    const float a = glm::length(Pos(pose, 2) - Pos(pose, 1)), b = glm::length(FootOf(pose, tip) - Pos(pose, 2));
    Check(Near(a, 1) && Near(b, 1), "ik: the test leg has two 1-unit bones");
    const glm::vec3 rest = FootOf(pose, tip);
    const glm::vec3 axisBefore = glm::normalize(glm::cross(Pos(pose, 1) - Pos(pose, 2), rest - Pos(pose, 2)));

    ModelPose p = pose;
    const glm::vec3 target(0.1f, 0.4f, 0.6f);
    Check(SolveTwoBoneIK(model, p, 1, 2, tip, target), "ik: solves");
    Check(NearV(FootOf(p, tip), target), "ik: the foot reaches a reachable target");
    Check(Near(glm::length(Pos(p, 2) - Pos(p, 1)), 1) && Near(glm::length(FootOf(p, tip) - Pos(p, 2)), 1), "ik: the bones keep their lengths");
    Check(NearV(Pos(p, 1), Pos(pose, 1)), "ik: the hip does not move");

    p = pose;
    SolveTwoBoneIK(model, p, 1, 2, tip, glm::vec3(0, 0.3f, 0.2f));
    const glm::vec3 axisAfter = glm::normalize(glm::cross(Pos(p, 1) - Pos(p, 2), FootOf(p, tip) - Pos(p, 2)));
    Check(Near(std::abs(glm::dot(axisBefore, axisAfter)), 1.0, 1e-3) && NearV(FootOf(p, tip), glm::vec3(0, 0.3f, 0.2f)),
          "ik: a target in the leg's plane: the knee bends in that same plane");

    p = pose;
    const glm::vec3 far(0, -5, 1);
    SolveTwoBoneIK(model, p, 1, 2, tip, far);
    const glm::vec3 toward = glm::normalize(far - Pos(p, 1));
    Check(Near(glm::length(FootOf(p, tip) - Pos(p, 1)), 2.0, 1e-3) && NearV(glm::normalize(FootOf(p, tip) - Pos(p, 1)), toward, 1e-3),
          "ik: out of reach: the leg points straight at it, at full length");

    p = pose;
    SolveTwoBoneIK(model, p, 1, 2, tip, target, 0.0f);
    Check(NearV(FootOf(p, tip), rest, 1e-6), "ik: weight 0 leaves the pose");
    p = pose;
    SolveTwoBoneIK(model, p, 1, 2, tip, target, 0.5f);
    const glm::vec3 half = FootOf(p, tip);
    Check(!NearV(half, rest) && !NearV(half, target), "ik: weight 0.5 lands between");

    // A straight leg asked to bend uses the given axis; nothing becomes NaN.
    const auto straight = MakeLeg(0.0f);
    ModelPose s; EvaluateModelPose(straight, InvalidModelIndex, 0, s);
    Check(SolveTwoBoneIK(straight, s, 1, 2, tip, glm::vec3(0, 0.5f, 0), 1.0f, glm::vec3(1, 0, 0)) && NearV(FootOf(s, tip), glm::vec3(0, 0.5f, 0)),
          "ik: a straight leg bends to reach a nearer target");
    Check(std::abs(Pos(s, 2).x) < 1e-4f && std::abs(Pos(s, 2).z) > 0.1f, "ik: ... about the axis given (the knee moves in z, not x)");
    s = ModelPose{}; EvaluateModelPose(straight, InvalidModelIndex, 0, s);
    SolveTwoBoneIK(straight, s, 1, 2, tip, glm::vec3(0, 0.5f, 0));
    Check(NearV(FootOf(s, tip), glm::vec3(0, 0.5f, 0)), "ik: ... and some axis without one");

    // Scaled bones (the bone has scale 2, its child 0.5): the same.
    const auto scaled = MakeLeg(20.0f, 2.0f);
    ModelPose q; EvaluateModelPose(scaled, InvalidModelIndex, 0, q);
    SolveTwoBoneIK(scaled, q, 1, 2, tip, target);
    Check(NearV(FootOf(q, tip), target), "ik: with scaled bones too");

    Check(SolveTwoBoneIK(model, p, 7, 2, tip, target) && SolveTwoBoneIK(model, p, 1, 2, tip, glm::vec3(std::nanf(""))), "ik: bad bones or a NaN target change nothing and do not fail");
    {   // a target a hair's breadth from the foot (0.4 mrad of hip turn) is reached too: small turns are kept
        ModelPose h = pose;
        SolveTwoBoneIK(model, h, 1, 2, tip, glm::vec3(rest.x, rest.y, 0.019f));
        const glm::vec3 near(rest.x, rest.y, 0.0182f);
        SolveTwoBoneIK(model, h, 1, 2, tip, near);
        Check(NearV(FootOf(h, tip), near, 1e-5), "ik: a target a hair's breadth away is reached exactly");
    }

    // OffsetModelNode: in model space, whatever the parent's turn and scale.
    p = pose;
    const glm::vec3 lowerBefore = Pos(p, 2);
    Check(OffsetModelNode(model, p, 2, glm::vec3(0, -0.25f, 0.1f)) && NearV(Pos(p, 2), lowerBefore + glm::vec3(0, -0.25f, 0.1f), 1e-5),
          "ik: OffsetModelNode moves a node by a model-space offset");
}

namespace {
    struct Ground { float height = 0.0f; int calls = 0; };
    bool ProbeFlat(void* user, const glm::vec3& from, const glm::vec3& to, glm::vec3& hit)
    {
        auto* g = static_cast<Ground*>(user); ++g->calls;
        if (!((from.y >= g->height) && (to.y <= g->height))) return false;
        const float t = (from.y - g->height) / (from.y - to.y);
        hit = from + (to - from) * t; return true;
    }
}

static void TestFootPlanting()
{
    const auto model = MakeLeg();
    const glm::vec3 tip(0, 1, 0);
    FootPlanter planter; std::string error;
    Check(planter.Setup(model, {{1, 2}}, InvalidModelIndex, &error), "feet: Setup: " + error);
    Check(planter.Legs().size() == 1 && NearV(planter.Legs()[0].tip, tip, 1e-5) && Near(planter.Legs()[0].length, 2.0, 1e-4),
          "feet: the foot is found from the lower bone's mesh (1 along it); the leg is 2 long");
    Check(!planter.Setup(model, {{2, 1}}, InvalidModelIndex, &error) && error.find("not a child") != std::string::npos, "feet: a pair the wrong way round is refused");
    ModelResource bare = model; bare.nodes[3].mesh = InvalidModelIndex;
    Check(!planter.Setup(bare, {{1, 2}}, InvalidModelIndex, &error) && error.find("mesh") != std::string::npos, "feet: a lower bone with no mesh is refused");
    Check(!planter.Setup(model, {}, InvalidModelIndex, &error), "feet: no legs is refused");

    FootPlantingSettings s; s.plantSeconds = 0; s.releaseSeconds = 0.1f; s.maxReach = 0.98f;
    const double dt = 1.0 / 60.0;
    ModelPose rest; EvaluateModelPose(model, InvalidModelIndex, 0, rest);
    const glm::vec3 restFoot = FootOf(rest, tip);
    // The animation's foot in a stance: on the ground at z (model space), as a clip moving it back at its feet's speed has it.
    const auto stance = [&](float z) { ModelPose p = rest; SolveTwoBoneIK(model, p, 1, 2, tip, glm::vec3(restFoot.x, restFoot.y, z)); return p; };
    const auto runPose = [&](FootPlanter& f, const ModelPose& animation, float x, float velocity, float feet, ModelPose& out, float scale = 1.0f,
                             FootGroundProbe probe = nullptr, void* user = nullptr) {
        out = animation;
        const glm::mat4 world = glm::translate(glm::mat4(1.0f), glm::vec3(0, 0, x)) * glm::scale(glm::mat4(1.0f), glm::vec3(scale));
        const bool ok = f.Update(model, out, world, glm::vec3(0, 0, velocity), feet, scale, dt, s, probe, user);
        return std::make_pair(ok, glm::vec3(world * glm::vec4(FootOf(out, tip), 1)));
    };
    const auto run = [&](FootPlanter& f, float x, float velocity, float feet, ModelPose& out, float scale = 1.0f, FootGroundProbe probe = nullptr, void* user = nullptr) {
        return runPose(f, rest, x, velocity, feet, out, scale, probe, user);
    };

    // The body walks forward at 1 / s; the animation's foot moves back at 1 / s too (a stance): it plants and stays put.
    planter.Setup(model, {{1, 2}}, InvalidModelIndex);
    ModelPose out; float x = 0, z = 0.3f;
    auto first = runPose(planter, stance(z), x, 1, 1, out);
    Check(first.first && !planter.Legs()[0].planted, "feet: the first frame of a moving body has no speed for the foot yet: not planted");
    x += float(dt); z -= float(dt);
    first = runPose(planter, stance(z), x, 1, 1, out);
    Check(first.first && planter.Legs()[0].planted && planter.Legs()[0].landed, "feet: a foot that is down and still on the ground plants");
    bool still = true, lengths = true;
    for (int i = 0; i < 20; ++i) {
        x += float(dt); z -= float(dt); auto r = runPose(planter, stance(z), x, 1, 1, out);
        still = still && NearV(r.second, first.second, 1e-3) && planter.Legs()[0].planted && !planter.Legs()[0].landed;
        lengths = lengths && Near(glm::length(Pos(out, 2) - Pos(out, 1)), 1, 1e-4) && Near(glm::length(FootOf(out, tip) - Pos(out, 2)), 1, 1e-4);
    }
    Check(still, "feet: while the body moves 0.33, the planted foot stays where it touched down (no slide)");
    Check(lengths, "feet: ... and the leg keeps its bones' lengths");

    // Slower than the feet's floor (0.2 / s, the foot standing in the animation): held, and past its reach it lets go,
    // blends back under the body and plants again further on.
    FootPlanter creep; creep.Setup(model, {{1, 2}}, InvalidModelIndex);
    x = 0; auto c0 = run(creep, x, 0.2f, 0.2f, out);
    bool released = false, replanted = false; glm::vec3 last = c0.second;
    for (int i = 0; i < 900 && !replanted; ++i) {
        x += 0.2f * float(dt); auto r = run(creep, x, 0.2f, 0.2f, out);
        if (!creep.Legs()[0].planted) released = true;
        else if (released) { replanted = true; last = r.second; }
    }
    Check(c0.first && released && replanted && last.z > c0.second.z + 0.3f, "feet: past its reach the foot lets go and plants again further on (a step)");

    // Pushed while the animation's feet stand still (footSpeed 0): not planted; the foot goes with the body.
    FootPlanter pushed; pushed.Setup(model, {{1, 2}}, InvalidModelIndex);
    auto p0 = run(pushed, 0, 2, 0, out); auto p1 = run(pushed, 0.5f, 2, 0, out);
    Check(!pushed.Legs()[0].planted && NearV(p1.second - p0.second, glm::vec3(0, 0, 0.5f), 1e-4), "feet: moving with still feet (pushed): no planting");
    // Much faster than the legs can stride (a dash): no planting.
    FootPlanter dash; dash.Setup(model, {{1, 2}}, InvalidModelIndex);
    run(dash, 0, 10, 1, out);
    Check(!dash.Legs()[0].planted, "feet: 10 x faster than the feet (a dash): no planting");
    // Standing still: planted, and the pose is the animation's.
    FootPlanter stand; stand.Setup(model, {{1, 2}}, InvalidModelIndex);
    auto st = run(stand, 0, 0, 0, out);
    Check(stand.Legs()[0].planted && NearV(st.second, restFoot, 1e-4), "feet: standing: planted where the animation has it");

    // A step up: the ground is 0.3 higher under the foot.
    Ground ground; ground.height = 0.3f;
    FootPlanter step; step.Setup(model, {{1, 2}}, InvalidModelIndex);
    auto up = run(step, 0, 0, 0, out, 1.0f, &ProbeFlat, &ground);
    Check(ground.calls == 1 && Near(up.second.y, 0.3 + restFoot.y, 1e-3), "feet: the foot is planted on the ground the probe finds (0.3 up, keeping its animated lift)");

    // At world scale 0.5: lengths and speeds scale with it.
    FootPlanter half; half.Setup(model, {{1, 2}}, InvalidModelIndex);
    runPose(half, stance(0.3f), 0, 0.5f, 1, out, 0.5f);
    auto h0 = runPose(half, stance(0.3f - float(dt)), 0.5f * float(dt), 0.5f, 1, out, 0.5f); bool held = half.Legs()[0].planted;
    for (int i = 2; i <= 11; ++i) {
        auto r = runPose(half, stance(0.3f - float(dt) * float(i)), 0.5f * float(dt) * float(i), 0.5f, 1, out, 0.5f);
        held = held && NearV(r.second, h0.second, 1e-3);
    }
    Check(held && Near(half.Stride(), 1.0), "feet: at scale 0.5, 0.5 m/s on feet of 1 unit/s is stride 1, and the foot holds");

    // Stride: 1.2 x faster than the feet: a lifted foot's offset along the travel grows 1.2 x.
    FootPlantingSettings lifted = s; lifted.plantHeight = -10.0f;   // never down: only the stride shows
    const auto bent = MakeLeg(50.0f);
    ModelPose b0; EvaluateModelPose(bent, InvalidModelIndex, 0, b0);
    SolveTwoBoneIK(bent, b0, 1, 2, tip, glm::vec3(0, 0.3f, 0.6f));   // the "animation": the foot ahead of the hip
    FootPlanter stride; stride.Setup(bent, {{1, 2}}, InvalidModelIndex);
    ModelPose b1 = b0;
    stride.Update(bent, b1, glm::mat4(1.0f), glm::vec3(0, 0, 1.2f), 1.0f, 1.0f, dt, lifted);
    const float before = FootOf(b0, tip).z - Pos(b0, 1).z, after = FootOf(b1, tip).z - Pos(b1, 1).z;
    Check(Near(stride.Stride(), 1.2) && std::abs(before) > 0.05f && Near(after, before * 1.2f, 1e-3), "feet: stride 1.2: the foot's reach along the travel is 1.2 x");
    for (int i = 0; i < 60; ++i) stride.Update(bent, b1 = b0, glm::mat4(1.0f), glm::vec3(0, 0, 6.0f), 4.0f, 1.0f, dt, lifted);   // 1.5 x: within maxSlide
    Check(Near(stride.Stride(), lifted.maxStride, 1e-4), "feet: the stride is held to maxStride");
    {   // a change in the feet's speed (a crossfade into another gait) eases the stride over about 0.08 s, not in one frame
        FootPlanter eased; eased.Setup(bent, {{1, 2}}, InvalidModelIndex);
        eased.Update(bent, b1 = b0, glm::mat4(1.0f), glm::vec3(0, 0, 1.2f), 1.0f, 1.0f, dt, lifted);
        eased.Update(bent, b1 = b0, glm::mat4(1.0f), glm::vec3(0, 0, 1.0f), 1.0f, 1.0f, dt, lifted);
        const float oneFrame = eased.Stride();
        for (int i = 0; i < 30; ++i) eased.Update(bent, b1 = b0, glm::mat4(1.0f), glm::vec3(0, 0, 1.0f), 1.0f, 1.0f, dt, lifted);
        Check(oneFrame < 1.2f - 0.01f && oneFrame > 1.1f && Near(eased.Stride(), 1.0, 1e-3), "feet: the stride eases to a new speed (" +
              std::to_string(oneFrame) + " a frame after 1.2 -> 1.0), and gets there");
    }

    // The pelvis sinks when a planted foot is out of reach, by at most maxPelvisDrop.
    ModelResource withPelvis = model;
    FootPlantingSettings sink = s; sink.maxPelvisDrop = 0.2f; sink.pelvisSeconds = 0.0f; sink.maxReach = 0.9f;
    FootPlanter pelvis; pelvis.Setup(withPelvis, {{1, 2}}, 1);
    ModelPose po = rest;
    pelvis.Update(withPelvis, po, glm::mat4(1.0f), glm::vec3(0), 0, 1, dt, sink);   // plants under the hip
    po = rest;   // the body has moved 0.3 on: the foot, still held, is further than the animation reaches
    pelvis.Update(withPelvis, po, glm::translate(glm::mat4(1.0f), glm::vec3(0, 0, 0.3f)), glm::vec3(0), 0, 1, dt, sink);
    Check(pelvis.Legs()[0].planted && pelvis.PelvisDrop() > 0.01f && pelvis.PelvisDrop() <= 0.2f + 1e-6f && Pos(po, 1).y < 2.0f - 0.01f,
          "feet: the pelvis sinks to keep a held foot in reach (at most 0.2)");
    FootPlantingSettings none = sink; none.maxPelvisDrop = 0.0f;
    po = rest; pelvis.Update(withPelvis, po, glm::translate(glm::mat4(1.0f), glm::vec3(0, 0, 0.3f)), glm::vec3(0), 0, 1, dt, none);
    Check(pelvis.PelvisDrop() == 0.0f && Near(Pos(po, 1).y, 2.0), "feet: maxPelvisDrop 0: the pelvis never moves");

    pelvis.Release();
    Check(!pelvis.Legs()[0].planted && pelvis.PelvisDrop() == 0.0f, "feet: Release lets every foot go");
    ModelPose broken = rest; broken.global.clear();
    Check(pelvis.Update(withPelvis, broken, glm::mat4(1.0f), glm::vec3(0), 0, 1, dt, s), "feet: an unevaluated pose is left alone");
    Check(pelvis.Update(withPelvis, po = rest, glm::mat4(0.0f), glm::vec3(0), 0, 1, dt, s), "feet: a singular placement is left alone");
}

// ------------------------------------------------------------------------------------------ weight (step 7e)
// A body made in code: Root, Pelvis at (0, 2, 0), and legs hanging from it as MakeLeg's (Upper turned to point down,
// Lower 1 below, a foot mesh 1 below that), each Upper at `places[k]` (x, z) from the pelvis: its foot rests there on
// the ground. Leg k is (2 + 3k, 3 + 3k).
static ModelResource MakeBody(const std::vector<glm::vec2>& places, float bend = 20.0f)
{
    ModelResource model;
    ModelNode root; root.name = "Root"; root.children = {1};
    ModelNode pelvis; pelvis.name = "Pelvis"; pelvis.parent = 0; pelvis.local.translation = {0, 2, 0};
    model.nodes = {root, pelvis};
    model.nodeOrder = {0, 1};
    for (size_t k = 0; k < places.size(); ++k) {
        const uint32_t u = uint32_t(model.nodes.size());
        ModelNode upper; upper.name = "Upper" + std::to_string(k); upper.parent = 1; upper.children = {u + 1};
        upper.local.translation = {places[k].x, 0, places[k].y};
        upper.local.rotation = glm::angleAxis(glm::radians(180.0f), glm::vec3(0, 0, 1)) * glm::angleAxis(glm::radians(-bend * 0.5f), glm::vec3(1, 0, 0));
        ModelNode lower; lower.name = "Lower" + std::to_string(k); lower.parent = u; lower.children = {u + 2};
        lower.local.translation = {0, 1, 0};
        lower.local.rotation = glm::angleAxis(glm::radians(bend), glm::vec3(1, 0, 0));
        ModelNode foot; foot.name = "Foot" + std::to_string(k); foot.parent = u + 1; foot.mesh = 0;
        model.nodes.push_back(upper); model.nodes.push_back(lower); model.nodes.push_back(foot);
        model.nodes[1].children.push_back(u);
        model.nodeOrder.insert(model.nodeOrder.end(), {u, u + 1, u + 2});
    }
    ModelMesh mesh; ModelPrimitive prim;
    for (float y : {0.0f, 0.5f, 1.0f}) { ModelVertex v; v.position = {0.05f, y, 0}; prim.vertices.push_back(v); }
    prim.indices = {0, 1, 2};
    mesh.primitives.push_back(prim); model.meshes.push_back(mesh);
    model.sceneRoots = {0};
    return model;
}
static std::vector<std::pair<uint32_t, uint32_t>> BodyLegs(size_t count)
{
    std::vector<std::pair<uint32_t, uint32_t>> legs;
    for (size_t k = 0; k < count; ++k) legs.push_back({uint32_t(2 + 3 * k), uint32_t(3 + 3 * k)});
    return legs;
}

static void TestFootWeight()
{
    const double dt = 1.0 / 60.0;
    const glm::vec3 tip(0, 1, 0);
    // ---- where each foot is on the body: labels, neighbours, FindLeg, FootWorld
    const auto biped = MakeBody({{0.4f, 0.0f}, {-0.4f, 0.0f}});
    const auto quad = MakeBody({{0.4f, 0.6f}, {0.4f, -0.6f}, {-0.4f, 0.6f}, {-0.4f, -0.6f}});
    FootPlanter two, four;
    Check(two.Setup(biped, BodyLegs(2), 1) && four.Setup(quad, BodyLegs(4), 1), "weight: the test bodies set up");
    Check(two.Legs()[0].label == "L" && two.Legs()[1].label == "R", "weight: two legs are L (model +X) and R");
    Check(two.Legs()[0].neighbours == 2u && two.Legs()[1].neighbours == 1u, "weight: two legs are each other's neighbours (one steps at a time)");
    Check(four.Legs()[0].label == "FL" && four.Legs()[1].label == "BL" && four.Legs()[2].label == "FR" && four.Legs()[3].label == "BR",
          "weight: four legs are FL BL FR BR (front = model +Z)");
    Check(four.Legs()[0].neighbours == ((1u << 1) | (1u << 2)) && four.Legs()[3].neighbours == ((1u << 1) | (1u << 2)) &&
          four.Legs()[1].neighbours == ((1u << 0) | (1u << 3)), "weight: four legs: neighbours are the same side or end, so FL and BR may step together");
    Check(four.FindLeg("BR") == 3 && four.FindLeg("L") == -1 && two.FindLeg("R") == 1, "weight: FindLeg by label");
    {
        ModelPose rest; EvaluateModelPose(quad, InvalidModelIndex, 0, rest);
        const glm::mat4 world = glm::translate(glm::mat4(1.0f), glm::vec3(3, 0, 1)) * glm::rotate(glm::mat4(1.0f), 0.7f, glm::vec3(0, 1, 0)) *
                                glm::scale(glm::mat4(1.0f), glm::vec3(0.5f));
        glm::vec3 at;
        Check(four.FootWorld(rest, world, 3, at) && NearV(at, glm::vec3(world * rest.global[12] * glm::vec4(tip, 1)), 1e-5) &&
              !four.FootWorld(rest, world, 4, at), "weight: FootWorld is the foot's tip in the world; no such leg: false");
    }

    // ---- the stance: low AND still on the ground. The body moves at 1 / s; the animation's foot, low (y 0.05 above the
    // foot's rest), first still reaches forward (moving +z in the model: 2 / s over the ground), then stands on the
    // ground (moving back at 0.8 / s: it slides a little, as clips do), then moves on: planted only while it stands,
    // let go the first frame it moves on, from where it was held.
    {
        const auto leg = MakeLeg();
        ModelPose rest; EvaluateModelPose(leg, InvalidModelIndex, 0, rest);
        const glm::vec3 restFoot = FootOf(rest, tip);
        FootPlanter f; f.Setup(leg, {{1, 2}}, InvalidModelIndex);
        FootPlantingSettings s; s.plantSeconds = 0.0f; s.releaseSeconds = 0.1f;
        float x = 0, z = -0.2f; int k = 0;
        bool plantedWhileReaching = false, plantedOnStance = false, letGoAtOnce = false, smooth = true;
        glm::vec3 lastDrawn(0), lastAnimated(0);
        for (; k < 60; ++k) {
            const int phase = k < 15 ? 0 : k < 35 ? 1 : 2;          // reach, stance (the clip's foot slides a little), moving on
            x += float(dt);
            z += float(dt) * (phase == 1 ? -0.8f : 1.0f);
            ModelPose p = rest; SolveTwoBoneIK(leg, p, 1, 2, tip, glm::vec3(restFoot.x, restFoot.y + 0.05f, z));
            const glm::mat4 world = glm::translate(glm::mat4(1.0f), glm::vec3(0, 0, x));
            const glm::vec3 animated = glm::vec3(world * glm::vec4(FootOf(p, tip), 1));
            f.Update(leg, p, world, glm::vec3(0, 0, 1), 1.0f, 1.0f, dt, s);
            const glm::vec3 drawn = glm::vec3(world * glm::vec4(FootOf(p, tip), 1));
            const bool planted = f.Legs()[0].planted;
            if (phase == 0 && k > 1 && planted) plantedWhileReaching = true;
            if (phase == 1 && k >= 17 && planted) plantedOnStance = true;
            if (k == 35) letGoAtOnce = !planted;
            // From one frame to the next the drawn foot moves as the animation's does, give or take the blend back (at most
            // its whole offset over releaseSeconds a frame): never a jump.
            if (k > 1) smooth = smooth && glm::length((drawn - lastDrawn) - (animated - lastAnimated)) < 0.012f;
            lastDrawn = drawn; lastAnimated = animated;
        }
        Check(!plantedWhileReaching, "weight: a low foot still reaching forward over the ground is not planted (a run's last frames before contact)");
        Check(plantedOnStance, "weight: ... it plants as it stands on the ground");
        Check(letGoAtOnce, "weight: ... and is let go the first frame it moves on, not when it rises past plantHeight");
        Check(smooth, "weight: ... the drawn foot never jumps: it moves on with the animation (and the body), blending back");
        Check(NearV(lastDrawn, lastAnimated, 1e-4), "weight: ... and is the animation's again after releaseSeconds");
    }

    // ---- held where it touched from the first frame: only its height eases onto the ground (plantSeconds)
    {
        const auto leg = MakeLeg();
        ModelPose rest; EvaluateModelPose(leg, InvalidModelIndex, 0, rest);
        Ground ground; ground.height = 0.2f;
        FootPlanter f; f.Setup(leg, {{1, 2}}, InvalidModelIndex);
        FootPlantingSettings s; s.plantSeconds = 0.1f;
        glm::vec3 first(0); bool held = true; float lastY = -1, heights = 0;
        for (int k = 0; k < 12; ++k) {
            ModelPose p = rest;
            f.Update(leg, p, glm::mat4(1.0f), glm::vec3(0), 0.0f, 1.0f, dt, s, &ProbeFlat, &ground);
            const glm::vec3 drawn = FootOf(p, tip);
            if (k == 0) first = drawn;
            held = held && Near(drawn.x, first.x, 1e-4) && Near(drawn.z, first.z, 1e-4) && drawn.y >= lastY - 1e-5f;
            lastY = drawn.y; heights = drawn.y;
        }
        Check(held && Near(heights, 0.2f + FootOf(rest, tip).y, 1e-3), "weight: a plant holds the foot where it touched from the first frame; its height eases onto the ground");
    }

    // ---- the body's speed, eased: physics moves it in 1/60 s steps (none, one or two a frame at other frame rates)
    {
        const auto stepped = [](double fps, double seconds, float speed, double stopAt, float& worst, float& atEnd) {
            glm::vec3 eased(0); float since = 0; double owed = 0, t = 0; worst = 0;
            for (int k = 0; t < seconds; ++k, t += 1.0 / fps) {
                owed += 1.0 / fps; int steps = 0;
                while (owed >= 1.0 / 60.0 - 1e-9) { owed -= 1.0 / 60.0; ++steps; }
                const float v = t < stopAt ? speed : 0.0f;
                eased = EaseFootVelocity(eased, since, glm::vec3(0, 0, v / 60.0f * float(steps)), 1.0 / fps);
                if (t >= 0.5 && t < stopAt) worst = std::max(worst, std::abs(eased.z - speed) / speed);
            }
            atEnd = eased.z;
        };
        float worst144, worst40, worst60, stopped, ignore;
        stepped(144, 1.5, 8, 99, worst144, ignore);
        stepped(40, 1.5, 8, 99, worst40, ignore);
        stepped(60, 1.5, 8, 99, worst60, ignore);
        stepped(144, 1.5, 8, 1.0, ignore, stopped);
        Check(worst144 < 0.05f && worst40 < 0.1f && worst60 < 1e-3f, "weight: the body's speed, from frames that move none, one or two physics steps, is eased to within 5 % at 144 fps (" +
              std::to_string(worst144) + "), 10 % at 40 (" + std::to_string(worst40) + "), exact at 60 (" + std::to_string(worst60) + ")");
        Check(std::abs(stopped) < 0.05f * 8, "weight: ... and back to standing within 0.5 s of stopping (" + std::to_string(stopped) + ")");
        float since = 0;
        Check(EaseFootVelocity(glm::vec3(1, 2, 3), since, glm::vec3(5), 0.0) == glm::vec3(1, 2, 3) &&
              EaseFootVelocity(glm::vec3(1), since, glm::vec3(std::nanf("")), 1.0 / 60) == glm::vec3(1), "weight: no time or a NaN: the eased speed stays");
        // ... so a stance at 144 fps with the body moving in steps: held, without letting go, sliding nothing.
        const auto leg = MakeLeg();
        ModelPose rest; EvaluateModelPose(leg, InvalidModelIndex, 0, rest);
        const glm::vec3 restFoot = FootOf(rest, tip);
        FootPlanter f; f.Setup(leg, {{1, 2}}, InvalidModelIndex);
        FootPlantingSettings s;
        const double step = 1.0 / 144.0;
        double body = 0, shown = 0, lastShown = 0, owed = 0; glm::vec3 v(0, 0, 1); float z = 0.2f, sinceMove = 0;   // already moving at 1 / s
        bool planted = false, letGo = false; glm::vec3 at(0); float slid = 0;
        for (int k = 0; k < 60; ++k) {
            body += step; z -= float(step);   // 1 / s forward; the clip's foot back at 1 / s
            owed += step; while (owed >= 1.0 / 60.0 - 1e-9) { owed -= 1.0 / 60.0; shown = body; }
            v = EaseFootVelocity(v, sinceMove, glm::vec3(0, 0, float(shown - lastShown)), step); lastShown = shown;
            ModelPose p = rest; SolveTwoBoneIK(leg, p, 1, 2, tip, glm::vec3(restFoot.x, restFoot.y, z));
            const glm::mat4 world = glm::translate(glm::mat4(1.0f), glm::vec3(0, 0, float(shown)));
            f.Update(leg, p, world, v, 1.0f, 1.0f, step, s);
            const glm::vec3 drawn = glm::vec3(world * glm::vec4(FootOf(p, tip), 1));
            if (f.Legs()[0].planted) { if (planted) slid = std::max(slid, glm::length(drawn - at)); else at = drawn; planted = true; }
            else if (planted) letGo = true;
        }
        Check(planted && !letGo && slid < 1e-3f, "weight: at 144 fps with the body moving in physics steps a stance is held throughout, sliding nothing (" + std::to_string(slid) + ")");
    }

    // ---- steps of their own: the body turns on the spot (the clip's feet standing)
    const auto turn = [&](const ModelResource& body, size_t legs, float degreesPerSecond, float seconds, const FootPlantingSettings& s,
                          float footSpeed, int& steps, int& landings, int& together, float& highest, float& furthest, bool& firstIsFurthest) {
        FootPlanter f; f.Setup(body, BodyLegs(legs), 1);
        ModelPose rest; EvaluateModelPose(body, InvalidModelIndex, 0, rest);
        steps = landings = together = 0; highest = 0; furthest = 0; firstIsFurthest = true;
        float yaw = 0; std::vector<bool> was(legs, false);
        const int frames = int(seconds / dt) + 90;
        for (int k = 0; k < frames; ++k) {
            if (k >= 10 && k < 10 + int(seconds / dt)) yaw += glm::radians(degreesPerSecond) * float(dt);
            const glm::mat4 world = glm::rotate(glm::mat4(1.0f), yaw, glm::vec3(0, 1, 0));
            ModelPose p = rest;
            std::vector<float> away(legs);
            for (size_t i = 0; i < legs; ++i) {
                const glm::vec3 posed = glm::vec3(world * rest.global[3 + 3 * i] * glm::vec4(tip, 1));
                const auto& L = f.Legs()[i];
                away[i] = L.planted ? glm::length(glm::vec2(L.plant.x - posed.x, L.plant.z - posed.z)) / L.length : 0.0f;
            }
            f.Update(body, p, world, glm::vec3(0), footSpeed, 1.0f, dt, s);
            for (size_t i = 0; i < legs; ++i) {
                const auto& L = f.Legs()[i];
                if (L.stepping && !was[i]) {
                    ++steps;
                    for (size_t j = 0; j < legs; ++j) if (j != i && !f.Legs()[j].stepping && away[j] > away[i] + 1e-4f && away[j] > s.stepDistance) firstIsFurthest = false;
                }
                if (L.stepped) ++landings;
                was[i] = L.stepping;
                const glm::vec3 drawn = glm::vec3(world * p.global[3 + 3 * i] * glm::vec4(tip, 1));
                if (L.stepping) highest = std::max(highest, drawn.y / L.length);
                const glm::vec3 posed = glm::vec3(world * rest.global[3 + 3 * i] * glm::vec4(tip, 1));
                if (k >= frames - 2) furthest = std::max(furthest, glm::length(glm::vec2(drawn.x - posed.x, drawn.z - posed.z)) / L.length);
            }
            for (size_t i = 0; i < legs; ++i) for (size_t j = i + 1; j < legs; ++j)
                if (f.Legs()[i].stepping && f.Legs()[j].stepping && (f.Legs()[i].neighbours & (1u << j))) ++together;
        }
    };
    FootPlantingSettings stepS; stepS.stepDistance = 0.15f; stepS.stepHeight = 0.1f; stepS.stepSeconds = 0.2f;
    int steps, landings, together; float highest, furthest; bool firstIsFurthest;
    turn(quad, 4, 120, 1.0f, stepS, 0.0f, steps, landings, together, highest, furthest, firstIsFurthest);
    Check(steps >= 4 && landings == steps, "weight: turning on the spot, the feet step (" + std::to_string(steps) + "), and every step lands");
    Check(together == 0, "weight: ... never two neighbours at once");
    Check(highest > 0.08f && highest < 0.12f, "weight: ... each lifting the foot about stepHeight (" + std::to_string(highest) + " leg lengths)");
    Check(firstIsFurthest, "weight: ... the foot furthest out first");
    Check(furthest <= 0.4f * stepS.stepDistance + 1e-3f, "weight: ... and a while after the turn stops, every foot is within 0.4 x stepDistance of the pose (the tidying step)");
    turn(biped, 2, 120, 1.0f, stepS, 0.0f, steps, landings, together, highest, furthest, firstIsFurthest);
    Check(steps >= 2 && landings == steps && together == 0, "weight: two legs step one at a time");
    {   // two neighbours both out of place (the body turned 40 degrees in a frame): the one further out steps first
        const auto uneven = MakeBody({{0.9f, 0.0f}, {-0.3f, 0.0f}});
        FootPlanter f; f.Setup(uneven, BodyLegs(2), 1);
        ModelPose rest; EvaluateModelPose(uneven, InvalidModelIndex, 0, rest);
        ModelPose p = rest;
        f.Update(uneven, p, glm::mat4(1.0f), glm::vec3(0), 0.0f, 1.0f, dt, stepS);
        p = rest;
        f.Update(uneven, p, glm::rotate(glm::mat4(1.0f), glm::radians(40.0f), glm::vec3(0, 1, 0)), glm::vec3(0), 0.0f, 1.0f, dt, stepS);
        Check(f.Legs()[0].stepping && !f.Legs()[1].stepping, "weight: two out of place at once: the foot further out steps first");
    }
    FootPlantingSettings noStep = stepS; noStep.stepDistance = 0.0f;
    turn(quad, 4, 120, 1.0f, noStep, 0.0f, steps, landings, together, highest, furthest, firstIsFurthest);
    Check(steps == 0 && landings == 0, "weight: stepDistance 0: no steps of its own (held, then let go out of reach, as before)");
    turn(quad, 4, 120, 1.0f, stepS, 1.0f, steps, landings, together, highest, furthest, firstIsFurthest);
    Check(steps == 0, "weight: no steps of its own while the clip's feet walk (footSpeed > 0)");

    // ---- the footfall spring
    {
        FootPlantingSettings s; s.settleDepth = 0.1f; s.settleSeconds = 0.1f; s.plantSeconds = 0.0f;
        ModelPose rest; EvaluateModelPose(biped, InvalidModelIndex, 0, rest);
        FootPlanter f; f.Setup(biped, BodyLegs(2), 1);
        float deepest = 0, when = 0, after = 1; bool pelvisFollows = true;
        for (int k = 0; k < 60; ++k) {
            ModelPose p = rest;
            f.Update(biped, p, glm::mat4(1.0f), glm::vec3(0), 0.0f, 1.0f, dt, s);   // both feet plant on the first frame
            if (f.Settle() > deepest) { deepest = f.Settle(); when = float(k + 1) * float(dt); }
            if (k == 47) after = f.Settle();
            pelvisFollows = pelvisFollows && Near(Pos(p, 1).y, 2.0f - f.Settle(), 1e-4);
        }
        Check(Near(deepest, 0.1, 0.005) && std::abs(when - 0.1f) <= float(dt) * 1.5f, "weight: a footfall dips the pelvis settleDepth, lowest settleSeconds after (" +
              std::to_string(deepest) + " at " + std::to_string(when) + " s); two feet landing together dip it once");
        {   // ... and so do two landing two frames apart (a trot's pair is never quite together)
            FootPlanter apart; apart.Setup(biped, BodyLegs(2), 1);
            float most = 0;
            for (int k = 0; k < 40; ++k) {
                ModelPose p = rest;
                if (k < 2) SolveTwoBoneIK(biped, p, 5, 6, tip, glm::vec3(-0.4f, 0.5f, 0.0f));   // the right foot comes down two frames late
                apart.Update(biped, p, glm::mat4(1.0f), glm::vec3(0), 0.0f, 1.0f, dt, s);
                most = std::max(most, apart.Settle());
            }
            Check(Near(most, 0.1, 0.01), "weight: two feet landing 2 frames apart dip it once (" + std::to_string(most) + ")");
        }
        Check(std::abs(after) < 0.005f, "weight: ... and it is back within 5 % of rest after 0.8 s (" + std::to_string(after) + ")");
        Check(pelvisFollows, "weight: ... the pelvis bone is down by just that");
        // Quick footfalls (a foot every 0.1 s): kept low, never sunk past the depth.
        FootPlanter q; q.Setup(biped, BodyLegs(2), 1);
        FootPlantingSettings lifted = s; float most = 0;
        for (int k = 0; k < 240; ++k) {
            ModelPose p = rest;
            if ((k / 3) % 2 == 1) SolveTwoBoneIK(biped, p, 2, 3, tip, glm::vec3(0.4f, 0.5f, 0.0f));   // the left foot lifts and lands every 0.1 s
            q.Update(biped, p, glm::mat4(1.0f), glm::vec3(0), 0.0f, 1.0f, dt, lifted);
            most = std::max(most, q.Settle());
        }
        Check(most > 0.08f && most <= 0.11f, "weight: quick footfalls keep the pelvis low without sinking it deeper (" + std::to_string(most) + ")");
        // A swinging foot keeps its animated place while the pelvis dips: the leg bends instead.
        FootPlanter w; w.Setup(biped, BodyLegs(2), 1);
        bool swingKept = true; float dippedWith = 0;
        for (int k = 0; k < 20; ++k) {
            ModelPose p = rest;
            SolveTwoBoneIK(biped, p, 5, 6, tip, glm::vec3(-0.4f, 0.6f, 0.2f));   // the right foot up in the air
            const glm::vec3 animatedRight = glm::vec3(p.global[6] * glm::vec4(tip, 1));
            w.Update(biped, p, glm::mat4(1.0f), glm::vec3(0), 0.0f, 1.0f, dt, s);
            dippedWith = std::max(dippedWith, w.Settle());
            swingKept = swingKept && !w.Legs()[1].planted && NearV(glm::vec3(p.global[6] * glm::vec4(tip, 1)), animatedRight, 1e-4);
        }
        Check(swingKept && dippedWith > 0.05f, "weight: a swinging foot keeps its animated place while the pelvis dips");
        // settleDepth 0: no dip at all; a long frame: no ringing.
        FootPlanter none; none.Setup(biped, BodyLegs(2), 1);
        FootPlantingSettings zero = s; zero.settleDepth = 0.0f; ModelPose p0 = rest;
        none.Update(biped, p0, glm::mat4(1.0f), glm::vec3(0), 0.0f, 1.0f, dt, zero);
        Check(none.Settle() == 0.0f && Pos(p0, 1).y == 2.0f, "weight: settleDepth 0: the pelvis never dips");
        FootPlanter longFrame; longFrame.Setup(biped, BodyLegs(2), 1);
        bool calm = true;
        for (int k = 0; k < 8; ++k) { ModelPose p = rest; longFrame.Update(biped, p, glm::mat4(1.0f), glm::vec3(0), 0.0f, 1.0f, 0.25, s);
                                      calm = calm && std::isfinite(longFrame.Settle()) && std::abs(longFrame.Settle()) <= 0.11f; }
        Check(calm, "weight: quarter-second frames: the spring stays finite and within its depth");
        f.Release();
        Check(f.Settle() == 0.0f && !f.Legs()[0].planted && !f.Legs()[0].stepping, "weight: Release lets the pelvis and every foot go");
    }
}

// ------------------------------------------------------------------------------------------ the project's files
// Every controller in the project loads, and written back says the same as before (as JSON, the
// Editor's own "editor" block left aside): nothing in step 1 changes an existing controller.
// ------------------------------------------------------------------------------------------ events on clips (step 3)
static AnimationEventLibrary EventsFromText(const std::string& text, bool& ok, std::string& error)
{
    auto r = DecodeAnimationEvents({reinterpret_cast<const unsigned char*>(text.data()), text.size()});
    ok = r.ok; error = r.error;
    return r.library;
}
static AnimationClipEvent Ev(const std::string& name, float time, float duration = 0.0f, const std::string& text = "")
{
    AnimationClipEvent e; e.name = name; e.time = time; e.duration = duration; e.text = text; return e;
}
// "Hit" / "Hit+" (began) / "Hit-" (ended), as a list, for comparing.
static std::string Said(const std::vector<FiredClipEvent>& fired)
{
    std::string out;
    for (const auto& f : fired)
    {
        if (!out.empty()) out += " ";
        out += f.event.name + (f.kind == AnimationEventKind::Began ? "+" : f.kind == AnimationEventKind::Ended ? "-" : "");
    }
    return out;
}
static std::shared_ptr<const ClipEventTable> Table(std::vector<std::vector<AnimationClipEvent>> byClip)
{
    auto t = std::make_shared<ClipEventTable>(); t->byClip = std::move(byClip); return t;
}
static ClipEventSpan SpanOf(uint64_t serial, double from, double to, bool loop = true, bool reverse = false, bool fresh = false,
                            uint32_t clip = 0, float duration = 1.0f)
{
    ClipEventSpan s; s.serial = serial; s.clip = clip; s.duration = duration; s.from = from; s.to = to;
    s.loop = loop; s.reverse = reverse; s.fresh = fresh; return s;
}

static void TestEventFile()
{
    bool ok; std::string error;
    const std::string text = R"({"version": 1, "model": "Legs", "clips": {
        "Walk": [{"name": "Footstep", "time": 0.5, "text": "R", "auto": "feet"},
                 {"name": "Footstep", "time": 0.0, "text": "L", "auto": "feet"}],
        "Attack": [{"name": "Active", "time": 0.2, "duration": 0.15, "number": 2.5, "asset": 18446744073709551615}]}})";
    const auto library = EventsFromText(text, ok, error);
    Check(ok, "event file: reads: " + error);
    Check(library.model == "Legs" && library.clips.size() == 2 && library.clips[0].first == "Attack" && library.clips[1].first == "Walk",
          "event file: the clips, in name order");
    const auto* walk = library.Find("Walk");
    Check(walk && walk->size() == 2 && (*walk)[0].text == "L" && (*walk)[0].time == 0.0f && (*walk)[1].text == "R" && (*walk)[0].autoSource == "feet",
          "event file: each clip's events in time order, with their text and tool");
    const auto* attack = library.Find("Attack");
    Check(attack && (*attack)[0].IsWindow() && Near((*attack)[0].duration, 0.15) && Near((*attack)[0].number, 2.5) &&
          (*attack)[0].asset == 18446744073709551615ull && !(*walk)[0].IsWindow(), "event file: a window with its number and a 64-bit asset id");
    Check(!library.Find("Jog") && library.EventCount() == 3, "event file: Find, EventCount");
    const auto written = EncodeAnimationEvents(library);
    const auto back = EventsFromText(written, ok, error);
    Check(ok && SameAnimationEvents(back, library), "event file: survives a save and load");
    Check(written.find("\"duration\"") != std::string::npos && written.find("\"number\"") != std::string::npos &&
          std::count(written.begin(), written.end(), '\n') > 5, "event file: written readably, optional keys only when set");
    Check(EncodeAnimationEvents(back) == written, "event file: writing is stable");

    const auto refused = [&](const std::string& t, const std::string& why) {
        EventsFromText(t, ok, error);
        Check(!ok && !error.empty(), "event file: refused: " + why);
    };
    refused(R"({"version": 2, "clips": {}})", "another version");
    refused(R"({"version": 1})", "no clips");
    refused(R"({"version": 1, "clips": {"A": [{"name": "", "time": 0}]}})", "an empty name");
    refused(R"({"version": 1, "clips": {"A": [{"name": "Hit", "time": -0.1}]}})", "a negative time");
    refused(R"({"version": 1, "clips": {"A": [{"name": "Hit", "time": 0.1, "duration": -1}]}})", "a negative duration");
    refused(R"({"version": 1, "clips": {"A": [{"name": "Hit"}]}})", "no time");
    refused(R"({"version": 1, "clips": {"A": [{"name": "Hit", "time": 0, "asset": -3}]}})", "a negative asset id");
    refused(R"({"version": 1, "clips": {"A": [], "A": []}})", "a clip listed twice");
    refused(R"({"version": 1, "clips": {"A": [{"name": ")" + std::string(65, 'x') + R"(", "time": 0}]}})", "a name over 64 characters");
    refused(R"({"version": 1, "clips": {"A": [{"name": "Hit", "time": 1e999}]}})", "a number too big");
    refused(R"({"version": 1, "clips": {"A": {"name": "Hit"}}})", "events not in a list");
    refused("{\"version\": 1, \"clips\": ", "broken JSON");
    std::string big = "{\"version\": 1, \"clips\": {\"A\": [";
    for (int i = 0; i < 1025; ++i) big += std::string(i ? "," : "") + "{\"name\": \"E\", \"time\": 0}";
    refused(big + "]}}", "more than 1024 events in a clip");
    std::vector<unsigned char> huge(MaxAnimationEventBytes + 1, ' ');
    Check(!DecodeAnimationEvents(huge).ok, "event file: refused: over 1 MiB");

    // The table: by clip number, by name; clips the model does not have, and events past the end, are said.
    const auto model = MakeModel({"Idle", "Walk", "Attack"}, 1.0f);
    AnimationEventLibrary l;
    l.clips = {{"Walk", {Ev("Footstep", 0.0f), Ev("Footstep", 0.5f)}}, {"Jump", {Ev("Land", 0.1f)}}, {"Attack", {Ev("Hit", 1.5f)}}};
    std::vector<std::string> warnings;
    const auto table = BuildClipEventTable(model, l, &warnings);
    Check(table && table->byClip.size() == 3 && table->byClip[0].empty() && table->byClip[1].size() == 2 && table->byClip[2].size() == 1 && !table->Empty(),
          "event table: each clip's events at its number, found by name");
    Check(warnings.size() == 2 && warnings[0].find("'Jump'") != std::string::npos && warnings[1].find("past the clip's end") != std::string::npos,
          "event table: a clip the model lacks and an event past the end are said");
    Check(BuildClipEventTable(model, AnimationEventLibrary{})->Empty(), "event table: no events: empty");
}

static void TestEventCursor()
{
    ClipEventCursor c;
    c.Start(0.25, 1);
    Check(c.serial != 0 && c.pending && c.fresh && Near(c.position, 0.25) && c.direction == 1, "cursor: starts where asked, pending");
    const uint64_t first = c.serial;
    Check(Near(c.Move(0.5, 1, true), 0.25) && Near(c.position, 0.75), "cursor: moves on");
    Check(Near(c.Move(-1.0, 1, true), 0.75) && Near(c.position, 0.75), "cursor: a negative step does not move it");
    Check(Near(c.Move(0.125, -1, true), 0.25) && Near(c.position, 0.375) && c.direction == -1,
          "cursor: turning round on a loop: the same place counted from the other end (0.75 -> 0.25), then on");
    c.position = 2.75;
    Check(Near(c.Move(0.0, 1, true), 2.25) && c.direction == 1, "cursor: turning round keeps the cycle count (2.75 -> 2.25)");
    Check(Near(c.Move(0.0, 0, true), 2.25) && c.direction == 1, "cursor: direction 0 keeps the way it was going");
    c.Start(0.0, -1);
    Check(c.serial != first && c.direction == -1, "cursor: a new start is a new playing");
    c.position = 0.3;
    Check(Near(c.Move(0.2, 1, false), 0.7) && Near(c.position, 0.9), "cursor: turning round on a clip that does not loop: 0.3 -> 0.7");
    c.Start(7.0, 0);
    Check(Near(c.position, 1.0) && c.direction == 1, "cursor: a start is held to 0..1; direction 0 starts forwards");
}

static void TestEventTracker()
{
    AnimationEventTracker t; std::vector<FiredClipEvent> fired;
    const auto marks = Table({{Ev("A", 0.0f), Ev("B", 0.25f), Ev("C", 0.5f), Ev("D", 0.75f)}});
    auto span = SpanOf(1, 0.0, 0.5);
    t.Track(marks, &span, fired);
    Check(Said(fired) == "B C", "tracker: what the clock passed, in order; not what it started on");
    fired.clear(); span = SpanOf(2, 0.0, 0.5, true, false, true);
    t.Track(marks, &span, fired);
    Check(Said(fired) == "A B C", "tracker: a playing's first update also fires what is exactly where it starts");
    fired.clear(); span = SpanOf(2, 0.5, 1.25);
    t.Track(marks, &span, fired);
    Check(Said(fired) == "D A B" && fired[0].serial == 2, "tracker: around the loop: D, then the next cycle's A (the end is the next start) and B");
    fired.clear(); span = SpanOf(2, 1.25, 1.25);
    t.Track(marks, &span, fired);
    Check(fired.empty(), "tracker: a clock that did not move fires nothing (speed 0, a hit stop)");
    fired.clear(); span = SpanOf(2, 1.25, 21.25);
    t.Track(marks, &span, fired);
    Check(fired.size() == 16, "tracker: a very long update fires at most four cycles' events");
    // Exact steps landing on the events: each fires once.
    {
        AnimationEventTracker e; std::vector<FiredClipEvent> out;
        double at = 0.0;
        for (int i = 0; i < 40; ++i) { auto s = SpanOf(9, at, at + 0.125, true, false, i == 0); e.Track(marks, &s, out); at += 0.125; }
        Check(out.size() == 21 && Said(out).rfind("A B C D A", 0) == 0, "tracker: steps landing exactly on events fire each once (0 to 5 cycles: 21)");
    }
    // A clip that does not loop: the end fires once.
    {
        AnimationEventTracker e; std::vector<FiredClipEvent> out;
        const auto ends = Table({{Ev("Start", 0.0f), Ev("End", 1.0f), Ev("Late", 3.0f)}});
        auto s = SpanOf(3, 0.0, 0.9, false, false, true); e.Track(ends, &s, out);
        s = SpanOf(3, 0.9, 1.0, false); e.Track(ends, &s, out);
        s = SpanOf(3, 1.0, 1.0, false); e.Track(ends, &s, out);
        Check(Said(out) == "Start End Late", "tracker: no loop: its end fires once (an event past the end fires there); held at the end, nothing more");
    }
    // Backwards: from the clip's end towards its start.
    {
        AnimationEventTracker e; std::vector<FiredClipEvent> out;
        auto s = SpanOf(4, 0.0, 0.3, true, true); e.Track(marks, &s, out);
        Check(Said(out) == "D", "tracker: backwards: 0.3 of the way back from the end passes D (0.75 s), not B");
        out.clear(); s = SpanOf(4, 0.3, 1.0, true, true); e.Track(marks, &s, out);
        Check(Said(out) == "C B A", "tracker: backwards: C, B, then A at the start");
    }
    // Windows.
    {
        AnimationEventTracker e; std::vector<FiredClipEvent> out;
        // W is 0.25 to 0.5 s of a 1 s clip, M at 0.375 s (numbers a float holds exactly).
        const auto windows = Table({{Ev("W", 0.25f, 0.25f), Ev("M", 0.375f)}});
        auto s = SpanOf(5, 0.0, 0.375, true, false, true); e.Track(windows, &s, out);
        Check(Said(out) == "W+ M" && e.OpenWindows() == 1 && out[0].kind == AnimationEventKind::Began, "tracker: a window begins as the clock enters it");
        out.clear(); s = SpanOf(5, 0.375, 0.625); e.Track(windows, &s, out);
        Check(Said(out) == "W-" && e.OpenWindows() == 0 && out[0].kind == AnimationEventKind::Ended, "tracker: and ends as it leaves");
        out.clear(); s = SpanOf(5, 0.625, 1.75); e.Track(windows, &s, out);
        Check(Said(out) == "W+ M W-", "tracker: a long update passes a whole window: began, then ended");
        out.clear(); s = SpanOf(5, 1.75, 2.3125); e.Track(windows, &s, out);
        Check(Said(out) == "W+" && e.OpenWindows() == 1, "tracker: the next cycle enters it again");
        out.clear(); s = SpanOf(6, 0.0, 0.125, true, false, true); e.Track(windows, &s, out);
        Check(Said(out) == "W-" && out[0].serial == 5, "tracker: a new playing ends the windows of the old one first");
        out.clear(); s = SpanOf(7, 0.375, 0.4375, true, false, true); e.Track(windows, &s, out);
        Check(Said(out) == "M W+", "tracker: a playing that starts inside a window opens it (after what is at its start)");
        out.clear(); s = SpanOf(7, 0.4375, 0.4375, true, false, false, 1); e.Track(windows, &s, out);
        Check(Said(out) == "W-", "tracker: a window ends when its clip stops being the source (another clip of the same playing)");
        out.clear(); s = SpanOf(8, 0.375, 0.375, true, false, false); e.Track(windows, &s, out);
        out.clear(); e.Track(Table({{Ev("W", 0.25f, 0.25f)}}), &s, out);
        Check(Said(out) == "W- W+", "tracker: a reloaded table ends what was open, then opens it again from the new one");
        out.clear(); e.Track(windows, nullptr, out);
        Check(Said(out) == "W-" && e.OpenWindows() == 0, "tracker: nothing on screen: open windows end");
        s = SpanOf(8, 0.375, 0.375, true); e.Track(windows, &s, out); out.clear();
        e.EndAll(out);
        Check(Said(out) == "W-", "tracker: EndAll");
        e.Track(windows, &s, out); out.clear();
        e.Clear();
        Check(e.OpenWindows() == 0 && out.empty(), "tracker: Clear forgets without Ended");
        // A loop's window to the end of the cycle, and one from its start: the first ends before the second begins.
        AnimationEventTracker f; out.clear();
        const auto wrap = Table({{Ev("Head", 0.0f, 0.2f), Ev("Tail", 0.8f, 0.2f)}});
        s = SpanOf(10, 0.7, 0.9); f.Track(wrap, &s, out);
        out.clear(); s = SpanOf(10, 0.9, 1.1); f.Track(wrap, &s, out);
        Check(Said(out) == "Tail- Head+", "tracker: at a loop's end, a window ending there ends before one beginning there");
        // Backwards, a window's Began is at its end.
        AnimationEventTracker g; out.clear();
        s = SpanOf(11, 0.0, 0.625, true, true); g.Track(windows, &s, out);
        Check(Said(out) == "W+ M", "tracker: backwards, a window begins at its end time (0.5 s), then M (0.375 s)");
        out.clear(); s = SpanOf(11, 0.625, 0.875, true, true); g.Track(windows, &s, out);
        Check(Said(out) == "W-", "tracker: and ends at its start time (0.25 s)");
        // Not a loop: windows end at the clip's end at the latest.
        AnimationEventTracker h; out.clear();
        const auto last = Table({{Ev("Tail", 0.8f, 0.5f), Ev("AtEnd", 1.0f, 0.3f)}});
        s = SpanOf(12, 0.0, 0.9, false, false, true); h.Track(last, &s, out);
        out.clear(); s = SpanOf(12, 0.9, 1.0, false); h.Track(last, &s, out);
        Check(Said(out) == "Tail- AtEnd+ AtEnd-", "tracker: no loop: a window ends at the clip's end; one that starts there begins and ends at once");
    }
}

// The animator's spans through a tracker: what fired, with the time of the update that fired it.
struct EventRun
{
    AnimatorInstance a; AnimationEventTracker t; ModelPose pose;
    std::shared_ptr<const ClipEventTable> table;
    std::vector<FiredClipEvent> fired; std::vector<double> when;
    double clock = 0.0;
    void Step(double dt, float speed = 1.0f, bool advance = true)
    {
        a.Update(dt, speed, advance, pose);
        clock += advance ? dt : 0.0;
        for (const auto& s : a.EventSpans())
        {
            const size_t before = fired.size();
            t.Track(table, &s, fired);
            when.resize(fired.size(), clock);
            (void)before;
        }
    }
    std::string Said() const { return ::Said(fired); }
};

static void TestAnimatorEvents()
{
    // Walk (1 s): Footstep L at 0, R at 0.5. Attack (0.5 s, not looping): Start at 0, Active 0.125..0.375, Hit at 0.25.
    // Run (1 s): L at 0.25, R at 0.75, Flight 0.3125..0.5. (Times a float holds exactly.)
    const auto model = MakeModel({"Walk", "Attack", "Run"}, 1.0f);
    auto clips = MakeModel({"Walk", "Attack", "Run"}, 1.0f);
    clips.animations[1].duration = 0.5f; clips.animations[1].endTime = 0.5f;
    AnimationEventLibrary l;
    l.clips = {{"Walk", {Ev("Footstep", 0.0f, 0, "L"), Ev("Footstep", 0.5f, 0, "R")}},
               {"Attack", {Ev("Start", 0.0f), Ev("Active", 0.125f, 0.25f), Ev("Hit", 0.25f)}},
               {"Run", {Ev("Footstep", 0.25f, 0, "L"), Ev("Footstep", 0.75f, 0, "R"), Ev("Flight", 0.3125f, 0.1875f)}}};
    const auto table = BuildClipEventTable(clips, l);
    AnimatorController c;
    c.parameters = {Param("Attack", AnimatorParameterType::Trigger), Param("Run", AnimatorParameterType::Bool)};
    c.states = {State("Walk", 0), State("Attack", 1, "", 1, false), State("Run", 2)};
    AnimatorTransition attack = Go(InvalidModelIndex, 1, 0, 0.1f, true);
    AnimatorTransition back = Go(1, 0, InvalidModelIndex, 0.1f); back.hasExitTime = true; back.exitTime = 1.0f;
    AnimatorTransition run = Go(0, 2, InvalidModelIndex, 0.2f); { AnimatorCondition on; on.parameter = 1; on.mode = AnimatorConditionMode::If; run.conditions = {on}; }
    run.keepPhase = true;
    c.transitions = {attack, back, run};

    // Steps of the walk, at several frame rates: the same events at the same times.
    std::vector<std::string> said;
    for (double fps : {30.0, 60.0, 144.0, 7.0})
    {
        EventRun r; r.table = table; r.a.Reset(c, clips);
        const int frames = int(std::lround(2.2 * fps));
        for (int i = 0; i < frames; ++i) r.Step(1.0 / fps);
        said.push_back(r.Said());
        bool onTime = r.fired.size() == 5;
        for (size_t i = 0; i < r.fired.size() && onTime; ++i)
            onTime = r.when[i] >= 0.5 * double(i) - 1e-9 && r.when[i] < 0.5 * double(i) + 1.0 / fps + 1e-9;
        Check(onTime, "animator events: at " + std::to_string(int(fps)) + " fps each footstep fires in the update that reaches it");
    }
    Check(said[0] == "Footstep Footstep Footstep Footstep Footstep" && said[1] == said[0] && said[2] == said[0] && said[3] == said[0],
          "animator events: frame rate does not change what fires (L at 0, R at 0.5, ... over 2.2 s)");
    {
        EventRun r; r.table = table; r.a.Reset(c, clips);
        r.Step(0.25);
        Check(r.fired.size() == 1 && r.fired[0].event.text == "L" && r.fired[0].state == 0 && r.fired[0].clip == 0 &&
              r.fired[0].clipName == "Walk" && r.fired[0].stateName == "Walk",
              "animator events: the entry state's event at its start fires on the first update, with its state and clip (number and name)");
        r.Step(1.0, 0.0f);
        r.Step(1.0, 1.0f, false);
        Check(r.fired.size() == 1, "animator events: speed 0 and a paused update fire nothing");
        r.Step(0.25, 1.0f);
        Check(r.fired.size() == 2 && r.fired[1].event.text == "R", "animator events: then carry on from where they stood");
        r.Step(0.5, -1.0f);
        Check(r.fired.size() == 3 && r.fired[2].event.text == "L",
              "animator events: played backwards from R, the clip turns round there (R not again) and reaches L at its start");
    }
    // Backwards: a clip turned round mid-cycle passes again, the other way, what it had just passed.
    {
        AnimationEventLibrary marked;
        marked.clips = {{"Walk", {Ev("Footstep", 0.0f, 0, "L"), Ev("Mark", 0.25f), Ev("Footstep", 0.5f, 0, "R")}}};
        EventRun r; r.table = BuildClipEventTable(clips, marked); r.a.Reset(c, clips);
        r.Step(0.375);
        Check(r.Said() == "Footstep Mark", "animator events: forwards to 0.375 s: L, Mark");
        r.Step(0.25, -1.0f);
        Check(r.Said() == "Footstep Mark Mark", "animator events: then backwards to 0.125 s: Mark again, not R");
        r.Step(0.25, -1.0f);
        Check(r.Said() == "Footstep Mark Mark Footstep" && r.fired[3].event.text == "L", "animator events: and back past 0 s: L");
        AnimatorController reverse = c; reverse.states[0].speed = -1.0f;
        EventRun b; b.table = r.table; b.a.Reset(reverse, clips);
        b.Step(0.875);
        Check(b.Said() == "Footstep Footstep Mark" && b.fired[1].event.text == "R",
              "animator events: a state with speed -1 plays from the end: L (its end is 0 s on a loop), R at 0.5 s, then Mark at 0.25 s");
        AnimatorController attackBack = c; attackBack.entryState = 1; attackBack.states[1].speed = -1.0f;
        EventRun d; d.table = table; d.a.Reset(attackBack, clips);
        d.Step(0.125); d.Step(0.125); d.Step(0.25);
        Check(d.Said() == "Active+ Hit Active- Start Footstep",
              "animator events: an attack (no loop) played backwards from its entry: its window, Hit, Start at its end, then the walk it exits to");
        AnimatorController cutBack = c; cutBack.states[1].speed = -1.0f;
        EventRun e; e.table = table; e.a.Reset(cutBack, clips);
        e.Step(0.125);
        e.a.CrossFade(1, 0.0f);
        e.Step(0.125); e.Step(0.125); e.Step(0.25);
        Check(e.Said() == "Footstep Active+ Hit Active- Start Footstep",
              "animator events: the same attack started by Play (a cut, no fade): the same events, backwards");
        EventRun g; g.table = table; g.a.Reset(cutBack, clips);
        g.Step(0.125);
        g.a.CrossFade(1, 0.1f);
        g.Step(0.125); g.Step(0.125); g.Step(0.25);
        Check(g.Said() == "Footstep Active+ Hit Active- Start Footstep",
              "animator events: and by a crossfade: the same events, backwards");
    }
    // An attack from a walk: the walk stops firing when the fade begins; the attack fires from its start,
    // fade or not; its window ends with it, and the walk is back at its start after the exit.
    {
        EventRun r; r.table = table; r.a.Reset(c, clips);
        r.Step(0.25);
        r.a.SetTrigger("Attack");
        r.Step(0.0625);
        Check(r.Said() == "Footstep Start", "animator events: an attack starts with a 0.1 s fade: its frame-0 Start fires at once");
        Check(r.fired.size() == 2 && r.fired[1].state == 1 && r.fired[1].serial != r.fired[0].serial, "animator events: as a new playing of the Attack state");
        r.Step(0.25);   // the walk would pass R at 0.5 here; it is fading out
        Check(r.Said() == "Footstep Start Active+ Hit", "animator events: the walk being faded out fires nothing; the attack's Active and Hit do");
        r.Step(0.125);
        Check(r.Said() == "Footstep Start Active+ Hit Active-" && r.fired[4].clipName == "Attack" && r.fired[4].stateName == "Attack",
              "animator events: the window ends as the attack's clock leaves it (its Ended names its clip and state)");
        r.Step(0.125);
        Check(r.a.NextState() == 0 && r.Said() == "Footstep Start Active+ Hit Active- Footstep",
              "animator events: at the attack's end it fades back to the walk, which starts at its L");
    }
    // Interrupted inside its window: the window ends at once.
    {
        EventRun r; r.table = table; r.a.Reset(c, clips);
        r.a.SetTrigger("Attack"); r.Step(0.0625);
        r.Step(0.125);
        Check(r.Said() == "Footstep Start Active+", "animator events: inside the attack's window");
        r.a.CrossFade(0, 0.2f, 0.5f);
        r.Step(0.01);
        Check(r.Said() == "Footstep Start Active+ Active- Footstep", "animator events: Play elsewhere: the window ends, then the new state's start (R at 0.5) fires");
    }
    // Play while paused: nothing until it moves again, then the new state's start.
    {
        EventRun r; r.table = table; r.a.Reset(c, clips);
        r.Step(0.1);
        r.a.CrossFade(1, 0.0f); r.Step(0.1, 1.0f, false);
        Check(r.Said() == "Footstep", "animator events: Play while paused fires nothing yet");
        r.Step(0.05);
        Check(r.Said() == "Footstep Start", "animator events: its start fires when it moves again");
    }
    // A switch that keeps the cycle's place does not fire again what is exactly at its starting place.
    {
        EventRun r; r.table = table; r.a.Reset(c, clips);
        r.Step(0.25);
        r.a.SetBool("Run", true); r.Step(0.0);
        Check(r.Said() == "Footstep" && r.a.NextState() == 2,
              "animator events: walk -> run keeping the place (0.25): the run's L, exactly at the place it carries on from, does not fire");
        r.Step(0.0625);
        Check(r.Said() == "Footstep Flight+" && r.fired[1].clip == 2, "animator events: then the run's own events, from there");
    }
    {
        // The walk passes its R exactly at 0.5 and switches there: the run (R at 0.75) does not fire anything at 0.5.
        AnimationEventLibrary same;
        same.clips = {{"Walk", {Ev("Footstep", 0.5f, 0, "R")}}, {"Run", {Ev("Footstep", 0.5f, 0, "R")}}};
        EventRun r; r.table = BuildClipEventTable(clips, same); r.a.Reset(c, clips);
        r.Step(0.5);
        r.a.SetBool("Run", true); r.Step(0.0);
        r.Step(0.1);
        Check(r.Said() == "Footstep" && r.a.NextState() == 2, "animator events: a kept place exactly on a step: that step fires once, not twice");
    }
    // Blend trees: the heaviest motion's events.
    {
        AnimatorController t;
        t.parameters = {Param("Speed", AnimatorParameterType::Float)};
        AnimatorState move = State("Move", 0, "Walk");
        move.blend.type = AnimatorBlendType::Simple1D; move.blend.parameterX = 0;
        move.blend.motions = {Motion(0, "Walk", 0), Motion(2, "Run", 1)};
        t.states = {move};
        EventRun r; r.table = table; r.a.Reset(t, clips);
        r.a.SetFloat("Speed", 0.4f); r.Step(0.4);
        Check(r.Said() == "Footstep" && r.fired[0].clip == 0, "animator events: a tree fires its heaviest motion's events (the walk's L at 0)");
        r.a.SetFloat("Speed", 0.6f); r.Step(0.05);
        Check(r.Said() == "Footstep Flight+" && r.fired[1].clip == 2, "animator events: when the run becomes the heaviest, its window it is inside opens");
        r.a.SetFloat("Speed", 0.4f); r.Step(0.0);
        Check(r.Said() == "Footstep Flight+ Flight-", "animator events: and ends when the walk is heaviest again");
    }
    // Reverse motions in a tree: a motion with speed -1 runs its clip backwards.
    {
        AnimatorController t;
        t.parameters = {Param("Speed", AnimatorParameterType::Float)};
        AnimatorState reversed = State("Back", 0, "Walk");
        reversed.blend.type = AnimatorBlendType::Simple1D; reversed.blend.parameterX = 0;
        reversed.blend.motions = {Motion(0, "Walk", 0, -1.0f), Motion(2, "Run", 1)};
        t.states = {reversed};
        AnimationEventLibrary marked;
        marked.clips = {{"Walk", {Ev("Footstep", 0.0f, 0, "L"), Ev("Mark", 0.25f), Ev("Footstep", 0.5f, 0, "R")}}};
        EventRun r; r.table = BuildClipEventTable(clips, marked); r.a.Reset(t, clips);
        r.Step(0.125);
        Check(r.Said() == "Footstep" && r.fired[0].event.text == "L", "animator events: a backwards motion starts at its clip's end, which on a loop is L's 0 s");
        r.Step(0.5);
        Check(r.Said() == "Footstep Footstep" && r.fired[1].event.text == "R", "animator events: backwards, R (0.5 s) comes half way, before Mark (0.25 s)");
        r.Step(0.25);
        Check(r.Said() == "Footstep Footstep Mark", "animator events: then Mark, three quarters of the way back");
    }
}

// Random controllers and events: windows always pair up, nothing fires that the clip does not have.
static void TestEventsRandom()
{
    uint32_t seed = 7;
    const auto rnd = [&]() { seed = seed * 1664525u + 1013904223u; return seed >> 8; };
    const auto F = [&](float a, float b) { return a + (b - a) * float(rnd() % 100000) / 100000.0f; };
    const auto U = [&](int a, int b) { return a + int(rnd() % uint32_t(b - a + 1)); };
    int windowsOk = 0, runs = 0; bool valid = true;
    size_t moments = 0, began = 0;
    for (int run = 0; run < 400; ++run)
    {
        std::vector<std::string> names; const int clips = U(1, 4);
        for (int i = 0; i < clips; ++i) names.push_back("C" + std::to_string(i));
        auto model = MakeModel(names, 1.0f);
        for (auto& a : model.animations) { a.duration = F(0.05f, 1.5f); a.endTime = a.duration; }
        AnimationEventLibrary l;
        for (int i = 0; i < clips; ++i)
        {
            std::vector<AnimationClipEvent> list;
            for (int k = U(0, 4); k > 0; --k)
            {
                const float d = model.animations[i].duration;
                list.push_back(Ev("E" + std::to_string(k), F(0, d * 1.1f), U(0, 1) ? F(0, d * 0.6f) : 0.0f));
            }
            l.clips.push_back({names[i], list});
        }
        const auto table = BuildClipEventTable(model, l);
        AnimatorController c;
        c.parameters = {Param("T", AnimatorParameterType::Trigger), Param("S", AnimatorParameterType::Float)};
        const int states = U(1, 4);
        for (int s = 0; s < states; ++s)
        {
            AnimatorState st = State("S" + std::to_string(s), uint32_t(U(0, clips - 1)), "", U(0, 5) ? F(-2, 2) : 0.0f, U(0, 1) != 0);
            if (clips > 1 && U(0, 3) == 0)
            {
                st.blend.type = AnimatorBlendType::Simple1D; st.blend.parameterX = 1;
                st.blend.motions = {Motion(0, "", 0, U(0, 1) ? 1.0f : -1.0f), Motion(1, "", 1)};
            }
            c.states.push_back(st);
        }
        for (int k = U(0, 6); k > 0; --k)
        {
            AnimatorTransition tr = Go(U(0, 3) ? uint32_t(U(0, states - 1)) : InvalidModelIndex, uint32_t(U(0, states - 1)), U(0, 1) ? 0u : InvalidModelIndex,
                                       U(0, 2) ? F(0, 0.4f) : 0.0f, U(0, 1) != 0);
            tr.hasExitTime = U(0, 1) != 0; tr.exitTime = F(0, 2); tr.keepPhase = U(0, 2) == 0; tr.canTransitionToSelf = true;
            c.transitions.push_back(tr);
        }
        EventRun r; r.table = table;
        if (!r.a.Reset(c, model)) continue;
        ++runs;
        for (int f = 0; f < 300; ++f)
        {
            if (U(0, 9) == 0) r.a.SetTrigger("T");
            if (U(0, 6) == 0) r.a.SetFloat("S", F(-0.5f, 1.5f));
            if (U(0, 25) == 0) r.a.CrossFade(uint32_t(U(0, states - 1)), U(0, 1) ? F(0, 0.3f) : 0.0f, F(0, 1));
            r.Step(U(0, 30) ? F(0.0f, 0.12f) : F(0.5f, 9.0f), U(0, 12) ? F(-1.5f, 2.0f) : 0.0f, U(0, 15) != 0);
        }
        r.t.EndAll(r.fired);
        // Every Began has exactly one Ended after it (same playing, clip and event); no Ended without a Began.
        std::vector<std::tuple<uint64_t, uint32_t, uint32_t>> open; bool pairs = true;
        for (const auto& e : r.fired)
        {
            valid = valid && e.clip < table->byClip.size() && e.index < table->byClip[e.clip].size() && table->byClip[e.clip][e.index].name == e.event.name;
            const auto key = std::make_tuple(e.serial, e.clip, e.index);
            const auto found = std::find(open.begin(), open.end(), key);
            if (e.kind == AnimationEventKind::Began) { pairs = pairs && found == open.end(); open.push_back(key); }
            else if (e.kind == AnimationEventKind::Ended) { pairs = pairs && found != open.end(); if (found != open.end()) open.erase(found); }
            else pairs = pairs && !table->byClip[e.clip][e.index].IsWindow();
            moments += e.kind == AnimationEventKind::Moment; began += e.kind == AnimationEventKind::Began;
        }
        if (pairs && open.empty()) ++windowsOk;
    }
    Check(runs > 300 && windowsOk == runs, "events, random controllers: every window's Began gets one Ended, never twice (" +
          std::to_string(windowsOk) + " of " + std::to_string(runs) + ")");
    Check(valid, "events, random controllers: every event fired is one of its clip's");
    Check(moments > 1000 && began > 1000, "events, random controllers: many moments (" + std::to_string(moments) + ") and windows (" +
          std::to_string(began) + ") fired");
}

// ------------------------------------------------------------------------------------------ step 5: where an event is
// AnimatorInstance::EventTime, which the scripts' Animator.EventTime asks: seconds from a state's start to its clip's event.
static void TestEventTimes()
{
    // Walk (1 s): Footstep at 0 and 0.5. Attack (0.5 s): Trail 0.125..0.3125, Hit at 0.25, a second Hit at 0.4375, Late past the end.
    auto model = MakeModel({"Walk", "Attack"}, 1.0f);
    model.animations[1].duration = 0.5f; model.animations[1].endTime = 0.5f;
    AnimationEventLibrary l;
    l.clips = {{"Walk", {Ev("Footstep", 0.0f, 0, "L"), Ev("Footstep", 0.5f, 0, "R")}},
               {"Attack", {Ev("Trail", 0.125f, 0.1875f), Ev("Hit", 0.25f), Ev("Hit", 0.4375f), Ev("Late", 0.75f)}}};
    const auto table = BuildClipEventTable(model, l);
    AnimatorController c;
    c.parameters = {Param("Mix", AnimatorParameterType::Float)};
    AnimatorState tree = State("Move", 0, "Walk");
    tree.blend.type = AnimatorBlendType::Simple1D; tree.blend.parameterX = 0;
    tree.blend.motions = {Motion(0, "Walk", 0), Motion(1, "Attack", 1)};
    AnimatorState turned = tree;   // the same tree with the attack played backwards
    turned.name = "Turned"; turned.blend.motions[1].speed = -1.0f;
    c.states = {State("Attack", 1, "Attack", 1, false), State("Fast", 1, "Attack", 2, false), State("Back", 1, "Attack", -1, false),
                State("Still", 1, "Attack", 0, false), tree, turned};
    AnimatorInstance a;
    std::string error;
    Check(a.Reset(c, model, &error), "event times: Reset: " + error);
    const ClipEventTable* t = table.get();
    Check(Near(a.EventTime(0, t, "Hit"), 0.25) && Near(a.EventTime(0, t, "Hit", true), 0.25),
          "event times: a moment: its time (the first of two of that name); its end is the same");
    Check(Near(a.EventTime(0, t, "Trail"), 0.125) && Near(a.EventTime(0, t, "Trail", true), 0.3125), "event times: a window: its begin and its end");
    Check(Near(a.EventTime(0, t, "Late"), 0.5), "event times: an event past the clip's end counts at the end, where it fires");
    Check(a.EventTime(0, t, "Footstep") < 0 && a.EventTime(0, t, "hit") < 0, "event times: none of that name on this clip (names are exact): -1");
    Check(Near(a.EventTime(1, t, "Hit"), 0.125) && Near(a.EventTime(1, t, "Trail", true), 0.15625), "event times: a state at speed 2 reaches them in half the time");
    Check(Near(a.EventTime(2, t, "Hit"), 0.0625) && Near(a.EventTime(2, t, "Trail"), 0.1875) && Near(a.EventTime(2, t, "Trail", true), 0.375),
          "event times: played backwards: met from the clip's end (the later Hit first), a window from its later edge");
    Check(a.EventTime(3, t, "Hit") < 0, "event times: a state that does not move: -1");
    Check(a.EventTime(0, nullptr, "Hit") < 0 && a.EventTime(9, t, "Hit") < 0, "event times: no events at all, or no such state: -1");
    a.SetFloat("Mix", 0.0f);
    Check(Near(a.EventTime(4, t, "Footstep"), 0.0) && a.EventTime(4, t, "Hit") < 0, "event times: a blend tree: its heaviest motion's clip (the walk)");
    a.SetFloat("Mix", 1.0f);
    Check(Near(a.EventTime(4, t, "Hit"), 0.25), "event times: ... and the attack once it is the heavier one, over the tree's cycle");
    Check(Near(a.EventTime(5, t, "Hit"), 0.0625), "event times: a tree whose heaviest motion plays backwards: met from that clip's end");

    // What EventTime says is where the event fires when the state is played from its start.
    for (uint32_t s : {0u, 1u, 2u, 4u, 5u})
    {
        AnimatorController one = c;
        one.entryState = s;
        EventRun r; r.table = table;
        Check(r.a.Reset(one, model), "event times: Reset to " + one.states[s].name);
        r.a.SetFloat("Mix", 1.0f);   // the trees: the attack is the heavier
        const double expected = r.a.EventTime(s, t, "Hit");
        const double step = 1.0 / 240.0;
        const auto hitAt = [&r]() {
            for (size_t i = 0; i < r.fired.size(); ++i)
                if (r.fired[i].event.name == "Hit") return r.when[i];
            return -1.0;
        };
        for (int k = 0; k < 480 && hitAt() < 0; ++k) r.Step(step);
        const double at = hitAt();
        Check(expected > 0 && at >= expected - 1e-6 && at < expected + step + 1e-6,
              "event times: " + one.states[s].name + ": its Hit fires in the update that reaches " + std::to_string(expected) + " s (at " +
              std::to_string(at) + ")");
    }
}

static void TestProjectFiles(const std::string& assets)
{
    int files = 0;
    for (const auto& entry : std::filesystem::recursive_directory_iterator(assets))
    {
        if (entry.path().extension() != ".animcontroller") continue;
        std::ifstream in(entry.path(), std::ios::binary);
        std::stringstream buffer; buffer << in.rdbuf();
        const std::string text = buffer.str();
        bool ok; std::string error;
        const auto c = FromText(text, ok, error);
        const std::string name = entry.path().filename().string();
        Check(ok, "project: " + name + " loads: " + error);
        if (!ok) continue;
        ++files;
        const auto written = EncodeAnimatorController(c);
        bool ok2; auto back = FromText(written, ok2, error);
        Check(ok2 && SameAnimatorControllerDefinition(back, c), "project: " + name + " survives a save and load");
        const auto count = [](const std::string& s, const std::string& key) {
            size_t n = 0; for (size_t at = s.find(key); at != std::string::npos; at = s.find(key, at + 1)) ++n; return n;
        };
        for (const char* key : {"\"clipName\"", "\"interruptible\"", "\"resetOnStateChange\"", "\"keepPhase\"", "\"blend\"", "\"motions\"", "\"stride\"", "\"groundSpeed\""})
            Check(count(written, key) == count(text, key), "project: " + name + " written back has as many " + key + " as the file");
    }
    std::printf("project: %d controller files read\n", files);
    Check(files > 0, "project: found controller files");

    // The clips' events files (step 3): each loads, and writing it back changes nothing (but line endings).
    int eventFiles = 0;
    for (const auto& entry : std::filesystem::recursive_directory_iterator(assets))
    {
        if (entry.path().extension() != ".animevents") continue;
        std::ifstream in(entry.path(), std::ios::binary);
        std::stringstream buffer; buffer << in.rdbuf();
        std::string text = buffer.str();
        bool ok; std::string error;
        const auto library = EventsFromText(text, ok, error);
        const std::string name = entry.path().filename().string();
        Check(ok, "project: " + name + " loads: " + error);
        if (!ok) continue;
        ++eventFiles;
        text.erase(std::remove(text.begin(), text.end(), '\r'), text.end());
        Check(EncodeAnimationEvents(library) == text, "project: " + name + " is written back exactly as it is");
    }
    std::printf("project: %d clip event files read\n", eventFiles);
}

// ------------------------------------------------------------------------------------------ the preview (step 4b)
// The Animator panel's preview: its camera round the model, the mouse, the floor and grid, and the events
// named at the playhead (Editor/src/Animation/AnimatorPreviewSetup.h).
static void TestPreviewSetup()
{
    namespace P = AnimatorPreviewSetup;
    uint32_t seed = 4242u;
    const auto random = [&](float a, float b) { seed = seed * 1664525u + 1013904223u; return a + (b - a) * float(seed >> 8) / 16777216.0f; };

    // Its direction is the Camera's own, so the camera it sets up looks where the sums say.
    bool sameForward = true;
    for (float yaw = -360.0f; yaw <= 360.0f; yaw += 37.0f)
        for (float pitch = -85.0f; pitch <= 85.0f; pitch += 17.0f) {
            Camera camera; camera.yaw = yaw; camera.pitch = pitch;
            sameForward = sameForward && glm::length(camera.Forward() - P::Forward(yaw, pitch)) < 1e-5f;
        }
    Check(sameForward, "preview: the camera looks where Forward says (Camera::Forward)");

    // At zoom 1 all of the model (the sphere round it) is in the image, across and up, for wide and for
    // tall thin images; none of it is in front of the near plane or past the far plane; the floor's far
    // corners are inside the far plane; the camera never sees the Shader Graph preview's place.
    int framed = 0, planes = 0, floorSeen = 0, apart = 0;
    const int cases = 2000;
    for (int k = 0; k < cases; ++k) {
        const glm::vec3 target = P::kPlace + glm::vec3(random(-3, 3), random(-1, 3), random(-3, 3));
        const float radius = std::exp(random(std::log(0.05f), std::log(10.0f)));
        const float aspect = std::exp(random(std::log(0.25f), std::log(4.0f)));
        P::Orbit orbit; orbit.yaw = random(-180, 180); orbit.pitch = random(-85, 85);
        const P::View view = P::OrbitView(target, radius, orbit, aspect);
        Camera camera; camera.yaw = orbit.yaw; camera.pitch = orbit.pitch; camera.position = view.position;
        camera.fovY = P::kFovY; camera.nearZ = view.nearZ; camera.farZ = view.farZ; camera.aspect = aspect;
        const glm::mat4 viewProjection = camera.GetViewProjection(), viewMatrix = camera.GetView();
        bool inImage = true, inPlanes = true;
        for (int i = 0; i < 64; ++i) {
            glm::vec3 d(random(-1, 1), random(-1, 1), random(-1, 1));
            if (glm::length(d) < 1e-3f) continue;
            const glm::vec3 point = target + glm::normalize(d) * radius;
            const glm::vec4 clip = viewProjection * glm::vec4(point, 1.0f);
            inImage = inImage && clip.w > 0.0f && std::abs(clip.x / clip.w) <= 1.0f && std::abs(clip.y / clip.w) <= 1.0f;
            const float depth = -(viewMatrix * glm::vec4(point, 1.0f)).z;
            inPlanes = inPlanes && depth >= view.nearZ && depth <= view.farZ;
        }
        framed += inImage; planes += inPlanes;
        bool floorIn = true;
        for (const float x : { -1.0f, 1.0f }) for (const float z : { -1.0f, 1.0f }) {
            const glm::vec3 corner = target + glm::vec3(x, 0.0f, z) * radius * P::kFloorRadii - glm::vec3(0.0f, radius, 0.0f);
            floorIn = floorIn && -(viewMatrix * glm::vec4(corner, 1.0f)).z <= view.farZ;
        }
        floorSeen += floorIn;
        apart += glm::length(view.position - glm::vec3(0.0f, 5000.0f, 0.0f)) > view.farZ + 10.0f && view.farZ <= P::kMaxFar;
    }
    Check(framed == cases, "preview: the whole model is in view at zoom 1 (" + std::to_string(framed) + " of " + std::to_string(cases) + ")");
    Check(planes == cases, "preview: the model is between the near and far planes (" + std::to_string(planes) + ")");
    Check(floorSeen == cases, "preview: the floor's corners are inside the far plane (" + std::to_string(floorSeen) + ")");
    Check(apart == cases, "preview: the camera cannot see the Shader Graph preview's place (" + std::to_string(apart) + ")");
    {   // a 0.4-wide image: the model still fits across (the narrower angle decides)
        const P::View wide = P::OrbitView(P::kPlace, 1.0f, {}, 2.0f), thin = P::OrbitView(P::kPlace, 1.0f, {}, 0.4f);
        Check(thin.distance > wide.distance * 1.5f, "preview: a tall thin image moves the camera back");
    }

    // A drag with the right button moves the view with the mouse: the point looked at moves as many
    // pixels as the mouse, the same way. (Near the origin: 5 km up, floats round a tenth of a pixel off.)
    bool follows = true;
    for (int k = 0; k < 300; ++k) {
        const glm::vec3 target = glm::vec3(random(-2, 2), random(0, 2), random(-2, 2));
        const float radius = random(0.2f, 4.0f), aspect = random(0.5f, 2.5f), height = random(150, 900), width = height * aspect;
        P::Orbit orbit; orbit.yaw = random(-180, 180); orbit.pitch = random(-80, 80); orbit.zoom = random(0.3f, 4.0f);
        const P::View before = P::OrbitView(target, radius, orbit, aspect);
        const float dx = random(-40, 40), dy = random(-40, 40);
        orbit.pan += P::PanBy(before, dx, dy, height);
        const P::View after = P::OrbitView(target, radius, orbit, aspect);
        const auto pixel = [&](const P::View& v, const glm::vec3& point) {
            Camera camera; camera.yaw = orbit.yaw; camera.pitch = orbit.pitch; camera.position = v.position;
            camera.fovY = P::kFovY; camera.nearZ = v.nearZ; camera.farZ = v.farZ; camera.aspect = aspect;
            const glm::vec4 clip = camera.GetViewProjection() * glm::vec4(point, 1.0f);
            return glm::vec2((clip.x / clip.w * 0.5f + 0.5f) * width, (0.5f - clip.y / clip.w * 0.5f) * height);   // pixels go down
        };
        const glm::vec2 moved = pixel(after, target) - pixel(before, target);
        follows = follows && std::abs(moved.x - dx) < 0.05f + std::abs(dx) * 1e-3f && std::abs(moved.y - dy) < 0.05f + std::abs(dy) * 1e-3f;
    }
    Check(follows, "preview: a right-drag moves the model with the mouse, pixel for pixel");

    // Turning and zooming stay in range; bad numbers change nothing.
    {
        P::Orbit orbit;
        P::Turn(orbit, 2000.0f, 0.0f);
        Check(orbit.yaw > -360.0f && orbit.yaw < 360.0f, "preview: the yaw wraps round");
        P::Turn(orbit, 0.0f, 1000.0f); Check(orbit.pitch == -85.0f, "preview: the pitch stops at -85");
        P::Turn(orbit, 0.0f, -5000.0f); Check(orbit.pitch == 85.0f, "preview: the pitch stops at 85");
        const P::Orbit kept = orbit;
        P::Turn(orbit, NAN, 3.0f); P::ZoomBy(orbit, INFINITY);
        Check(orbit.yaw == kept.yaw && orbit.pitch == kept.pitch && orbit.zoom == kept.zoom, "preview: NaN and infinite mouse moves are ignored");
        orbit = {}; P::ZoomBy(orbit, 1.0f); Check(orbit.zoom < 1.0f, "preview: the wheel up comes closer");
        for (int i = 0; i < 200; ++i) P::ZoomBy(orbit, 1.0f);
        Check(Near(orbit.zoom, 0.15), "preview: zooming in stops at 0.15");
        for (int i = 0; i < 400; ++i) P::ZoomBy(orbit, -1.0f);
        Check(Near(orbit.zoom, 6.0), "preview: zooming out stops at 6");
        const P::View bad = P::OrbitView(glm::vec3(0.0f), NAN, { NAN, NAN, NAN, glm::vec3(NAN) }, NAN);
        Check(std::isfinite(bad.position.x) && std::isfinite(bad.distance) && bad.nearZ > 0.0f && bad.farZ > bad.nearZ,
              "preview: a view made from bad numbers is still a camera");
        Check(glm::length(P::PanBy(bad, 5.0f, 5.0f, 0.0f)) == 0.0f, "preview: no move for an image with no height");
    }

    // Framing a box: its middle and the sphere round it; nothing for an empty or broken box.
    {
        const P::Framing f = P::FrameBox(glm::vec3(-1, -2, -3), glm::vec3(1, 2, 3));
        Check(f.valid && glm::length(f.target) < 1e-6f && Near(f.radius, std::sqrt(14.0)), "preview: a box is framed by its middle and half its diagonal");
        Check(!P::FrameBox(glm::vec3(1), glm::vec3(0)).valid, "preview: an empty box frames nothing");
        Check(!P::FrameBox(glm::vec3(0), glm::vec3(NAN, 1, 1)).valid, "preview: a NaN box frames nothing");
        Check(P::FrameBox(glm::vec3(2), glm::vec3(2)).valid && P::FrameBox(glm::vec3(2), glm::vec3(2)).radius >= 0.01f, "preview: a point is framed with a small sphere");
    }

    // The floor (the built-in Plane: 1 x 1 on XZ, facing +Y) reaches kFloorRadii radii each way at the ground.
    {
        const glm::mat4 floor = P::FloorPlacement(glm::vec3(3, 7, -2), 1.5f, 2.0f);
        const glm::vec4 a = floor * glm::vec4(0.5f, 0, 0.5f, 1), b = floor * glm::vec4(-0.5f, 0, -0.5f, 1);
        const glm::vec4 up = floor * glm::vec4(0, 1, 0, 0);
        Check(Near(a.x, 3 + 6) && Near(a.z, -2 + 6) && Near(b.x, 3 - 6) && Near(b.z, -2 - 6) && Near(a.y, 1.5) && Near(b.y, 1.5),
              "preview: the floor is 3 radii each way round the model's middle, at its ground");
        Check(up.y > 0.0f && Near(up.x, 0) && Near(up.z, 0), "preview: the floor faces up");
    }

    // The grid: round cells (1, 2 or 5 x a power of ten) of a quarter of the radius or a little more,
    // enough of them to cover the floor.
    bool roundCells = true, covers = true;
    for (float radius = 0.01f; radius < 200.0f; radius *= 1.17f) {
        const float spacing = P::GridSpacing(radius);
        const float mantissa = spacing / std::pow(10.0f, std::floor(std::log10(spacing) + 1e-6f));
        roundCells = roundCells && (Near(mantissa, 1, 1e-3) || Near(mantissa, 2, 1e-3) || Near(mantissa, 5, 1e-3) || Near(mantissa, 10, 1e-2))
                     && spacing >= radius * 0.25f * 0.999f && spacing <= radius * 0.25f * 2.5f * 1.001f;
        const int half = P::GridHalfCells(radius, spacing);
        covers = covers && half >= 1 && half <= 200 && (static_cast<float>(half) * spacing >= radius * P::kFloorRadii * 0.999f || half == 200);
    }
    Check(roundCells, "preview: grid cells are round sizes near a quarter of the radius");
    Check(covers, "preview: the grid covers the floor");

    // The events named at the playhead.
    {
        AnimationClipEvent step; step.name = "Footstep"; step.text = "L"; step.time = 0.5f;
        AnimationClipEvent active; active.name = "Active"; active.time = 0.2f; active.duration = 0.3f;
        const std::vector<AnimationClipEvent> events = { active, step };
        const auto at = [&](float t) { return P::EventsAtPlayhead(events, t); };
        const auto has = [&](const std::vector<P::ShownEvent>& shown, size_t index, float* alpha = nullptr) {
            for (const auto& s : shown) if (s.index == index) { if (alpha) *alpha = s.alpha; return true; }
            return false;
        };
        float alpha = 0.0f;
        Check(!has(at(0.49f), 1), "preview: a moment is not named before the playhead reaches it");
        Check(has(at(0.5f), 1, &alpha) && Near(alpha, 1.0), "preview: a moment is named, bright, on its frame");
        Check(has(at(0.7f), 1, &alpha) && Near(alpha, 0.625, 1e-3), "preview: a moment fades after it");
        Check(has(at(0.9f), 1, &alpha) && alpha >= 0.24f, "preview: a moment is still named 0.4 s on");
        Check(!has(at(0.91f), 1), "preview: then it goes");
        Check(!has(at(0.19f), 0) && has(at(0.2f), 0) && has(at(0.35f), 0) && has(at(0.5f), 0) && !has(at(0.51f), 0),
              "preview: a window is named while the playhead is in it");
        Check(at(NAN).empty(), "preview: no names for a NaN playhead");
        std::vector<AnimationClipEvent> broken = { step }; broken[0].time = NAN;
        Check(P::EventsAtPlayhead(broken, 0.5f).empty(), "preview: an event with a NaN time is not named");
        // Times written as frame / fps (as Tools/animation_events.py writes them) against the playhead on that frame.
        bool onFrame = true;
        for (int frame = 0; frame <= 240; ++frame) {
            AnimationClipEvent e; e.name = "Footstep"; e.time = static_cast<float>(static_cast<double>(frame) / 30.0);
            const auto shown = P::EventsAtPlayhead({ e }, static_cast<float>(frame) / 30.0f);
            onFrame = onFrame && shown.size() == 1 && shown[0].alpha > 0.999f;
        }
        Check(onFrame, "preview: every frame's event is named on its frame");
    }
}

int main(int argc, char** argv)
{
    TestNames();
    TestQuestions();
    TestInterruption();
    TestTriggerReset();
    TestKeepPhase();
    TestPoseHook();
    TestFrameRate();
    TestFile();
    TestBlendWeights();
    TestBlendTrees();
    TestBlendFile();
    TestStride();
    TestTwoBoneIK();
    TestFootPlanting();
    TestFootWeight();
    TestEventFile();
    TestEventCursor();
    TestEventTracker();
    TestAnimatorEvents();
    TestEventsRandom();
    TestEventTimes();
    TestPreviewSetup();
    if (argc > 1) TestProjectFiles(argv[1]);
    std::printf("%d checks, %d failed\n", g_checks, g_failed);
    return g_failed ? 1 : 0;
}
