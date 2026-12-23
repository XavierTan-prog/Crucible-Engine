/*************************************************************************
* \file:         AnimationEvents.cpp
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          20 December 2026
* \brief         Events on animation clips: the file, the per-clip table and
*                the tracker (see AnimationEvents.h).
**************************************************************************/
#include "Animation/AnimationEvents.h"
#include "Resources/ModelResource.h"
#include <rapidjson/document.h>
#include <rapidjson/error/en.h>
#include <rapidjson/prettywriter.h>
#include <rapidjson/stringbuffer.h>
#include <algorithm>
#include <atomic>
#include <charconv>
#include <cmath>
#include <limits>
#include <stdexcept>

namespace Crucible {
    namespace {
        constexpr std::size_t MaxClips = 4096, MaxEventsPerClip = 1024;
        using Value = rapidjson::Value;

        const Value& Required(const Value& object, const char* name) {
            if (!object.IsObject() || !object.HasMember(name)) throw std::runtime_error(std::string("Missing field: ") + name);
            return object[name];
        }
        std::string Text(const Value& value) {
            if (!value.IsString()) throw std::runtime_error("Expected a string");
            return {value.GetString(), value.GetStringLength()};
        }
        float Number(const Value& value) {
            if (!value.IsNumber() || !std::isfinite(value.GetDouble()) || std::abs(value.GetDouble()) > std::numeric_limits<float>::max())
                throw std::runtime_error("Expected a finite number");
            return static_cast<float>(value.GetDouble());
        }
        bool SameNumber(float a, float b) { return a == b || (std::isnan(a) && std::isnan(b)); }
        bool SameEvent(const AnimationClipEvent& a, const AnimationClipEvent& b) {
            return a.name == b.name && SameNumber(a.time, b.time) && SameNumber(a.duration, b.duration) &&
                   SameNumber(a.number, b.number) && a.text == b.text && a.asset == b.asset && a.autoSource == b.autoSource;
        }
        void String(rapidjson::PrettyWriter<rapidjson::StringBuffer>& w, const std::string& text) {
            w.String(text.c_str(), static_cast<rapidjson::SizeType>(text.size()));
        }
        // A float as the shortest decimal that reads back as the same float ("0.1", not
        // "0.10000000149011612"), so the file stays readable and the tools write it the same way.
        void Float(rapidjson::PrettyWriter<rapidjson::StringBuffer>& w, float value) {
            char text[32];
            const auto written = std::to_chars(text, text + sizeof(text), value);
            double shortest = value;
            if (written.ec == std::errc{}) std::from_chars(text, written.ptr, shortest);
            w.Double(shortest);
        }
    }

    const std::vector<AnimationClipEvent>* AnimationEventLibrary::Find(const std::string& clip) const {
        for (const auto& [name, events] : clips) if (name == clip) return &events;
        return nullptr;
    }

    std::size_t AnimationEventLibrary::EventCount() const {
        std::size_t count = 0;
        for (const auto& entry : clips) count += entry.second.size();
        return count;
    }

    bool ClipEventTable::Empty() const {
        for (const auto& events : byClip) if (!events.empty()) return false;
        return true;
    }

    const char* ToString(AnimationEventKind kind) {
        switch (kind) {
        case AnimationEventKind::Moment: return "Moment";
        case AnimationEventKind::Began: return "Began";
        case AnimationEventKind::Ended: return "Ended";
        }
        return "Unknown";
    }

    std::uint64_t NewClipPlayingSerial() {
        static std::atomic<std::uint64_t> last{0};
        return ++last;
    }

    // ---- The file ------------------------------------------------------------------------------

    bool ValidateAnimationEvents(const AnimationEventLibrary& library, std::string& error) {
        const auto fail = [&](const std::string& text) { error = text; return false; };
        if (library.clips.size() > MaxClips) return fail("More than 4096 clips");
        if (library.model.size() > 1024) return fail("The model name is over 1024 characters");
        for (std::size_t i = 0; i < library.clips.size(); ++i) {
            const auto& [clip, events] = library.clips[i];
            if (clip.empty() || clip.size() > 1024) return fail("A clip name is empty or over 1024 characters");
            for (std::size_t j = 0; j < i; ++j)
                if (library.clips[j].first == clip) return fail("Clip '" + clip + "' is listed twice");
            if (events.size() > MaxEventsPerClip) return fail("Clip '" + clip + "' has more than 1024 events");
            for (const auto& e : events) {
                if (e.name.empty() || e.name.size() > 64) return fail("Clip '" + clip + "' has an event whose name is empty or over 64 characters");
                const std::string who = "Clip '" + clip + "', event '" + e.name + "'";
                if (!std::isfinite(e.time) || e.time < 0) return fail(who + ": the time must be 0 or more");
                if (!std::isfinite(e.duration) || e.duration < 0) return fail(who + ": the duration must be 0 or more");
                if (!std::isfinite(e.number)) return fail(who + ": the number is not finite");
                if (e.text.size() > 256) return fail(who + ": the text is over 256 characters");
                if (e.autoSource.size() > 32) return fail(who + ": its tool name is over 32 characters");
            }
        }
        error.clear();
        return true;
    }

