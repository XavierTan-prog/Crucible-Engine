/*************************************************************************
* \file:         ImGuiPanel_AnimatorTimeline.cpp
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          20 December 2026
* \brief         The Animator panel's Timeline (animation plan step 4): the
*                selected state's clip on a bar of frames, its events as
*                tracks to add, drag, resize and remove, and a playhead that
*                poses the selected entity in the Scene view.
*
* \details
*    The events belong to the model's clips (<MODEL>.animevents beside the
*    model, Animation/AnimationEvents.h), not to the controller: the panel
*    reads a model's file the first time the Timeline shows one of its clips
*    (AnimatorDocument::AdoptEvents), edits it in the document (so Undo and
*    the unsaved mark cover it), and Save writes it with the controller
*    (ResourceManager::SaveModelEvents). A file that changed on disk since it
*    was read is not overwritten.
*
*    Mouse: click a mark to select it (its fields are in the properties
*    column), drag it to move it, drag a window's ends to resize it;
*    double-click a track to add a moment there (on the last row, a new
*    name); right-click for more; Delete removes the selected event; the bar
*    of frames and the empty tracks move the playhead. Times snap to frames
*    (hold Alt not to). Space plays and pauses.
*
*    Outside Play the playhead poses the selected entity if it has the
*    model (AnimatedModelSystem::PreviewClip): nothing in the scene changes,
*    and its own animation carries on when the Timeline lets go.
*
*    22 Dec 2026, later: the wheel zooms the bar about the mouse (Shift +
*    wheel or a middle drag moves it, Fit shows the whole clip again); the
*    state's speed is shown when it is not 1; the state's blends are drawn
*    on the bar (orange: it blends out from there, green: it blends in);
*    right-click an empty track to copy the clip's events, paste them, or
*    copy them to the mirrored clip (_L / _R); an event still called
*    "Event" is marked; and a sound dropped on an event is heard when the
*    playhead passes it while the Timeline plays (outside Play).
*
*    An event's asset (step 8, 22 Dec 2026): a sound or an effect prefab
*    dropped on it plays by itself in game, at the bone or foot its Text
*    names (Assets/Scripts/Animation/AnimationCues.cs); the panel says which.
**************************************************************************/
#include "ImGui/Panels/ImGuiPanel_Animator.h"
#include "ImGui/Panels/ImGuiPanel_Inspector.h"
#include "ImGui/EditorWidgets.h"
#include "Animation/AnimatedModelSystem.h"
#include "AssetPipe/Assetmanager.h"
#include "ECS/ECSAudioSystem.h"
#include "Core.h"
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <filesystem>

namespace Crucible {
    namespace {
        constexpr const char* commonNames[] = {"Footstep", "Hit", "Fire", "Cancel", "Active", "Trail", "Release",
                                               "Land", "Impact", "ChargeStart", "Boost", "Brake", "TakeOff", "Cue"};

        // A state's or motion's clip in this model: by name if it names exactly one, else by number.
        uint32_t ResolveClip(const ModelResource& model, uint32_t clip, const std::string& name) {
            if (!name.empty()) {
                uint32_t found = InvalidModelIndex, count = 0;
                for (uint32_t i = 0; i < model.animations.size(); ++i)
                    if (model.animations[i].name == name) { found = i; ++count; }
                if (count == 1) return found;
            }
            return clip < model.animations.size() ? clip : InvalidModelIndex;
        }
        std::vector<AnimationClipEvent>* FindClip(AnimationEventLibrary& library, const std::string& clip) {
            for (auto& entry : library.clips) if (entry.first == clip) return &entry.second;
            return nullptr;
        }
        // The clip's list, made if it has none yet (only when an event is added: an empty list is no change).
        std::vector<AnimationClipEvent>& ClipList(AnimationEventLibrary& library, const std::string& clip) {
            if (auto* events = FindClip(library, clip)) return *events;
            library.clips.emplace_back(clip, std::vector<AnimationClipEvent>{});
            return library.clips.back().second;
        }
        void RemoveEvent(AnimationEventLibrary& library, const std::string& clip, int index) {
            for (auto it = library.clips.begin(); it != library.clips.end(); ++it) {
                if (it->first != clip) continue;
                if (index >= 0 && index < static_cast<int>(it->second.size())) it->second.erase(it->second.begin() + index);
                if (it->second.empty()) library.clips.erase(it);   // no empty lists left behind
                return;
            }
        }
        bool SameEvent(const AnimationClipEvent& a, const AnimationClipEvent& b) {
            return a.name == b.name && a.time == b.time && a.duration == b.duration && a.number == b.number &&
                   a.text == b.text && a.asset == b.asset;
        }
        bool EditText(const char* label, std::string& text, size_t limit) {
            std::vector<char> buffer(std::max(limit, text.size()) + 2, 0);
            std::copy(text.begin(), text.end(), buffer.begin());
            if (!ImGui::InputText(label, buffer.data(), limit + 1)) return false;
            text = buffer.data();
            return true;
        }
        // The name a double-click gives a new event. One still called this was most likely left by accident.
        constexpr const char* unnamedEvent = "Event";

