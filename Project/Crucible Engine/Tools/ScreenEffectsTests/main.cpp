/*!
* @file			main.cpp
* @author		Chewn Thing Kwan
* @par			kwan.c@digipen.edu
* @date			12 December 2026
*
* @brief		Tests for the player's own screen effects (Engine/src/Graphics/ScreenEffects):
*				layers, flashes, fades, and how they combine into what the shader is given.
*
* A small program of its own, because that code needs neither the renderer nor a window:
*
*     ScreenEffectsTests               runs the tests; prints what failed; returns 1 if any did
*
* What is tested: an empty stack is "no effect"; a layer set again is replaced, not added;
* layers pile up without passing full strength, mix their colours by strength, and give the
* same result in any order; fades in and out take the time asked and free their layer at the
* end; a flash is full at once, a quarter at half time and gone at the end; the layer and
* flash limits; a name gives the same key as the C# side (ScreenEffects.cs); values that are
* out of range or not numbers never reach the result; colours are converted from sRGB; and
* twenty thousand frames of a pulsing layer with random flashes stay in range and leave
* nothing behind.
*
* Also here, because it too needs neither the renderer nor a window: the order see-through
* meshes are drawn in (Engine/src/Graphics/SeeThroughOrder.h). With every material's order 0
* the scene pass draws exactly what it drew before there was an order; with orders, every
* mesh is drawn once, a lower order before a higher one, in one half or in two.
*
* All Content copyrighted 2026 DigiPen Institute of Technology Singapore.
* All Rights Reserved
*/
#include "Graphics/ScreenEffects.h"
#include "Graphics/SceneLook.h"
#include "Graphics/SeeThroughOrder.h"

#include <algorithm>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <limits>
#include <string>
#include <vector>