    AnimationEventDecodeResult DecodeAnimationEvents(std::span<const unsigned char> bytes) {
        AnimationEventDecodeResult result;
        try {
            if (bytes.size() > MaxAnimationEventBytes) throw std::runtime_error("The file is over 1 MiB");
            rapidjson::Document document;
            document.Parse(reinterpret_cast<const char*>(bytes.data()), bytes.size());
            if (document.HasParseError())
                throw std::runtime_error(std::string("JSON: ") + rapidjson::GetParseError_En(document.GetParseError()) +
                                         " at byte " + std::to_string(document.GetErrorOffset()));
            if (!document.IsObject()) throw std::runtime_error("Expected an object");
            const auto& version = Required(document, "version");
            if (!version.IsInt() || version.GetInt() != 1) throw std::runtime_error("Unsupported version (expected 1)");
            if (document.HasMember("model")) result.library.model = Text(document["model"]);
            const auto& clips = Required(document, "clips");
            if (!clips.IsObject() || clips.MemberCount() > MaxClips) throw std::runtime_error("\"clips\" must be an object of at most 4096 clips");
            for (auto member = clips.MemberBegin(); member != clips.MemberEnd(); ++member) {
                const auto& list = member->value;
                if (!list.IsArray() || list.Size() > MaxEventsPerClip) throw std::runtime_error("Each clip's events must be a list of at most 1024");
                std::vector<AnimationClipEvent> events;
                for (const auto& item : list.GetArray()) {
                    AnimationClipEvent e;
                    e.name = Text(Required(item, "name"));
                    e.time = Number(Required(item, "time"));
                    if (item.HasMember("duration")) e.duration = Number(item["duration"]);
                    if (item.HasMember("number")) e.number = Number(item["number"]);
                    if (item.HasMember("text")) e.text = Text(item["text"]);
                    if (item.HasMember("asset")) {
                        if (!item["asset"].IsUint64()) throw std::runtime_error("An event's asset must be an unsigned 64-bit id");
                        e.asset = item["asset"].GetUint64();
                    }
                    if (item.HasMember("auto")) e.autoSource = Text(item["auto"]);
                    events.push_back(std::move(e));
                }
                result.library.clips.emplace_back(Text(member->name), std::move(events));
            }
            std::string error;
            if (!ValidateAnimationEvents(result.library, error)) throw std::runtime_error(error);
            SortAnimationEvents(result.library);
            result.ok = true;
        } catch (const std::exception& e) {
            result = {};
            result.error = e.what();
        }
        return result;
    }

    void SortAnimationEvents(AnimationEventLibrary& library) {
        for (auto& entry : library.clips)
            std::stable_sort(entry.second.begin(), entry.second.end(),
                             [](const AnimationClipEvent& a, const AnimationClipEvent& b) { return a.time < b.time; });
        std::stable_sort(library.clips.begin(), library.clips.end(), [](const auto& a, const auto& b) { return a.first < b.first; });
    }

    std::string EncodeAnimationEvents(const AnimationEventLibrary& source) {
        AnimationEventLibrary library = source;
        SortAnimationEvents(library);
        rapidjson::StringBuffer buffer;
        rapidjson::PrettyWriter<rapidjson::StringBuffer> w(buffer);
        w.SetIndent(' ', 2);
        w.StartObject();
        w.Key("version"); w.Int(1);
        if (!library.model.empty()) { w.Key("model"); String(w, library.model); }
        w.Key("clips"); w.StartObject();
        for (const auto& [clip, events] : library.clips) {
            w.Key(clip.c_str(), static_cast<rapidjson::SizeType>(clip.size()));
            w.StartArray();
            for (const auto& e : events) {
                w.StartObject();
                w.Key("name"); String(w, e.name);
                w.Key("time"); Float(w, e.time);
                if (e.duration != 0.0f) { w.Key("duration"); Float(w, e.duration); }
                if (e.number != 0.0f) { w.Key("number"); Float(w, e.number); }
                if (!e.text.empty()) { w.Key("text"); String(w, e.text); }
                if (e.asset != 0) { w.Key("asset"); w.Uint64(e.asset); }
                if (!e.autoSource.empty()) { w.Key("auto"); String(w, e.autoSource); }
                w.EndObject();
            }
            w.EndArray();
        }
        w.EndObject();
        w.EndObject();
        return std::string(buffer.GetString(), buffer.GetSize()) + "\n";
    }

