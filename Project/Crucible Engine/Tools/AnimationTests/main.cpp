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
#include "Resources/AnimatorControllerIO.h"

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
          text.find("resetOnStateChange") == std::string::npos && text.find("\"version\": 1") != std::string::npos,
          "file: written back, it carries no new keys and stays version 1 (older Editors read it)");

    c.states[0].clipName = "Walk \"fast\""; c.parameters[0].resetOnStateChange = true; c.transitions[0].interruptible = true;
    c.parameters[1].resetOnStateChange = true;   // not a trigger: not written
    const auto again = EncodeAnimatorController(c);
    auto back = FromText(again, ok, error);
    Check(ok && back.states[0].clipName == "Walk \"fast\"" && back.parameters[0].resetOnStateChange && back.transitions[0].interruptible,
          "file: the new settings survive a save and load");
    Check(!back.parameters[1].resetOnStateChange, "file: resetOnStateChange is only written for a trigger");

    AnimatorController d = back;
    Check(SameAnimatorControllerDefinition(d, back), "file: same");
    d.states[0].clipName = "Walk"; Check(!SameAnimatorControllerDefinition(d, back), "file: a changed clipName counts as a change");
    d = back; d.transitions[0].interruptible = false; Check(!SameAnimatorControllerDefinition(d, back), "file: interruptible counts");
    d = back; d.parameters[0].resetOnStateChange = false; Check(!SameAnimatorControllerDefinition(d, back), "file: resetOnStateChange counts");

    FromText(R"({"version": 1, "entryState": 0, "parameters": [], "states": [{"name": "A", "clip": 0, "clipName": 5}], "transitions": []})", ok, error);
    Check(!ok, "file: a clipName that is not text is refused");
    std::string longName(1100, 'x');
    FromText(R"({"version": 1, "entryState": 0, "parameters": [], "states": [{"name": "A", "clip": 0, "clipName": ")" + longName + R"("}], "transitions": []})", ok, error);
    Check(!ok, "file: a clipName over 1024 characters is refused");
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
        for (const char* key : {"\"clipName\"", "\"interruptible\"", "\"resetOnStateChange\""})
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
    TestFrameRate();
    TestFile();
    if (argc > 1) TestProjectFiles(argv[1]);
    std::printf("%d checks, %d failed\n", g_checks, g_failed);
    return g_failed ? 1 : 0;
}
