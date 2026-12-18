/* Start Header ************************************************************************/
/*!
\file       ImGuiPanel_EffectPreview.h
\brief      View > Effect Preview: plays the selected effect in the Scene view outside
            Play, with pause and a time bar that can be dragged to any moment.
\details
            An effect is a prefab copy with the EffectLife script on its top entity; its
            children may carry EffectLayer (a start delay and a length). Those scripts only
            run in Play, so the panel does their timing itself and tells the engine what to
            draw through EffectPreview (Engine/src/Graphics/EffectPreview.h): each mesh's
            Effect Age and whether it shows, and each emitter's play, hold, start-over and
            run-on. Nothing in the scene is changed, nothing is saved.

            The time bar goes both ways. Particles are simulated, not recorded, so going
            back starts the effect over and runs it on to that moment (at most
            EffectPreview::kMostAdvance seconds). A layer's sound, shake and flash need the
            game running and are not previewed.
*/
/* End Header **************************************************************************/
#pragma once
#include "ImGui/ImGuiManager.h"
#include "ECS/Core/ECSCore.h"
#include <vector>

namespace Crucible {

	class Core;
	class World;

	class EffectPreviewPanel : public EditorPanel {
	public:
		explicit EffectPreviewPanel(Core& core) : m_core(core) {}
		void Init() override {}
		void Update(float dt) override;

		bool IsOpen() const { return m_open; }
		void SetOpen(bool open) { m_open = open; }

		// One thing of the effect with a time of its own: an entity with a mesh or an emitter.
		struct Piece {
			Entity entity{};
			float  delay  = 0.0f;     // seconds after the effect's start that it starts (its layer's Start Delay)
			float  length = 0.0f;     // seconds it lasts; 0 = to the effect's end (its layer's Length)
			bool   hasMesh = false;
			bool   hasEmitter = false;
			float  emitterSeconds = 0.0f;   // how long its particles are about, once started
			bool   started = false;         // its emitter has been started in this run
		};

		// The timing sums, apart from the window so that they can be tested by themselves.
		static bool  ShowsAt(const Piece& piece, float time);           // within its delay and length
		static float AgeAt(const Piece& piece, float time);             // seconds since it started, never below 0
		static float LengthOf(const std::vector<Piece>& pieces, float effectSeconds);   // how long the whole effect runs

	private:
		Entity EffectRootOf(const World& world, Entity selected, float& effectSeconds) const;
		void   Gather(const World& world, Entity entity, float delay, float length, bool top);
		void   Write(float jumped, bool startOver);
		void   WriteReset();

		Core& m_core;
		bool  m_open = false;
		Entity m_root{};
		std::vector<Piece> m_pieces;
		bool  m_running = false;    // a run is going (playing or paused)
		bool  m_paused = false;
		bool  m_loop = true;
		float m_time = 0.0f;
		float m_length = 1.0f;
	};

}   // namespace Crucible
