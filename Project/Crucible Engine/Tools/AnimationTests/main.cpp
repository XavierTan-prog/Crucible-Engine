// AnimationTests: the animator (Engine/src/Animation/AnimatorController) and the controller file
// (Engine/src/Resources/AnimatorControllerIO), run on small models made here, with no engine,
// window or GPU. Animation plan, step 1 (18 Dec 2026).
//
//     AnimationTests                      the tests below
//     AnimationTests <Assets folder>      also reads every .animcontroller under it and checks that
//                                         writing it back changes nothing but what step 1 added
//
// Each clip of the test model moves its one node to x = 10 x (clip number + 1) and holds it there,
// so the pose's x says which clip is playing, and a blend shows as a value in between.
// Prints what failed; returns 1 if anything did.
#include "Animation/AnimatorController.h"
#include "Animation/ModelPose.h"
#include <glm/gtc/matrix_transform.hpp>
#include <glm/gtc/quaternion.hpp>
#include "Resources/AnimatorControllerIO.h"

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <filesystem>
#include <fstream>
#include <functional>
#include <sstream>
#include <string>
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
    const auto run = [&](FootPlanter& f, float x, float velocity, float feet, ModelPose& out, float scale = 1.0f, FootGroundProbe probe = nullptr, void* user = nullptr) {
        out = rest;
        const glm::mat4 world = glm::translate(glm::mat4(1.0f), glm::vec3(0, 0, x)) * glm::scale(glm::mat4(1.0f), glm::vec3(scale));
        const bool ok = f.Update(model, out, world, glm::vec3(0, 0, velocity), feet, scale, dt, s, probe, user);
        return std::make_pair(ok, glm::vec3(world * glm::vec4(FootOf(out, tip), 1)));
    };

    // The body walks forward at 1 / s; the animation's feet move at 1 / s too: a planted foot stays put.
    planter.Setup(model, {{1, 2}}, InvalidModelIndex);
    ModelPose out; float x = 0;
    auto first = run(planter, x, 1, 1, out);
    Check(first.first && planter.Legs()[0].planted, "feet: a foot that is down plants");
    bool still = true, lengths = true;
    for (int i = 0; i < 20; ++i) {
        x += float(dt); auto r = run(planter, x, 1, 1, out);
        still = still && NearV(r.second, first.second, 1e-3);
        lengths = lengths && Near(glm::length(Pos(out, 2) - Pos(out, 1)), 1, 1e-4) && Near(glm::length(FootOf(out, tip) - Pos(out, 2)), 1, 1e-4);
    }
    Check(still, "feet: while the body moves 0.33, the planted foot stays where it touched down (no slide)");
    Check(lengths, "feet: ... and the leg keeps its bones' lengths");

    // Too far: it lets go, blends back under the body, and plants again.
    bool released = false, replanted = false; glm::vec3 last = first.second;
    for (int i = 0; i < 120 && !replanted; ++i) {
        x += float(dt); auto r = run(planter, x, 1, 1, out);
        if (!planter.Legs()[0].planted) released = true;
        else if (released) { replanted = true; last = r.second; }
    }
    Check(released && replanted && last.z > first.second.z + 0.3f, "feet: past its reach the foot lets go and plants again further on (a step)");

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
    auto h0 = run(half, 0, 0.5f, 1, out, 0.5f); bool held = true;
    for (int i = 1; i <= 10; ++i) { auto r = run(half, 0.5f * float(dt) * float(i), 0.5f, 1, out, 0.5f); held = held && NearV(r.second, h0.second, 1e-3); }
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
    stride.Update(bent, b1 = b0, glm::mat4(1.0f), glm::vec3(0, 0, 6.0f), 4.0f, 1.0f, dt, lifted);   // 1.5 x: within maxSlide
    Check(Near(stride.Stride(), lifted.maxStride), "feet: the stride is held to maxStride");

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

// ------------------------------------------------------------------------------------------ the project's files
// Every controller in the project loads, and written back says the same as before (as JSON, the
// Editor's own "editor" block left aside): nothing in step 1 changes an existing controller.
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
    if (argc > 1) TestProjectFiles(argv[1]);
    std::printf("%d checks, %d failed\n", g_checks, g_failed);
    return g_failed ? 1 : 0;
}