    bool SameAnimationEvents(const AnimationEventLibrary& a, const AnimationEventLibrary& b) {
        if (a.model != b.model || a.clips.size() != b.clips.size()) return false;
        for (std::size_t i = 0; i < a.clips.size(); ++i) {
            const auto& x = a.clips[i]; const auto& y = b.clips[i];
            if (x.first != y.first || x.second.size() != y.second.size()) return false;
            for (std::size_t j = 0; j < x.second.size(); ++j) if (!SameEvent(x.second[j], y.second[j])) return false;
        }
        return true;
    }

    std::shared_ptr<const ClipEventTable> BuildClipEventTable(const ModelResource& model, const AnimationEventLibrary& library,
                                                              std::vector<std::string>* warnings) {
        auto table = std::make_shared<ClipEventTable>();
        table->byClip.resize(model.animations.size());
        for (const auto& clip : model.animations) table->clipNames.push_back(clip.name);
        for (const auto& [clip, events] : library.clips) {
            // The first clip of that name (clip names are not promised to be unique; the animator's own
            // name binding refuses a doubled name, so the tools never make one).
            uint32_t found = InvalidModelIndex;
            for (uint32_t i = 0; i < model.animations.size() && found == InvalidModelIndex; ++i)
                if (model.animations[i].name == clip) found = i;
            if (found == InvalidModelIndex) {
                if (warnings && !events.empty())
                    warnings->push_back("events for clip '" + clip + "', which the model does not have (renamed or removed?): ignored");
                continue;
            }
            table->byClip[found] = events;
            const float length = model.animations[found].duration;
            if (warnings)
                for (const auto& e : events)
                    if (e.time > length + 1e-4f)
                        warnings->push_back("clip '" + clip + "': '" + e.name + "' at " + std::to_string(e.time) +
                                            " s is past the clip's end (" + std::to_string(length) + " s): it fires at the end");
        }
        return table;
    }

    // ---- Following a clip ------------------------------------------------------------------------

    void ClipEventCursor::Start(double where, int way) {
        serial = NewClipPlayingSerial();
        position = std::isfinite(where) ? std::clamp(where, 0.0, 1.0) : 0.0;
        direction = way < 0 ? -1 : 1;
        pending = true; fresh = true;
    }

    double ClipEventCursor::Move(double travel, int way, bool loop) {
        if (way != 0 && (way < 0 ? -1 : 1) != direction) {
            // Turning round: the same place in the clip, counted from its other end.
            if (loop) { const double whole = std::floor(position); position = whole + (1.0 - (position - whole)); }
            else position = 1.0 - std::clamp(position, 0.0, 1.0);
            direction = way < 0 ? -1 : 1;
        }
        const double from = position;
        if (std::isfinite(travel) && travel > 0) {
            const double to = position + travel;
            position = std::isfinite(to) ? to : position;
        }
        return from;
    }

    // ---- The tracker -----------------------------------------------------------------------------
    namespace {
        // Where an event's start and end sit in one cycle (0..1), counted the way the clock moves
        // (forwards: by clip time; backwards: from the clip's end). Clamped to the clip.
        void Span(const AnimationClipEvent& e, float duration, bool reverse, double& start, double& end) {
            const double length = duration;
            const double t = std::clamp(double(e.time), 0.0, length);
            const double t2 = std::clamp(double(e.time) + double(e.duration), t, length);
            if (!reverse) { start = t / length; end = t2 / length; }
            else { start = 1.0 - t2 / length; end = 1.0 - t / length; }
        }
    }

    bool AnimationEventTracker::IsOpen(std::uint64_t serial, std::uint32_t clip, std::uint32_t index) const {
        for (const auto& open : m_open) if (open.serial == serial && open.clip == clip && open.index == index) return true;
        return false;
    }

    void AnimationEventTracker::Close(std::size_t i, std::vector<FiredClipEvent>& out) {
        Open& open = m_open[i];
        out.push_back({std::move(open.event), open.clip, open.index, open.state, AnimationEventKind::Ended, open.serial,
                       std::move(open.clipName), std::move(open.stateName)});
        m_open.erase(m_open.begin() + static_cast<std::ptrdiff_t>(i));
    }

    // A moment, or a window beginning (which is then remembered as open), of the span's clip.
    void AnimationEventTracker::Fire(const ClipEventSpan& span, std::uint32_t index, AnimationEventKind kind, std::vector<FiredClipEvent>& out) {
        const auto& e = m_table->byClip[span.clip][index];
        std::string clipName = span.clip < m_table->clipNames.size() ? m_table->clipNames[span.clip] : std::string();
        std::string stateName(span.stateName);
        if (kind == AnimationEventKind::Began) m_open.push_back({span.serial, span.clip, index, span.state, e, clipName, stateName});
        out.push_back({e, span.clip, index, span.state, kind, span.serial, std::move(clipName), std::move(stateName)});
    }

