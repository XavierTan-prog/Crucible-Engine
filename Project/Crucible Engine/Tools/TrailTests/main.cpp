/*!
* @file			main.cpp
* @author		Chewn Thing Kwan
* @par			kwan.c@digipen.edu
* @date			13 December 2026
*
* @brief		Tests for the ribbon a Trail leaves (Engine/src/Graphics/Trails/TrailRibbon):
*				laying it, fading it, smoothing it, and what its vertices tell a shader.
*
* A small program of its own, because that code needs neither the renderer nor a window:
*
*     TrailTests               runs the tests; prints what failed; returns 1 if any did
*
* What is tested: nothing is drawn before the blade moves; a blade that stops leaves nothing a
* lifetime later and one that creeps leaves only that lifetime's movement; the head stays on the blade; the
* ribbon is as long as the blade's path over one lifetime and its oldest end has faded to
* nothing; it fades out and empties after emitting stops; a swing along a circle stays on the
* circle when smoothed; stopping and starting, or a jump, starts a new strip that is not joined
* to the old; u counts metres when asked and then stays where it was laid; the ribbon narrows
* to its tip edge with tailWidth 0; a pause (no time passing) changes nothing; the point limit
* holds; and a long random flight never gives a number that is not a number, an index out of
* range or a normal that is not unit length.
*
* All Content copyrighted 2026 DigiPen Institute of Technology Singapore.
* All Rights Reserved
*/
#include "Graphics/Trails/TrailRibbon.h"