        // The clip that mirrors `name` in this model (..._L <-> ..._R, .L <-> .R, Left <-> Right), or empty.
        std::string MirrorClipName(const ModelResource& model, const std::string& name) {
            static const std::pair<const char*, const char*> sides[] = {{"_L", "_R"}, {"_R", "_L"}, {".L", ".R"}, {".R", ".L"},
                                                                         {"Left", "Right"}, {"Right", "Left"}};
            for (const auto& [a, b] : sides) {
                const std::string from(a), to(b);
                for (size_t at = name.rfind(from); at != std::string::npos; at = at ? name.rfind(from, at - 1) : std::string::npos) {
                    const size_t after = at + from.size();
                    // "_L" only as a whole part of the name: at its end, or before another part (Attack_L_Chain).
                    if (from.size() == 2 && after < name.size() && name[after] != '_' && name[after] != '.') continue;
                    const std::string other = name.substr(0, at) + to + name.substr(after);
                    for (const auto& animation : model.animations) if (animation.name == other) return other;
                }
            }
            return {};
        }
        // A side in an event's text, swapped for the mirrored clip: L <-> R, FL <-> FR, BL <-> BR, and a bone's
        // .L / .R or _L / _R ending.
        std::string MirrorText(const std::string& text) {
            static const std::pair<const char*, const char*> whole[] = {{"L", "R"}, {"R", "L"}, {"FL", "FR"}, {"FR", "FL"}, {"BL", "BR"}, {"BR", "BL"}};
            for (const auto& [a, b] : whole) if (text == a) return b;
            static const std::pair<const char*, const char*> endings[] = {{".L", ".R"}, {".R", ".L"}, {"_L", "_R"}, {"_R", "_L"}};
            for (const auto& [a, b] : endings) {
                const std::string from(a);
                if (text.size() > from.size() && text.compare(text.size() - from.size(), from.size(), from) == 0)
                    return text.substr(0, text.size() - from.size()) + b;
            }
            return text;
        }
        // Puts copies of `source` on `clip` in place of the events it has. Times are kept (held inside a clip of
        // `length` seconds). A copy that is exactly an event the clip already had from a tool stays the tool's;
        // the others are the user's. Returns how many were put.
        size_t PutEvents(AnimationEventLibrary& library, const std::string& clip, const std::vector<AnimationClipEvent>& source,
                         float length, bool mirror) {
            const std::vector<AnimationClipEvent> old = FindClip(library, clip) ? *FindClip(library, clip) : std::vector<AnimationClipEvent>{};
            std::vector<AnimationClipEvent> list;
            for (AnimationClipEvent e : source) {
                if (e.name.empty()) continue;
                e.time = std::clamp(e.time, 0.0f, length);
                if (e.IsWindow()) e.duration = std::max(std::min(e.duration, length - e.time), 1e-3f);
                if (mirror) e.text = MirrorText(e.text);
                e.autoSource.clear();
                for (const auto& was : old) if (!was.autoSource.empty() && SameEvent(was, e)) { e.autoSource = was.autoSource; break; }
                list.push_back(std::move(e));
            }
            // In the clip's own place in the file, so that the file changes only where its events did.
            for (auto it = library.clips.begin(); it != library.clips.end(); ++it)
                if (it->first == clip) {
                    if (list.empty()) library.clips.erase(it); else it->second = list;
                    return list.size();
                }
            if (!list.empty()) library.clips.emplace_back(clip, list);
            return list.size();
        }
        // A state's speed as authored: its Speed, times its speed parameter's default if it has one (22 Dec 2026).
        float AuthoredSpeed(const AnimatorController& c, const AnimatorState& s) {
            const float by = s.speedParameter < c.parameters.size() ? c.parameters[s.speedParameter].initial.number : 1.0f;
            return std::isfinite(s.speed * by) ? s.speed * by : s.speed;
        }
        std::string FrameText(float seconds, float fps) {
            char text[48];
            std::snprintf(text, sizeof(text), "%.0f", std::round(seconds * fps));
            return text;
        }
    }

    bool AnimatorPanel::TimelineClip(uint64_t& model, uint32_t& clip) {
        model = ClipSourceModel(); clip = InvalidModelIndex;
        const auto loaded = model ? m_core.GetResources().GetModel(model) : nullptr;
        const auto& c = m_document.Machine();   // the layer the graph shows (step 6)
        if (!loaded || m_state < 0 || m_state >= static_cast<int>(c.states.size())) return false;
        const auto& s = c.states[m_state];
        if (s.IsBlendTree()) {
            if (s.blend.motions.empty()) return false;
            m_timelineMotion = std::clamp(m_timelineMotion, 0, static_cast<int>(s.blend.motions.size()) - 1);
            const auto& motion = s.blend.motions[m_timelineMotion];
            clip = ResolveClip(*loaded, motion.clip, motion.clipName);
        } else clip = ResolveClip(*loaded, s.clip, s.clipName);
        return clip != InvalidModelIndex;
    }

    AnimationEventLibrary* AnimatorPanel::TimelineEvents(uint64_t model, bool& readable) {
        readable = m_eventsUnreadable.count(model) == 0;
        if (auto* events = m_document.Events(model)) return events;
        if (!readable) return nullptr;
        // The first time this model is shown: its file as it is on disk now (the runtime's copy may be older).
        auto& resources = m_core.GetResources();
        auto& assets = m_core.GetAssets();
        const std::string path = resources.GetModelEventsPath(model);
        if (path.empty()) { m_eventsUnreadable[model] = "the model's path is not known"; readable = false; return nullptr; }
        AnimationEventLibrary library;
        std::string text;
        if (const auto* entry = assets.Find(path)) {
            if (entry->sizeBytes > MaxAnimationEventBytes || !assets.ReadText(entry->virtualPath, text)) {
                m_eventsUnreadable[model] = "it could not be read (over 1 MiB?)"; readable = false; return nullptr;
            }
            auto decoded = DecodeAnimationEvents({reinterpret_cast<const unsigned char*>(text.data()), text.size()});
            if (!decoded.ok) { m_eventsUnreadable[model] = decoded.error; readable = false; return nullptr; }
            library = std::move(decoded.library);
        } else library.model = std::filesystem::path(path).stem().string();   // no file yet: Save makes one
        m_eventsDisk[model] = text;
        m_document.AdoptEvents(model, library);
        return m_document.Events(model);
    }

    bool AnimatorPanel::StateHasEvents(uint32_t state) {
        const auto model = ClipSourceModel();
        const auto loaded = model ? m_core.GetResources().GetModel(model) : nullptr;
        const auto& c = m_document.Machine();   // the layer the graph shows (step 6)
        if (!loaded || state >= c.states.size()) return false;
        std::shared_ptr<const AnimationEventLibrary> file;
        const AnimationEventLibrary* library = m_document.Events(model);
        if (!library) { file = m_core.GetResources().GetModelEvents(model); library = file.get(); }
        if (!library) return false;
        const auto has = [&](uint32_t clip, const std::string& name) {
            const uint32_t index = ResolveClip(*loaded, clip, name);
            if (index == InvalidModelIndex) return false;
            const auto* events = library->Find(loaded->animations[index].name);
            return events && !events->empty();
        };
        const auto& s = c.states[state];
        if (s.IsBlendTree()) return std::any_of(s.blend.motions.begin(), s.blend.motions.end(), [&](const auto& m) { return has(m.clip, m.clipName); });
        return has(s.clip, s.clipName);
    }

    std::vector<std::pair<uint64_t, AnimationEventLibrary>> AnimatorPanel::SaveEvents() {
        std::vector<std::pair<uint64_t, AnimationEventLibrary>> unsaved;
        auto& resources = m_core.GetResources();
        auto& assets = m_core.GetAssets();
        for (const uint64_t model : m_document.ChangedEvents()) {
            const auto* events = m_document.Events(model);
            const auto* saved = m_document.SavedEvents(model);
            if (!events) continue;
            const auto keep = [&](const std::string& why) {
                m_error = "The clip events of " + resources.GetName(model) + " were not saved: " + why;
                unsaved.emplace_back(model, saved ? *saved : AnimationEventLibrary{});
            };
            // Changed on disk since the Timeline read it (the tool run again, another Editor): not overwritten.
            const std::string path = resources.GetModelEventsPath(model);
            std::string now;
            if (const auto* entry = path.empty() ? nullptr : assets.Find(path)) assets.ReadText(entry->virtualPath, now);
            if (now != m_eventsDisk[model]) { keep("its file changed on disk since it was read. Reload the controller to read it again."); continue; }
            std::string error;
            if (!resources.SaveModelEvents(model, *events, &error)) { keep(error); continue; }
            m_eventsDisk[model] = EncodeAnimationEvents(*events);
        }
        return unsaved;
    }

