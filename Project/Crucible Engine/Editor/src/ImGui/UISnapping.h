#pragma once
/*!
* @file			UISnapping.h
*
* @brief		The UI Editor tab's snapping maths, one axis at a time (no ImGui, no World).
*/

#include <cmath>
#include <initializer_list>

namespace Crucible::UISnapping {

	/// The multiple of `step` nearest to `value`.
	inline float ToStep(float value, float step) { return step > 0.0f ? std::round(value / step) * step : value; }

	/// How far to move a point to the nearest line of a grid with lines every `step` from 0. For a
	/// box, always give the same edge: letting the closer of its two edges snap makes a box whose
	/// size isn't a multiple of the step move in part steps (50 px wide on a 20 px grid: 10 at a time).
	inline float GridNudge(float value, float step) { return ToStep(value, step) - value; }

	/// A box along one axis: its two edges. Both the same: a single point.
	struct Span {
		float lo = 0.0f, hi = 0.0f;
		float Mid() const { return (lo + hi) * 0.5f; }
	};

	/// The smallest move found so far that lines something up.
	struct AlignResult {
		bool  found = false;
		float nudge = 0.0f;
	};

	/// Lines up `moving` with `target` if it is within `reach`, keeping the smallest move in `best`:
	/// any edge with any edge, and middle with middle.
	inline void AlignTo(Span moving, Span target, float reach, AlignResult& best) {
		for (float const move : { target.lo - moving.lo, target.hi - moving.hi, target.Mid() - moving.Mid(),
		                          target.hi - moving.lo, target.lo - moving.hi }) {
			if (std::abs(move) <= reach && (!best.found || std::abs(move) < std::abs(best.nudge))) { best = { true, move }; }
		}
	}

	/// Calls visit(where) for every line on which `moving` and `target` are lined up now.
	template <typename Visit>
	void ForEachAlignment(Span moving, Span target, Visit&& visit) {
		constexpr float same = 0.05f;
		auto const at = [&](float a, float b) { return std::abs(a - b) <= same; };
		if (at(target.lo, moving.lo) || at(target.lo, moving.hi)) { visit(target.lo); }
		if (at(target.hi, moving.lo) || at(target.hi, moving.hi)) { visit(target.hi); }
		if (at(target.Mid(), moving.Mid()))                       { visit(target.Mid()); }
	}

	/// Draw every Nth grid line, so that drawn lines are at least `least` pixels apart. `spacing`: pixels between lines.
	inline int GridLineSkip(float spacing, float least) {
		if (!(spacing > 0.0f)) { return 0; }   // nothing sensible to draw
		int skip = 1;
		for (int const factor : { 2, 5, 10, 20, 50, 100, 200, 500, 1000 }) {
			if (spacing * static_cast<float>(skip) >= least) { break; }
			skip = factor;
		}
		return skip;
	}
}
