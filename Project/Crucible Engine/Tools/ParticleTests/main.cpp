/*!
* @file			main.cpp
* @author		Chewn Thing Kwan
* @par			kwan.c@digipen.edu
* @date			16 December 2026
*
* @brief		Tests for what changes over a particle's life: the curves and colour gradients
*				of Engine/src/Graphics/Particles/ParticleCurves.h.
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
* All Content copyrighted 2026 DigiPen Institute of Technology Singapore.
* All Rights Reserved
*/
#include "Graphics/Particles/ParticleCurves.h"

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <limits>
#include <vector>

using namespace Crucible;
using namespace Crucible::ParticleCurves;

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

}   // namespace

int main() {
	TestCurve();
	TestSafety();
	TestGradient();
	TestEditing();
	TestMany();

	std::printf("ParticleTests: %d checks, %d failed\n", g_checks, g_failed);
	return g_failed == 0 ? 0 : 1;
}
