/*************************************************************************
* \file:         Profiler.cpp
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          4 December 2026
* \version       1.1
* \brief
*                The profiler's rows, its once-a-frame bookkeeping, and the
*                table it writes to the log. See Profiler.h.
*
* \details
*                Each row adds up its time for the current frame. EndFrame
*                moves that into the window (a few seconds of frames), and
*                when the window is full its average and worst frame are
*                published, and logged if CRU_PROFILE is set.
*
* \history
*    -v1.0       first version
*    -v1.1       WindowCount; Row gives the short display name
*
**************************************************************************/
#include "Profiler.h"

// STL
#include <algorithm>
#include <atomic>
#include <chrono>
#include <cstdlib>
#include <deque>
#include <string>
#include <string_view>
#include <thread>
#include <vector>

// Crucible engine
#include "Logger.h"

namespace {

    using Clock = std::chrono::steady_clock;
    using Crucible::Debug::ProfileGroup;
    using Crucible::Debug::ProfileSlot;

    constexpr ProfileSlot kNoSlot = 0xFFFF;     // "no row": Add ignores it

    // Results refresh this often when nothing is being logged (for a panel).
    constexpr float kDefaultWindowSeconds = 1.0f;

    // The Systems and Scopes sections list only the slowest rows; the rest
    // are summed into one "+N more" line so the table stays readable.
    constexpr std::size_t kMaxListed = 12;

    struct Slot {

        std::string  name;
        ProfileGroup group       = ProfileGroup::Scope;

        std::int64_t frameTicks  = 0;       // this frame so far
        std::int64_t windowTicks = 0;       // every finished frame of the window, added up
        std::int64_t worstTicks  = 0;       // the window's slowest single frame

        float        averageMs   = 0.0f;    // the last finished window
        float        worstMs     = 0.0f;

    };  // SLOT STRUCT

    struct State {

        // A deque, not a vector: adding a row never moves the others, so the
        // name pointers handed out by Profiler::Row stay valid.
        std::deque<Slot>         slots;
        std::vector<ProfileSlot> bySystem;          // schedule index -> row

        std::int64_t  frameStart       = 0;
        std::int64_t  windowStart      = 0;
        std::int64_t  windowFrameTicks = 0;
        std::int64_t  windowWorstFrame = 0;
        std::uint32_t windowFrames     = 0;

        float         frameAverageMs   = 0.0f;      // the last finished window
        float         frameWorstMs     = 0.0f;
        std::uint32_t publishedFrames  = 0;
        std::uint32_t windowCount      = 0;         // windows published so far

        float         windowSeconds    = kDefaultWindowSeconds;
        bool          logging          = false;
        bool          started          = false;     // the first EndFrame has run

        std::thread::id   mainThread{};
        std::atomic<bool> warnedThread{ false };    // atomic: written by the wrong thread, by definition

    };  // STATE STRUCT

    // Built on first use, so a CRU_PROFILE_SCOPE in another file's static
    // initialisation can't run before it exists.
    State& GetState() {
        static State state;
        return state;
    }

    double ToMs(std::int64_t ticks) {
        // Wrapping the count back in Clock::duration restores its unit (see ScopedTimer.cpp).
        return std::chrono::duration<double, std::milli>(Clock::duration{ ticks }).count();
    }

    // False (with one warning) on any thread but the main one, once it is known.
    // The rows are plain numbers with no locking, which is only safe on one thread.
    bool OnMainThread(State& s) {
        if (!s.started || std::this_thread::get_id() == s.mainThread) return true;
        if (!s.warnedThread.exchange(true))
            CRU_WARN("[Profiler] called from a worker thread - ignored; the profiler is main-thread only");
        return false;
    }

    /*!
        \brief
        CRU_PROFILE in seconds, or 0 when it is unset or not a positive number.
        _dupenv_s on Windows because MSVC warns about getenv (as Assetmanager.cpp does).
    */
    float ReadLogInterval() {

        std::string text;
#ifdef _WIN32
        char*  value = nullptr;
        size_t size  = 0;
        if (_dupenv_s(&value, &size, "CRU_PROFILE") == 0 && value != nullptr) {
            text = value;
            std::free(value);
        }
#else
        if (const char* value = std::getenv("CRU_PROFILE")) text = value;
#endif
        if (text.empty()) return 0.0f;

        char* end = nullptr;
        const float seconds = std::strtof(text.c_str(), &end);
        if (end == text.c_str() || !(seconds > 0.0f)) return 0.0f;     // not a number, zero, negative or NaN
        return std::clamp(seconds, 0.5f, 600.0f);

    }   // ReadLogInterval()

