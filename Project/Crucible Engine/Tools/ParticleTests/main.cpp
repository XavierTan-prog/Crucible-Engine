/*!
* @file			main.cpp
* @author		Chewn Thing Kwan
* @par			kwan.c@digipen.edu
* @date			16 December 2026
*
* @brief		Tests for what changes over a particle's life: the curves and colour gradients
*				of Engine/src/Graphics/Particles/ParticleCurves.h; for what moves it: the
*				turbulence and inherited velocity of Engine/src/Graphics/Particles/ParticleMotion.h;
*				and for sub-emitters: when and where the particles of an emitter fed by another's
*				particles are born, Engine/src/Graphics/Particles/ParticleSubEmit.h.
*
* A small program of its own, because that code is one header that needs only glm:
*
*     ParticleTests            runs the tests; prints what failed; returns 1 if any did
*
* What is tested: an empty list is "off"; one key is a constant; between keys the value moves in
* a straight line, and stays at the first key's value before it and the last's after it; keys
* given in any order give the same curve; two keys at one time make a step; numbers that are not
* numbers, times outside 0..1, a ragged end and too many keys are all made safe; a gradient of
* two keys is exactly the blend the emitter always made of its start and end colours; adding,
* removing and moving keys (what the Inspector does) keeps every other key's place in the list;
* a curve just switched on is the straight line between its two seed values; and thousands of
* random lists never give a number that is not a number, a value outside its keys' range or a
* colour outside 0..1.
*
* And for the motion: the noise stays between -1 and 1 and its slope is the slope trying nearby
* points gives; the turbulent wind has speed 1 on average and no favourite direction, changes
* gently from place to place and from moment to moment, and neither gathers nor thins out (so
* the particles it carries do not bunch up); strength 0 is no wind at all; a pattern that does
* not drift is the same later; an emitter's velocity is its movement over the frame's time, and
* nothing for no time or for a teleport; a plume of particles carried by the wind spreads wider
* than one without it while its middle stays where it was; and the particles an emitter owes for
* a frame are born spread over it, so that a flying emitter's particles are exactly where the
* rate says they should be, evenly spaced, at 24, 30, 60 and 120 frames a second alike; and the
* way a particle travels (for Align To Velocity) has length 1 at any speed, down to one that drag
* has all but stopped, and is nothing only for a particle that is not moving at all. Sub-emitters:
* a particle gives off exactly lifetime x rate trail particles over its life (rounded down), each
* once, whatever the frame times and whether it is born or dies in the middle of a frame; each is
* born where the particle was at the age k / rate and is told how long before the frame's end that
* was; the burst at its death is where and when it died.
*
* All Content copyrighted 2026 DigiPen Institute of Technology Singapore.
* All Rights Reserved
*/
#include "Graphics/Particles/ParticleCurves.h"
#include "Graphics/Particles/ParticleMesh.h"
#include "Graphics/Particles/ParticleMotion.h"
#include "Graphics/Particles/ParticleSubEmit.h"

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <limits>
#include <vector>

using namespace Crucible;
using namespace Crucible::ParticleCurves;
using namespace Crucible::ParticleMotion;

namespace {

