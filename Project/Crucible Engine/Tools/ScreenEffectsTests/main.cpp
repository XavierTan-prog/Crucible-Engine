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
* All Content copyrighted 2026 DigiPen Institute of Technology Singapore.
* All Rights Reserved
*/
#include "Graphics/ScreenEffects.h"

#include <cmath>
#include <cstdint>
#include <cstdio>
#include <limits>
#include <string>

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

	std::printf("ScreenEffectsTests: %d checks, %d failed\n", g_checks, g_failed);
	return g_failed == 0 ? 0 : 1;
}