    // A system's name without the "Crucible::" every engine system starts with,
    // so the column is about the system. Display only: the row keeps the full
    // name, which SystemSlot compares against every frame.
    const char* ShortName(const std::string& name) {
        constexpr std::string_view kPrefix = "Crucible::";
        return name.starts_with(kPrefix) ? name.c_str() + kPrefix.size() : name.c_str();
    }

    // One line per row: name, average, worst, share of the frame.
    void LogRow(const char* name, std::size_t width, float averageMs, float worstMs, float frameMs) {
        const float share = frameMs > 0.0f ? 100.0f * averageMs / frameMs : 0.0f;
        CRU_INFO("[Profiler]   {:<{}} {:>8.3f} {:>9.3f} {:>6.1f}%", name, width, averageMs, worstMs, share);
    }

    // A section of the table: its rows as given, or the slowest kMaxListed plus a "+N more" line.
    void LogSection(const char* title, std::vector<const Slot*> rows, bool slowestFirst, std::size_t width, float frameMs) {

        if (rows.empty()) return;
        CRU_INFO("[Profiler] {:<{}} {:>8} {:>9} {:>7}", title, width + 2, "avg ms", "worst ms", "frame");

        if (slowestFirst) {
            std::stable_sort(rows.begin(), rows.end(),
                [](const Slot* a, const Slot* b) { return a->averageMs > b->averageMs; });
        }

        const std::size_t shown = slowestFirst ? std::min(rows.size(), kMaxListed) : rows.size();
        for (std::size_t i = 0; i < shown; ++i)
            LogRow(ShortName(rows[i]->name), width, rows[i]->averageMs, rows[i]->worstMs, frameMs);

        if (shown < rows.size()) {
            float restMs = 0.0f;
            for (std::size_t i = shown; i < rows.size(); ++i) restMs += rows[i]->averageMs;
            const std::string more = "+" + std::to_string(rows.size() - shown) + " more";
            LogRow(more.c_str(), width, restMs, 0.0f, frameMs);
        }

    }   // LogSection()

    /*!
        \brief
        Writes the last window as a table: a summary line, then Phases in frame
        order (plus any time no phase covered), then the slowest Systems and Scopes.
    */
    void LogTable(const State& s, double windowMs) {

        const float frameMs = s.frameAverageMs;
        CRU_INFO("[Profiler] ---- {:.1f} s, {} frames: {:.2f} ms average ({:.0f} fps), {:.2f} ms worst ----",
                 windowMs / 1000.0, s.publishedFrames, frameMs, frameMs > 0.0f ? 1000.0f / frameMs : 0.0f, s.frameWorstMs);

        std::vector<const Slot*> phases, systems, scopes;
        std::size_t width = 16;
        float phaseMs = 0.0f;
        for (const Slot& slot : s.slots) {
            if (slot.averageMs <= 0.0f && slot.worstMs <= 0.0f) continue;    // didn't run this window
            width = std::max(width, std::string_view(ShortName(slot.name)).size());
            switch (slot.group) {
            case ProfileGroup::Phase:  phases.push_back(&slot); phaseMs += slot.averageMs; break;
            case ProfileGroup::System: systems.push_back(&slot); break;
            case ProfileGroup::Scope:  scopes.push_back(&slot);  break;
            }
        }
        width = std::min<std::size_t>(width, 40);

        LogSection("Phases", phases, false, width, frameMs);
        // Time between the phases: if this grows, something new runs outside them.
        if (!phases.empty() && frameMs - phaseMs > 0.05f)
            LogRow("(outside every phase)", width, frameMs - phaseMs, 0.0f, frameMs);
        LogSection("Systems", systems, true, width, frameMs);
        LogSection("Scopes",  scopes,  true, width, frameMs);

    }   // LogTable()

}   // ANONYMOUS NAMESPACE

namespace Crucible::Debug {

    ProfileSlot Profiler::Register(const char* name, ProfileGroup group) {

        State& s = GetState();
        if (!OnMainThread(s)) return kNoSlot;
        if (name == nullptr) name = "(unnamed)";

        // Linear, but only ever run once per call site or system.
        for (std::size_t i = 0; i < s.slots.size(); ++i)
            if (s.slots[i].group == group && s.slots[i].name == name) return static_cast<ProfileSlot>(i);

        if (s.slots.size() >= kNoSlot) return kNoSlot;
        Slot slot;
        slot.name  = name;
        slot.group = group;
        s.slots.push_back(std::move(slot));
        return static_cast<ProfileSlot>(s.slots.size() - 1);

    }   // Profiler::Register()

