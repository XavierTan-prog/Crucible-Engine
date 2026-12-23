/*************************************************************************
* \file:         AnimationEvents.h
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          20 December 2026
* \version       1.0
* \brief         Events on animation clips (animation plan step 3): what they
*                are, the file they live in, and the tracker that says which
*                of them a playing clip has just passed.
*
* \details
*    An event belongs to a CLIP, not to a controller state: a hit frame is a
*    fact about the clip, so every controller that plays the clip agrees. A
*    model's clips' events live beside the model, by clip name:
*
*        Models/Golem model/LEGS_Biped.glb           the model
*        Models/Golem model/LEGS_Biped.animevents    its clips' events
*
*    ResourceManager::GetModelEventTable reads it (a Text asset: Cook ships
*    it, and it hot reloads), AnimatorInstance says what its clips did each
*    update (EventSpans), and AnimatedModelSystem runs this tracker and sends
*    what fired on the engine bus (AnimationEventMessage.h); scripts get
*    EntityScript.OnAnimationEvent.
*
*    Two kinds, both on the clip's own clock (seconds into the clip):
*      - a MOMENT (duration 0): Hit, Fire, Footstep ... sent once as the
*        clock passes it;
*      - a WINDOW (duration > 0): Active, Trail, Cancel ... "Began" when the
*        clock enters it, "Ended" when it leaves. Every Began gets its Ended
*        (unless the entity is destroyed). A window ends at the clip's end at
*        the latest; on a loop it ends and begins again every cycle.
*    Each carries a free number, text and asset id for whoever hears it (a
*    footstep's side, a cue's effect prefab ...).
*
*    When an event fires (AnimationEventTracker::Track):
*      - as the clock passes it: a long frame fires every event passed, in
*        order; a looping clip fires them every cycle (at most 4 cycles in one
*        frame); a clip played backwards fires them backwards;
*      - Speed 0 (hit stop) and Pause: nothing passes, nothing fires;
*      - a state entered exactly on an event fires it (an attack's frame 0);
*        a state entered in the middle of a window opens it (Began);
*      - only ONE clip is the source at a time (AnimatorInstance): the newest
*        state, from the moment it is entered (during a crossfade, the state
*        being faded TO), and for a blend tree its heaviest motion. A window
*        still open when its clip stops being the source ends then.
*
*    The file (version 1):
*        {"version": 1, "model": "LEGS_Biped",
*         "clips": {"LegsBiped_Jog": [
*             {"name": "Footstep", "time": 0.0, "text": "L"},
*             {"name": "Cancel", "time": 0.8, "duration": 0.2}]}}
*    Optional keys per event: duration, number, text, asset, auto (which tool
*    made it: a tool replaces only its own events, so events added by hand
*    survive the tool being run again).
**************************************************************************/
#pragma once
#include "EngineExport.h"
#include <cstdint>
#include <memory>
#include <span>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

#ifdef _MSC_VER
#pragma warning(push)
#pragma warning(disable : 4251)   // STL members in exported types; Engine.dll and its clients share one toolchain
#endif

namespace Crucible {
    struct ModelResource;

    struct AnimationClipEvent {
        std::string name;          // "Hit", "Footstep" ...: 1..64 characters
        float time = 0.0f;         // seconds into the clip, >= 0
        float duration = 0.0f;     // 0 = a moment; > 0 = a window from time to time + duration
        float number = 0.0f;       // free payload
        std::string text;          // free payload (a side, a socket ...), up to 256 characters
        std::uint64_t asset = 0;   // free payload: an asset id (an effect prefab, a sound), or 0
        std::string autoSource;    // the tool that made it ("feet", "markers"); empty = made by hand
        bool IsWindow() const { return duration > 0.0f; }
    };

    // One model's clips' events, by clip name, each clip's in time order.
    struct ENGINE_API AnimationEventLibrary {
        std::string model;   // informational: the model's name
        std::vector<std::pair<std::string, std::vector<AnimationClipEvent>>> clips;
        const std::vector<AnimationClipEvent>* Find(const std::string& clip) const;
        std::size_t EventCount() const;
    };

    struct AnimationEventDecodeResult {
        bool ok = false;
        AnimationEventLibrary library;
        std::string error;
    };

    // Limits: 1 MiB of file, 4096 clips, 1024 events a clip.
    inline constexpr std::size_t MaxAnimationEventBytes = 1u << 20;
    ENGINE_API AnimationEventDecodeResult DecodeAnimationEvents(std::span<const unsigned char> bytes);
    ENGINE_API std::string EncodeAnimationEvents(const AnimationEventLibrary& library);   // clips by name, events by time
    ENGINE_API bool ValidateAnimationEvents(const AnimationEventLibrary& library, std::string& error);
    ENGINE_API bool SameAnimationEvents(const AnimationEventLibrary& a, const AnimationEventLibrary& b);
    // Puts each clip's events in time order (stable) and the clips in name order.
    ENGINE_API void SortAnimationEvents(AnimationEventLibrary& library);