    void AnimationEventTracker::EndAll(std::vector<FiredClipEvent>& out) {
        while (!m_open.empty()) Close(0, out);
        m_table.reset();
    }

    void AnimationEventTracker::Clear() {
        m_open.clear();
        m_table.reset();
    }

    void AnimationEventTracker::Track(const std::shared_ptr<const ClipEventTable>& table, const ClipEventSpan* span,
                                      std::vector<FiredClipEvent>& out) {
        // 1. A new or reloaded table: its event numbers may mean other events, so what is open ends.
        if (table != m_table) { while (!m_open.empty()) Close(0, out); m_table = table; }
        // 2. Windows of anything that is not the source now end.
        for (std::size_t i = 0; i < m_open.size();) {
            if (span && m_open[i].serial == span->serial && m_open[i].clip == span->clip) ++i;
            else Close(i, out);
        }
        if (!span || !table || span->clip >= table->byClip.size()) return;
        const auto& events = table->byClip[span->clip];
        if (events.empty() || !(span->duration > 0.0f) || !std::isfinite(span->from) || !std::isfinite(span->to)) return;
        const double to = span->to;
        double from = std::min(span->from, to);
        if (span->loop && to - from > 4.0) from = to - 4.0;   // at most four cycles' events in one update
        const bool fresh = span->fresh;
        // 3. What the clock passed: (from, to], or [from, to] in a playing's first update. Compared
        //    within each cycle (to - cycle, from - cycle), exactly as step 4 places the clock, so an
        //    event passed at the very end of one update is not passed again at the start of the next.
        m_crossings.clear();
        const auto consider = [&](double place, int rank, std::uint32_t index, AnimationEventKind kind) {
            if (!span->loop) {
                if ((place > from || (fresh && place == from)) && place <= to) m_crossings.push_back({0.0, place, rank, index, kind});
                return;
            }
            const double p = place >= 1.0 ? place - 1.0 : place;   // the cycle's very end is the next one's start
            for (double cycle = std::floor(from); cycle <= std::floor(to); cycle += 1.0) {
                const double a = from - cycle, b = to - cycle;
                if ((p > a || (fresh && p == a)) && p <= b) m_crossings.push_back({cycle, p, rank, index, kind});
            }
        };
        for (std::uint32_t i = 0; i < events.size(); ++i) {
            double start, end;
            Span(events[i], span->duration, span->reverse, start, end);
            if (!events[i].IsWindow()) { consider(span->reverse ? end : start, 1, i, AnimationEventKind::Moment); continue; }
            if (end <= start) {   // a window squeezed to nothing (at the clip's very end): begins and ends at once
                consider(start, 2, i, AnimationEventKind::Began);
                consider(start, 3, i, AnimationEventKind::Ended);
                continue;
            }
            // At one place: what ends, then moments, then what begins. (A loop's window that reaches the
            // cycle's end ends at the next cycle's start, so before its own next Began.)
            consider(start, 2, i, AnimationEventKind::Began);
            consider(end, 0, i, AnimationEventKind::Ended);
        }
        std::stable_sort(m_crossings.begin(), m_crossings.end(), [](const Crossing& x, const Crossing& y) {
            if (x.cycle != y.cycle) return x.cycle < y.cycle;
            if (x.at != y.at) return x.at < y.at;
            return x.rank < y.rank;
        });
        for (const auto& c : m_crossings) {
            if (c.kind == AnimationEventKind::Moment) { Fire(*span, c.index, c.kind, out); continue; }
            if (c.kind == AnimationEventKind::Began) {
                if (!IsOpen(span->serial, span->clip, c.index)) Fire(*span, c.index, c.kind, out);
                continue;
            }
            for (std::size_t i = 0; i < m_open.size(); ++i)
                if (m_open[i].serial == span->serial && m_open[i].clip == span->clip && m_open[i].index == c.index) { Close(i, out); break; }
        }
        // 4. Windows the clock is inside now but did not pass the start of (entered part-way, or the
        //    clip just became the source) begin; open ones it is not inside end.
        const double place = span->loop ? to - std::floor(to) : std::clamp(to, 0.0, 1.0);
        for (std::uint32_t i = 0; i < events.size(); ++i) {
            if (!events[i].IsWindow()) continue;
            double start, end;
            Span(events[i], span->duration, span->reverse, start, end);
            const bool inside = start <= place && place < end;
            const bool open = IsOpen(span->serial, span->clip, i);
            if (inside && !open) {
                Fire(*span, i, AnimationEventKind::Began, out);
            } else if (!inside && open) {
                for (std::size_t j = 0; j < m_open.size(); ++j)
                    if (m_open[j].serial == span->serial && m_open[j].clip == span->clip && m_open[j].index == i) { Close(j, out); break; }
            }
        }
    }
}