    ProfileSlot Profiler::SystemSlot(std::size_t index, const char* name) {

        State& s = GetState();
        if (!OnMainThread(s) || name == nullptr) return kNoSlot;

        if (index >= s.bySystem.size()) s.bySystem.resize(index + 1, kNoSlot);
        ProfileSlot& slot = s.bySystem[index];

        // Checked by name every call because the schedule is rebuilt when a system
        // is registered, and a system can then sit at another index.
        if (slot == kNoSlot || s.slots[slot].name != name) slot = Register(name, ProfileGroup::System);
        return slot;

    }   // Profiler::SystemSlot()

    void Profiler::Add(ProfileSlot slot, std::int64_t ticks) {
        State& s = GetState();
        if (slot >= s.slots.size() || !OnMainThread(s)) return;
        s.slots[slot].frameTicks += ticks;
    }

    std::int64_t Profiler::Now() {
        return Clock::now().time_since_epoch().count();
    }

    /*!
        \brief
        Closes a frame: every row's frame total goes into the window. When the
        window has lasted long enough, its averages are published (and logged
        if CRU_PROFILE is set) and a new window starts.
    */
    void Profiler::EndFrame() {

        State& s = GetState();
        const std::int64_t now = Now();

        // The first call only starts the clock: what ran before it was not a whole frame.
        if (!s.started) {
            s.started    = true;
            s.mainThread = std::this_thread::get_id();
            const float interval = ReadLogInterval();
            s.logging       = interval > 0.0f;
            s.windowSeconds = s.logging ? interval : kDefaultWindowSeconds;
            if (s.logging) CRU_INFO("[Profiler] CRU_PROFILE is set: a timing table every {:.1f} s", interval);
            for (Slot& slot : s.slots) slot.frameTicks = 0;
            s.frameStart  = now;
            s.windowStart = now;
            return;
        }

        if (!OnMainThread(s)) return;

        // CLOSE THE FRAME ------------------------------------------------------ //
        const std::int64_t frameTicks = now - s.frameStart;
        s.frameStart        = now;
        s.windowFrameTicks += frameTicks;
        s.windowWorstFrame  = std::max(s.windowWorstFrame, frameTicks);
        ++s.windowFrames;

        for (Slot& slot : s.slots) {
            slot.windowTicks += slot.frameTicks;
            slot.worstTicks   = std::max(slot.worstTicks, slot.frameTicks);
            slot.frameTicks   = 0;
        }

        const double windowMs = ToMs(now - s.windowStart);
        if (windowMs < static_cast<double>(s.windowSeconds) * 1000.0) return;

        // PUBLISH THE WINDOW --------------------------------------------------- //
        // Averages are per frame over every frame of the window, so a row that only
        // runs now and then shows its real share of the frame, not its cost per run.
        const double frames = static_cast<double>(s.windowFrames);
        for (Slot& slot : s.slots) {
            slot.averageMs   = static_cast<float>(ToMs(slot.windowTicks) / frames);
            slot.worstMs     = static_cast<float>(ToMs(slot.worstTicks));
            slot.windowTicks = 0;
            slot.worstTicks  = 0;
        }
        s.frameAverageMs  = static_cast<float>(ToMs(s.windowFrameTicks) / frames);
        s.frameWorstMs    = static_cast<float>(ToMs(s.windowWorstFrame));
        s.publishedFrames = s.windowFrames;
        ++s.windowCount;

        s.windowFrameTicks = 0;
        s.windowWorstFrame = 0;
        s.windowFrames     = 0;
        s.windowStart      = now;

        if (s.logging) {
            LogTable(s, windowMs);
            // The table takes a few milliseconds to write. Restarting the frame clock
            // after it keeps that out of the next frame, so the profiler doesn't
            // report its own logging as a slow frame.
            s.frameStart = Now();
        }

    }   // Profiler::EndFrame()

    std::size_t Profiler::RowCount() {
        return GetState().slots.size();
    }

    ProfileRow Profiler::Row(std::size_t index) {
        const State& s = GetState();
        if (index >= s.slots.size()) return ProfileRow{};
        const Slot& slot = s.slots[index];
        return ProfileRow{ ShortName(slot.name), slot.group, slot.averageMs, slot.worstMs };
    }

    float         Profiler::FrameAverageMs() { return GetState().frameAverageMs; }
    float         Profiler::FrameWorstMs()   { return GetState().frameWorstMs; }
    std::uint32_t Profiler::WindowFrames()   { return GetState().publishedFrames; }
    std::uint32_t Profiler::WindowCount()    { return GetState().windowCount; }

}   // NAMESPACE CRUCIBLE::DEBUG