    // The events of each of a model's clips, by clip number: the engine's view of the file.
    struct ENGINE_API ClipEventTable {
        std::vector<std::vector<AnimationClipEvent>> byClip;
        std::vector<std::string> clipNames;   // the model's clip names, by number (for the messages)
        bool Empty() const;
    };
    // Clips named in the file but missing from the model, and events past their clip's end (they
    // fire at the end), are reported in `warnings`.
    ENGINE_API std::shared_ptr<const ClipEventTable> BuildClipEventTable(const ModelResource& model,
        const AnimationEventLibrary& library, std::vector<std::string>* warnings = nullptr);

    enum class AnimationEventKind : std::uint8_t { Moment = 0, Began = 1, Ended = 2 };
    ENGINE_API const char* ToString(AnimationEventKind kind);

    inline constexpr std::uint32_t NoAnimatorState = 0xFFFFFFFFu;

    // A number for one playing of a clip (a state entered, a clip started): never 0, never the same
    // twice in the program's life.
    ENGINE_API std::uint64_t NewClipPlayingSerial();

    // What one playing clip did in one update, for its events.
    struct ClipEventSpan {
        std::uint64_t serial = 0;          // which playing (NewClipPlayingSerial)
        std::uint32_t clip = 0;            // model clip number
        std::uint32_t state = NoAnimatorState;   // informational: the controller state playing it
        std::string_view stateName;        // informational: its name (points into the controller; valid until its next update)
        float duration = 0.0f;             // the clip's length, seconds
        // Where the clock was and is, in cycles of the clip counted in the direction it plays
        // (ClipEventCursor): 0.5 = half way through. `to` >= `from`.
        double from = 0.0, to = 0.0;
        bool loop = true;
        bool reverse = false;              // the clip plays backwards: its clock runs from its end
        bool fresh = false;                // its first update: an event exactly at `from` fires too
    };

    // Follows one playing of a clip for its events: where it is, in cycles counted in the direction
    // it plays (so a backwards clip's position also grows).
    struct ENGINE_API ClipEventCursor {
        std::uint64_t serial = 0;   // 0 = nothing playing
        double position = 0.0;
        int direction = 1;          // +1 forwards, -1 backwards
        bool pending = false;       // started, not reported yet
        bool fresh = false;         // its first report includes the starting place
        // A new playing at `position` (0..1, the place in the cycle it starts at, counted in the
        // direction it plays); direction 0 = forwards until it moves.
        void Start(double position, int direction);
        // Moves on `travel` cycles (negative or not finite = 0) played in `direction` (+1 / -1; 0 = as
        // before). A change of direction first mirrors the place (the clip turns round where it is).
        // Returns where it starts from.
        double Move(double travel, int direction, bool loop);
    };

    struct FiredClipEvent {
        AnimationClipEvent event;          // a copy, so an Ended still names its window after a reload
        std::uint32_t clip = 0;            // model clip number
        std::uint32_t index = 0;           // the event's place in its clip's list
        std::uint32_t state = NoAnimatorState;
        AnimationEventKind kind = AnimationEventKind::Moment;
        std::uint64_t serial = 0;          // which playing of the clip
        std::string clipName, stateName;   // as they were when it fired (or, for an Ended, when its window began)
    };

    // Says which events a moving clip passed. One per animated thing; it remembers the windows it
    // opened so that it can end them.
    class ENGINE_API AnimationEventTracker {
    public:
        // One update's span of the source clip (null: nothing is on screen). `table` may be null (no
        // events). Appends, in order: windows ended because their clip is no longer the source or
        // their table changed (a reload); then what the clock passed, in the order passed; then
        // windows the clock is inside but did not pass the start of (opened) or has left (ended).
        // Call it once per span, in order (AnimatorInstance::EventSpans).
        void Track(const std::shared_ptr<const ClipEventTable>& table, const ClipEventSpan* span,
                   std::vector<FiredClipEvent>& out);
        // Ends every open window (Ended), as for a span of nothing.
        void EndAll(std::vector<FiredClipEvent>& out);
        // Forgets the open windows without sending Ended (a new play session).
        void Clear();
        std::size_t OpenWindows() const { return m_open.size(); }
    private:
        struct Open { std::uint64_t serial; std::uint32_t clip, index, state; AnimationClipEvent event; std::string clipName, stateName; };
        struct Crossing { double cycle, at; int rank; std::uint32_t index; AnimationEventKind kind; };
        bool IsOpen(std::uint64_t serial, std::uint32_t clip, std::uint32_t index) const;
        void Close(std::size_t open, std::vector<FiredClipEvent>& out);
        void Fire(const ClipEventSpan& span, std::uint32_t index, AnimationEventKind kind, std::vector<FiredClipEvent>& out);
        std::vector<Open> m_open;
        std::shared_ptr<const ClipEventTable> m_table;   // the table the open windows came from
        std::vector<Crossing> m_crossings;               // scratch
    };
}

#ifdef _MSC_VER
#pragma warning(pop)
#endif