    void AnimatorPanel::DrawTimeline(bool readOnly) {
        if (ImGui::ArrowButton("##TimelineFold", m_timelineOpen ? ImGuiDir_Down : ImGuiDir_Right)) m_timelineOpen = !m_timelineOpen;
        ImGui::SameLine(); ImGui::TextUnformatted("Timeline");
        uint64_t model = 0; uint32_t clip = InvalidModelIndex;
        const bool have = TimelineClip(model, clip);
        const auto loaded = model ? m_core.GetResources().GetModel(model) : nullptr;
        const auto& c = m_document.Machine();   // the layer the graph shows (step 6)
        const bool tree = m_state >= 0 && m_state < static_cast<int>(c.states.size()) && c.states[m_state].IsBlendTree();
        if (tree && loaded && !c.states[m_state].blend.motions.empty()) {   // a blend tree: which motion's clip
            const auto& motions = c.states[m_state].blend.motions;
            const auto label = [&](int m) {
                const uint32_t index = ResolveClip(*loaded, motions[m].clip, motions[m].clipName);
                return index == InvalidModelIndex ? std::string("(rest pose)") : loaded->animations[index].name;
            };
            ImGui::SameLine(); ImGui::SetNextItemWidth(190);
            if (ImGui::BeginCombo("##TimelineMotion", label(m_timelineMotion).c_str())) {
                for (int m = 0; m < static_cast<int>(motions.size()); ++m) {
                    ImGui::PushID(m);
                    if (ImGui::Selectable(label(m).c_str(), m == m_timelineMotion)) m_timelineMotion = m;
                    ImGui::PopID();
                }
                ImGui::EndCombo();
            }
            ImGui::SetItemTooltip("A blend tree: the events of the motion shown here fire while it is the heaviest.");
        }
        if (!have) {
            ImGui::SameLine();
            ImGui::TextDisabled("%s", m_state < 0 ? "Select a state to see its clip." :
                                      !loaded ? "Needs the model: select an entity that has it, or choose the clip source under Advanced." :
                                                "This state plays no clip (the rest pose).");
            m_timelinePlaying = false; m_event = -1; m_timelineDrag = TimelineDrag::None;
            return;
        }
        const auto& animation = loaded->animations[clip];
        const float length = std::max(animation.duration, 1e-4f);
        const float fps = std::isfinite(m_timelineFps) ? std::clamp(m_timelineFps, 1.0f, 240.0f) : 30.0f;
        const float frame = 1.0f / fps;
        if (animation.name != m_timelineClipName) {   // another clip: from its start, nothing selected
            m_timelineClipName = animation.name; m_timelineTime = 0; m_event = -1; m_timelineDrag = TimelineDrag::None;
            m_timelineZoom = 1.0f; m_timelineScroll = 0.0f;
        }
        ImGui::SameLine();
        ImGui::TextDisabled("%s  %s frames, %.2f s", tree ? "" : animation.name.c_str(), FrameText(length, fps).c_str(), length);
        {   // How fast the state plays it: the frames below are the clip's own; in game they pass this much faster.
            const auto& s = c.states[m_state];
            const float rate = AuthoredSpeed(c, s) * (tree ? s.blend.motions[m_timelineMotion].speed : 1.0f);
            if (std::isfinite(rate) && std::abs(rate) > 1e-4f && std::abs(std::abs(rate) - 1.0f) > 1e-3f) {
                ImGui::SameLine();
                ImGui::TextColored({0.94f, 0.78f, 0.47f, 1.0f}, "played at %.2f x: %.2f s in game%s", std::abs(rate), length / std::abs(rate), rate < 0 ? ", backwards" : "");
                ImGui::SetItemTooltip("This state plays the clip at %.2f times its own rate (the state's Speed%s%s). The frames here are the clip's: "
                                      "an event on frame 20 comes %.3f s after the state starts.", rate, s.speedParameter < c.parameters.size() ? " x its speed parameter's default" : "", tree ? " x the motion's" : "", 20.0f / fps / std::abs(rate));
            }
        }
        // The playhead moves while playing, the Timeline folded or not: the preview (step 4b) follows it.
        const float timeBefore = m_timelineTime;
        const bool wasPlaying = m_timelinePlaying;   // a clip that is not looped stops on its last frame: its sounds there still count
        bool wrapped = false;
        if (m_timelinePlaying) {
            m_timelineTime += ImGui::GetIO().DeltaTime;
            if (m_timelineTime > length) { if (m_timelineLoop) { m_timelineTime = std::fmod(m_timelineTime, length); wrapped = true; } else { m_timelineTime = length; m_timelinePlaying = false; } }
        }
        m_timelineTime = std::clamp(m_timelineTime, 0.0f, length);
        // A sound dropped on an event is heard as the playhead passes it (22 Dec 2026): through the Editor's clip
        // preview (ECSAudioSystem::LoadPreview: one sound at a time, full volume, not placed in the world), so its
        // timing against the pose can be judged without entering Play. Only while the Timeline itself plays.
        if (m_timelineSound && wasPlaying && m_timelineTime != timeBefore && !m_core.GetScenes().IsPlaySessionActive()) {
            std::shared_ptr<const AnimationEventLibrary> file;
            const AnimationEventLibrary* sounds = m_document.Events(model);
            if (!sounds) { file = m_core.GetResources().GetModelEvents(model); sounds = file.get(); }
            if (const auto* list = sounds ? sounds->Find(animation.name) : nullptr)
                for (const auto& e : *list) {
                    if (!e.asset) continue;
                    const bool passed = wrapped ? (e.time > timeBefore || e.time <= m_timelineTime)
                                                : (e.time <= m_timelineTime && (e.time > timeBefore || (timeBefore <= 0.0f && e.time <= 0.0f)));
                    if (!passed) continue;
                    const AssetEntry* entry = m_core.GetAssets().FindByGuid(xresource::instance_guid{e.asset});
                    if (!entry || entry->type != AssetType::Audio) continue;
                    if (auto* audio = m_core.Systems().FindSystem<ECSAudioSystem>(); audio && audio->LoadPreview(entry->virtualPath)) audio->PlayPreview();
                    break;   // the preview holds one sound
                }
        }
        if (!m_timelineOpen) return;

        // ---- Transport ----
        const auto& io = ImGui::GetIO();
        const bool focused = ImGui::IsWindowFocused(ImGuiFocusedFlags_ChildWindows);
        if (ImGui::SmallButton("|<")) m_timelineTime = 0;
        ImGui::SameLine(); if (ImGui::SmallButton("<")) m_timelineTime = std::max(0.0f, std::round(m_timelineTime * fps - 1) / fps);
        ImGui::SameLine(); if (ImGui::SmallButton(m_timelinePlaying ? "Pause" : "Play") || (focused && !io.WantTextInput && ImGui::IsKeyPressed(ImGuiKey_Space, false))) {
            m_timelinePlaying = !m_timelinePlaying;
            if (m_timelinePlaying && m_timelineTime >= length) m_timelineTime = 0;
        }
        ImGui::SameLine(); if (ImGui::SmallButton(">")) m_timelineTime = std::min(length, std::round(m_timelineTime * fps + 1) / fps);
        ImGui::SameLine(); if (ImGui::SmallButton(">|")) m_timelineTime = length;
        ImGui::SameLine(); if (EditorWidgets::ToolbarToggle("Loop", m_timelineLoop)) m_timelineLoop = !m_timelineLoop;
        ImGui::SameLine(); if (EditorWidgets::ToolbarToggle("Snap", m_timelineSnap)) m_timelineSnap = !m_timelineSnap;
        ImGui::SetItemTooltip("Times snap to the clip's frames (hold Alt while dragging not to).");
        ImGui::SameLine(); if (EditorWidgets::ToolbarToggle("Pose entity", m_timelinePose)) m_timelinePose = !m_timelinePose;
        ImGui::SetItemTooltip("Outside Play, the selected entity shows the clip at the playhead (if it has this model). Nothing in the scene changes.");
        ImGui::SameLine(); if (EditorWidgets::ToolbarToggle("Sound", m_timelineSound)) m_timelineSound = !m_timelineSound;
        ImGui::SetItemTooltip("While the Timeline plays (outside Play), a sound dropped on an event is heard as the playhead passes it: "
                              "one at a time, at full volume, not placed in the world. Effects are not shown.");
        ImGui::SameLine();
        float current = m_timelineTime * fps;
        ImGui::SetNextItemWidth(70);
        if (ImGui::DragFloat("##Frame", &current, 0.25f, 0.0f, length * fps, "frame %.1f")) m_timelineTime = std::clamp(current / fps, 0.0f, length);
        ImGui::SameLine(); ImGui::SetNextItemWidth(55);
        ImGui::DragFloat("##Fps", &m_timelineFps, 0.25f, 1.0f, 240.0f, "%.0f fps");
        ImGui::SetItemTooltip("The clip's frame rate, for frame numbers and snapping (the Set 1 clips: 30).");
        if (m_timelineZoom > 1.001f) {
            ImGui::SameLine(); if (ImGui::SmallButton("Fit")) { m_timelineZoom = 1.0f; m_timelineScroll = 0.0f; }
            ImGui::SetItemTooltip("Show the whole clip again. The wheel zooms about the mouse; Shift + wheel or a middle drag moves the bar.");
        }
        if (!m_timelineNote.empty() && ImGui::GetTime() < m_timelineNoteUntil) { ImGui::SameLine(); ImGui::TextDisabled("%s", m_timelineNote.c_str()); }
        m_timelineTime = std::clamp(m_timelineTime, 0.0f, length);

        // Who else plays this clip: its events are the clip's, so they change for them too.
        {
            std::string here;
            for (uint32_t i = 0; i < c.states.size(); ++i) {
                if (static_cast<int>(i) == m_state) continue;
                const auto& s = c.states[i];
                bool uses = ResolveClip(*loaded, s.clip, s.clipName) == clip && !s.IsBlendTree();
                for (const auto& m : s.blend.motions) uses = uses || ResolveClip(*loaded, m.clip, m.clipName) == clip;
                if (uses) here += (here.empty() ? "" : ", ") + s.name;
            }
            const std::string key = std::to_string(model) + "|" + animation.name + "|" + std::to_string(m_asset);
            if (key != m_usedByKey) {   // other controllers, by clip name; worked out once per clip
                m_usedByKey = key; m_usedBy.clear();
                auto& resources = m_core.GetResources();
                for (const auto& info : resources.List(ResourceKind::AnimatorController)) {
                    if (info.id == m_asset) continue;
                    const auto other = resources.GetAnimatorController(info.id);
                    if (!other) continue;
                    const bool uses = std::any_of(other->states.begin(), other->states.end(), [&](const auto& s) {
                        return s.clipName == animation.name ||
                               std::any_of(s.blend.motions.begin(), s.blend.motions.end(), [&](const auto& m) { return m.clipName == animation.name; });
                    });
                    if (uses && m_usedBy.size() < 12) m_usedBy.push_back(info.name);
                }
            }
            if (!here.empty() || !m_usedBy.empty()) {
                std::string text = "Also played by ";
                if (!here.empty()) text += here + (m_usedBy.empty() ? "" : "; ");
                for (size_t i = 0; i < m_usedBy.size(); ++i) text += (i ? ", " : "") + m_usedBy[i];
                ImGui::PushStyleColor(ImGuiCol_Text, ImGui::GetStyleColorVec4(ImGuiCol_TextDisabled));
                ImGui::TextWrapped("%s: its events are the clip's, so they change there too.", text.c_str());
                ImGui::PopStyleColor();
            }
        }

        bool readable = true;
        AnimationEventLibrary* library = TimelineEvents(model, readable);
        if (!readable) {
            const auto why = m_eventsUnreadable.find(model);
            ImGui::PushStyleColor(ImGuiCol_Text, IM_COL32(255, 140, 110, 255));
            ImGui::TextWrapped("%s's events file cannot be read (%s). Fix or delete it, then Reload.", m_core.GetResources().GetName(model).c_str(),
                               why != m_eventsUnreadable.end() ? why->second.c_str() : "");
            ImGui::PopStyleColor();
        }
        const bool editable = !readOnly && library != nullptr;
        std::vector<AnimationClipEvent>* events = library ? FindClip(*library, animation.name) : nullptr;
        if (events && m_event >= static_cast<int>(events->size())) m_event = -1;
        if (!events) m_event = -1;

        // Events still called "Event" (the name a double-click gives): most likely left by accident. Said here for
        // this clip and counted for the model's other clips, so they can be found (22 Dec 2026).
        if (library) {
            int here = 0, elsewhere = 0; std::string where;
            for (const auto& [name, list] : library->clips) {
                const int n = static_cast<int>(std::count_if(list.begin(), list.end(), [](const auto& e) { return e.name == unnamedEvent; }));
                if (!n) continue;
                if (name == animation.name) here += n;
                else { elsewhere += n; if (where.size() < 90) where += (where.empty() ? "" : ", ") + name; }
            }
            if (here || elsewhere) {
                std::string text;
                if (here) text = std::to_string(here) + (here == 1 ? " event here is" : " events here are") + " still called \"Event\": name or delete " + (here == 1 ? "it" : "them") + ".";
                if (elsewhere) text += std::string(text.empty() ? "" : " ") + std::to_string(elsewhere) + " more on " + where + ".";
                ImGui::PushStyleColor(ImGuiCol_Text, IM_COL32(255, 160, 110, 255));
                ImGui::TextWrapped("%s", text.c_str());
                ImGui::PopStyleColor();
            }
        }

        // ---- The tracks: one row per name (in the order they first come), and a last row to add a new name ----
        std::vector<std::string> rows;
        if (events) for (const auto& e : *events) if (std::find(rows.begin(), rows.end(), e.name) == rows.end()) rows.push_back(e.name);
        rows.push_back(std::string());
        const float labels = 96.0f, ruler = 20.0f, rowHeight = std::max(20.0f, ImGui::GetTextLineHeight() + 8.0f);
        ImGui::BeginChild("##TimelineTracks", {0, 0}, ImGuiChildFlags_None, ImGuiWindowFlags_NoScrollWithMouse);   // the wheel zooms the bar
        const ImVec2 origin = ImGui::GetCursorScreenPos();
        const ImVec2 avail = ImGui::GetContentRegionAvail();
        const float contentHeight = ruler + rowHeight * static_cast<float>(rows.size()) + 4.0f;
        ImGui::InvisibleButton("##Tracks", {std::max(avail.x, 60.0f), std::max(avail.y, contentHeight)},
                               ImGuiButtonFlags_MouseButtonLeft | ImGuiButtonFlags_MouseButtonRight);
        const bool hovered = ImGui::IsItemHovered(), held = ImGui::IsItemActive();
        const float left = origin.x + labels, right = origin.x + std::max(avail.x, 60.0f) - 10.0f, width = std::max(20.0f, right - left);
        const float top = origin.y, tracksTop = top + ruler;
        // The part of the clip the bar shows: all of it at zoom 1, `visible` seconds from `scroll` when zoomed in.
        const float zoom = std::isfinite(m_timelineZoom) ? std::clamp(m_timelineZoom, 1.0f, 64.0f) : 1.0f;
        const float visible = length / zoom;
        const float scroll = std::isfinite(m_timelineScroll) ? std::clamp(m_timelineScroll, 0.0f, length - visible) : 0.0f;
        float nextZoom = zoom, nextScroll = scroll;   // the wheel and a middle drag change the next frame's view
        const auto X = [&](float t) { return left + (t - scroll) / visible * width; };
        const auto T = [&](float x) { return std::clamp(scroll + (x - left) / width * visible, 0.0f, length); };
        const auto snap = [&](float t) { return m_timelineSnap && !io.KeyAlt ? std::round(t * fps) / fps : t; };
        const auto rowY = [&](const std::string& name) {
            const auto it = std::find(rows.begin(), rows.end(), name);
            return tracksTop + rowHeight * (static_cast<float>(it - rows.begin()) + 0.5f);
        };
        const ImVec2 mouse = io.MousePos;
        if (hovered && io.MouseWheel != 0.0f) {
            if (io.KeyShift) nextScroll = scroll - io.MouseWheel * visible * 0.15f;
            else {   // zoom about the time under the mouse
                const float at = scroll + std::clamp((mouse.x - left) / width, 0.0f, 1.0f) * visible;
                nextZoom = std::clamp(zoom * std::pow(1.25f, io.MouseWheel), 1.0f, 64.0f);
                nextScroll = at - std::clamp((mouse.x - left) / width, 0.0f, 1.0f) * (length / nextZoom);
            }
        }
        if (hovered && ImGui::IsMouseDragging(ImGuiMouseButton_Middle, 0.0f)) nextScroll = scroll - io.MouseDelta.x / width * visible;
        // While playing zoomed in, the bar follows the playhead when it leaves the view.
        if (m_timelinePlaying && zoom > 1.001f && (m_timelineTime < scroll || m_timelineTime > scroll + visible)) nextScroll = m_timelineTime - visible * 0.1f;

        // What the mouse is over: an event (and which end of a window), or a row. Looked at on the frame of a
        // press too: ImGui makes the tracks active on the press itself, so "not held" would miss every click.
        int over = -1; TimelineDrag overPart = TimelineDrag::None;
        if (events && hovered && mouse.x >= left - 8.0f && mouse.x <= right + 8.0f)   // not under the names, where a zoomed-out-of-view event would be
            for (int i = static_cast<int>(events->size()) - 1; i >= 0 && over < 0; --i) {
                const auto& e = (*events)[i];
                const float y = rowY(e.name);
                if (std::abs(mouse.y - y) > rowHeight * 0.45f) continue;
                if (e.IsWindow()) {
                    const float a = X(e.time), b = std::max(X(std::min(length, e.time + e.duration)), a + 4.0f);
                    if (mouse.x < a - 4 || mouse.x > b + 4) continue;
                    over = i; overPart = std::abs(mouse.x - a) <= 5 ? TimelineDrag::Start : std::abs(mouse.x - b) <= 5 ? TimelineDrag::End : TimelineDrag::Move;
                } else if (std::abs(mouse.x - X(e.time)) <= 6) { over = i; overPart = TimelineDrag::Move; }
            }
        const int overRow = mouse.y >= tracksTop ? static_cast<int>((mouse.y - tracksTop) / rowHeight) : -1;
        const bool resizing = held ? m_timelineDrag == TimelineDrag::Start || m_timelineDrag == TimelineDrag::End
                                   : over >= 0 && (overPart == TimelineDrag::Start || overPart == TimelineDrag::End);
        if (editable && resizing) ImGui::SetMouseCursor(ImGuiMouseCursor_ResizeEW);

        // ---- Mouse ----
        if (ImGui::IsItemClicked(ImGuiMouseButton_Left)) {
            if (over >= 0) {
                m_event = over;
                m_timelineDrag = editable ? overPart : TimelineDrag::None;
                m_dragGrab = T(mouse.x) - (*events)[over].time;
            } else {
                if (mouse.y >= tracksTop) m_event = -1;   // a click on an empty track lets go of the selection
                m_timelineDrag = TimelineDrag::Scrub;
                m_timelinePlaying = false;
            }
        }
        if (held && m_timelineDrag == TimelineDrag::Scrub) m_timelineTime = snap(T(mouse.x));
        if (held && editable && events && m_event >= 0 && m_event < static_cast<int>(events->size()) &&
            ImGui::IsMouseDragging(ImGuiMouseButton_Left, 1.0f)) {
            auto& e = (*events)[m_event];
            const AnimationClipEvent before = e;
            const float end = std::min(length, e.time + e.duration);
            if (m_timelineDrag == TimelineDrag::Move)
                e.time = std::clamp(snap(T(mouse.x) - m_dragGrab), 0.0f, std::max(0.0f, length - (e.IsWindow() ? e.duration : 0.0f)));
            else if (m_timelineDrag == TimelineDrag::Start) {
                const float start = std::clamp(snap(T(mouse.x)), 0.0f, std::max(0.0f, end - frame));
                e.duration = end - start; e.time = start;
            } else if (m_timelineDrag == TimelineDrag::End) {
                const float shortest = std::min(e.time + frame, length);
                e.duration = std::max(frame * 0.5f, std::clamp(snap(T(mouse.x)), shortest, length) - e.time);
            }
            if (!SameEvent(before, e)) e.autoSource.clear();   // moved by hand: the tools leave it alone from now on
        }
        if (!held) m_timelineDrag = TimelineDrag::None;
        if (editable && hovered && over < 0 && overRow >= 0 && overRow < static_cast<int>(rows.size()) && ImGui::IsMouseDoubleClicked(ImGuiMouseButton_Left)) {
            AnimationClipEvent e;
            e.name = rows[overRow].empty() ? std::string(unnamedEvent) : rows[overRow];
            e.time = snap(T(mouse.x));
            auto& list = ClipList(*library, animation.name);
            list.push_back(e);
            events = &list;
            m_event = static_cast<int>(list.size()) - 1;
            m_timelineDrag = TimelineDrag::None;
        }
        if (hovered && ImGui::IsMouseClicked(ImGuiMouseButton_Right)) {
            if (over >= 0) m_event = over;
            m_contextTime = snap(T(mouse.x)); m_contextRow = overRow; m_contextOnEvent = over >= 0;
            ImGui::OpenPopup("Timeline actions");
        }
        if (ImGui::BeginPopup("Timeline actions")) {
            ImGui::BeginDisabled(!editable);
            const float contextTime = m_contextTime;
            const int contextRow = m_contextRow;
            const bool selected = m_contextOnEvent && events && m_event >= 0 && m_event < static_cast<int>(events->size());
            if (selected) {
                auto& e = (*events)[m_event];
                if (ImGui::MenuItem(e.IsWindow() ? "Make it a moment" : "Make it a window")) {
                    e.duration = e.IsWindow() ? 0.0f : std::max(frame, std::min(5 * frame, length - e.time));
                    e.autoSource.clear();
                }
                if (ImGui::MenuItem("Duplicate")) {
                    AnimationClipEvent copy = e; copy.autoSource.clear();
                    copy.time = std::min(length, e.time + frame);
                    events->push_back(copy); m_event = static_cast<int>(events->size()) - 1;
                }
                if (ImGui::MenuItem("Delete", "Delete")) { RemoveEvent(*library, animation.name, m_event); m_event = -1; events = FindClip(*library, animation.name); }
            } else {
                const std::string name = contextRow >= 0 && contextRow < static_cast<int>(rows.size()) && !rows[contextRow].empty() ? rows[contextRow] : std::string("Event");
                const auto add = [&](float duration) {
                    AnimationClipEvent e; e.name = name; e.time = contextTime; e.duration = duration;
                    auto& list = ClipList(*library, animation.name);
                    list.push_back(e); events = &list; m_event = static_cast<int>(list.size()) - 1;
                };
                if (ImGui::MenuItem(("Add a moment here (" + name + ")").c_str())) add(0.0f);
                if (ImGui::MenuItem(("Add a window here (" + name + ")").c_str())) add(std::max(frame, std::min(5 * frame, length - contextTime)));
                // The whole clip's events: to another clip, or to its mirror (..._L <-> ..._R), so a pair is done once.
                ImGui::Separator();
                const bool any = events && !events->empty();
                const auto note = [&](const std::string& text) { m_timelineNote = text; m_timelineNoteUntil = ImGui::GetTime() + 6.0; };
                if (ImGui::MenuItem("Copy this clip's events", nullptr, false, any)) {
                    m_eventClipboard = *events;
                    note("Copied " + std::to_string(events->size()) + " events: right-click another clip's track to paste them.");
                }
                if (ImGui::MenuItem(("Paste " + std::to_string(m_eventClipboard.size()) + " copied events (in place of this clip's)").c_str(), nullptr, false,
                                    !m_eventClipboard.empty())) {
                    const size_t put = PutEvents(*library, animation.name, m_eventClipboard, length, false);
                    events = FindClip(*library, animation.name); m_event = -1;
                    note("Pasted " + std::to_string(put) + " events.");
                }
                const std::string mirror = MirrorClipName(*loaded, animation.name);
                if (!mirror.empty()) {
                    float mirrorLength = length;
                    for (const auto& other : loaded->animations) if (other.name == mirror) mirrorLength = std::max(other.duration, 1e-4f);
                    const auto* theirs = FindClip(*library, mirror);
                    const std::string label = "Copy these events to " + mirror + " (in place of its " + std::to_string(theirs ? theirs->size() : 0) + ")";
                    if (ImGui::MenuItem(label.c_str(), nullptr, false, any)) {
                        const std::vector<AnimationClipEvent> mine = *events;   // PutEvents may move the lists
                        const size_t put = PutEvents(*library, mirror, mine, mirrorLength, true);
                        events = FindClip(*library, animation.name);
                        note("Copied " + std::to_string(put) + " events to " + mirror + (std::abs(mirrorLength - length) > frame ? " (its length differs: check them)." : "."));
                    }
                }
            }
            ImGui::EndDisabled();
            ImGui::EndPopup();
        }
        if (editable && events && m_event >= 0 && m_event < static_cast<int>(events->size()) && focused && !io.WantTextInput &&
            ImGui::IsKeyPressed(ImGuiKey_Delete, false)) {
            RemoveEvent(*library, animation.name, m_event); m_event = -1; events = FindClip(*library, animation.name);
        }

        // ---- Drawing ----
        auto* draw = ImGui::GetWindowDrawList();
        const ImVec2 end{origin.x + std::max(avail.x, 60.0f), origin.y + std::max(avail.y, contentHeight)};
        draw->AddRectFilled(origin, end, IM_COL32(26, 29, 35, 255));
        draw->AddRectFilled(origin, {end.x, tracksTop}, IM_COL32(36, 40, 48, 255));
        // Frames on the bar: a tick each frame where there is room, a number every few.
        const int frames = std::max(1, static_cast<int>(std::lround(length * fps)));
        const float perFrame = width / static_cast<float>(frames) * zoom;
        int every = 1;
        for (int step : {1, 2, 5, 10, 15, 30, 60, 120, 300}) { every = step; if (perFrame * static_cast<float>(step) >= 38.0f) break; }
        for (int f = 0; f <= frames; ++f) {
            const float x = X(std::min(length, static_cast<float>(f) / fps));
            const bool major = f % every == 0;
            if (x < left - 0.5f || x > right + 0.5f) continue;   // zoomed in: not in view
            if (!major && perFrame < 5.0f) continue;
            draw->AddLine({x, tracksTop - (major ? 9.0f : 4.0f)}, {x, tracksTop}, IM_COL32(150, 160, 175, 255));
            if (major) {
                draw->AddText({x + 2, top + 2}, IM_COL32(190, 198, 210, 255), std::to_string(f).c_str());
                draw->AddLine({x, tracksTop}, {x, end.y}, IM_COL32(40, 44, 52, 255));
            }
        }
        for (size_t r = 0; r < rows.size(); ++r) {
            const float y = tracksTop + rowHeight * static_cast<float>(r);
            draw->AddLine({origin.x, y + rowHeight}, {end.x, y + rowHeight}, IM_COL32(44, 48, 57, 255));
            const char* label = rows[r].empty() ? (editable ? "+ double-click" : "") : rows[r].c_str();
            draw->PushClipRect({origin.x, y}, {left - 4, y + rowHeight}, true);
            draw->AddText({origin.x + 4, y + (rowHeight - ImGui::GetTextLineHeight()) * 0.5f},
                          rows[r].empty() ? IM_COL32(120, 128, 140, 255) : rows[r] == unnamedEvent ? IM_COL32(255, 160, 110, 255) : IM_COL32(225, 229, 236, 255), label);
            draw->PopClipRect();
        }
        draw->AddLine({left, top}, {left, end.y}, IM_COL32(70, 76, 88, 255));
        draw->AddLine({right, top}, {right, end.y}, IM_COL32(70, 76, 88, 255));
        draw->PushClipRect({left - 8.0f, top}, {right + 8.0f, end.y}, true);   // zoomed in: nothing drawn over the names
        // ---- The state's blends, on the bar (22 Dec 2026) ----
        // Where this state starts to blend out by itself (a transition with an exit time: orange, and a line down the
        // tracks) and how long it blends in (green), in the clip's own seconds: a fade of d seconds covers d x the
        // state's speed of the clip. So a Cancel or a Hit can be put against the blends. Not for a blend tree.
        if (!tree) {
            const auto& s = c.states[m_state];
            const float authored = AuthoredSpeed(c, s);
            const float rate = std::abs(authored);
            struct Band { float from, to; bool out; std::string text; };
            std::vector<Band> bands;
            if (authored > 1e-4f && std::isfinite(rate))
                for (const auto& t : c.transitions) {
                    if (!std::isfinite(t.duration) || t.duration < 0.0f) continue;
                    const float fade = t.duration * rate;
                    if (t.from == static_cast<uint32_t>(m_state) && t.hasExitTime && t.to < c.states.size() && std::isfinite(t.exitTime)) {
                        float leave = std::max(0.0f, t.exitTime);
                        if (s.loop && leave > 1.0f) { leave -= std::floor(leave); if (leave <= 0.0f) leave = 1.0f; }
                        const float at = std::min(leave, 1.0f) * length;
                        bands.push_back({at, at + fade, true, "Blends out to " + c.states[t.to].name + " from frame " + FrameText(at, fps) +
                                                               ", over " + FrameText(fade, fps) + " frames of the clip (" + std::to_string(t.duration).substr(0, 5) + " s)"});
                    } else if (t.to == static_cast<uint32_t>(m_state) && t.from != static_cast<uint32_t>(m_state) && !t.keepPhase && fade > 0.0f) {
                        const float at = std::clamp(t.offset, 0.0f, 1.0f) * length;
                        const bool known = std::any_of(bands.begin(), bands.end(), [&](const Band& b) { return !b.out && std::abs(b.from - at) < 1e-4f && std::abs(b.to - at - fade) < 1e-4f; });
                        if (!known && bands.size() < 12)
                            bands.push_back({at, at + fade, false, "Blends in over " + FrameText(fade, fps) + " frames of the clip (" + std::to_string(t.duration).substr(0, 5) + " s)" +
                                                                    (t.from < c.states.size() ? ", from " + c.states[t.from].name : t.from == InvalidModelIndex ? ", from Any State" : "")});
                    }
                }
            for (const auto& b : bands) {
                const float a = X(std::min(b.from, length)), z = std::max(X(std::min(b.to, length)), a + 2.0f);
                const ImU32 colour = b.out ? IM_COL32(255, 165, 70, 220) : IM_COL32(110, 200, 130, 220);
                draw->AddRectFilled({a, tracksTop - (b.out ? 6.0f : 3.0f)}, {z, tracksTop - (b.out ? 3.0f : 0.0f)}, colour);
                if (b.out) draw->AddLine({a, tracksTop}, {a, end.y}, IM_COL32(255, 165, 70, 90));
                if (hovered && mouse.y >= tracksTop - 9.0f && mouse.y <= tracksTop + 1.0f && mouse.x >= a - 2.0f && mouse.x <= z + 2.0f)
                    ImGui::SetTooltip("%s", b.text.c_str());
            }
        }
        if (events)
            for (int i = 0; i < static_cast<int>(events->size()); ++i) {
                const auto& e = (*events)[i];
                const float y = rowY(e.name);
                const bool selected = i == m_event, hot = i == over && !held;   // no hover mark while dragging
                const bool unnamed = e.name == unnamedEvent;   // left by a double-click? marked in orange
                const ImU32 outline = selected ? IM_COL32(255, 255, 255, 255) : hot ? IM_COL32(255, 230, 160, 255) : unnamed ? IM_COL32(255, 120, 70, 255) : IM_COL32(20, 22, 26, 255);
                const int alpha = e.autoSource.empty() ? 255 : 190;   // made by a tool: a little dimmer
                if (e.IsWindow()) {
                    const float a = X(e.time), b = std::max(X(std::min(length, e.time + e.duration)), a + 4.0f);
                    draw->AddRectFilled({a, y - rowHeight * 0.32f}, {b, y + rowHeight * 0.32f}, IM_COL32(95, 155, 225, alpha), 3);
                    draw->AddRect({a, y - rowHeight * 0.32f}, {b, y + rowHeight * 0.32f}, outline, 3, 0, selected ? 2.0f : 1.0f);
                } else {
                    const float x = X(e.time), s = rowHeight * 0.3f;
                    draw->AddQuadFilled({x, y - s}, {x + s, y}, {x, y + s}, {x - s, y}, IM_COL32(240, 208, 125, alpha));
                    draw->AddQuad({x, y - s}, {x + s, y}, {x, y + s}, {x - s, y}, outline, selected ? 2.0f : 1.0f);
                }
                if (hot) {
                    ImGui::BeginTooltip();
                    ImGui::Text("%s%s%s, frame %s%s", e.name.c_str(), e.text.empty() ? "" : " ", e.text.c_str(), FrameText(e.time, fps).c_str(),
                                e.IsWindow() ? (" for " + FrameText(e.duration, fps) + " frames").c_str() : "");
                    if (!e.autoSource.empty()) ImGui::TextDisabled("Made by Tools/animation_events.py (%s); change it and it is yours.", e.autoSource.c_str());
                    if (unnamed) ImGui::TextColored({1.0f, 0.63f, 0.43f, 1.0f}, "Still called \"Event\": give it a name, or delete it.");
                    ImGui::EndTooltip();
                }
            }
        const float head = X(m_timelineTime);
        draw->AddLine({head, top}, {head, end.y}, IM_COL32(255, 96, 80, 255), 1.5f);
        draw->AddTriangleFilled({head - 5, top}, {head + 5, top}, {head, top + 8}, IM_COL32(255, 96, 80, 255));
        draw->PopClipRect();
        m_timelineZoom = nextZoom;
        m_timelineScroll = std::isfinite(nextScroll) ? std::clamp(nextScroll, 0.0f, length - length / nextZoom) : 0.0f;
        ImGui::EndChild();

        // ---- The selected entity, posed at the playhead (Edit mode only) ----
        if (m_timelinePose && !m_core.GetScenes().IsPlaySessionActive()) {
            const auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR);
            const auto entity = inspector ? inspector->GetSelectedEntity() : kNullEntity;
            const auto& world = m_core.GetWorld();
            const auto* renderer = world.IsAlive(entity) ? world.Read<MeshRenderer>(entity) : nullptr;
            if (renderer && renderer->modelAsset == model && world.Read<AnimatedModel>(entity))
                if (auto* system = m_core.Systems().FindSystem<AnimatedModelSystem>()) system->PreviewClip(entity, clip, m_timelineTime);
        }
    }

    void AnimatorPanel::DrawEventDetails(bool readOnly) {
        if (m_event < 0) return;
        uint64_t model = 0; uint32_t clip = InvalidModelIndex;
        if (!TimelineClip(model, clip)) { m_event = -1; return; }
        const auto loaded = m_core.GetResources().GetModel(model);
        auto* library = m_document.Events(model);
        if (!loaded || !library) { m_event = -1; return; }
        const std::string& clipName = loaded->animations[clip].name;
        auto* events = FindClip(*library, clipName);
        if (!events || m_event >= static_cast<int>(events->size())) { m_event = -1; return; }
        auto& e = (*events)[m_event];
        const float length = std::max(loaded->animations[clip].duration, 1e-4f);
        const float fps = std::isfinite(m_timelineFps) ? std::clamp(m_timelineFps, 1.0f, 240.0f) : 30.0f;
        const AnimationClipEvent before = e;
        ImGui::SeparatorText("Event");
        ImGui::TextDisabled("On %s (every state that plays it)", clipName.c_str());
        ImGui::BeginDisabled(readOnly);
        ImGui::SetNextItemWidth(-60); EditText("##EventName", e.name, 64);
        ImGui::SameLine();
        if (ImGui::BeginCombo("##CommonNames", "Name", ImGuiComboFlags_NoPreview | ImGuiComboFlags_PopupAlignLeft)) {
            for (const char* name : commonNames) if (ImGui::Selectable(name, e.name == name)) e.name = name;
            ImGui::EndCombo();
        }
        ImGui::SetItemTooltip("The usual names, so Hit is not hit in one clip and Hit in the next.");
        if (e.name.empty()) ImGui::TextColored({1.0f, 0.55f, 0.43f, 1.0f}, "A name is needed to save.");
        else if (e.name == unnamedEvent) ImGui::TextColored({1.0f, 0.63f, 0.43f, 1.0f}, "Still the name a double-click gives: choose one.");
        bool window = e.IsWindow();
        if (ImGui::RadioButton("Moment", !window) && window) e.duration = 0.0f;
        ImGui::SameLine();
        if (ImGui::RadioButton("Window", window) && !window) e.duration = std::max(1.0f / fps, std::min(5.0f / fps, length - e.time));
        float at = e.time * fps;
        ImGui::SetNextItemWidth(-90);
        if (ImGui::DragFloat("At frame", &at, 0.1f, 0.0f, length * fps, "%.1f")) e.time = std::clamp(at / fps, 0.0f, length);
        ImGui::TextDisabled("%.3f s into the clip (%.3f s long)", e.time, length);
        if (e.IsWindow()) {
            float frames = e.duration * fps;
            ImGui::SetNextItemWidth(-90);
            if (ImGui::DragFloat("Frames long", &frames, 0.1f, 0.5f, std::max(0.5f, (length - e.time) * fps), "%.1f"))
                e.duration = std::clamp(frames / fps, 0.5f / fps, std::max(0.5f / fps, length - e.time));
        }
        ImGui::SetNextItemWidth(-90); ImGui::DragFloat("Number", &e.number, 0.01f);
        ImGui::SetItemTooltip("A free number for whoever hears it. With a sound or an effect below: its volume (0..1) or size; 0 = 1.");
        ImGui::SetNextItemWidth(-90); EditText("Text", e.text, 256);
        ImGui::SetItemTooltip("Free text for whoever hears it: a foot (L, R), a socket ... With a sound or an effect below: the bone (Marker_Muzzle) or foot it plays at; empty = the part itself.");
        const std::string assetName = e.asset ? m_core.GetResources().GetName(e.asset) : std::string("Asset: none (drop one here)");
        ImGui::Button(assetName.c_str(), {-1, 0});
        if (ImGui::BeginDragDropTarget()) {
            if (const ImGuiPayload* payload = ImGui::AcceptDragDropPayload(EditorWidgets::kAssetPayload)) {
                const std::string path(static_cast<const char*>(payload->Data));
                if (const auto id = m_core.GetResources().GetIdForPath(path)) e.asset = id;
            }
            ImGui::EndDragDropTarget();
        }
        ImGui::SetItemTooltip("A sound or an effect prefab to play when the event comes (the mech's and the golems' parts play them; "
                              "another actor needs an AnimationCuePlayer), or any asset for a script: drag one here from Assets.");
        if (e.asset) {
            // What the game does with it (AnimationCues.cs plays sounds and prefabs; anything else is for a script).
            const AssetEntry* entry = m_core.GetAssets().FindByGuid(xresource::instance_guid{e.asset});
            const AssetType type = entry ? entry->type : AssetType::Unknown;
            const char* where = e.text.empty() ? "at the part" : "at the bone or foot in Text";
            if (type == AssetType::Audio) ImGui::TextDisabled("Plays this sound %s%s.", where, e.IsWindow() ? ", when the window begins" : "");
            else if (type == AssetType::Prefab) ImGui::TextDisabled("Plays this effect %s%s.", where, e.IsWindow() ? ", when the window begins" : "");
            else ImGui::TextColored({1.0f, 0.55f, 0.43f, 1.0f}, "Not a sound or a prefab: nothing plays it by itself.");
            if (ImGui::SmallButton("Clear asset")) e.asset = 0;
        }
        if (!e.autoSource.empty())
            ImGui::TextWrapped("Made by Tools/animation_events.py (%s): running it again replaces it, unless it is changed here.", e.autoSource.c_str());
        if (!SameEvent(before, e)) e.autoSource.clear();   // changed by hand: it is yours now
        const bool remove = ImGui::Button("Delete event");
        ImGui::EndDisabled();
        if (remove && !readOnly) { RemoveEvent(*library, clipName, m_event); m_event = -1; }
        ImGui::Separator();
    }
}