	int g_checks = 0;
	int g_failed = 0;

#define CHECK(condition)                                                                        \
	do {                                                                                        \
		++g_checks;                                                                             \
		if (!(condition)) {                                                                     \
			++g_failed;                                                                         \
			std::printf("  FAILED line %d: %s\n", __LINE__, #condition);                        \
		}                                                                                       \
	} while (false)

	bool Close(float a, float b, float tolerance = 1e-5f) { return std::fabs(a - b) <= tolerance; }
	bool Close(const glm::vec3& a, const glm::vec3& b, float tolerance = 1e-5f) { return glm::distance(a, b) <= tolerance; }

	float At(const std::vector<float>& keys, float t) { return Evaluate(PrepareCurve(keys), t); }

	// A small repeatable random number source (no <random>: the same numbers on every compiler).
	std::uint32_t g_seed = 0x1234ABCDu;
	std::uint32_t Next() { g_seed ^= g_seed << 13; g_seed ^= g_seed >> 17; g_seed ^= g_seed << 5; return g_seed; }
	float Rand01() { return static_cast<float>(Next() >> 8) * (1.0f / 16777216.0f); }
	float RandRange(float a, float b) { return a + (b - a) * Rand01(); }

	// ------------------------------------------------------------------------------------------ //

	void TestCurve() {
		std::printf("curve\n");

		// Off.
		std::vector<float> none;
		CHECK(PrepareCurve(none).count == 0);
		CHECK(Evaluate(PrepareCurve(none), 0.5f) == 0.0f);
		CHECK(KeyCount(none, kCurveStride) == 0);

		// One key: the same everywhere.
		std::vector<float> one = { 0.4f, 2.5f };
		CHECK(PrepareCurve(one).count == 1);
		CHECK(Close(At(one, 0.0f), 2.5f));
		CHECK(Close(At(one, 0.4f), 2.5f));
		CHECK(Close(At(one, 1.0f), 2.5f));

		// Two keys away from the ends: flat before, a straight line between, flat after.
		std::vector<float> two = { 0.2f, 1.0f, 0.8f, 3.0f };
		CHECK(Close(At(two, 0.0f), 1.0f));
		CHECK(Close(At(two, 0.2f), 1.0f));
		CHECK(Close(At(two, 0.5f), 2.0f));
		CHECK(Close(At(two, 0.65f), 2.5f));
		CHECK(Close(At(two, 0.8f), 3.0f));
		CHECK(Close(At(two, 1.0f), 3.0f));

		// Fade in, hold, fade out: the shape two values could never make.
		std::vector<float> hold = { 0.0f, 0.0f, 0.1f, 1.0f, 0.7f, 1.0f, 1.0f, 0.0f };
		CHECK(Close(At(hold, 0.0f), 0.0f));
		CHECK(Close(At(hold, 0.05f), 0.5f));
		CHECK(Close(At(hold, 0.1f), 1.0f));
		CHECK(Close(At(hold, 0.4f), 1.0f));
		CHECK(Close(At(hold, 0.85f), 0.5f));
		CHECK(Close(At(hold, 1.0f), 0.0f));

		// The same keys in another order are the same curve.
		std::vector<float> shuffled = { 0.7f, 1.0f, 0.0f, 0.0f, 1.0f, 0.0f, 0.1f, 1.0f };
		for (int i = 0; i <= 100; ++i) {
			const float t = static_cast<float>(i) / 100.0f;
			CHECK(Close(At(shuffled, t), At(hold, t)));
		}
		const Curve sorted = PrepareCurve(shuffled);
		CHECK(sorted.count == 4);
		for (int i = 1; i < sorted.count; ++i) { CHECK(sorted.time[i] >= sorted.time[i - 1]); }

		// Two keys at one time: a step. At that very time the earlier-added key's value, after it the later's.
		std::vector<float> step = { 0.0f, 0.0f, 0.5f, 1.0f, 0.5f, 3.0f, 1.0f, 3.0f };
		CHECK(Close(At(step, 0.25f), 0.5f));
		CHECK(Close(At(step, 0.5f), 1.0f));
		CHECK(Close(At(step, 0.5001f), 3.0f));
		CHECK(Close(At(step, 0.9f), 3.0f));

		// A time outside the particle's life.
		CHECK(Close(At(two, -3.0f), 1.0f));
		CHECK(Close(At(two, 7.0f), 3.0f));
		CHECK(Close(At(two, std::numeric_limits<float>::quiet_NaN()), 1.0f));
	}

	void TestSafety() {
		std::printf("safety\n");
		const float nan = std::numeric_limits<float>::quiet_NaN();
		const float inf = std::numeric_limits<float>::infinity();

		// Numbers that are not numbers become 0; times are clamped into 0..1.
		std::vector<float> bad = { nan, 1.0f, 0.5f, inf, 9.0f, 2.0f, -4.0f, -inf };
		const Curve c = PrepareCurve(bad);
		CHECK(c.count == 4);
		for (int i = 0; i < c.count; ++i) {
			CHECK(std::isfinite(c.time[i]) && std::isfinite(c.value[i]));
			CHECK(c.time[i] >= 0.0f && c.time[i] <= 1.0f);
		}
		for (int i = 0; i <= 20; ++i) { CHECK(std::isfinite(Evaluate(c, static_cast<float>(i) / 20.0f))); }

		// A ragged end is not a key.
		std::vector<float> ragged = { 0.0f, 1.0f, 1.0f, 2.0f, 0.5f };
		CHECK(KeyCount(ragged, kCurveStride) == 2);
		CHECK(Close(At(ragged, 0.5f), 1.5f));
		std::vector<float> lone = { 0.3f };
		CHECK(PrepareCurve(lone).count == 0);

		// Only the first kMaxKeys keys count.
		std::vector<float> many;
		for (int i = 0; i < kMaxKeys + 5; ++i) { many.push_back(static_cast<float>(i) / static_cast<float>(kMaxKeys + 4)); many.push_back(static_cast<float>(i)); }
		CHECK(KeyCount(many, kCurveStride) == kMaxKeys);
		CHECK(PrepareCurve(many).count == kMaxKeys);
		CHECK(Close(At(many, 1.0f), static_cast<float>(kMaxKeys - 1)));

		// The same for a gradient.
		std::vector<float> badColours = { nan, 2.0f, -1.0f, nan, 1.0f, 0.5f, inf, 0.25f, 0.3f };
		const Gradient g = PrepareGradient(badColours);
		CHECK(g.count == 2);
		for (int i = 0; i <= 20; ++i) {
			const glm::vec3 colour = Evaluate(g, static_cast<float>(i) / 20.0f);
			CHECK(std::isfinite(colour.r) && std::isfinite(colour.g) && std::isfinite(colour.b));
			CHECK(colour.r >= 0.0f && colour.r <= 1.0f && colour.g >= 0.0f && colour.g <= 1.0f && colour.b >= 0.0f && colour.b <= 1.0f);
		}
	}

	void TestGradient() {
		std::printf("gradient\n");

		std::vector<float> none;
		CHECK(PrepareGradient(none).count == 0);
		CHECK(Close(Evaluate(PrepareGradient(none), 0.3f), glm::vec3(1.0f)));

		// Two keys at the ends are exactly the emitter's own blend of colourStart and colourEnd:
		// each made linear (the 2.2 power ParticleSystem.cpp uses), then mixed.
		const glm::vec3 start(1.0f, 0.55f, 0.1f), end(0.25f, 0.05f, 0.6f);
		std::vector<float> two = { 0.0f, start.r, start.g, start.b, 1.0f, end.r, end.g, end.b };
		const Gradient g = PrepareGradient(two);
		const glm::vec3 startLinear = glm::pow(glm::clamp(start, glm::vec3(0.0f), glm::vec3(1.0f)), glm::vec3(2.2f));
		const glm::vec3 endLinear   = glm::pow(glm::clamp(end, glm::vec3(0.0f), glm::vec3(1.0f)), glm::vec3(2.2f));
		for (int i = 0; i <= 100; ++i) {
			const float t = static_cast<float>(i) / 100.0f;
			CHECK(Close(Evaluate(g, t), glm::mix(startLinear, endLinear, t)));
		}

		// A fire ramp: white hot, yellow, orange, dark. Each key's own colour at its own time.
		std::vector<float> fire = { 0.0f, 1.0f, 1.0f, 1.0f,   0.2f, 1.0f, 0.9f, 0.2f,   0.6f, 1.0f, 0.35f, 0.0f,   1.0f, 0.1f, 0.05f, 0.05f };
		const Gradient f = PrepareGradient(fire);
		CHECK(f.count == 4);
		CHECK(Close(Evaluate(f, 0.0f), SrgbToLinear(glm::vec3(1.0f, 1.0f, 1.0f))));
		CHECK(Close(Evaluate(f, 0.2f), SrgbToLinear(glm::vec3(1.0f, 0.9f, 0.2f))));
		CHECK(Close(Evaluate(f, 0.6f), SrgbToLinear(glm::vec3(1.0f, 0.35f, 0.0f))));
		CHECK(Close(Evaluate(f, 1.0f), SrgbToLinear(glm::vec3(0.1f, 0.05f, 0.05f))));
		CHECK(Close(Evaluate(f, 0.4f), 0.5f * (SrgbToLinear(glm::vec3(1.0f, 0.9f, 0.2f)) + SrgbToLinear(glm::vec3(1.0f, 0.35f, 0.0f)))));

		// Kept as picked when asked (the Inspector's key markers), and back from linear for its bar.
		const Gradient raw = PrepareGradient(two, false);
		CHECK(Close(raw.colour[0], start) && Close(raw.colour[1], end));
		for (int i = 0; i < 50; ++i) {
			const glm::vec3 colour(Rand01(), Rand01(), Rand01());
			CHECK(Close(LinearToSrgb(SrgbToLinear(colour)), colour, 1e-4f));
		}
	}

	void TestEditing() {
		std::printf("editing\n");

		// Switched on: the straight line between the two seed values, which for the emitter's
		// defaults (opacity 1 to 0, size 1 to 1) is what it drew before.
		std::vector<float> alpha;
		SeedCurve(alpha, 1.0f, 0.0f);
		CHECK(KeyCount(alpha, kCurveStride) == 2);
		for (int i = 0; i <= 50; ++i) {
			const float t = static_cast<float>(i) / 50.0f;
			CHECK(Close(At(alpha, t), glm::mix(1.0f, 0.0f, t)));
		}
		std::vector<float> colours;
		SeedGradient(colours);
		CHECK(KeyCount(colours, kGradientStride) == 2);
		CHECK(Close(Evaluate(PrepareGradient(colours), 0.37f), glm::vec3(1.0f)));   // white throughout

		// Switched on from an emitter's own start and end values (what the Inspector does for a
		// Particle Emitter): the list draws exactly what those two values drew, all the way.
		const glm::vec3 colourStart(1.0f, 0.6f, 0.15f), colourEnd(0.3f, 0.02f, 0.02f);
		SeedGradient(colours, colourStart, colourEnd);
		std::vector<float> size;
		SeedCurve(size, 1.0f, 2.5f);
		std::vector<float> fade;
		SeedCurve(fade, 0.8f, 0.1f);
		for (int i = 0; i <= 50; ++i) {
			const float t = static_cast<float>(i) / 50.0f;
			CHECK(Close(Evaluate(PrepareGradient(colours), t), glm::mix(SrgbToLinear(colourStart), SrgbToLinear(colourEnd), t)));
			CHECK(Close(At(size, t), glm::mix(1.0f, 2.5f, t)));
			CHECK(Close(At(fade, t), glm::mix(0.8f, 0.1f, t)));
		}
		SeedGradient(colours, glm::vec3(0.2f, 0.4f, 0.6f), glm::vec3(0.2f, 0.4f, 0.6f));
		CHECK(KeyCount(colours, kGradientStride) == 2);
		CHECK(Close(Evaluate(PrepareGradient(colours, false), 0.5f), glm::vec3(0.2f, 0.4f, 0.6f)));

		// A new key goes on the end of the list, whatever its time: the others keep their index.
		const float half = 0.5f;
		const int added = AddKey(alpha, kCurveStride, 0.3f, &half);
		CHECK(added == 2);
		CHECK(KeyCount(alpha, kCurveStride) == 3);
		CHECK(Close(alpha[0], 0.0f) && Close(alpha[1], 1.0f) && Close(alpha[2], 1.0f) && Close(alpha[3], 0.0f));
		CHECK(Close(alpha[4], 0.3f) && Close(alpha[5], 0.5f));
		CHECK(Close(At(alpha, 0.3f), 0.5f));
		CHECK(Close(At(alpha, 0.15f), 0.75f));

		// Dragging it past the last key: its index stays 2, the curve follows.
		CHECK(SetKeyTime(alpha, kCurveStride, 2, 1.7f));
		CHECK(Close(alpha[4], 1.0f));   // clamped to the end of life
		CHECK(SetKeyTime(alpha, kCurveStride, 2, 0.9f));
		CHECK(Close(alpha[4], 0.9f) && Close(alpha[5], 0.5f));
		CHECK(Close(At(alpha, 0.9f), 0.5f));
		CHECK(!SetKeyTime(alpha, kCurveStride, 3, 0.5f));
		CHECK(!SetKeyTime(alpha, kCurveStride, -1, 0.5f));

		// The nearest key to a time (what a click picks).
		CHECK(NearestKey(alpha, kCurveStride, 0.05f) == 0);
		CHECK(NearestKey(alpha, kCurveStride, 0.99f) == 1);
		CHECK(NearestKey(alpha, kCurveStride, 0.8f) == 2);
		std::vector<float> none;
		CHECK(NearestKey(none, kCurveStride, 0.5f) == -1);

		// Removing one closes the gap; a wrong index changes nothing.
		CHECK(!RemoveKey(alpha, kCurveStride, 3));
		CHECK(!RemoveKey(alpha, kCurveStride, -1));
		CHECK(alpha.size() == 6);
		CHECK(RemoveKey(alpha, kCurveStride, 0));
		CHECK(alpha.size() == 4);
		CHECK(Close(alpha[0], 1.0f) && Close(alpha[1], 0.0f) && Close(alpha[2], 0.9f) && Close(alpha[3], 0.5f));
		CHECK(RemoveKey(alpha, kCurveStride, 0));
		CHECK(RemoveKey(alpha, kCurveStride, 0));
		CHECK(alpha.empty());   // the last key gone: off again
		CHECK(PrepareCurve(alpha).count == 0);

		// A full list takes no more, and is left as it was.
		std::vector<float> full;
		for (int i = 0; i < kMaxKeys; ++i) { const float v = static_cast<float>(i); CHECK(AddKey(full, kCurveStride, 0.1f * static_cast<float>(i), &v) == i); }
		const std::vector<float> before = full;
		const float extra = 99.0f;
		CHECK(AddKey(full, kCurveStride, 0.5f, &extra) == -1);
		CHECK(full == before);

		// A ragged end is cut off before a key is added (a hand-edited file).
		std::vector<float> ragged = { 0.0f, 1.0f, 0.5f };
		const float two = 2.0f;
		CHECK(AddKey(ragged, kCurveStride, 1.0f, &two) == 1);
		CHECK(ragged.size() == 4 && Close(ragged[2], 1.0f) && Close(ragged[3], 2.0f));

		// A colour key.
		const float orange[3] = { 1.0f, 0.5f, 0.0f };
		CHECK(AddKey(colours, kGradientStride, 0.5f, orange) == 2);
		CHECK(Close(Evaluate(PrepareGradient(colours, false), 0.5f), glm::vec3(1.0f, 0.5f, 0.0f)));
		CHECK(RemoveKey(colours, kGradientStride, 0));
		CHECK(KeyCount(colours, kGradientStride) == 2);
		CHECK(Close(colours[4], 0.5f) && Close(colours[5], 1.0f) && Close(colours[6], 0.5f) && Close(colours[7], 0.0f));

		// Nonsense arguments.
		CHECK(AddKey(full, 1, 0.5f, &extra) == -1);
		CHECK(AddKey(colours, kGradientStride, 0.5f, nullptr) == -1);
		CHECK(KeyCount(full, 0) == 0);
	}

	void TestMany() {
		std::printf("many random lists\n");
		const float nan = std::numeric_limits<float>::quiet_NaN();
		const float inf = std::numeric_limits<float>::infinity();
		int bad = 0;
		for (int round = 0; round < 20000; ++round) {
			// A list as a broken file or a wild drag might leave it: any length, any numbers.
			std::vector<float> keys;
			const int length = static_cast<int>(Next() % 40u);
			for (int i = 0; i < length; ++i) {
				const std::uint32_t kind = Next() % 12u;
				keys.push_back(kind == 0 ? nan : kind == 1 ? inf : kind == 2 ? -inf : kind == 3 ? RandRange(-1.0e6f, 1.0e6f) : RandRange(-0.5f, 1.5f));
			}

			const Curve curve = PrepareCurve(keys);
			if (curve.count < 0 || curve.count > kMaxKeys) { ++bad; continue; }
			float lowest = 0.0f, highest = 0.0f;
			for (int i = 0; i < curve.count; ++i) {
				if (i > 0 && curve.time[i] < curve.time[i - 1]) { ++bad; }
				if (!(curve.time[i] >= 0.0f && curve.time[i] <= 1.0f)) { ++bad; }
				lowest  = i == 0 ? curve.value[i] : std::min(lowest, curve.value[i]);
				highest = i == 0 ? curve.value[i] : std::max(highest, curve.value[i]);
			}
			const Gradient gradient = PrepareGradient(keys);
			for (int i = 0; i < 8; ++i) {
				const float t = i == 0 ? 0.0f : i == 1 ? 1.0f : i == 2 ? nan : RandRange(-0.25f, 1.25f);
				const float v = Evaluate(curve, t);
				// Straight lines between keys: never above the highest key or below the lowest.
				const float slack = 1e-3f * std::max(1.0f, std::max(std::fabs(lowest), std::fabs(highest)));
				if (!std::isfinite(v) || v < lowest - slack || v > highest + slack) { ++bad; }
				const glm::vec3 colour = Evaluate(gradient, t);
				if (!(colour.r >= 0.0f && colour.r <= 1.0f && colour.g >= 0.0f && colour.g <= 1.0f && colour.b >= 0.0f && colour.b <= 1.0f)) { ++bad; }
			}

			// And edited: every edit leaves a list of whole keys, never more than the limit.
			std::vector<float> edited = keys;
			for (int i = 0; i < 6; ++i) {
				const std::uint32_t what = Next() % 3u;
				const int index = static_cast<int>(Next() % 12u) - 2;
				const float values[3] = { RandRange(-2.0f, 2.0f), Rand01(), Rand01() };
				const int stride = (round & 1) ? kCurveStride : kGradientStride;
				if (what == 0) { AddKey(edited, stride, RandRange(-0.5f, 1.5f), values); }
				else if (what == 1) { RemoveKey(edited, stride, index); }
				else { SetKeyTime(edited, stride, index, RandRange(-0.5f, 1.5f)); }
				if (KeyCount(edited, stride) > kMaxKeys) { ++bad; }
			}
		}
		CHECK(bad == 0);
	}

	// ------------------------------------------------------------------------------------------ //
	//  What moves a particle (ParticleMotion.h)
	// ------------------------------------------------------------------------------------------ //

	glm::vec3 RandPoint(float reach) { return glm::vec3(RandRange(-reach, reach), RandRange(-reach, reach), RandRange(-reach, reach)); }

	void TestNoise() {
		std::printf("noise\n");
		const float nan = std::numeric_limits<float>::quiet_NaN();
		const float inf = std::numeric_limits<float>::infinity();

		// Between -1 and 1 everywhere, and using most of that.
		float lowest = 1.0f, highest = -1.0f;
		int   outside = 0;
		for (int i = 0; i < 200000; ++i) {
			const float n = Noise(RandPoint(300.0f));
			lowest  = std::min(lowest, n);
			highest = std::max(highest, n);
			if (!(n >= -1.0f && n <= 1.0f)) { ++outside; }
		}
		CHECK(outside == 0);
		CHECK(lowest < -0.6f && highest > 0.6f);

		// The same point always gives the same number.
		CHECK(Noise(glm::vec3(1.25f, -7.5f, 3.75f)) == Noise(glm::vec3(1.25f, -7.5f, 3.75f)));

		// Its slope is the slope that trying nearby points gives.
		int wrongSlopes = 0;
		for (int i = 0; i < 20000; ++i) {
			const glm::vec3 p = RandPoint(20.0f);
			glm::vec3 slope;
			Noise(p, slope);
			const float e = 1.0e-3f;
			const glm::vec3 tried((Noise(p + glm::vec3(e, 0.0f, 0.0f)) - Noise(p - glm::vec3(e, 0.0f, 0.0f))) / (2.0f * e),
			                      (Noise(p + glm::vec3(0.0f, e, 0.0f)) - Noise(p - glm::vec3(0.0f, e, 0.0f))) / (2.0f * e),
			                      (Noise(p + glm::vec3(0.0f, 0.0f, e)) - Noise(p - glm::vec3(0.0f, 0.0f, e))) / (2.0f * e));
			if (glm::distance(slope, tried) > 0.02f) { ++wrongSlopes; }
		}
		CHECK(wrongSlopes == 0);

		// Smooth: a small step changes it a little, across the grid's lines as anywhere else.
		int jumps = 0;
		for (int i = 0; i < 20000; ++i) {
			const glm::vec3 p = RandPoint(50.0f);
			if (std::fabs(Noise(p + RandPoint(1.0f) * 0.002f) - Noise(p)) > 0.02f) { ++jumps; }
			const glm::vec3 onLine(std::floor(p.x), p.y, std::floor(p.z));   // on two of the grid's lines at once
			if (std::fabs(Noise(onLine + glm::vec3(1.0e-4f)) - Noise(onLine - glm::vec3(1.0e-4f))) > 0.01f) { ++jumps; }
		}
		CHECK(jumps == 0);

		// Numbers that are not numbers, and places far beyond any scene, still give a number.
		glm::vec3 slope;
		CHECK(std::isfinite(Noise(glm::vec3(nan, inf, -inf), slope)) && std::isfinite(slope.x + slope.y + slope.z));
		CHECK(std::isfinite(Noise(glm::vec3(1.0e30f, -1.0e30f, 4.0e9f), slope)) && std::isfinite(slope.x + slope.y + slope.z));
	}

	void TestWind() {
		std::printf("wind\n");

		// Speed 1 on average, no favourite direction, never wildly fast.
		const int   count = 400000;
		double      squared = 0.0;
		glm::dvec3  sum(0.0);
		float       fastest = 0.0f;
		for (int i = 0; i < count; ++i) {
			const glm::vec3 wind = Flow(RandPoint(400.0f));
			squared += static_cast<double>(glm::dot(wind, wind));
			sum     += glm::dvec3(wind);
			fastest  = std::max(fastest, glm::length(wind));
		}
		const double average = std::sqrt(squared / count);
		CHECK(average > 0.97 && average < 1.03);
		CHECK(std::fabs(sum.x / count) < 0.01 && std::fabs(sum.y / count) < 0.01 && std::fabs(sum.z / count) < 0.01);
		CHECK(fastest < 3.5f);

		// It neither gathers nor thins out: what flows into a small box flows out of it again.
		// (Measured by trying nearby points. A plain noise wind fails this by a wide margin.)
		const float e = 2.0e-3f;
		float worstGathering = 0.0f, typicalChange = 0.0f;
		const int boxes = 5000;
		for (int i = 0; i < boxes; ++i) {
			const glm::vec3 p = RandPoint(40.0f);
			const float dx = (Flow(p + glm::vec3(e, 0.0f, 0.0f)).x - Flow(p - glm::vec3(e, 0.0f, 0.0f)).x) / (2.0f * e);
			const float dy = (Flow(p + glm::vec3(0.0f, e, 0.0f)).y - Flow(p - glm::vec3(0.0f, e, 0.0f)).y) / (2.0f * e);
			const float dz = (Flow(p + glm::vec3(0.0f, 0.0f, e)).z - Flow(p - glm::vec3(0.0f, 0.0f, e)).z) / (2.0f * e);
			worstGathering = std::max(worstGathering, std::fabs(dx + dy + dz));
			typicalChange += (std::fabs(dx) + std::fabs(dy) + std::fabs(dz)) / static_cast<float>(boxes);
		}
		CHECK(typicalChange > 1.0f);                       // the wind does change from place to place ...
		CHECK(worstGathering < 0.05f * typicalChange);     // ... yet the three changes cancel out everywhere

		// Gentle: neighbouring places have nearly the same wind.
		int gusts = 0;
		for (int i = 0; i < 20000; ++i) {
			const glm::vec3 p = RandPoint(50.0f);
			if (glm::distance(Flow(p + RandPoint(1.0f) * 0.002f), Flow(p)) > 0.05f) { ++gusts; }
		}
		CHECK(gusts == 0);
	}

	void TestTurbulence() {
		std::printf("turbulence\n");
		const float nan = std::numeric_limits<float>::quiet_NaN();
		const glm::vec3 place(3.7f, 1.2f, -8.4f);

		// Off: no wind at all.
		CHECK(!PrepareTurbulence(0.0f, 1.5f, 0.4f, 10.0).on);
		CHECK(!PrepareTurbulence(-2.0f, 1.5f, 0.4f, 10.0).on);
		CHECK(!PrepareTurbulence(nan, 1.5f, 0.4f, 10.0).on);
		CHECK(TurbulenceVelocity(PrepareTurbulence(0.0f, 1.5f, 0.4f, 10.0), place) == glm::vec3(0.0f));
		CHECK(TurbulenceVelocity(Turbulence{}, place) == glm::vec3(0.0f));

		// The strength is its speed; the scale is the size of its swirls.
		const Turbulence one = PrepareTurbulence(1.0f, 2.0f, 0.0f, 0.0), three = PrepareTurbulence(3.0f, 2.0f, 0.0f, 0.0);
		CHECK(one.on && three.on);
		CHECK(Close(TurbulenceVelocity(three, place), 3.0f * TurbulenceVelocity(one, place), 1.0e-4f));
		CHECK(Close(TurbulenceVelocity(one, place), Flow(place * 0.5f), 1.0e-5f));
		CHECK(glm::length(TurbulenceVelocity(one, place)) > 0.01f);

		// Nonsense settings are made safe.
		for (const float scale : { 0.0f, -3.0f, nan, 1.0e-9f }) {
			const glm::vec3 wind = TurbulenceVelocity(PrepareTurbulence(1.0f, scale, 0.4f, 5.0), place);
			CHECK(std::isfinite(wind.x) && std::isfinite(wind.y) && std::isfinite(wind.z));
		}
		for (const float speed : { -1.0f, nan }) {
			CHECK(Close(TurbulenceVelocity(PrepareTurbulence(1.0f, 1.5f, speed, 5.0), place), TurbulenceVelocity(PrepareTurbulence(1.0f, 1.5f, 0.0f, 5.0), place)));
		}
		CHECK(Close(TurbulenceVelocity(PrepareTurbulence(1.0f, 1.5f, 0.4f, -5.0), place), TurbulenceVelocity(PrepareTurbulence(1.0f, 1.5f, 0.4f, 0.0), place)));

		// A pattern that does not drift is the same later.
		CHECK(TurbulenceVelocity(PrepareTurbulence(1.0f, 1.5f, 0.0f, 0.0), place) == TurbulenceVelocity(PrepareTurbulence(1.0f, 1.5f, 0.0f, 90.0), place));

		// One that drifts changes: a little from one frame to the next, a lot after a few seconds.
		int   sudden = 0, unchanged = 0;
		for (int i = 0; i < 2000; ++i) {
			const glm::vec3 p = RandPoint(30.0f);
			const double    when = static_cast<double>(RandRange(0.0f, 600.0f));
			const glm::vec3 now   = TurbulenceVelocity(PrepareTurbulence(1.0f, 1.5f, 0.4f, when), p);
			const glm::vec3 next  = TurbulenceVelocity(PrepareTurbulence(1.0f, 1.5f, 0.4f, when + 1.0 / 60.0), p);
			const glm::vec3 later = TurbulenceVelocity(PrepareTurbulence(1.0f, 1.5f, 0.4f, when + 6.0), p);
			if (glm::distance(now, next) > 0.1f) { ++sudden; }
			if (glm::distance(now, later) < 0.05f) { ++unchanged; }
		}
		CHECK(sudden == 0);
		CHECK(unchanged < 40);   // a few places happen to have the same wind again; nearly all do not

		// Ten hours in, it is as gentle from frame to frame as at the start.
		int suddenLate = 0;
		for (int i = 0; i < 2000; ++i) {
			const glm::vec3 p = RandPoint(30.0f);
			const double    when = 36000.0 + static_cast<double>(RandRange(0.0f, 60.0f));
			const glm::vec3 now  = TurbulenceVelocity(PrepareTurbulence(1.0f, 1.5f, 0.4f, when), p);
			const glm::vec3 next = TurbulenceVelocity(PrepareTurbulence(1.0f, 1.5f, 0.4f, when + 1.0 / 60.0), p);
			if (!(glm::distance(now, next) <= 0.1f)) { ++suddenLate; }
		}
		CHECK(suddenLate <= 1);   // the pattern starts over once in a long while: at most one of these lands on that frame
	}

	void TestEmitterVelocity() {
		std::printf("emitter velocity\n");
		const float nan = std::numeric_limits<float>::quiet_NaN();

		// The movement over the frame's time.
		CHECK(Close(EmitterVelocity(glm::vec3(0.0f), glm::vec3(1.0f, 0.0f, 0.0f), 0.5f), glm::vec3(2.0f, 0.0f, 0.0f)));
		CHECK(Close(EmitterVelocity(glm::vec3(1.0f, 2.0f, 3.0f), glm::vec3(1.0f, 2.3f, 2.9f), 1.0f / 60.0f), glm::vec3(0.0f, 18.0f, -6.0f), 1.0e-3f));
		CHECK(EmitterVelocity(glm::vec3(5.0f), glm::vec3(5.0f), 1.0f / 60.0f) == glm::vec3(0.0f));

		// No time has passed (a frame of no length): no velocity, and no division by nothing.
		CHECK(EmitterVelocity(glm::vec3(0.0f), glm::vec3(1.0f), 0.0f) == glm::vec3(0.0f));
		CHECK(EmitterVelocity(glm::vec3(0.0f), glm::vec3(1.0f), -0.1f) == glm::vec3(0.0f));
		CHECK(EmitterVelocity(glm::vec3(0.0f), glm::vec3(1.0f), nan) == glm::vec3(0.0f));

		// A teleport (a respawn across the map in one frame) is not a movement ...
		CHECK(EmitterVelocity(glm::vec3(0.0f), glm::vec3(100.0f, 0.0f, 0.0f), 1.0f / 60.0f) == glm::vec3(0.0f));
		// ... but a fast projectile is: 240 metres a second.
		CHECK(Close(EmitterVelocity(glm::vec3(0.0f), glm::vec3(4.0f, 0.0f, 0.0f), 1.0f / 60.0f), glm::vec3(240.0f, 0.0f, 0.0f), 1.0e-2f));

		// A broken position gives none.
		CHECK(EmitterVelocity(glm::vec3(nan), glm::vec3(1.0f), 1.0f / 60.0f) == glm::vec3(0.0f));
		CHECK(EmitterVelocity(glm::vec3(0.0f), glm::vec3(nan, 0.0f, 0.0f), 1.0f / 60.0f) == glm::vec3(0.0f));
	}

	// Smoke rising from a point for six seconds, moved the way ParticleSystem::Simulate moves it
	// (its own velocity, then the wind where it is). Gives how wide the plume ends up (the usual
	// distance of a particle from the line straight up) and how high its particles are on average.
	void Plume(const glm::vec3& emitter, float strength, float& width, float& height) {
		struct Mote { glm::vec3 position, velocity; float age, life; };
		std::vector<Mote> motes;
		const float dt = 1.0f / 60.0f;
		double      clock = 0.0;
		for (int frame = 0; frame < 360; ++frame) {
			clock += static_cast<double>(dt);
			const Turbulence turbulence = PrepareTurbulence(strength, 1.5f, 0.4f, clock);
			for (size_t i = 0; i < motes.size();) {
				Mote& m = motes[i];
				m.age += dt;
				if (m.age >= m.life) { m = motes.back(); motes.pop_back(); continue; }
				m.position += m.velocity * dt;
				if (turbulence.on) { m.position += TurbulenceVelocity(turbulence, m.position) * dt; }
				++i;
			}
			motes.push_back(Mote{ emitter, glm::vec3(RandRange(-0.1f, 0.1f), RandRange(1.1f, 1.5f), RandRange(-0.1f, 0.1f)), 0.0f, 3.0f });
		}
		double across = 0.0, up = 0.0;
		for (const Mote& m : motes) {
			const glm::vec3 from = m.position - emitter;
			across += static_cast<double>(from.x * from.x + from.z * from.z);
			up     += static_cast<double>(from.y);
		}
		width  = static_cast<float>(std::sqrt(across / static_cast<double>(motes.size())));
		height = static_cast<float>(up / static_cast<double>(motes.size()));
	}

	void TestBirths() {
		std::printf("births spread over the frame\n");

		// Four particles owed for the frame, none carried over: born at each quarter of it.
		const FrameBirths four = SpreadBirths(0.0f, 4.0f);
		CHECK(Close(BornBeforeFrameEnd(four, 0, 1.0f), 0.75f) && Close(BornBeforeFrameEnd(four, 1, 1.0f), 0.5f));
		CHECK(Close(BornBeforeFrameEnd(four, 2, 1.0f), 0.25f) && Close(BornBeforeFrameEnd(four, 3, 1.0f), 0.0f));
		// Half a particle already owed: the first comes that much sooner.
		const FrameBirths carried = SpreadBirths(0.5f, 2.0f);
		CHECK(Close(BornBeforeFrameEnd(carried, 0, 1.0f), 0.75f) && Close(BornBeforeFrameEnd(carried, 1, 1.0f), 0.25f));
		// A slow emitter, one particle every few frames: it is born part-way through its frame too.
		CHECK(Close(BornBeforeFrameEnd(SpreadBirths(0.9f, 0.25f), 0, 1.0f / 60.0f), 0.6f / 60.0f, 1.0e-6f));
		// In seconds: the same moments of a shorter frame.
		CHECK(Close(BornBeforeFrameEnd(four, 0, 1.0f / 60.0f), 0.75f / 60.0f, 1.0e-6f));

		// Nothing owed, a frame of no length, or no spreading asked for (a burst, Emit): born as the frame ends.
		CHECK(BornBeforeFrameEnd(SpreadBirths(0.3f, 0.0f), 0, 1.0f / 60.0f) == 0.0f);
		CHECK(BornBeforeFrameEnd(four, 0, 0.0f) == 0.0f);
		CHECK(BornBeforeFrameEnd(FrameBirths{}, 5, 1.0f / 60.0f) == 0.0f);
		// Never before the frame began, whatever the numbers.
		for (int i = 0; i < 2000; ++i) {
			const float dt = RandRange(0.0f, 0.2f);
			const float before = BornBeforeFrameEnd(SpreadBirths(RandRange(-1.0f, 2.0f), RandRange(-1.0f, 50.0f)), static_cast<int>(Next() % 60u), dt);
			CHECK(before >= 0.0f && before <= dt);
		}

		// Brought up to the frame's end. Born at the end: nothing to do.
		glm::vec3 position(1.0f, 2.0f, 3.0f), velocity(0.0f, 2.0f, 0.0f);
		CHECK(BringUpToDate(position, velocity, glm::vec3(9.0f), glm::vec3(0.0f, -9.81f, 0.0f), 0.0f) == 0.0f);
		CHECK(Close(position, glm::vec3(1.0f, 2.0f, 3.0f)) && Close(velocity, glm::vec3(0.0f, 2.0f, 0.0f)));
		// An emitter that stands still: the particle has flown for the time since.
		CHECK(Close(BringUpToDate(position, velocity, glm::vec3(0.0f), glm::vec3(0.0f), 0.5f), 0.5f));
		CHECK(Close(position, glm::vec3(1.0f, 3.0f, 3.0f)));
		// A moving emitter, a particle with no speed of its own: it is where the emitter was then.
		position = glm::vec3(10.0f, 0.0f, 0.0f); velocity = glm::vec3(0.0f);
		BringUpToDate(position, velocity, glm::vec3(10.0f, 0.0f, 0.0f), glm::vec3(0.0f), 0.25f);
		CHECK(Close(position, glm::vec3(7.5f, 0.0f, 0.0f)));
		// ... and one thrown along with the emitter's whole velocity is still with it.
		position = glm::vec3(10.0f, 0.0f, 0.0f); velocity = glm::vec3(10.0f, 0.0f, 0.0f);
		BringUpToDate(position, velocity, glm::vec3(10.0f, 0.0f, 0.0f), glm::vec3(0.0f), 0.25f);
		CHECK(Close(position, glm::vec3(10.0f, 0.0f, 0.0f)));
		// Gravity has pulled on it for that time.
		position = glm::vec3(0.0f); velocity = glm::vec3(0.0f);
		BringUpToDate(position, velocity, glm::vec3(0.0f), glm::vec3(0.0f, -10.0f, 0.0f), 0.1f);
		CHECK(Close(velocity, glm::vec3(0.0f, -1.0f, 0.0f)) && Close(position, glm::vec3(0.0f, -0.1f, 0.0f)));

		// The point of it all: an emitter flying along at 8 m/s, giving off 36.75 particles a
		// second that rise at 3 m/s, for two seconds. Whatever the frame rate, particle k must be
		// where one born at exactly k / rate seconds would be - and so evenly spaced, no beads.
		const float     rate = 36.75f, seconds = 2.0f;
		const glm::vec3 flight(8.0f, 0.0f, 0.0f), rise(0.0f, 3.0f, 0.0f);
		for (const int framesASecond : { 30, 60, 120, 24 }) {
			struct Mote { glm::vec3 position, velocity; float age; };
			std::vector<Mote> motes;
			glm::vec3 emitter(0.0f), last(0.0f);
			float     debt = 0.0f;
			const int frames = static_cast<int>(seconds * static_cast<float>(framesASecond));
			const float dt = 1.0f / static_cast<float>(framesASecond);
			for (int frame = 0; frame < frames; ++frame) {
				emitter = flight * (static_cast<float>(frame + 1) * dt);
				const glm::vec3 emitterVelocity = EmitterVelocity(last, emitter, dt);
				last = emitter;
				for (Mote& m : motes) { m.position += m.velocity * dt; m.age += dt; }   // as ParticleSystem::Simulate: move, then spawn
				const float perFrame = rate * dt;
				const FrameBirths births = SpreadBirths(debt, perFrame);
				debt += perFrame;
				const int owed = static_cast<int>(debt);
				debt -= static_cast<float>(owed);
				for (int n = 0; n < owed; ++n) {
					Mote m{ emitter, rise, 0.0f };
					m.age = BringUpToDate(m.position, m.velocity, emitterVelocity, glm::vec3(0.0f), BornBeforeFrameEnd(births, n, dt));
					motes.push_back(m);
				}
			}
			CHECK(motes.size() == 73u);   // 36.75 a second for two seconds
			float worst = 0.0f, worstAge = 0.0f, widestGap = 0.0f, narrowestGap = 1.0e9f;
			for (size_t k = 0; k < motes.size(); ++k) {
				const float born = static_cast<float>(k + 1) / rate;   // the moment the rate says
				worst    = std::max(worst, glm::distance(motes[k].position, flight * born + rise * (seconds - born)));
				worstAge = std::max(worstAge, std::fabs(motes[k].age - (seconds - born)));
				if (k > 0) {
					const float gap = motes[k].position.x - motes[k - 1].position.x;
					widestGap = std::max(widestGap, gap); narrowestGap = std::min(narrowestGap, gap);
				}
			}
			CHECK(worst < 2.0e-3f);          // within 2 mm of where each should be
			CHECK(worstAge < 1.0e-3f);
			CHECK(widestGap < 1.02f * (8.0f / rate) && narrowestGap > 0.98f * (8.0f / rate));   // evenly spaced along the flight
		}
	}

	void TestTravelDirection() {
		std::printf("the way a particle travels\n");

		// Along an axis, and at a slant: the same way, length 1.
		CHECK(Close(TravelDirection(glm::vec3(0.0f, 3.0f, 0.0f)), glm::vec3(0.0f, 1.0f, 0.0f)));
		CHECK(Close(TravelDirection(glm::vec3(-7.0f, 0.0f, 0.0f)), glm::vec3(-1.0f, 0.0f, 0.0f)));
		CHECK(Close(TravelDirection(glm::vec3(3.0f, 0.0f, -4.0f)), glm::vec3(0.6f, 0.0f, -0.8f)));
		// Its own velocity and the wind together: straight up at 1 m/s in a 1 m/s side wind goes up at 45 degrees.
		CHECK(Close(TravelDirection(glm::vec3(0.0f, 1.0f, 0.0f) + glm::vec3(1.0f, 0.0f, 0.0f)), glm::vec3(0.70710678f, 0.70710678f, 0.0f)));

		// Not moving, or not a number: no direction (the shader then does not turn it).
		CHECK(TravelDirection(glm::vec3(0.0f)) == glm::vec3(0.0f));
		const float nan = std::numeric_limits<float>::quiet_NaN(), inf = std::numeric_limits<float>::infinity();
		CHECK(TravelDirection(glm::vec3(nan, 1.0f, 0.0f)) == glm::vec3(0.0f));
		CHECK(TravelDirection(glm::vec3(1.0f, 0.0f, nan)) == glm::vec3(0.0f));
		CHECK(TravelDirection(glm::vec3(0.0f, inf, 0.0f)) == glm::vec3(0.0f));
		CHECK(TravelDirection(glm::vec3(-inf, inf, 1.0f)) == glm::vec3(0.0f));

		// Drag slows a particle for ever without stopping it: it keeps its direction all the way
		// down, and at speeds whose square a float cannot hold (very slow, very fast).
		const glm::vec3 way = glm::normalize(glm::vec3(0.3f, -0.9f, 0.5f));
		for (const float speed : { 1.0e-25f, 1.0e-20f, 1.0e-12f, 1.0e-6f, 1.0f, 1.0e6f, 1.0e20f, 1.0e30f }) {
			CHECK(Close(TravelDirection(way * speed), way, 1.0e-5f));
		}
		// A particle shot straight up turns over at the top, and only there.
		glm::vec3 velocity(0.0f, 2.0f, 0.0f);
		bool up = true, clean = true;
		for (int i = 0; i < 600; ++i) {
			velocity.y -= 9.81f / 240.0f;
			const glm::vec3 d = TravelDirection(velocity);
			const bool nowUp = d.y > 0.0f;
			clean = clean && Close(glm::length(d), 1.0f) && d.x == 0.0f && d.z == 0.0f && !(nowUp && !up);   // never back up once it is falling
			up = nowUp;
		}
		CHECK(clean && !up);

		// Any movement at all: length 1, and the same way as the movement.
		for (int i = 0; i < 4000; ++i) {
			const float     size   = std::pow(10.0f, RandRange(-20.0f, 20.0f));
			const glm::vec3 travel = glm::vec3(RandRange(-1.0f, 1.0f), RandRange(-1.0f, 1.0f), RandRange(-1.0f, 1.0f)) * size;
			const glm::vec3 d      = TravelDirection(travel);
			if (travel == glm::vec3(0.0f)) { CHECK(d == glm::vec3(0.0f)); continue; }
			CHECK(std::fabs(glm::length(d) - 1.0f) < 1.0e-5f);
			CHECK(glm::distance(d, glm::normalize(travel / size)) < 1.0e-4f);
		}
	}

	// One particle's whole life as ParticleSystem::Simulate steps it (age += dt; gone once its age
	// reaches its lifetime), flying straight at `velocity` from `start`, born `firstAge` seconds
	// before the end of its first frame. Checks every trail particle it gives off at `rate` and,
	// when it dies, the place and moment of its death. Returns how many trail particles there were.
	int LifeOfOne(const glm::vec3& start, const glm::vec3& velocity, float lifetime, float firstAge, float rate, const float* steps, int stepCount) {
		namespace Sub = ParticleSubEmit;
		float     age = firstAge;                       // as the particle system keeps it: a float, added to each frame
		double    frameEnd = static_cast<double>(firstAge);   // seconds since the particle was born, at the end of the frame
		glm::vec3 position = start + velocity * firstAge;
		int       count = 0;
		std::int64_t expected = 1;                      // the next k that has to come
		bool      ok = true, placed = true, timed = true, dead = false;

		const auto births = [&](const Sub::Source& source, float dt) {
			const Sub::Births range = Sub::TrailBirths(source, rate);
			for (std::int64_t k = range.first; k <= range.last; ++k) {
				ok = ok && k == expected;               // each k once, in order, none left out
				++expected; ++count;
				const Sub::Birth birth = Sub::TrailBirth(source, rate, k);
				const float      bornAt = static_cast<float>(static_cast<double>(k) / static_cast<double>(rate));   // the particle's age then
				placed = placed && glm::distance(birth.position, start + velocity * bornAt) <= 2.0e-4f * (1.0f + glm::length(velocity));
				timed  = timed && birth.earlier >= 0.0f && birth.earlier <= dt + 1.0e-5f
				               && std::fabs((frameEnd - static_cast<double>(birth.earlier)) - static_cast<double>(bornAt)) < 1.0e-4;
			}
		};

		// Its first frame: born in the middle of it.
		births(Sub::Born(position, velocity, age), firstAge);
		for (int frame = 0; frame < 100000 && !dead; ++frame) {
			const float dt = steps[frame % stepCount];
			const float ageBefore = age;
			age += dt;
			frameEnd += static_cast<double>(dt);
			if (age >= lifetime) {
				const Sub::Source source = Sub::Died(position, velocity, ageBefore, lifetime, dt);
				births(source, dt);
				const Sub::Birth last = Sub::DeathBirth(source);
				CHECK(source.died && Close(source.ageTo, lifetime, 1.0e-5f));
				CHECK(glm::distance(last.position, start + velocity * lifetime) <= 2.0e-4f * (1.0f + glm::length(velocity)));   // where it died, not where the frame ended
				CHECK(last.earlier >= 0.0f && last.earlier <= dt + 1.0e-5f && std::fabs((frameEnd - static_cast<double>(last.earlier)) - static_cast<double>(lifetime)) < 1.0e-4);
				dead = true;
				break;
			}
			const glm::vec3 before = position;
			position += velocity * dt;
			births(Sub::Moved(before, position, velocity, ageBefore, age), dt);
		}
		CHECK(dead);
		CHECK(ok);
		CHECK(placed);
		CHECK(timed);
		return count;
	}

	void TestSubEmitters() {
		std::printf("sub-emitters\n");
		namespace Sub = ParticleSubEmit;
		const float nan = std::numeric_limits<float>::quiet_NaN(), inf = std::numeric_limits<float>::infinity();

		// What a particle did in a frame.
		const Sub::Source moved = Sub::Moved(glm::vec3(1.0f, 0.0f, 0.0f), glm::vec3(3.0f, 0.0f, 0.0f), glm::vec3(20.0f, 0.0f, 0.0f), 0.5f, 0.6f);
		CHECK(moved.from == glm::vec3(1.0f, 0.0f, 0.0f) && moved.to == glm::vec3(3.0f, 0.0f, 0.0f) && moved.velocity == glm::vec3(20.0f, 0.0f, 0.0f));
		CHECK(moved.ageFrom == 0.5f && moved.ageTo == 0.6f && moved.left == 0.0f && !moved.died);
		const Sub::Source born = Sub::Born(glm::vec3(0.0f, 4.0f, 0.0f), glm::vec3(0.0f, 10.0f, 0.0f), 0.01f);
		CHECK(Close(born.from, glm::vec3(0.0f, 3.9f, 0.0f)) && born.to == glm::vec3(0.0f, 4.0f, 0.0f) && born.ageFrom == 0.0f && born.ageTo == 0.01f && !born.died);
		const Sub::Source died = Sub::Died(glm::vec3(0.0f, 0.0f, 2.0f), glm::vec3(0.0f, 0.0f, 5.0f), 0.95f, 1.0f, 0.1f);   // half way through the frame
		CHECK(died.died && Close(died.to, glm::vec3(0.0f, 0.0f, 2.25f)) && Close(died.ageTo, 1.0f) && Close(died.left, 0.05f));
		CHECK(Close(Sub::DeathBirth(died).position, glm::vec3(0.0f, 0.0f, 2.25f)) && Close(Sub::DeathBirth(died).earlier, 0.05f));
		// A particle that dies has lived its lifetime, to the last digit: a short-lived one dies in a
		// frame that covers most of its life, where "its age before + what it lived of the frame"
		// would round to something else, and a trail particle due at that very age could be lost.
		bool exact = true;
		for (int i = 0; i < 3000; ++i) {
			const float lifetime  = RandRange(0.01f, 2.0f);
			const float ageBefore = lifetime * RandRange(0.0f, 0.5f);
			const Sub::Source gone = Sub::Died(glm::vec3(0.0f), glm::vec3(1.0f), ageBefore, lifetime, lifetime);
			exact = exact && gone.ageTo == lifetime && gone.left >= 0.0f;
		}
		CHECK(exact);
		// Its lifetime was already up (cut short from outside): it dies where it is, as the frame begins.
		const Sub::Source late = Sub::Died(glm::vec3(7.0f), glm::vec3(1.0f), 2.0f, 1.0f, 0.1f);
		CHECK(late.died && late.to == glm::vec3(7.0f) && Close(late.left, 0.1f));

		// Which trail particles a stretch of life owes: those whose age k / rate is after its start
		// and not after its end.
		Sub::Births b = Sub::TrailBirths(Sub::Moved(glm::vec3(0.0f), glm::vec3(1.0f), glm::vec3(0.0f), 0.0f, 0.1f), 20.0f);     // ages 0.05 and 0.1
		CHECK(b.first == 1 && b.last == 2);
		b = Sub::TrailBirths(Sub::Moved(glm::vec3(0.0f), glm::vec3(1.0f), glm::vec3(0.0f), 0.25f, 0.5f), 4.0f);               // 0.25 belongs to the frame before; 0.5 to this one
		CHECK(b.first == 2 && b.last == 2);
		b = Sub::TrailBirths(Sub::Moved(glm::vec3(0.0f), glm::vec3(1.0f), glm::vec3(0.0f), 0.26f, 0.49f), 4.0f);              // none
		CHECK(b.last < b.first);
		b = Sub::TrailBirths(Sub::Moved(glm::vec3(0.0f), glm::vec3(1.0f), glm::vec3(0.0f), 0.3f, 0.3f), 1000.0f);             // a frame of no time
		CHECK(b.last < b.first);
		// A rate that is no rate: nothing. One beyond the fastest counts as the fastest.
		for (const float rate : { 0.0f, -5.0f, nan, inf, -inf }) {
			b = Sub::TrailBirths(Sub::Moved(glm::vec3(0.0f), glm::vec3(1.0f), glm::vec3(0.0f), 0.0f, 1.0f), rate);
			CHECK(b.last < b.first);
		}
		CHECK(Sub::TrailRate(1.0e9f) == Sub::kFastestTrail && Sub::TrailRate(-1.0f) == 0.0f && Sub::TrailRate(nan) == 0.0f && Sub::TrailRate(50.0f) == 50.0f);
		b = Sub::TrailBirths(Sub::Moved(glm::vec3(0.0f), glm::vec3(1.0f), glm::vec3(0.0f), 0.0f, 1.0f), 1.0e9f);
		CHECK(b.first == 1 && b.last == static_cast<std::int64_t>(Sub::kFastestTrail));
		// Ages that are not numbers: nothing (and no endless loop).
		Sub::Source broken = moved; broken.ageTo = nan;
		b = Sub::TrailBirths(broken, 100.0f);
		CHECK(b.last < b.first);
		broken = moved; broken.ageFrom = nan; broken.ageTo = inf;
		b = Sub::TrailBirths(broken, 100.0f);
		CHECK(b.last < b.first);
		broken = moved; broken.ageFrom = nan;
		b = Sub::TrailBirths(broken, 100.0f);
		CHECK(b.last < b.first);

		// Where and when: a quarter, a half and all of the way along the stretch.
		const Sub::Source stretch = Sub::Moved(glm::vec3(0.0f), glm::vec3(8.0f, 0.0f, 0.0f), glm::vec3(80.0f, 0.0f, 0.0f), 1.0f, 1.1f);
		Sub::Birth at = Sub::TrailBirth(stretch, 40.0f, 41);      // age 1.025
		CHECK(Close(at.position, glm::vec3(2.0f, 0.0f, 0.0f), 1.0e-4f) && Close(at.earlier, 0.075f, 1.0e-5f));
		at = Sub::TrailBirth(stretch, 40.0f, 42);                 // age 1.05
		CHECK(Close(at.position, glm::vec3(4.0f, 0.0f, 0.0f), 1.0e-4f) && Close(at.earlier, 0.05f, 1.0e-5f));
		at = Sub::TrailBirth(stretch, 40.0f, 44);                 // age 1.1: the frame's end
		CHECK(Close(at.position, glm::vec3(8.0f, 0.0f, 0.0f), 1.0e-4f) && Close(at.earlier, 0.0f, 1.0e-5f));
		// On a particle that died half way through the frame, the rest of the frame counts too.
		at = Sub::TrailBirth(died, 40.0f, 39);                    // age 0.975, half way between 0.95 and its death at 1.0
		CHECK(Close(at.position, glm::vec3(0.0f, 0.0f, 2.125f), 1.0e-4f) && Close(at.earlier, 0.075f, 1.0e-5f));

		// A whole life, at steady frame rates and at awkward ones: exactly lifetime x rate (rounded
		// down) trail particles, each k once and in order, each where the particle was at k / rate.
		const float steady[4][1] = { { 1.0f / 24.0f }, { 1.0f / 30.0f }, { 1.0f / 60.0f }, { 1.0f / 120.0f } };
		const float mixed[]   = { 1.0f / 60.0f, 1.0f / 24.0f, 0.0f, 1.0f / 144.0f, 0.1f, 1.0f / 500.0f };
		const glm::vec3 start(2.0f, -1.0f, 5.0f), velocity(6.0f, 9.0f, -3.0f);
		for (int r = 0; r < 4; ++r) {
			CHECK(LifeOfOne(start, velocity, 0.8f, 0.0f, 37.0f, steady[r], 1) == 29);       // 0.8 x 37 = 29.6
			CHECK(LifeOfOne(start, velocity, 0.8f, 0.007f, 37.0f, steady[r], 1) == 29);     // born in the middle of a frame
			CHECK(LifeOfOne(start, velocity, 1.3f, 0.004f, 500.0f, steady[r], 1) == 649);   // several a frame; 1.3f is just under 1.3
			CHECK(LifeOfOne(start, velocity, 2.0f, 0.0f, 0.7f, steady[r], 1) == 1);         // fewer than one a second
			CHECK(LifeOfOne(start, velocity, 1.0f, 0.0f, 0.5f, steady[r], 1) == 0);         // its first would come after its death
		}
		CHECK(LifeOfOne(start, velocity, 0.8f, 0.003f, 37.0f, mixed, 6) == 29);
		CHECK(LifeOfOne(start, velocity, 1.3f, 0.0f, 500.0f, mixed, 6) == 649);
		CHECK(LifeOfOne(start, velocity, 0.05f, 0.049f, 2000.0f, mixed, 6) == 100);         // nearly its whole life in its first frame

		// Any life, any rate, any frame times.
		for (int i = 0; i < 400; ++i) {
			float steps[5];
			for (float& s : steps) { s = Rand01() < 0.15f ? 0.0f : RandRange(0.001f, 0.12f); }
			if (steps[0] + steps[1] + steps[2] + steps[3] + steps[4] <= 0.0f) { steps[0] = 0.02f; }   // time has to pass
			const float lifetime = RandRange(0.02f, 3.0f);
			const float rate     = std::pow(10.0f, RandRange(-0.5f, 3.2f));
			const float firstAge = std::min(RandRange(0.0f, 0.05f), lifetime * 0.9f);
			const glm::vec3 from(RandRange(-20.0f, 20.0f), RandRange(-20.0f, 20.0f), RandRange(-20.0f, 20.0f));
			const glm::vec3 way(RandRange(-15.0f, 15.0f), RandRange(-15.0f, 15.0f), RandRange(-15.0f, 15.0f));
			const int count = LifeOfOne(from, way, lifetime, firstAge, rate, steps, 5);
			CHECK(count == static_cast<int>(std::floor(static_cast<double>(lifetime) * static_cast<double>(Sub::TrailRate(rate)))));
		}
	}

	void TestPlume() {
		std::printf("a plume in the wind\n");
		// Many plumes in different places, so that one place's wind does not decide the answer.
		const int plumes = 40;
		float calmWidth = 0.0f, calmHeight = 0.0f, windyWidth = 0.0f, windyHeight = 0.0f;
		bool  allNumbers = true;
		for (int i = 0; i < plumes; ++i) {
			const glm::vec3 emitter = RandPoint(200.0f);
			float width = 0.0f, height = 0.0f;
			Plume(emitter, 0.0f, width, height);
			calmWidth += width / plumes; calmHeight += height / plumes;
			Plume(emitter, 0.8f, width, height);
			windyWidth += width / plumes; windyHeight += height / plumes;
			allNumbers = allNumbers && std::isfinite(width) && std::isfinite(height);
		}
		CHECK(allNumbers);
		CHECK(calmWidth < 0.25f);                              // without wind: a thin column
		CHECK(windyWidth > 3.0f * calmWidth);                  // the wind spreads it well out ...
		CHECK(windyWidth < 3.0f);                              // ... about as far as its speed and the time allow, no further
		CHECK(std::fabs(windyHeight - calmHeight) < 0.15f * calmHeight);   // and it has no favourite direction: no higher, no lower
	}

	void TestBirthRandom() {
		std::printf("a particle's own random number\n");

		// Always at least 0 and below 1; the same for the same birth and seed.
		bool inRange = true, repeats = true;
		for (std::uint32_t birth = 0; birth < 20000; ++birth) {
			const float r = BirthRandom(birth, 7u);
			inRange = inRange && r >= 0.0f && r < 1.0f;
			repeats = repeats && r == BirthRandom(birth, 7u);
		}
		CHECK(inRange);
		CHECK(repeats);
		CHECK(BirthRandom(0xFFFFFFFFu, 0xFFFFFFFFu) < 1.0f && BirthRandom(0u, 0u) >= 0.0f);

		// Spread evenly: ten equal shares of 0..1 each get about a tenth of 20000 births, and the
		// numbers average a half - for the default seed, for seed 0, and for a large one.
		for (const std::uint32_t seed : { 1u, 0u, 3000000000u }) {
			int    shares[10] = {};
			double sum = 0.0;
			for (std::uint32_t birth = 0; birth < 20000; ++birth) {
				const float r = BirthRandom(birth, seed);
				++shares[std::min(static_cast<int>(r * 10.0f), 9)];
				sum += r;
			}
			bool even = true;
			for (const int share : shares) { even = even && share > 1800 && share < 2200; }
			CHECK(even);
			CHECK(std::fabs(sum / 20000.0 - 0.5) < 0.01);
		}

		// One birth after another is not like the last: neighbours are no nearer each other than
		// chance would have them (a third apart on average), and never the same.
		double apart = 0.0;
		bool   same = false;
		for (std::uint32_t birth = 0; birth + 1 < 20000; ++birth) {
			const float a = BirthRandom(birth, 1u), b = BirthRandom(birth + 1, 1u);
			apart += std::fabs(a - b);
			same = same || a == b;
		}
		CHECK(!same);
		CHECK(std::fabs(apart / 19999.0 - 1.0 / 3.0) < 0.01);

		// Another emitter (another seed) has other numbers: the first hundred births share next to none.
		int alike = 0;
		for (std::uint32_t birth = 0; birth < 100; ++birth) {
			if (std::fabs(BirthRandom(birth, 1u) - BirthRandom(birth, 2u)) < 0.001f) { ++alike; }
		}
		CHECK(alike <= 2);
	}

	// ---- Mesh particles (ParticleMesh.h): the turn, the matrix, the life in the seed -------------
	void TestParticleMesh() {
		std::printf("mesh particles\n");
		using namespace Crucible::ParticleMesh;
		const glm::vec3 X(1.0f, 0.0f, 0.0f), Y(0.0f, 1.0f, 0.0f), Z(0.0f, 0.0f, 1.0f);
		const auto isTurn = [](const glm::quat& q) { return std::fabs(glm::length(q) - 1.0f) < 1e-4f; };
		std::uint32_t lcg = 12345u;
		const auto next = [&lcg]() { lcg = lcg * 1664525u + 1013904223u; return static_cast<float>(lcg >> 8) * (1.0f / 16777216.0f); };

		// A particle starts turned any way at all: every start is a turn, no direction is a favourite
		// (the mesh's own up, over many particles, averages to nothing and its square to a third on each
		// axis), neighbours in the emitter's run of random numbers are not alike, and its axis the same.
		{
			const int n = 20000;
			int notTurns = 0, notUnitAxes = 0, alike = 0;
			glm::vec3 sumUp(0.0f), sumUpSquared(0.0f), sumAxis(0.0f), sumAxisSquared(0.0f), previousUp(0.0f);
			for (int i = 0; i < n; ++i) {
				const float random = (static_cast<float>(i) + 0.5f) / static_cast<float>(n);
				const glm::quat start = StartTurn(random);
				if (!isTurn(start)) { ++notTurns; }
				const glm::vec3 up = start * Y;
				sumUp += up; sumUpSquared += up * up;
				const glm::vec3 axis = TumbleAxis(random);
				if (std::fabs(glm::length(axis) - 1.0f) > 1e-4f) { ++notUnitAxes; }
				sumAxis += axis; sumAxisSquared += axis * axis;
				if (i > 0 && glm::length(up - previousUp) < 0.02f) { ++alike; }
				previousUp = up;
			}
			const float count = static_cast<float>(n);
			CHECK(notTurns == 0);
			CHECK(notUnitAxes == 0);
			CHECK(glm::length(sumUp / count) < 0.03f);
			CHECK(glm::length(sumAxis / count) < 0.03f);
			for (int k = 0; k < 3; ++k) {
				CHECK(std::fabs(sumUpSquared[k] / count - 1.0f / 3.0f) < 0.02f);
				CHECK(std::fabs(sumAxisSquared[k] / count - 1.0f / 3.0f) < 0.02f);
			}
			CHECK(alike < n / 1000);
			// The same particle is turned the same way every frame.
			CHECK(StartTurn(0.37f) == StartTurn(0.37f));
			CHECK(TumbleAxis(0.37f) == TumbleAxis(0.37f));
			// Each of the numbers made from a particle's own is below 1 and at least 0, whatever it is given.
			int outside = 0;
			for (const float random : { -1.0f, 0.0f, 0.25f, 0.999999f, 1.0f, 2.0f }) {
				for (std::uint32_t which = 0; which < 8; ++which) {
					const float v = Spread(random, which);
					if (!(v >= 0.0f && v < 1.0f)) { ++outside; }
				}
			}
			CHECK(outside == 0);
		}

		// Tumbling: at angle 0 it is the start; after that it is the start turned by exactly that angle
		// about the particle's own axis.
		for (int i = 0; i < 400; ++i) {
			const float random = next();
			const float angle  = (next() - 0.5f) * 6.0f;                     // -3 .. 3 radians
			CHECK(glm::length((Tumbling(random, 0.0f) * X) - (StartTurn(random) * X)) < 1e-4f);
			const glm::quat turned = Tumbling(random, angle);
			CHECK(isTurn(turned));
			const glm::quat since = turned * glm::inverse(StartTurn(random));
			const float     w     = std::min(std::fabs(since.w), 1.0f);
			CHECK(std::fabs(2.0f * std::acos(w) - std::fabs(angle)) < 2e-3f);
			if (std::fabs(angle) > 0.1f) {
				const glm::vec3 about = glm::normalize(glm::vec3(since.x, since.y, since.z)) * (since.w < 0.0f ? -1.0f : 1.0f);
				CHECK(glm::dot(about, TumbleAxis(random)) * (angle < 0.0f ? -1.0f : 1.0f) > 0.999f);
			}
		}

		// Aligned: the mesh's own +Y is the way the particle travels, whichever way that is (straight
		// up and straight down included); nothing is mirrored; the roll turns the mesh about that
		// line by exactly the angle and leaves the line alone.
		{
			std::vector<glm::vec3> headings = { Y, -Y, X, -X, Z, -Z, glm::normalize(glm::vec3(0.001f, 1.0f, 0.0f)), glm::normalize(glm::vec3(0.0f, -1.0f, 0.002f)) };
			for (int i = 0; i < 2000; ++i) {
				const float y = next() * 2.0f - 1.0f, phi = next() * kTwoPi, r = std::sqrt(std::max(0.0f, 1.0f - y * y));
				headings.push_back(glm::vec3(r * std::cos(phi), y, r * std::sin(phi)));
			}
			int offLine = 0, notTurns = 0, mirrored = 0, wrongRoll = 0;
			for (const glm::vec3& heading : headings) {
				const float     angle = (next() - 0.5f) * 6.0f;
				const glm::quat rest  = Aligned(heading, 0.0f);
				const glm::quat q     = Aligned(heading, angle);
				if (!isTurn(q) || !isTurn(rest)) { ++notTurns; }
				if (glm::length(q * Y - heading) > 2e-3f || glm::length(rest * Y - heading) > 2e-3f) { ++offLine; }
				if (glm::dot(glm::cross(q * X, q * Y), q * Z) < 0.999f) { ++mirrored; }
				if (std::fabs(glm::dot(q * X, rest * X) - std::cos(angle)) > 2e-3f) { ++wrongRoll; }
				if (std::fabs(glm::dot(glm::cross(rest * X, q * X), heading) - std::sin(angle)) > 2e-3f) { ++wrongRoll; }   // and the right way round
			}
			CHECK(offLine == 0);
			CHECK(notTurns == 0);
			CHECK(mirrored == 0);
			CHECK(wrongRoll == 0);
		}

		// Turn: which of the two a particle gets. Aligned and moving: its heading. Aligned and not
		// moving, or not aligned: it tumbles. An emitter's own turn is applied to a tumbling particle
		// (one that lives in the emitter's space) and not to a heading, which is already the world's.
		{
			const glm::quat none(1.0f, 0.0f, 0.0f, 0.0f);
			const glm::quat frame = glm::angleAxis(1.1f, glm::normalize(glm::vec3(0.3f, 1.0f, -0.2f)));
			const glm::vec3 heading = glm::normalize(glm::vec3(1.0f, 2.0f, -0.5f));
			CHECK(glm::length(Turn(true, heading, 0.4f, 0.7f, none) * Y - heading) < 2e-3f);
			CHECK(glm::length(Turn(true, heading, 0.4f, 0.7f, frame) * Y - heading) < 2e-3f);
			CHECK(glm::length(Turn(true, glm::vec3(0.0f), 0.4f, 0.7f, none) * X - Tumbling(0.4f, 0.7f) * X) < 1e-4f);
			CHECK(glm::length(Turn(false, heading, 0.4f, 0.7f, none) * X - Tumbling(0.4f, 0.7f) * X) < 1e-4f);
			CHECK(glm::length(Turn(false, heading, 0.4f, 0.7f, frame) * X - frame * (Tumbling(0.4f, 0.7f) * X)) < 1e-4f);
			CHECK(isTurn(Turn(false, heading, 0.4f, 0.7f, frame)));
		}

		// TurnOf: an emitter's matrix without its scale. A matrix with an axis flattened to nothing
		// or mirrored gives no turn (and no bad number).
		{
			const glm::quat turn = glm::angleAxis(0.9f, glm::normalize(glm::vec3(1.0f, -2.0f, 0.5f)));
			glm::mat3 basis = glm::mat3_cast(turn);
			basis[0] *= 3.0f; basis[1] *= 0.25f; basis[2] *= 7.0f;
			const glm::quat back = TurnOf(basis);
			CHECK(glm::length(back * X - turn * X) < 1e-4f && glm::length(back * Y - turn * Y) < 1e-4f);
			glm::mat3 flat = basis; flat[1] = glm::vec3(0.0f);
			CHECK(TurnOf(flat) == glm::quat(1.0f, 0.0f, 0.0f, 0.0f));
			glm::mat3 mirror = basis; mirror[0] = -mirror[0];
			CHECK(TurnOf(mirror) == glm::quat(1.0f, 0.0f, 0.0f, 0.0f));
		}

		// Placement: the mesh's own axes are as long as the shape times the size and point where the
		// turn puts them, its origin is the particle's place, and it is never mirrored. Size 0 gives
		// a matrix of plain zeros and the place, no bad number.
		{
			int wrong = 0;
			for (int i = 0; i < 500; ++i) {
				const glm::quat turn = Tumbling(next(), next() * 5.0f);
				const glm::vec3 place(next() * 100.0f - 50.0f, next() * 20.0f, next() * 100.0f - 50.0f);
				const glm::vec3 shape(0.1f + next() * 3.0f, 0.1f + next() * 3.0f, 0.1f + next() * 3.0f);
				const float     size = 0.05f + next() * 4.0f;
				const glm::mat4 m = Placement(place, turn, size, shape);
				bool ok = glm::length(glm::vec3(m[3]) - place) < 1e-5f && m[3].w == 1.0f && m[0].w == 0.0f && m[1].w == 0.0f && m[2].w == 0.0f;
				ok = ok && glm::length(glm::vec3(m[0]) - (turn * X) * (shape.x * size)) < 1e-3f;
				ok = ok && glm::length(glm::vec3(m[1]) - (turn * Y) * (shape.y * size)) < 1e-3f;
				ok = ok && glm::length(glm::vec3(m[2]) - (turn * Z) * (shape.z * size)) < 1e-3f;
				ok = ok && glm::determinant(glm::mat3(m)) > 0.0f;
				if (!ok) { ++wrong; }
			}
			CHECK(wrong == 0);
			const glm::mat4 nothing = Placement(glm::vec3(1.0f, 2.0f, 3.0f), StartTurn(0.5f), 0.0f, glm::vec3(1.0f));
			CHECK(glm::vec3(nothing[0]) == glm::vec3(0.0f) && glm::vec3(nothing[1]) == glm::vec3(0.0f) && glm::vec3(nothing[2]) == glm::vec3(0.0f));
			CHECK(glm::vec3(nothing[3]) == glm::vec3(1.0f, 2.0f, 3.0f));
			const glm::mat4 negative = Placement(glm::vec3(0.0f), StartTurn(0.5f), -2.0f, glm::vec3(1.0f, -1.0f, 1.0f));
			CHECK(glm::vec3(negative[0]) == glm::vec3(0.0f) && glm::vec3(negative[1]) == glm::vec3(0.0f));
		}

		// What the particle pass's vertex shader does to a vertex (Particle.slang, particleMeshVert:
		// place + TurnedByQuaternion(turn, vertex x shape x size), copied here word for word) is what
		// Placement gives as a matrix; and its normal (the normal over the shape, turned) is square to
		// the stretched surface.
		{
			const auto turnedByQuaternion = [](const glm::vec4& q, const glm::vec3& v) {
				const glm::vec3 qv(q.x, q.y, q.z);
				const glm::vec3 t = 2.0f * glm::cross(qv, v);
				return v + q.w * t + glm::cross(qv, t);
			};
			int wrong = 0, normalWrong = 0;
			for (int i = 0; i < 2000; ++i) {
				const glm::quat turn = i % 2 == 0 ? Tumbling(next(), next() * 9.0f)
				                                  : Aligned(glm::normalize(glm::vec3(next() - 0.5f, next() - 0.5f, next() - 0.5f) + glm::vec3(1e-3f)), next() * 9.0f);
				const glm::vec4 sent(turn.x, turn.y, turn.z, turn.w);   // as ParticleSystem::Submit writes it into GpuParticle::axisRot
				const glm::vec3 place(next() * 60.0f - 30.0f, next() * 10.0f, next() * 60.0f - 30.0f);
				const glm::vec3 shape(0.1f + next() * 2.0f, 0.1f + next() * 2.0f, 0.1f + next() * 2.0f);
				const float     size = 0.05f + next() * 3.0f;
				const glm::vec3 vertex(next() - 0.5f, next() - 0.5f, next() - 0.5f);
				const glm::vec3 shader = place + turnedByQuaternion(sent, vertex * shape * size);
				const glm::vec3 matrix = glm::vec3(Placement(place, turn, size, shape) * glm::vec4(vertex, 1.0f));
				if (glm::length(shader - matrix) > 2e-4f) { ++wrong; }
				// Two directions that lie in a face, and the face's normal: after the stretch and the turn
				// the shader's normal is still square to both.
				const glm::vec3 n = glm::normalize(glm::vec3(next() - 0.5f, next() - 0.5f, next() - 0.5f) + glm::vec3(1e-3f));
				const glm::vec3 inFace1 = glm::normalize(glm::cross(n, glm::vec3(0.3f, 1.0f, 0.2f)));
				const glm::vec3 inFace2 = glm::cross(n, inFace1);
				const glm::vec3 shaderNormal = glm::normalize(turnedByQuaternion(sent, n / glm::max(shape, glm::vec3(1e-4f))));
				const glm::vec3 moved1 = glm::normalize(turnedByQuaternion(sent, inFace1 * shape * size));
				const glm::vec3 moved2 = glm::normalize(turnedByQuaternion(sent, inFace2 * shape * size));
				if (std::fabs(glm::dot(shaderNormal, moved1)) > 2e-3f || std::fabs(glm::dot(shaderNormal, moved2)) > 2e-3f) { ++normalWrong; }
			}
			CHECK(wrong == 0);
			CHECK(normalWrong == 0);
		}
	}

}   // namespace

int main() {
	TestCurve();
	TestSafety();
	TestGradient();
	TestEditing();
	TestMany();
	TestNoise();
	TestWind();
	TestTurbulence();
	TestEmitterVelocity();
	TestPlume();
	TestBirths();
	TestTravelDirection();
	TestBirthRandom();
	TestSubEmitters();
	TestParticleMesh();

	std::printf("ParticleTests: %d checks, %d failed\n", g_checks, g_failed);
	return g_failed == 0 ? 0 : 1;
}