using namespace Crucible;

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

	bool Close(float a, float b, float tolerance = 1e-4f) {
		return std::fabs(a - b) <= tolerance;
	}

	bool CloseRgb(const glm::vec4& colour, float r, float g, float b, float tolerance = 1e-4f) {
		return Close(colour.r, r, tolerance) && Close(colour.g, g, tolerance) && Close(colour.b, b, tolerance);
	}

	// What ScreenEffects.cs does with a C# string: FNV-1a over each 16-bit character, low byte
	// then high byte.
	std::uint64_t ManagedKey(const std::u16string& name) {
		std::uint64_t hash = 14695981039346656037ull;
		for (const char16_t c : name) {
			hash ^= static_cast<std::uint8_t>(c & 0xFF);
			hash *= 1099511628211ull;
			hash ^= static_cast<std::uint8_t>(c >> 8);
			hash *= 1099511628211ull;
		}
		return hash;
	}

	ScreenEffect Glow(float r, float g, float b, float strength, float softness = 0.0f) {
		ScreenEffect effect;
		effect.edgeColour   = glm::vec3(r, g, b);
		effect.edgeGlow     = strength;
		effect.edgeSoftness = softness;
		return effect;
	}

	ScreenEffect Wash(float r, float g, float b, float amount) {
		ScreenEffect effect;
		effect.washColour = glm::vec3(r, g, b);
		effect.wash       = amount;
		return effect;
	}

	void TestNothingSet() {
		ScreenEffectStack stack;
		const ScreenEffectState state = stack.Resolve();
		CHECK(state.edge.a == 0.0f && state.wash.a == 0.0f && state.desaturate == 0.0f && state.chromaticAberration == 0.0f);
		CHECK(Close(state.edgeSoftness, 0.5f));
		CHECK(stack.ActiveCount() == 0);
		// A default state is the same "no effect": what views other than the game's are given.
		const ScreenEffectState none;
		CHECK(none.edge.a == 0.0f && none.wash.a == 0.0f && none.desaturate == 0.0f && none.chromaticAberration == 0.0f);
	}

	void TestOneLayer() {
		ScreenEffectStack stack;
		CHECK(stack.Set("out of bounds", Glow(1, 0, 0, 0.5f)));
		ScreenEffectState state = stack.Resolve();
		CHECK(Close(state.edge.a, 0.5f) && CloseRgb(state.edge, 1, 0, 0));
		CHECK(Close(state.edgeSoftness, ScreenEffectStack::kDefaultEdgeSoftness));
		CHECK(stack.ActiveCount() == 1);
		// Set again: replaced, not added.
		CHECK(stack.Set("out of bounds", Glow(0, 0, 1, 0.25f, 0.8f)));
		state = stack.Resolve();
		CHECK(Close(state.edge.a, 0.25f) && CloseRgb(state.edge, 0, 0, 1) && Close(state.edgeSoftness, 0.8f));
		CHECK(stack.ActiveCount() == 1);
	}

	void TestLayersCombine() {
		// Strengths pile up without passing 1; colour and softness are weighted by strength; the
		// order the layers were set in does not matter.
		ScreenEffectStack first, second;
		first.Set("x", Glow(1, 0, 0, 0.5f, 0.2f));
		first.Set("y", Glow(0, 0, 1, 0.5f, 0.6f));
		second.Set("y", Glow(0, 0, 1, 0.5f, 0.6f));
		second.Set("x", Glow(1, 0, 0, 0.5f, 0.2f));
		const ScreenEffectState a = first.Resolve();
		const ScreenEffectState b = second.Resolve();
		CHECK(Close(a.edge.a, 0.75f) && CloseRgb(a.edge, 0.5f, 0, 0.5f) && Close(a.edgeSoftness, 0.4f));
		CHECK(Close(a.edge.a, b.edge.a) && CloseRgb(a.edge, b.edge.r, b.edge.g, b.edge.b) && Close(a.edgeSoftness, b.edgeSoftness));

		// Unequal strengths: the stronger layer's colour counts for more.
		ScreenEffectStack uneven;
		uneven.Set("x", Glow(1, 0, 0, 0.6f));
		uneven.Set("y", Glow(0, 0, 1, 0.2f));
		const ScreenEffectState c = uneven.Resolve();
		CHECK(Close(c.edge.a, 1.0f - 0.4f * 0.8f) && CloseRgb(c.edge, 0.75f, 0, 0.25f));

		// Wash, drained colour and fringing.
		ScreenEffectStack other;
		ScreenEffect effect = Wash(0, 0, 0, 0.5f);
		effect.desaturate          = 0.5f;
		effect.chromaticAberration = 0.7f;
		other.Set("a", effect);
		other.Set("b", effect);
		const ScreenEffectState d = other.Resolve();
		CHECK(Close(d.wash.a, 0.75f) && CloseRgb(d.wash, 0, 0, 0));
		CHECK(Close(d.desaturate, 0.75f));
		CHECK(Close(d.chromaticAberration, 1.0f));   // 0.7 + 0.7, capped
		CHECK(d.edge.a == 0.0f);
	}

	void TestFadeIn() {
		// Setting the layer every frame (to animate it) does not restart its fade.
		ScreenEffectStack stack;
		stack.Set("x", Glow(1, 0, 0, 0.8f), 2.0f);
		CHECK(Close(stack.Resolve().edge.a, 0.0f));
		for (int i = 0; i < 10; ++i) { stack.Advance(0.1f); stack.Set("x", Glow(1, 0, 0, 0.8f), 2.0f); }
		CHECK(Close(stack.Resolve().edge.a, 0.4f, 1e-3f));
		for (int i = 0; i < 10; ++i) { stack.Advance(0.1f); stack.Set("x", Glow(1, 0, 0, 0.8f), 2.0f); }
		CHECK(Close(stack.Resolve().edge.a, 0.8f, 1e-3f));
		for (int i = 0; i < 10; ++i) { stack.Advance(0.1f); stack.Set("x", Glow(1, 0, 0, 0.8f), 2.0f); }
		CHECK(Close(stack.Resolve().edge.a, 0.8f, 1e-3f));   // stays at full weight

		// Set with no fade: at full weight at once, even on a layer still fading in.
		ScreenEffectStack other;
		other.Set("x", Glow(1, 0, 0, 0.8f), 2.0f);
		other.Advance(0.5f);
		other.Set("x", Glow(1, 0, 0, 0.8f));
		CHECK(Close(other.Resolve().edge.a, 0.8f));
	}

	void TestClear() {
		ScreenEffectStack stack;
		stack.Set("x", Glow(1, 0, 0, 1.0f));
		CHECK(stack.Clear("x") && stack.ActiveCount() == 0 && stack.Resolve().edge.a == 0.0f);
		CHECK(!stack.Clear("x"));   // nothing there now

		// Fading out, then its place is free again.
		stack.Set("x", Glow(1, 0, 0, 1.0f));
		CHECK(stack.Clear("x", 1.0f) && stack.ActiveCount() == 1);
		stack.Advance(0.25f);
		CHECK(Close(stack.Resolve().edge.a, 0.75f));
		stack.Advance(0.5f);
		CHECK(Close(stack.Resolve().edge.a, 0.25f));
		stack.Advance(0.5f);
		CHECK(stack.ActiveCount() == 0 && stack.Resolve().edge.a == 0.0f);

		// Set again while fading out: back up from where it was.
		stack.Set("x", Glow(1, 0, 0, 1.0f));
		stack.Clear("x", 1.0f);
		stack.Advance(0.5f);
		stack.Set("x", Glow(1, 0, 0, 1.0f), 1.0f);
		CHECK(Close(stack.Resolve().edge.a, 0.5f));
		stack.Advance(0.25f);
		CHECK(Close(stack.Resolve().edge.a, 0.75f));
		stack.Advance(1.0f);
		CHECK(Close(stack.Resolve().edge.a, 1.0f) && stack.ActiveCount() == 1);
	}

	void TestFlash() {
		// Full at once, a quarter at half time, gone at the end.
		ScreenEffectStack stack;
		stack.Flash(Wash(1, 0, 0, 0.8f), 0.4f);
		CHECK(Close(stack.Resolve().wash.a, 0.8f) && stack.ActiveCount() == 1);
		stack.Advance(0.2f);
		CHECK(Close(stack.Resolve().wash.a, 0.8f * 0.25f, 1e-3f));
		stack.Advance(0.19f);
		CHECK(stack.ActiveCount() == 1);
		stack.Advance(0.02f);
		CHECK(stack.ActiveCount() == 0 && stack.Resolve().wash.a == 0.0f);

		// A length that is not above 0 is no flash.
		stack.Flash(Wash(1, 0, 0, 0.8f), 0.0f);
		CHECK(stack.ActiveCount() == 0);
		stack.Flash(Wash(1, 0, 0, 0.8f), -1.0f);
		CHECK(stack.ActiveCount() == 0);
		stack.Flash(Wash(1, 0, 0, 0.8f), std::numeric_limits<float>::quiet_NaN());
		CHECK(stack.ActiveCount() == 0);

		// A flash over a layer.
		stack.Set("x", Wash(0, 0, 1, 0.5f));
		stack.Flash(Wash(1, 0, 0, 0.5f), 1.0f);
		const ScreenEffectState state = stack.Resolve();
		CHECK(Close(state.wash.a, 0.75f) && CloseRgb(state.wash, 0.5f, 0, 0.5f));
	}

	void TestLimits() {
		// Layers: a new name is refused at the limit; a name already there can still be set.
		ScreenEffectStack stack;
		for (std::uint32_t i = 0; i < ScreenEffectStack::kMaxLayers; ++i) {
			CHECK(stack.Set("layer " + std::to_string(i), Glow(1, 0, 0, 0.1f)));
		}
		CHECK(!stack.Set("one too many", Glow(1, 0, 0, 0.1f)));
		CHECK(stack.Set("layer 3", Glow(0, 1, 0, 0.2f)));
		CHECK(stack.ActiveCount() == ScreenEffectStack::kMaxLayers);
		CHECK(stack.Clear("layer 7"));
		CHECK(stack.Set("one too many", Glow(1, 0, 0, 0.1f)));
		stack.ClearAll();
		CHECK(stack.ActiveCount() == 0 && stack.Resolve().edge.a == 0.0f);

		// Flashes: one more replaces the faintest (here the oldest).
		for (std::uint32_t i = 0; i < ScreenEffectStack::kMaxFlashes; ++i) {
			stack.Flash(Wash(1, 1, 1, 0.1f), 10.0f);
			stack.Advance(0.1f);
		}
		CHECK(stack.ActiveCount() == ScreenEffectStack::kMaxFlashes);
		const float before = stack.Resolve().wash.a;
		stack.Flash(Wash(1, 1, 1, 0.1f), 10.0f);
		CHECK(stack.ActiveCount() == ScreenEffectStack::kMaxFlashes);
		CHECK(stack.Resolve().wash.a > before);   // a fresh one took the place of a faded one
		stack.ClearAll();
		CHECK(stack.ActiveCount() == 0);
	}

	void TestKeys() {
		// The same as the C# side for plain ASCII names; different names differ.
		CHECK(ScreenEffectStack::Key("out of bounds") == ManagedKey(u"out of bounds"));
		CHECK(ScreenEffectStack::Key("low health") == ManagedKey(u"low health"));
		CHECK(ScreenEffectStack::Key("") == ManagedKey(u""));
		// The values Crucible.ScreenEffects.Key gave for these names, run under Mono (12 Dec 2026).
		CHECK(ScreenEffectStack::Key("out of bounds") == 728035735873024507ull);
		CHECK(ScreenEffectStack::Key("low health") == 4305641193826459069ull);
		CHECK(ScreenEffectStack::Key("fade") == 9416508320659792403ull);
		CHECK(ScreenEffectStack::Key("a") != ScreenEffectStack::Key("b"));
		CHECK(ScreenEffectStack::Key("ab") != ScreenEffectStack::Key("ba"));
		CHECK(ScreenEffectStack::Key("damage") != ScreenEffectStack::Key("Damage"));
		ScreenEffectStack stack;
		stack.Set("x", Glow(1, 0, 0, 0.5f));
		CHECK(stack.Clear(ScreenEffectStack::Key("x")));
	}

	void TestBadValues() {
		// Values out of range, or not numbers, never reach the result.
		const float nan = std::numeric_limits<float>::quiet_NaN();
		const float inf = std::numeric_limits<float>::infinity();
		ScreenEffectStack stack;
		ScreenEffect effect = Glow(nan, 2.0f, -1.0f, 5.0f, 99.0f);
		effect.wash                = nan;
		effect.washColour          = glm::vec3(inf, nan, 0.5f);
		effect.desaturate          = -3.0f;
		effect.chromaticAberration = nan;
		stack.Set("x", effect);
		ScreenEffectState state = stack.Resolve();
		CHECK(Close(state.edge.a, 1.0f) && CloseRgb(state.edge, 0, 1, 0) && Close(state.edgeSoftness, 1.0f));
		CHECK(state.wash.a == 0.0f && state.desaturate == 0.0f && state.chromaticAberration == 0.0f);

		stack.Set("x", Glow(1, 0, 0, 0.5f, 0.001f));   // softness has a floor
		CHECK(Close(stack.Resolve().edgeSoftness, 0.05f));
		stack.Set("y", Glow(1, 0, 0, nan), nan);       // a fade time that is not a number counts as none
		CHECK(Close(stack.Resolve().edge.a, 0.5f));

		const ScreenEffectState before = stack.Resolve();
		stack.Advance(0.0f);
		stack.Advance(-1.0f);
		stack.Advance(nan);
		CHECK(Close(stack.Resolve().edge.a, before.edge.a) && stack.ActiveCount() == 2);

		stack.Set("z", Wash(inf, inf, inf, inf));
		state = stack.Resolve();
		CHECK(Close(state.wash.a, 1.0f) && CloseRgb(state.wash, 1, 1, 1));
		CHECK(std::isfinite(state.edge.r) && std::isfinite(state.edge.a) && std::isfinite(state.wash.r) && std::isfinite(state.edgeSoftness));
	}

	void TestColours() {
		// Set as picked (sRGB); linear in the result.
		ScreenEffectStack stack;
		stack.Set("x", Glow(0.5f, 0.04045f, 1.0f, 1.0f));
		const ScreenEffectState state = stack.Resolve();
		CHECK(Close(state.edge.r, 0.21404f) && Close(state.edge.g, 0.04045f / 12.92f, 1e-5f) && Close(state.edge.b, 1.0f));
	}

	void TestManyFrames() {
		// A pulsing layer, set every frame and now and then cleared, under random flashes.
		ScreenEffectStack stack;
		std::uint32_t seed = 12345;
		const auto random01 = [&seed] {
			seed = seed * 1664525u + 1013904223u;
			return static_cast<float>(seed >> 8) / 16777216.0f;
		};
		bool inRange = true;
		for (int frame = 0; frame < 20000; ++frame) {
			stack.Set("pulse", Glow(1, 0, 0, 0.5f + 0.5f * std::sin(static_cast<float>(frame) * 0.1f)), 0.3f);
			if (random01() < 0.2f) {
				ScreenEffect effect = Wash(random01(), random01(), random01(), random01());
				effect.desaturate          = random01();
				effect.chromaticAberration = random01();
				stack.Flash(effect, 0.05f + random01());
			}
			if (random01() < 0.01f) { stack.Clear("pulse", random01()); }
			stack.Advance(random01() * 0.05f);

			const ScreenEffectState state = stack.Resolve();
			inRange = inRange && state.edge.a >= 0.0f && state.edge.a <= 1.0f && state.wash.a >= 0.0f && state.wash.a <= 1.0f
			       && state.desaturate >= 0.0f && state.desaturate <= 1.0f
			       && state.chromaticAberration >= 0.0f && state.chromaticAberration <= 1.0f
			       && state.edgeSoftness >= 0.05f && state.edgeSoftness <= 1.0f
			       && state.edge.r >= 0.0f && state.edge.r <= 1.0f && state.wash.r >= 0.0f && state.wash.r <= 1.0f
			       && stack.ActiveCount() <= 1 + ScreenEffectStack::kMaxFlashes;
		}
		CHECK(inRange);
		stack.Clear("pulse");
		for (int i = 0; i < 100; ++i) { stack.Advance(0.1f); }
		CHECK(stack.ActiveCount() == 0);
	}

	// ---- The order see-through meshes are drawn in (Graphics/SeeThroughOrder.h) ----

	// A batch as the scene pass sees its material.
	struct Sheet {
		bool additive    = false;
		bool transparent = false;
		bool readsDepth  = false;
		int  order       = 0;
	};

	using Part = SeeThroughOrder::Part;

	// The scene pass's own walk over the batches (ScenePass::DrawQueue), with each draw replaced
	// by writing down which batch it was: round 0, then every (order, kind) found on the way.
	std::vector<int> Walk(const std::vector<Sheet>& batches, Part part) {
		std::vector<int> drawn;
		SeeThroughOrder::Seen seen;
		const auto drawMeshes = [&](int round, int order) {
			for (std::size_t i = 0; i < batches.size(); ++i) {
				const Sheet& sheet = batches[i];
				const int ownRound = SeeThroughOrder::RoundOf(sheet.additive, sheet.transparent);
				const int ownOrder = SeeThroughOrder::OrderOf(ownRound, sheet.order);
				if (part != Part::All) {
					const bool late = SeeThroughOrder::Late(ownRound, ownRound != 0 && sheet.readsDepth, ownOrder);
					if (!SeeThroughOrder::InPart(part, late)) { continue; }
				}
				if (ownRound != round || ownOrder != order) {
					if (round == SeeThroughOrder::kSolidRound) { seen.Note(ownRound, ownOrder); }
					continue;
				}
				drawn.push_back(static_cast<int>(i));
			}
		};
		drawMeshes(SeeThroughOrder::kSolidRound, 0);
		if (seen.Any()) { SeeThroughOrder::ForEach(seen, drawMeshes); }
		return drawn;
	}

	// The walk as it was before materials had an order: everything solid, the transparent ones,
	// the additive ones; in two halves, a see-through material that reads the depth is in the second.
	std::vector<int> WalkAsBefore(const std::vector<Sheet>& batches, Part part) {
		std::vector<int> drawn;
		for (int round = 0; round < 3; ++round) {
			for (std::size_t i = 0; i < batches.size(); ++i) {
				const Sheet& sheet = batches[i];
				const int ownRound = sheet.additive ? 2 : sheet.transparent ? 1 : 0;
				if (part != Part::All) {
					const bool late = ownRound != 0 && sheet.readsDepth;
					if (late != (part == Part::AfterCopy)) { continue; }
				}
				if (ownRound != round) { continue; }
				drawn.push_back(static_cast<int>(i));
			}
		}
		return drawn;
	}

	// A list of batches of every kind. withOrders false: only solid materials carry a number
	// (which must not count); true: the see-through ones do too, some of them beyond the limits.
	std::vector<Sheet> RandomBatches(std::uint32_t& seed, bool withOrders) {
		const auto next = [&seed] {
			seed = seed * 1664525u + 1013904223u;
			return seed >> 8;
		};
		std::vector<Sheet> batches(next() % 40u);
		for (Sheet& sheet : batches) {
			const std::uint32_t kind = next() % 8u;
			sheet.additive    = kind == 0 || kind == 1 || kind == 2;
			sheet.transparent = kind == 2 || kind == 3 || kind == 4;   // kind 2: marked as both, additive wins
			sheet.readsDepth  = next() % 3u == 0;                      // on a solid one it must not count
			const bool solid  = !sheet.additive && !sheet.transparent;
			if (solid || withOrders) { sheet.order = static_cast<int>(next() % 25u) - 12; }
			if (withOrders && next() % 3u == 0) { sheet.order = 0; }
		}
		return batches;
	}

	int KindOf(const Sheet& sheet) { return SeeThroughOrder::RoundOf(sheet.additive, sheet.transparent); }
	int OrderOf(const Sheet& sheet) { return SeeThroughOrder::OrderOf(KindOf(sheet), sheet.order); }

	void TestSeeThroughBasics() {
		static_assert(SeeThroughOrder::Clamp(0) == 0 && SeeThroughOrder::Clamp(3) == 3 && SeeThroughOrder::Clamp(-3) == -3);
		static_assert(SeeThroughOrder::Clamp(1000) == SeeThroughOrder::kLimit && SeeThroughOrder::Clamp(-1000) == -SeeThroughOrder::kLimit);
		static_assert(SeeThroughOrder::RoundOf(false, false) == 0 && SeeThroughOrder::RoundOf(false, true) == 1);
		static_assert(SeeThroughOrder::RoundOf(true, false) == 2 && SeeThroughOrder::RoundOf(true, true) == 2);
		static_assert(SeeThroughOrder::OrderOf(0, 5) == 0 && SeeThroughOrder::OrderOf(1, 5) == 5 && SeeThroughOrder::OrderOf(2, -50) == -SeeThroughOrder::kLimit);
		// The second half: a see-through material that reads the depth, or has an order above 0.
		static_assert(!SeeThroughOrder::Late(0, true, 5) && !SeeThroughOrder::Late(1, false, 0) && !SeeThroughOrder::Late(2, false, -3));
		static_assert(SeeThroughOrder::Late(1, true, 0) && SeeThroughOrder::Late(2, true, -3) && SeeThroughOrder::Late(1, false, 1));
		static_assert(SeeThroughOrder::InPart(Part::All, true) && SeeThroughOrder::InPart(Part::All, false));
		static_assert(SeeThroughOrder::InPart(Part::BeforeCopy, false) && !SeeThroughOrder::InPart(Part::BeforeCopy, true));
		static_assert(SeeThroughOrder::InPart(Part::AfterCopy, true) && !SeeThroughOrder::InPart(Part::AfterCopy, false));
		// The limits fit the 32 bits they are kept in.
		static_assert(2 * SeeThroughOrder::kLimit + 1 <= 32);

		SeeThroughOrder::Seen seen;
		CHECK(!seen.Any());
		seen.Note(SeeThroughOrder::kSolidRound, 3);   // a solid material is never noted
		CHECK(!seen.Any());
		seen.Note(SeeThroughOrder::kAdditiveRound, 2);
		seen.Note(SeeThroughOrder::kTransparentRound, 2);
		seen.Note(SeeThroughOrder::kAdditiveRound, -99);   // beyond the limit: the lowest order
		seen.Note(SeeThroughOrder::kTransparentRound, 99);
		seen.Note(SeeThroughOrder::kAdditiveRound, 2);     // again: still once
		CHECK(seen.Any());
		std::vector<int> calls;
		SeeThroughOrder::ForEach(seen, [&calls](int round, int order) { calls.push_back(order * 10 + round); });
		const int low = -SeeThroughOrder::kLimit * 10, high = SeeThroughOrder::kLimit * 10;
		const std::vector<int> expected{ low + 2, 21, 22, high + 1 };
		CHECK(calls == expected);
	}

	void TestSeeThroughUnchangedAtZero() {
		// No see-through material has an order: what is drawn, and in which sequence, is exactly
		// what it was - whole, and in each of the two halves.
		std::uint32_t seed = 2026;
		bool same = true;
		std::size_t seeThrough = 0;
		for (int trial = 0; trial < 4000; ++trial) {
			const std::vector<Sheet> batches = RandomBatches(seed, false);
			for (const Sheet& sheet : batches) { seeThrough += KindOf(sheet) != 0 ? 1u : 0u; }
			for (const Part part : { Part::All, Part::BeforeCopy, Part::AfterCopy }) {
				same = same && Walk(batches, part) == WalkAsBefore(batches, part);
			}
		}
		CHECK(same);
		CHECK(seeThrough > 20000);   // the trials really had see-through batches in them
	}

	// Every batch in `drawn` once, the solid ones first in list order, then by order, then
	// transparent before additive, then list order (which is far to near for the transparent ones).
	bool InSequence(const std::vector<Sheet>& batches, const std::vector<int>& drawn) {
		for (std::size_t k = 1; k < drawn.size(); ++k) {
			const Sheet& a = batches[static_cast<std::size_t>(drawn[k - 1])];
			const Sheet& b = batches[static_cast<std::size_t>(drawn[k])];
			const bool solidA = KindOf(a) == 0, solidB = KindOf(b) == 0;
			if (solidA != solidB) { if (solidB) { return false; } continue; }
			if (solidA) { if (drawn[k - 1] >= drawn[k]) { return false; } continue; }
			if (OrderOf(a) != OrderOf(b)) { if (OrderOf(a) > OrderOf(b)) { return false; } continue; }
			if (KindOf(a) != KindOf(b)) { if (KindOf(a) > KindOf(b)) { return false; } continue; }
			if (drawn[k - 1] >= drawn[k]) { return false; }
		}
		return true;
	}

	void TestSeeThroughOrders() {
		std::uint32_t seed = 77;
		bool once = true, sequence = true, halves = true, rule = true;
		std::size_t pairsTried = 0, exceptions = 0;
		for (int trial = 0; trial < 4000; ++trial) {
			const std::vector<Sheet> batches = RandomBatches(seed, true);

			// One half: every batch once, in sequence.
			const std::vector<int> all = Walk(batches, Part::All);
			std::vector<int> sorted = all;
			std::sort(sorted.begin(), sorted.end());
			once = once && sorted.size() == batches.size();
			for (std::size_t i = 0; i < sorted.size() && once; ++i) { once = sorted[i] == static_cast<int>(i); }
			sequence = sequence && InSequence(batches, all);

			// Two halves: between them every batch once; nothing solid in the second; the second
			// holds exactly the see-through ones that read the depth or have an order above 0.
			const std::vector<int> before = Walk(batches, Part::BeforeCopy);
			const std::vector<int> after  = Walk(batches, Part::AfterCopy);
			std::vector<int> both = before;
			both.insert(both.end(), after.begin(), after.end());
			sorted = both;
			std::sort(sorted.begin(), sorted.end());
			once = once && sorted.size() == batches.size();
			for (std::size_t i = 0; i < sorted.size() && once; ++i) { once = sorted[i] == static_cast<int>(i); }
			sequence = sequence && InSequence(batches, before) && InSequence(batches, after);
			for (const int index : after) {
				const Sheet& sheet = batches[static_cast<std::size_t>(index)];
				halves = halves && KindOf(sheet) != 0 && (sheet.readsDepth || OrderOf(sheet) > 0);
			}
			for (const int index : before) {
				const Sheet& sheet = batches[static_cast<std::size_t>(index)];
				halves = halves && (KindOf(sheet) == 0 || (!sheet.readsDepth && OrderOf(sheet) <= 0));
			}

			// The rule across the two halves: a lower order is drawn before a higher one, with one
			// exception - a depth reader cannot come before a material of order 0 or below that is
			// not one.
			for (std::size_t i = 0; i < both.size(); ++i) {
				for (std::size_t j = i + 1; j < both.size(); ++j) {
					const Sheet& first  = batches[static_cast<std::size_t>(both[i])];
					const Sheet& second = batches[static_cast<std::size_t>(both[j])];
					if (KindOf(first) == 0 || KindOf(second) == 0) { continue; }
					++pairsTried;
					if (OrderOf(first) <= OrderOf(second)) { continue; }
					// Drawn first with the higher order: only the exception allows it.
					++exceptions;
					rule = rule && second.readsDepth && !first.readsDepth && OrderOf(first) <= 0;
				}
			}
		}
		CHECK(once);
		CHECK(sequence);
		CHECK(halves);
		CHECK(rule);
		CHECK(pairsTried > 100000 && exceptions > 100);   // the rule and its exception were both met
	}

	void TestSeeThroughEffects() {
		// The cases the order is for.
		const Sheet solid{};
		const Sheet fire{ true, false, true, 0 };      // additive, reads the depth (Depth Fade)
		const Sheet core{ false, true, true, 1 };      // a dark, unlit core from the same graph, over the fire
		const Sheet smoke{ false, true, false, 1 };    // dark smoke from a graph that does not read the depth
		const Sheet fill{ false, true, false, 0 };     // a warning's see-through fill ...
		const Sheet edge{ true, false, false, 0 };     // ... and its glowing edge, as they are today
		const Sheet under{ true, false, false, -1 };   // a glow that must lie under the fill

		const auto place = [](const std::vector<int>& drawn, int index) {
			return std::find(drawn.begin(), drawn.end(), index) - drawn.begin();
		};
		// The core is listed first and still drawn after its fire; the smoke too, although it is
		// not a depth reader and the fire is.
		const std::vector<Sheet> blast{ core, smoke, solid, fire };
		const std::vector<int> whole = Walk(blast, Part::All);
		CHECK(whole.size() == 4 && whole[0] == 2 && place(whole, 3) < place(whole, 0) && place(whole, 3) < place(whole, 1));
		const std::vector<int> before = Walk(blast, Part::BeforeCopy);
		const std::vector<int> after  = Walk(blast, Part::AfterCopy);
		CHECK(before.size() == 1 && before[0] == 2);
		CHECK(after.size() == 3 && after[0] == 3);

		// Nothing given an order: the fill, then the edge, as always. A glow of order -1 goes under.
		const std::vector<Sheet> warning{ edge, fill, under };
		const std::vector<int> expected{ 2, 1, 0 };
		CHECK(Walk(warning, Part::All) == expected);
	}

	// ---- Projected see-through materials (Graphics/SeeThroughOrder.h: Projects, FacesOf) ----

	void TestProjected() {
		using Faces = SeeThroughOrder::Faces;
		// Only a see-through material can be projected: the tick on a solid one does nothing.
		static_assert(!SeeThroughOrder::Projects(false, false, true) && !SeeThroughOrder::Projects(false, false, false));
		static_assert(SeeThroughOrder::Projects(true, false, true) && SeeThroughOrder::Projects(false, true, true) && SeeThroughOrder::Projects(true, true, true));
		static_assert(!SeeThroughOrder::Projects(true, false, false) && !SeeThroughOrder::Projects(false, true, false));
		// The faces drawn: the near ones, both for a double-sided material, the far ones for a
		// projected one whatever else it says.
		static_assert(SeeThroughOrder::FacesOf(false, false) == Faces::Near && SeeThroughOrder::FacesOf(true, false) == Faces::Both);
		static_assert(SeeThroughOrder::FacesOf(false, true) == Faces::Far && SeeThroughOrder::FacesOf(true, true) == Faces::Far);

		// The scene pass's own bookkeeping (ScenePass::DrawQueue), with each state it would set
		// written down in place of the Vulkan call: whatever the batches and their order, every draw
		// is made with the faces and the depth test its own material asks for, a solid one never from
		// its far faces or kept behind the scene.
		struct Volume { bool additive, transparent, projected, doubleSided; };
		uint32_t seed = 4321u;
		const auto next = [&seed]() { seed = seed * 1664525u + 1013904223u; return seed >> 8; };
		bool right = true;
		for (int trial = 0; trial < 400; ++trial) {
			std::vector<Volume> batches(1 + next() % 12);
			for (Volume& batch : batches) { batch = Volume{ next() % 3 == 0, next() % 2 == 0, next() % 2 == 0, next() % 3 == 0 }; }

			Faces facesBound = Faces::Near;   // as DrawQueue starts: the solid pipeline, back faces culled
			bool  behindBound = false, behindSet = false;   // the see-through pipelines' own state: not set until they are bound
			const auto drawRound = [&](int round) {
				for (const Volume& batch : batches) {
					if (SeeThroughOrder::RoundOf(batch.additive, batch.transparent) != round) { continue; }
					const bool  projects = SeeThroughOrder::Projects(batch.additive, batch.transparent, batch.projected);
					const Faces faces    = SeeThroughOrder::FacesOf(batch.doubleSided, projects);
					if (faces != facesBound) { facesBound = faces; }
					if (round != SeeThroughOrder::kSolidRound && projects != behindBound) { behindBound = projects; }
					// The draw: what is bound is what this material asks for.
					const bool solid = round == SeeThroughOrder::kSolidRound;
					right = right && facesBound == faces && (solid ? (faces != Faces::Far && !projects) : (behindSet && behindBound == projects));
					right = right && (faces == Faces::Far) == (!solid && batch.projected);
				}
			};
			drawRound(SeeThroughOrder::kSolidRound);
			// The sky, then the see-through section: everything set afresh.
			facesBound = Faces::Near; behindBound = false; behindSet = true;
			drawRound(SeeThroughOrder::kTransparentRound);
			drawRound(SeeThroughOrder::kAdditiveRound);
		}
		CHECK(right);
	}

	// ---- Step 11: the scene's look blended while playing (Graphics/SceneLook.h) ----------------

	using Field = SceneLookField;

	// The scene's own values for a test: every setting its own number, so a mix-up shows.
	SceneLookValues SceneOwn() {
		SceneLookValues values{};
		for (size_t i = 0; i < kSceneLookFields; ++i) { values[i] = glm::vec3(10.0f + static_cast<float>(i), 20.0f + static_cast<float>(i), 30.0f + static_cast<float>(i)); }
		return values;
	}
	SceneLookValues Shown(const SceneLookBlend& blend) {
		SceneLookValues values = SceneOwn();
		blend.Apply(values);
		return values;
	}
	bool Same(const glm::vec3& a, const glm::vec3& b, float within = 1e-4f) { return glm::length(a - b) <= within; }
	const glm::vec3& At(const SceneLookValues& values, Field field) { return values[static_cast<size_t>(field)]; }

	void TestSceneLookNothing() {
		SceneLookBlend blend;
		CHECK(!blend.Active() && !blend.Blending() && blend.Progress() == 1.0f);
		const SceneLookValues own = SceneOwn();
		bool untouched = true;
		for (size_t i = 0; i < kSceneLookFields; ++i) { untouched = untouched && Shown(blend)[i] == own[i]; }
		CHECK(untouched);
		blend.Advance(1.0f);
		CHECK(!blend.Active());
		// A look with nothing in it, and a restore with nothing to restore, leave nothing on.
		blend.BlendTo(SceneLook{}, 2.0f);
		for (int i = 0; i < 200; ++i) { blend.Advance(0.02f); }
		CHECK(!blend.Active());
		CHECK(kSceneLookFields == 17 && kSceneLookFields <= 32);   // one bit each in the mask
		SceneLook look;
		CHECK(look.Empty() && !look.Has(Field::FogDensity));
		look.Set(Field::FogDensity, 0.05f);
		CHECK(!look.Empty() && look.Has(Field::FogDensity) && !look.Has(Field::FogColour) && look.value[static_cast<size_t>(Field::FogDensity)].x == 0.05f);
	}

	void TestSceneLookBlendIn() {
		SceneLook fog;
		fog.Set(Field::FogDensity, 0.5f);
		fog.Set(Field::FogColour, glm::vec3(1.0f, 0.0f, 0.0f));
		SceneLookBlend blend;
		blend.BlendTo(fog, 2.0f);
		// The frame it starts: nothing has changed yet.
		CHECK(blend.Active() && blend.Blending() && blend.Progress() == 0.0f);
		CHECK(Same(At(Shown(blend), Field::FogDensity), At(SceneOwn(), Field::FogDensity)));
		// Half way: half way between the scene's value and the look's (the ease is 0.5 at 0.5).
		blend.Advance(1.0f);
		CHECK(Same(glm::vec3(blend.Progress()), glm::vec3(0.5f)));
		const float ownDensity = At(SceneOwn(), Field::FogDensity).x;
		CHECK(std::abs(At(Shown(blend), Field::FogDensity).x - (ownDensity + 0.5f) * 0.5f) < 1e-3f);
		CHECK(Same(At(Shown(blend), Field::FogColour), (At(SceneOwn(), Field::FogColour) + glm::vec3(1.0f, 0.0f, 0.0f)) * 0.5f, 1e-3f));
		// What the look does not name is the scene's, all the way through.
		CHECK(At(Shown(blend), Field::Exposure) == At(SceneOwn(), Field::Exposure) && At(Shown(blend), Field::Saturation) == At(SceneOwn(), Field::Saturation));
		// The end: exactly the look's values, and held there.
		blend.Advance(1.0f);
		CHECK(!blend.Blending() && blend.Active() && blend.Progress() == 1.0f);
		CHECK(At(Shown(blend), Field::FogDensity).x == 0.5f && At(Shown(blend), Field::FogColour) == glm::vec3(1.0f, 0.0f, 0.0f));
		for (int i = 0; i < 1000; ++i) { blend.Advance(0.1f); }
		CHECK(At(Shown(blend), Field::FogDensity).x == 0.5f && blend.WeightOf(Field::FogDensity) == 1.0f && blend.WeightOf(Field::Exposure) == 0.0f);

		// It never overshoots and never goes back on the way, at any frame rate.
		for (const float dt : { 1.0f / 144.0f, 1.0f / 60.0f, 1.0f / 24.0f, 0.3f }) {
			SceneLookBlend run;
			run.BlendTo(fog, 1.5f);
			bool monotone = true, inside = true;
			float last = 0.0f;
			for (float t = 0.0f; t < 2.0f; t += dt) {
				run.Advance(dt);
				const float weight = run.WeightOf(Field::FogDensity);
				monotone = monotone && weight >= last;
				inside = inside && weight >= 0.0f && weight <= 1.0f;
				last = weight;
			}
			CHECK(monotone && inside && last == 1.0f);
		}
		// The curve: 0 at 0, 1 at 1, half at half, flat at both ends, clamped outside.
		CHECK(SceneLookBlend::Ease(0.0f) == 0.0f && SceneLookBlend::Ease(1.0f) == 1.0f && SceneLookBlend::Ease(0.5f) == 0.5f);
		CHECK(SceneLookBlend::Ease(-3.0f) == 0.0f && SceneLookBlend::Ease(7.0f) == 1.0f && SceneLookBlend::Ease(0.01f) < 0.001f && SceneLookBlend::Ease(0.99f) > 0.999f);
	}

	void TestSceneLookRestoreAndCross() {
		SceneLook fog;
		fog.Set(Field::FogDensity, 0.5f);
		fog.Set(Field::FogColour, glm::vec3(1.0f, 0.0f, 0.0f));
		SceneLook alert;   // shares the fog's colour, adds a grade, has no density
		alert.Set(Field::FogColour, glm::vec3(0.0f, 0.0f, 1.0f));
		alert.Set(Field::Saturation, 0.2f);

		// Back to the scene's own: through half, to exactly the scene's values, and then nothing is on.
		SceneLookBlend blend;
		blend.BlendTo(fog, 0.0f);
		CHECK(!blend.Blending() && At(Shown(blend), Field::FogDensity).x == 0.5f);   // 0 seconds = at once
		blend.BlendTo(SceneLook{}, 2.0f);
		blend.Advance(1.0f);
		CHECK(std::abs(At(Shown(blend), Field::FogDensity).x - (At(SceneOwn(), Field::FogDensity).x + 0.5f) * 0.5f) < 1e-3f);
		blend.Advance(1.0f);
		CHECK(!blend.Active() && At(Shown(blend), Field::FogDensity) == At(SceneOwn(), Field::FogDensity) && At(Shown(blend), Field::FogColour) == At(SceneOwn(), Field::FogColour));

		// From one look to another: a setting in both goes value to value at full strength; one
		// only in the old fades out; one only in the new fades in.
		blend.BlendTo(fog, 0.0f);
		blend.BlendTo(alert, 2.0f);
		blend.Advance(1.0f);
		CHECK(blend.WeightOf(Field::FogColour) == 1.0f && Same(At(Shown(blend), Field::FogColour), glm::vec3(0.5f, 0.0f, 0.5f), 1e-3f));
		CHECK(std::abs(blend.WeightOf(Field::FogDensity) - 0.5f) < 1e-3f && std::abs(blend.WeightOf(Field::Saturation) - 0.5f) < 1e-3f);
		CHECK(std::abs(At(Shown(blend), Field::Saturation).x - (At(SceneOwn(), Field::Saturation).x + 0.2f) * 0.5f) < 1e-3f);
		blend.Advance(1.0f);
		CHECK(At(Shown(blend), Field::FogColour) == glm::vec3(0.0f, 0.0f, 1.0f) && At(Shown(blend), Field::Saturation).x == 0.2f);
		CHECK(blend.WeightOf(Field::FogDensity) == 0.0f && At(Shown(blend), Field::FogDensity) == At(SceneOwn(), Field::FogDensity));

		// A blend interrupted by another, or by a restore, carries on from what was shown: no jump.
		for (const float cut : { 0.1f, 0.7f, 1.3f, 1.9f }) {
			SceneLookBlend run;
			run.BlendTo(fog, 2.0f);
			run.Advance(cut);
			const SceneLookValues before = Shown(run);
			run.BlendTo(alert, 1.0f);
			const SceneLookValues after = Shown(run);
			run.Advance(0.0001f);
			const SceneLookValues next = Shown(run);
			bool same = true, near = true;
			for (size_t i = 0; i < kSceneLookFields; ++i) { same = same && Same(before[i], after[i], 1e-3f); near = near && Same(after[i], next[i], 1e-2f); }
			CHECK(same && near);
			run.BlendTo(SceneLook{}, 1.0f);
			bool sameAgain = true;
			const SceneLookValues restored = Shown(run);
			for (size_t i = 0; i < kSceneLookFields; ++i) { sameAgain = sameAgain && Same(next[i], restored[i], 1e-2f); }
			CHECK(sameAgain);
			for (int i = 0; i < 100; ++i) { run.Advance(0.05f); }
			CHECK(!run.Active());
		}

		// The same look asked for every frame at 0 seconds (a script tuning it live) simply holds it.
		SceneLookBlend live;
		for (int i = 0; i < 50; ++i) {
			live.BlendTo(fog, 0.0f);
			live.Advance(0.016f);
		}
		CHECK(At(Shown(live), Field::FogDensity).x == 0.5f && live.WeightOf(Field::FogDensity) == 1.0f && !live.Blending());
		// Clear: the scene's own at once.
		live.Clear();
		CHECK(!live.Active() && At(Shown(live), Field::FogDensity) == At(SceneOwn(), Field::FogDensity));
	}

	void TestSceneLookBadValues() {
		const float nan = std::numeric_limits<float>::quiet_NaN(), inf = std::numeric_limits<float>::infinity();
		SceneLook bad;
		bad.Set(Field::FogDensity, nan);
		bad.Set(Field::FogColour, glm::vec3(0.2f, inf, 0.2f));
		bad.Set(Field::Exposure, 2.0f);
		SceneLookBlend blend;
		blend.BlendTo(bad, nan);   // a bad time = at once
		CHECK(!blend.Blending() && blend.WeightOf(Field::FogDensity) == 0.0f && blend.WeightOf(Field::FogColour) == 0.0f && blend.WeightOf(Field::Exposure) == 1.0f);
		bool finite = true;
		for (const glm::vec3& value : Shown(blend)) { finite = finite && std::isfinite(value.x) && std::isfinite(value.y) && std::isfinite(value.z); }
		CHECK(finite && At(Shown(blend), Field::Exposure).x == 2.0f);
		// Bad frame times do not move it; a negative time is at once.
		blend.BlendTo(SceneLook{}, 1.0f);
		blend.Advance(nan);
		blend.Advance(-5.0f);
		blend.Advance(inf);
		CHECK(blend.Blending() && blend.Progress() == 0.0f && At(Shown(blend), Field::Exposure).x == 2.0f);
		blend.BlendTo(SceneLook{}, -1.0f);
		CHECK(!blend.Active());
		// A bit beyond the settings there are is not a setting.
		SceneLook beyond;
		beyond.mask = 0xFFFFFFFFu;
		for (glm::vec3& value : beyond.value) { value = glm::vec3(0.25f); }
		blend.BlendTo(beyond, 0.0f);
		bool all = true;
		for (const glm::vec3& value : Shown(blend)) { all = all && value == glm::vec3(0.25f); }
		CHECK(all);

		// Many frames of anything: never a bad number, never outside what was blended between.
		uint32_t seed = 99u;
		const auto random = [&seed]() { seed = seed * 1664525u + 1013904223u; return static_cast<float>(seed >> 8) / 16777216.0f; };
		SceneLookBlend busy;
		bool fine = true;
		for (int frame = 0; frame < 20000; ++frame) {
			if (random() < 0.02f) {
				SceneLook look;
				for (size_t i = 0; i < kSceneLookFields; ++i) { if (random() < 0.5f) { look.Set(static_cast<Field>(i), glm::vec3(random(), random(), random())); } }
				busy.BlendTo(look, random() < 0.2f ? 0.0f : random() * 3.0f);
			}
			busy.Advance(random() < 0.05f ? 0.0f : random() * 0.05f);
			SceneLookValues values{};   // the scene's own: all zero, the looks are 0..1
			busy.Apply(values);
			for (size_t i = 0; i < kSceneLookFields; ++i) {
				const float weight = busy.WeightOf(static_cast<Field>(i));
				fine = fine && weight >= 0.0f && weight <= 1.0f;
				for (int c = 0; c < 3; ++c) { fine = fine && std::isfinite(values[i][c]) && values[i][c] >= -1e-4f && values[i][c] <= 1.0001f; }
			}
		}
		CHECK(fine);
	}

}   // anonymous namespace

int main() {
	TestNothingSet();
	TestOneLayer();
	TestLayersCombine();
	TestFadeIn();
	TestClear();
	TestFlash();
	TestLimits();
	TestKeys();
	TestBadValues();
	TestColours();
	TestManyFrames();
	TestSeeThroughBasics();
	TestSeeThroughUnchangedAtZero();
	TestSeeThroughOrders();
	TestSeeThroughEffects();
	TestProjected();
	TestSceneLookNothing();
	TestSceneLookBlendIn();
	TestSceneLookRestoreAndCross();
	TestSceneLookBadValues();

	std::printf("ScreenEffectsTests: %d checks, %d failed\n", g_checks, g_failed);
	return g_failed == 0 ? 0 : 1;
}