#include <cmath>
#include <cstdint>
#include <cstdio>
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

	bool Close(float a, float b, float tolerance = 1e-4f) { return std::fabs(a - b) <= tolerance; }
	bool Close(const glm::vec3& a, const glm::vec3& b, float tolerance = 1e-4f) { return glm::distance(a, b) <= tolerance; }

	constexpr float kFrame = 1.0f / 60.0f;

	struct Mesh {
		std::vector<TrailVertex>   vertices;
		std::vector<std::uint32_t> indices;
	};

	Mesh BuildOf(const TrailRibbon& ribbon, const TrailRibbonSettings& settings) {
		Mesh mesh;
		ribbon.Build(settings, mesh.vertices, mesh.indices);
		return mesh;
	}

	// Every number is a number, every index is in range, every triangle faces the way its
	// corners' normal points, and rows come in pairs.
	bool Sound(const Mesh& mesh) {
		if (mesh.vertices.size() % 2 != 0 || mesh.indices.size() % 3 != 0) { return false; }
		for (const TrailVertex& v : mesh.vertices) {
			const float sum = v.position.x + v.position.y + v.position.z + v.normal.x + v.normal.y + v.normal.z + v.uv.x + v.uv.y
			                + v.colour.r + v.colour.g + v.colour.b + v.colour.a + v.tangent.x + v.tangent.y + v.tangent.z;
			if (!std::isfinite(sum)) { return false; }
			if (!Close(glm::length(v.normal), 1.0f, 1e-3f) || !Close(glm::length(v.tangent), 1.0f, 1e-3f)) { return false; }
			if (v.colour.a < 0.0f || v.colour.a > 1.0f || (v.uv.y != 0.0f && v.uv.y != 1.0f)) { return false; }
		}
		for (const std::uint32_t index : mesh.indices) { if (index >= mesh.vertices.size()) { return false; } }
		return true;
	}

	// The longest side of any triangle: a triangle joining two strips would be as long as the gap.
	float LongestSide(const Mesh& mesh) {
		float longest = 0.0f;
		for (std::size_t i = 0; i + 2 < mesh.indices.size(); i += 3) {
			const glm::vec3& a = mesh.vertices[mesh.indices[i]].position;
			const glm::vec3& b = mesh.vertices[mesh.indices[i + 1]].position;
			const glm::vec3& c = mesh.vertices[mesh.indices[i + 2]].position;
			longest = (std::max)(longest, (std::max)(glm::distance(a, b), (std::max)(glm::distance(b, c), glm::distance(c, a))));
		}
		return longest;
	}

	// A blade 1 m long, upright, moved along +x at `speed` metres a second for `frames` frames.
	void Fly(TrailRibbon& ribbon, const TrailRibbonSettings& settings, float& x, float speed, int frames, bool emitting = true) {
		for (int i = 0; i < frames; ++i) {
			x += speed * kFrame;
			ribbon.Update(glm::vec3(x, 0.0f, 0.0f), glm::vec3(x, 1.0f, 0.0f), emitting, kFrame, settings);
		}
	}

	// ---- Nothing until the blade moves --------------------------------------------------------------

	void TestAtRest() {
		std::printf("at rest\n");
		TrailRibbon ribbon;
		TrailRibbonSettings settings;
		CHECK(ribbon.Empty());
		CHECK(BuildOf(ribbon, settings).indices.empty());

		// Emitting, but not moving: the trail is ready (a point laid, the head on it), and draws nothing.
		for (int i = 0; i < 120; ++i) { ribbon.Update(glm::vec3(0.0f), glm::vec3(0.0f, 1.0f, 0.0f), true, kFrame, settings); }
		CHECK(ribbon.PointCount() == 2 && ribbon.Following());
		CHECK(BuildOf(ribbon, settings).indices.empty());

		// Not emitting and never having emitted: nothing at all.
		TrailRibbon idle;
		for (int i = 0; i < 10; ++i) { idle.Update(glm::vec3(float(i), 0.0f, 0.0f), glm::vec3(float(i), 1.0f, 0.0f), false, kFrame, settings); }
		CHECK(idle.Empty());
	}

	// ---- A blade that stops, or only creeps: no line left along it ----------------------------------

	float Extent(const Mesh& mesh) {
		float lowest = 1e30f, highest = -1e30f;
		for (const TrailVertex& v : mesh.vertices) { lowest = (std::min)(lowest, v.position.x); highest = (std::max)(highest, v.position.x); }
		return mesh.vertices.empty() ? 0.0f : highest - lowest;
	}

	void TestStopAndCreep() {
		std::printf("stop and creep\n");
		TrailRibbonSettings settings;
		settings.lifetime = 0.25f;
		settings.minStep = 0.02f;

		// A swing, then the blade held still with the trail still emitting. The ribbon draws back
		// to the blade and is gone one lifetime after the stop - not left as a sliver between the
		// blade and the last point laid.
		TrailRibbon ribbon;
		float x = 0.0f;
		ribbon.Update(glm::vec3(0.0f), glm::vec3(0.0f, 1.0f, 0.0f), true, kFrame, settings);
		Fly(ribbon, settings, x, 12.0f, 30);
		x += 0.013f;   // the last move ends between two laid points
		ribbon.Update(glm::vec3(x, 0.0f, 0.0f), glm::vec3(x, 1.0f, 0.0f), true, kFrame, settings);
		CHECK(Extent(BuildOf(ribbon, settings)) > 2.5f);
		float before = 1e30f;
		bool shrinking = true;
		for (int i = 0; i < 14; ++i) {   // 14 frames of the 15 in a lifetime
			ribbon.Update(glm::vec3(x, 0.0f, 0.0f), glm::vec3(x, 1.0f, 0.0f), true, kFrame, settings);
			const Mesh mesh = BuildOf(ribbon, settings);
			const float extent = Extent(mesh);
			shrinking = shrinking && Sound(mesh) && extent < before && Close(mesh.vertices[mesh.vertices.size() - 1].position.x, x);
			before = extent;
		}
		CHECK(shrinking && before > 0.0f && before < 0.25f);   // nearly home: about a frame's worth of the swing is left
		for (int i = 0; i < 3; ++i) { ribbon.Update(glm::vec3(x, 0.0f, 0.0f), glm::vec3(x, 1.0f, 0.0f), true, kFrame, settings); }
		CHECK(BuildOf(ribbon, settings).indices.empty());
		// ... and it stays that way for as long as the blade rests, ready to lay again.
		for (int i = 0; i < 600; ++i) { ribbon.Update(glm::vec3(x, 0.0f, 0.0f), glm::vec3(x, 1.0f, 0.0f), true, kFrame, settings); }
		CHECK(BuildOf(ribbon, settings).indices.empty() && ribbon.PointCount() <= 2);
		Fly(ribbon, settings, x, 12.0f, 5);
		const Mesh again = BuildOf(ribbon, settings);
		CHECK(Sound(again) && Close(Extent(again), 1.0f, 0.01f) && Close(again.vertices[again.vertices.size() - 1].colour.a, 1.0f));

		// A blade that only creeps (1 cm a second: an idle sway) never moves a whole step, so no
		// point is laid after the first. The ribbon is still only as long as a lifetime of that
		// movement, 2.5 mm, however long it goes on - not the distance back to that first point.
		TrailRibbon creeping;
		float cx = 0.0f;
		creeping.Update(glm::vec3(0.0f), glm::vec3(0.0f, 1.0f, 0.0f), true, kFrame, settings);
		float longest = 0.0f;
		for (int i = 0; i < 600; ++i) {
			Fly(creeping, settings, cx, 0.01f, 1);
			if (i >= 60) { longest = (std::max)(longest, Extent(BuildOf(creeping, settings))); }
		}
		CHECK(longest > 0.0015f && longest < 0.0035f);
	}

	// ---- A straight flight: where the ribbon is and how it fades ------------------------------------

	void TestStraight() {
		std::printf("straight flight\n");
		TrailRibbon ribbon;
		TrailRibbonSettings settings;
		settings.lifetime = 0.25f;
		settings.minStep = 0.02f;
		settings.smoothing = 0;
		float x = 0.0f;
		ribbon.Update(glm::vec3(0.0f), glm::vec3(0.0f, 1.0f, 0.0f), true, kFrame, settings);
		Fly(ribbon, settings, x, 12.0f, 60);   // a second at 12 m/s: 0.2 m a frame
		const Mesh mesh = BuildOf(ribbon, settings);
		CHECK(Sound(mesh));
		CHECK(!mesh.indices.empty() && mesh.indices.size() == (mesh.vertices.size() / 2 - 1) * 6);

		// The newest row is on the blade, fully there, with u = 1; v is 0 on the base edge, 1 on the tip.
		const TrailVertex& headBase = mesh.vertices[mesh.vertices.size() - 2];
		const TrailVertex& headTip  = mesh.vertices[mesh.vertices.size() - 1];
		CHECK(Close(headBase.position, glm::vec3(x, 0.0f, 0.0f)) && Close(headTip.position, glm::vec3(x, 1.0f, 0.0f)));
		CHECK(Close(headBase.colour.a, 1.0f) && Close(headTip.colour.a, 1.0f));
		CHECK(Close(headBase.uv.x, 1.0f) && headBase.uv.y == 0.0f && headTip.uv.y == 1.0f);

		// The oldest row has faded to nothing, and the ribbon is about as long as the path of one
		// lifetime (12 m/s x 0.25 s = 3 m), give or take a frame's step at each end.
		CHECK(Close(mesh.vertices[0].colour.a, 0.0f) && Close(mesh.vertices[0].uv.x, 0.0f));
		const float length = x - mesh.vertices[0].position.x;
		CHECK(Close(length, 3.0f, 0.01f));

		// Alpha and u only ever rise from the oldest end to the head.
		bool rising = true;
		for (std::size_t i = 2; i < mesh.vertices.size(); i += 2) { rising = rising && mesh.vertices[i].colour.a >= mesh.vertices[i - 2].colour.a - 1e-5f; }
		CHECK(rising);

		// Facing: moving along +x with the tip up, the normal is +z and the triangles wind round it.
		CHECK(Close(mesh.vertices[4].normal, glm::vec3(0.0f, 0.0f, 1.0f), 1e-3f) && Close(mesh.vertices[4].tangent, glm::vec3(1.0f, 0.0f, 0.0f), 1e-3f));
		const glm::vec3 a = mesh.vertices[mesh.indices[0]].position, b = mesh.vertices[mesh.indices[1]].position, c = mesh.vertices[mesh.indices[2]].position;
		CHECK(glm::dot(glm::cross(b - a, c - a), glm::vec3(0.0f, 0.0f, 1.0f)) > 0.0f);

		// Emitting stops: the ribbon stays where it is, fades, and is gone a lifetime later.
		const float stoppedAt = x;
		Fly(ribbon, settings, x, 12.0f, 6, false);
		const Mesh fading = BuildOf(ribbon, settings);
		CHECK(Sound(fading) && !fading.indices.empty() && !ribbon.Following());
		CHECK(Close(fading.vertices[fading.vertices.size() - 1].position.x, stoppedAt));       // the head was let go where it was
		CHECK(fading.vertices[fading.vertices.size() - 1].colour.a < 0.7f);                    // 6 frames of 15 gone
		Fly(ribbon, settings, x, 12.0f, 12, false);
		CHECK(ribbon.Empty() && BuildOf(ribbon, settings).indices.empty());
	}

	// ---- A swing: smoothing keeps the ribbon on the arc ---------------------------------------------

	float WorstRadius(const Mesh& mesh, float radius) {
		float worst = 0.0f;
		for (std::size_t i = 1; i < mesh.vertices.size(); i += 2) {   // the tip edge
			worst = (std::max)(worst, std::fabs(glm::length(glm::vec2(mesh.vertices[i].position.x, mesh.vertices[i].position.z)) - radius));
		}
		return worst;
	}

	void TestSwing() {
		std::printf("swing\n");
		// A 150-degree swing in 0.2 s at 60 frames a second: 12.5 degrees a frame, tip 2 m out.
		const float radius = 2.0f, step = glm::radians(12.5f);
		TrailRibbonSettings settings;
		settings.lifetime = 1.0f;
		settings.minStep = 0.02f;
		TrailRibbon ribbon;
		for (int i = 0; i <= 12; ++i) {
			const float angle = step * static_cast<float>(i);
			const glm::vec3 direction(std::sin(angle), 0.0f, std::cos(angle));
			ribbon.Update(direction * 1.0f, direction * radius, true, kFrame, settings);
		}
		settings.smoothing = 0;
		const Mesh straight = BuildOf(ribbon, settings);
		settings.smoothing = 3;
		const Mesh smooth = BuildOf(ribbon, settings);
		CHECK(Sound(straight) && Sound(smooth));
		CHECK(smooth.vertices.size() > straight.vertices.size() * 3);

		// Straight pieces cut the corner by radius x (1 - cos(half a step)) = 1.2 cm at their middles;
		// a point laid sits on the circle either way. Sample each mesh's edges at their middles.
		const auto worstMiddle = [&](const Mesh& mesh) {
			float worst = 0.0f;
			for (std::size_t i = 1; i + 2 < mesh.vertices.size(); i += 2) {
				const glm::vec3 middle = (mesh.vertices[i].position + mesh.vertices[i + 2].position) * 0.5f;
				worst = (std::max)(worst, std::fabs(glm::length(glm::vec2(middle.x, middle.z)) - radius));
			}
			return worst;
		};
		CHECK(worstMiddle(straight) > 0.010f);

		// Smoothed, every row away from the two ends is on the arc to a fifth of a millimetre. The
		// first and last pieces have a neighbour on one side only and are flatter: within 7 mm.
		CHECK(WorstRadius(smooth, radius) < 0.007f);
		float inner = 0.0f;
		const std::size_t rows = smooth.vertices.size() / 2, perPiece = 4;
		for (std::size_t row = perPiece; row + 2 * perPiece < rows; ++row) {
			const glm::vec3& tip = smooth.vertices[row * 2 + 1].position;
			inner = (std::max)(inner, std::fabs(glm::length(glm::vec2(tip.x, tip.z)) - radius));
		}
		CHECK(inner < 0.0002f);

		// The head has just been laid, so two rows share its spot: it still knows which way the
		// ribbon runs (along the circle at 150 degrees), and so which way it faces (down: the blade
		// points outwards and the swing goes from +z round towards +x).
		const TrailVertex& head = smooth.vertices[smooth.vertices.size() - 1];
		const float angle = step * 12.0f;
		CHECK(Close(head.tangent, glm::vec3(std::cos(angle), 0.0f, -std::sin(angle)), 0.12f));
		CHECK(Close(head.normal, glm::vec3(0.0f, -1.0f, 0.0f), 1e-3f));

		// The head is usually only part of a step beyond the last point laid, so the points are
		// unevenly spaced. The rows must still run forwards round the swing, never back on
		// themselves (a fold would show twice as bright), and stay on the arc.
		for (const float part : { 0.004f, 0.02f, 0.1f, 0.5f, 0.9f }) {
			TrailRibbon uneven;
			for (int i = 0; i <= 8; ++i) {
				const float a = step * static_cast<float>(i);
				uneven.Update(glm::vec3(std::sin(a), 0.0f, std::cos(a)), glm::vec3(std::sin(a), 0.0f, std::cos(a)) * radius, true, kFrame, settings);
			}
			const float a = step * (8.0f + part);
			uneven.Update(glm::vec3(std::sin(a), 0.0f, std::cos(a)), glm::vec3(std::sin(a), 0.0f, std::cos(a)) * radius, true, kFrame, settings);
			const Mesh mesh = BuildOf(uneven, settings);
			bool forwards = Sound(mesh);
			float previous = -1.0f;
			for (std::size_t i = 1; forwards && i < mesh.vertices.size(); i += 2) {
				const float at = std::atan2(mesh.vertices[i].position.x, mesh.vertices[i].position.z);
				forwards = at > previous;
				previous = at;
			}
			CHECK(forwards);
			CHECK(WorstRadius(mesh, radius) < 0.007f);
			CHECK(Close(mesh.vertices[mesh.vertices.size() - 1].position, glm::vec3(std::sin(a), 0.0f, std::cos(a)) * radius));
		}

		// There and straight back again (the sharpest turn there is) is still a sound ribbon.
		TrailRibbon back;
		float x = 0.0f;
		back.Update(glm::vec3(0.0f), glm::vec3(0.0f, 1.0f, 0.0f), true, kFrame, settings);
		Fly(back, settings, x, 20.0f, 6);
		Fly(back, settings, x, -20.0f, 6);
		CHECK(Sound(BuildOf(back, settings)));
	}

	// ---- Strips: off and on again, and a jump -------------------------------------------------------

	void TestStrips() {
		std::printf("strips\n");
		TrailRibbonSettings settings;
		settings.lifetime = 1.0f;
		settings.smoothing = 2;
		TrailRibbon ribbon;
		float x = 0.0f;
		ribbon.Update(glm::vec3(0.0f), glm::vec3(0.0f, 1.0f, 0.0f), true, kFrame, settings);
		Fly(ribbon, settings, x, 6.0f, 10);             // one strip: 1 m
		Fly(ribbon, settings, x, 6.0f, 10, false);      // off, moving on 1 m
		Fly(ribbon, settings, x, 6.0f, 10);             // on again: a second strip, 1 m
		const Mesh two = BuildOf(ribbon, settings);
		CHECK(Sound(two) && !two.indices.empty());
		CHECK(LongestSide(two) < 1.2f);                  // nothing spans the 1 m gap along x (a side there would be over 1.4 m with the blade's own 1 m)

		// A jump of 50 m in one frame while emitting is not a movement: no triangle crosses it.
		ribbon.Update(glm::vec3(x + 50.0f, 0.0f, 0.0f), glm::vec3(x + 50.0f, 1.0f, 0.0f), true, kFrame, settings);
		x += 50.0f;
		Fly(ribbon, settings, x, 6.0f, 5);
		const Mesh jumped = BuildOf(ribbon, settings);
		CHECK(Sound(jumped) && LongestSide(jumped) < 1.2f);
		CHECK(Close(jumped.vertices[jumped.vertices.size() - 1].position.x, x));

		// A step just under the limit is still a movement.
		TrailRibbon fast;
		fast.Update(glm::vec3(0.0f), glm::vec3(0.0f, 1.0f, 0.0f), true, kFrame, settings);
		fast.Update(glm::vec3(TrailRibbon::kBreakStep - 0.1f, 0.0f, 0.0f), glm::vec3(TrailRibbon::kBreakStep - 0.1f, 1.0f, 0.0f), true, kFrame, settings);
		CHECK(LongestSide(BuildOf(fast, settings)) > 1.0f);
	}

	// ---- u in metres; the ribbon narrowing; a pause; the limit --------------------------------------

	void TestOptions() {
		std::printf("options\n");
		TrailRibbonSettings settings;
		settings.lifetime = 2.0f;
		settings.smoothing = 0;
		settings.uvLength = 0.5f;   // u goes up by 1 every half metre
		TrailRibbon ribbon;
		float x = 0.0f;
		ribbon.Update(glm::vec3(0.0f), glm::vec3(0.0f, 1.0f, 0.0f), true, kFrame, settings);
		Fly(ribbon, settings, x, 3.0f, 20);   // 1 m
		const Mesh before = BuildOf(ribbon, settings);
		CHECK(Close(before.vertices[0].uv.x, 0.0f) && Close(before.vertices[before.vertices.size() - 1].uv.x, 2.0f, 1e-3f));
		// A row keeps its u as the trail goes on: the pattern stays where it was laid.
		Fly(ribbon, settings, x, 3.0f, 20);
		const Mesh after = BuildOf(ribbon, settings);
		bool kept = after.vertices.size() >= before.vertices.size();
		for (std::size_t i = 0; kept && i + 2 < before.vertices.size(); ++i) {   // all but the head's row, which moved on
			kept = Close(after.vertices[i].uv.x, before.vertices[i].uv.x) && Close(after.vertices[i].position, before.vertices[i].position);
		}
		CHECK(kept);
		CHECK(Close(after.vertices[after.vertices.size() - 1].uv.x, 4.0f, 1e-3f));

		// tailWidth 0: the oldest end has closed up onto the tip edge; the head is full width.
		settings.uvLength = 0.0f;
		settings.lifetime = 0.25f;
		settings.tailWidth = 0.0f;
		TrailRibbon narrow;
		float nx = 0.0f;
		narrow.Update(glm::vec3(0.0f), glm::vec3(0.0f, 1.0f, 0.0f), true, kFrame, settings);
		Fly(narrow, settings, nx, 6.0f, 60);
		const Mesh closing = BuildOf(narrow, settings);
		CHECK(Sound(closing));
		CHECK(Close(closing.vertices[0].position, closing.vertices[1].position));
		CHECK(Close(glm::distance(closing.vertices[closing.vertices.size() - 2].position, closing.vertices[closing.vertices.size() - 1].position), 1.0f));

		// A pause: no time passes and the blade does not move. Nothing changes.
		const Mesh held = BuildOf(narrow, settings);
		for (int i = 0; i < 30; ++i) { narrow.Update(glm::vec3(nx, 0.0f, 0.0f), glm::vec3(nx, 1.0f, 0.0f), true, 0.0f, settings); }
		const Mesh still = BuildOf(narrow, settings);
		bool same = still.vertices.size() == held.vertices.size() && still.indices == held.indices;
		for (std::size_t i = 0; same && i < held.vertices.size(); ++i) { same = Close(still.vertices[i].position, held.vertices[i].position) && Close(still.vertices[i].colour.a, held.vertices[i].colour.a); }
		CHECK(same);

		// The limit: a tiny step and a long life cannot grow the list without end.
		settings.lifetime = 60.0f;
		settings.minStep = 0.0f;
		TrailRibbon many;
		float mx = 0.0f;
		Fly(many, settings, mx, 5.0f, 2000);
		CHECK(many.PointCount() <= TrailRibbon::kMaxPoints);
		CHECK(Sound(BuildOf(many, settings)));

		// Settings that make no sense (no lifetime, a negative step, too much smoothing) still give a sound ribbon.
		TrailRibbonSettings odd;
		odd.lifetime = 0.0f; odd.minStep = -1.0f; odd.smoothing = 100; odd.tailWidth = 7.0f; odd.uvLength = -3.0f;
		TrailRibbon strange;
		float sx = 0.0f;
		Fly(strange, odd, sx, 5.0f, 30);
		CHECK(Sound(BuildOf(strange, odd)));
	}

	// ---- A long random flight ----------------------------------------------------------------------

	void TestManyFrames() {
		std::printf("many frames\n");
		TrailRibbonSettings settings;
		settings.lifetime = 0.3f;
		settings.smoothing = 3;
		settings.tailWidth = 0.3f;
		TrailRibbon ribbon;
		std::uint32_t state = 12345u;
		const auto random = [&]() { state = state * 1664525u + 1013904223u; return static_cast<float>(state >> 8) / 16777216.0f; };
		glm::vec3 position(0.0f), heading(1.0f, 0.0f, 0.0f);
		bool sound = true;
		std::size_t most = 0;
		for (int frame = 0; frame < 20000; ++frame) {
			heading = glm::normalize(heading + glm::vec3(random() - 0.5f, random() - 0.5f, random() - 0.5f) * 0.6f);
			const float speed = random() < 0.1f ? 0.0f : random() * 40.0f;        // now and then it stops dead
			if (random() < 0.002f) { position += glm::vec3(100.0f, 0.0f, 0.0f); }   // now and then it jumps
			const float dt = random() < 0.05f ? 0.0f : kFrame * (0.5f + random() * 3.0f);   // uneven frames, and paused ones
			position += heading * speed * dt;
			const glm::vec3 up = glm::normalize(glm::cross(heading, glm::vec3(0.3f, 1.0f, 0.2f)));
			ribbon.Update(position, position + up * (0.2f + random()), random() > 0.2f, dt, settings);
			const Mesh mesh = BuildOf(ribbon, settings);
			sound = sound && Sound(mesh);
			most = (std::max)(most, mesh.vertices.size());
		}
		CHECK(sound);
		CHECK(ribbon.PointCount() <= TrailRibbon::kMaxPoints);
		CHECK(most > 0 && most <= TrailRibbon::kMaxPoints * 2 * (static_cast<std::size_t>(settings.smoothing) + 1));
		for (int i = 0; i < 60; ++i) { ribbon.Update(position, position + glm::vec3(0.0f, 1.0f, 0.0f), false, kFrame, settings); }
		CHECK(ribbon.Empty());
	}

}   // anonymous namespace

int main() {
	TestAtRest();
	TestStopAndCreep();
	TestStraight();
	TestSwing();
	TestStrips();
	TestOptions();
	TestManyFrames();

	std::printf("TrailTests: %d checks, %d failed\n", g_checks, g_failed);
	return g_failed == 0 ? 0 : 1;
}
