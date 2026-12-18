/* Start Header ************************************************************************/
/*!
\file       ImGuiPanel_EffectPreview.cpp
\brief      View > Effect Preview (see the header).
*/
/* End Header **************************************************************************/
#include "ImGui/Panels/ImGuiPanel_EffectPreview.h"

#include <algorithm>
#include <string>

#include "Core.h"
#include "ECS/World.h"
#include "ECS/Components/Components.h"
#include "Graphics/EffectPreview.h"
#include "ImGui/Panels/ImGuiPanel_Inspector.h"
#include "Systems/PlayMode.h"

namespace Crucible {

	namespace {
		// A script's field as the scene holds it; a field that was never changed is not there (its default applies).
		float FieldOf(const ScriptEntry& script, const char* name, float fallback) {
			for (const ScriptFieldValue& field : script.fields) {
				if (field.name == name) { return field.single; }
			}
			return fallback;
		}
		const ScriptEntry* ScriptOf(const World& world, Entity entity, const char* className) {
			const ScriptComponent* scripts = world.GetComponent<ScriptComponent>(entity);
			if (!scripts) { return nullptr; }
			for (const ScriptEntry& script : scripts->scripts) {
				if (script.enabled && script.className == className) { return &script; }
			}
			return nullptr;
		}
	}

	bool EffectPreviewPanel::ShowsAt(const Piece& piece, float time) {
		if (time < piece.delay) { return false; }
		return !(piece.length > 0.0f) || time < piece.delay + piece.length;
	}

	float EffectPreviewPanel::AgeAt(const Piece& piece, float time) {
		return std::max(0.0f, time - std::max(0.0f, piece.delay));
	}

	float EffectPreviewPanel::LengthOf(const std::vector<Piece>& pieces, float effectSeconds) {
		if (effectSeconds > 0.0f) { return effectSeconds; }       // EffectLife's own Seconds
		float longest = 0.0f;
		for (const Piece& piece : pieces) {
			float lasts = piece.length;
			if (!(lasts > 0.0f)) { lasts = piece.hasEmitter ? piece.emitterSeconds : 1.0f; }   // a mesh with no end of its own: a second to look at it
			else if (piece.hasEmitter) { lasts += piece.emitterSeconds; }                      // particles alive at the layer's end finish
			longest = std::max(longest, std::max(0.0f, piece.delay) + lasts);
		}
		return std::clamp(longest, 0.25f, 60.0f);
	}

	// The effect the selection belongs to: the nearest entity at or above it with EffectLife.
	Entity EffectPreviewPanel::EffectRootOf(const World& world, Entity selected, float& effectSeconds) const {
		for (Entity at = selected; at.IsValid() && world.IsAlive(at); ) {
			if (const ScriptEntry* life = ScriptOf(world, at, "EffectLife")) {
				effectSeconds = FieldOf(*life, "seconds", 0.0f);
				return at;
			}
			const HierarchyNode* node = world.GetComponent<HierarchyNode>(at);
			if (!node) { break; }
			at = node->parent;
		}
		return Entity{};
	}

	// Every mesh and emitter of the effect, each with the delay and length of the layer it answers to
	// (its own EffectLayer, else the nearest one above it, else none: from the start to the end).
	void EffectPreviewPanel::Gather(const World& world, Entity entity, float delay, float length, bool top) {
		if (!top) {
			if (const ScriptEntry* layer = ScriptOf(world, entity, "EffectLayer")) {
				delay  = std::max(0.0f, FieldOf(*layer, "startDelay", 0.0f));
				length = std::max(0.0f, FieldOf(*layer, "length", 0.0f));
			}
		}
		Piece piece;
		piece.entity = entity; piece.delay = delay; piece.length = length;
		piece.hasMesh = world.HasComponent<MeshRenderer>(entity);
		if (const ParticleEmitter* emitter = world.GetComponent<ParticleEmitter>(entity)) {
			piece.hasEmitter = true;
			const bool burstOnly = emitter->rate <= 0.0f;
			piece.emitterSeconds = std::max(emitter->lifetimeMin, emitter->lifetimeMax) + (burstOnly || emitter->loop ? 0.0f : std::max(0.0f, emitter->duration));
			if (emitter->loop && !burstOnly) { piece.emitterSeconds += 1.0f; }   // a looping stream: a second of it
		}
		if (piece.hasMesh || piece.hasEmitter) { m_pieces.push_back(piece); }
		world.ForEachChild(entity, [&](Entity child) { Gather(world, child, delay, length, false); });
	}

	// This frame's orders for the engine. `jumped`: seconds the time was moved on by hand this frame.
	void EffectPreviewPanel::Write(float jumped, bool startOver) {
		for (Piece& piece : m_pieces) {
			EffectPreview::Item item;
			item.entity = piece.entity;
			const bool shows = ShowsAt(piece, m_time);
			if (piece.hasMesh) {
				item.setsAge = true;
				item.age     = AgeAt(piece, m_time);
				item.hidden  = !shows;
			}
			if (piece.hasEmitter) {
				item.drivesParticles = true;
				item.playing = shows;
				item.hold    = m_paused;
				if (startOver) { piece.started = false; item.restart = true; }
				if (shows && !piece.started) {
					piece.started = true;
					item.restart  = true;
					// Started in the middle of a jump: it has already run for what is past its start.
					if (jumped > 0.0f) { item.advance = std::min(jumped, AgeAt(piece, m_time)); }
				} else if (piece.started && jumped > 0.0f) {
					item.advance = jumped;      // those alive run on; a layer past its end only lets them finish
				}
			}
			EffectPreview::Set(item);
		}
	}

	// One last frame after a run: meshes back at age 0 and showing, emitters emptied and as their components say.
	void EffectPreviewPanel::WriteReset() {
		for (Piece& piece : m_pieces) {
			EffectPreview::Item item;
			item.entity = piece.entity;
			if (piece.hasMesh) { item.setsAge = true; item.age = 0.0f; }
			if (piece.hasEmitter) { item.drivesParticles = true; item.playing = false; item.restart = true; }
			piece.started = false;
			EffectPreview::Set(item);
		}
	}

	void EffectPreviewPanel::Update(float dt) {
		// The table is this panel's alone: emptied every frame, so nothing stays previewed by accident.
		EffectPreview::Clear();

		const bool editing = m_core.GetPlayMode().State() == PlayState::Edit;
		if (!m_open || !editing) {
			if (m_running) { WriteReset(); m_running = false; m_paused = false; m_time = 0.0f; }
			if (!m_open) { return; }
		}

		ImGui::SetNextWindowSize({ 360.0f, 210.0f }, ImGuiCond_FirstUseEver);
		if (!ImGui::Begin("Effect Preview", &m_open)) { ImGui::End(); return; }
		if (!editing) {
			ImGui::TextWrapped("Outside Play only. In Play an effect's own scripts run it.");
			ImGui::End();
			return;
		}

		// Which effect: the one the selection is in.
		const World& world = m_core.GetWorld();
		Entity selected{};
		if (auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR)) { selected = inspector->GetSelectedEntity(); }
		float effectSeconds = 0.0f;
		const Entity root = EffectRootOf(world, selected, effectSeconds);
		if (root != m_root || (m_root.IsValid() && !world.IsAlive(m_root))) {
			if (m_running) { WriteReset(); }
			m_running = false; m_paused = false; m_time = 0.0f;
			m_root = root;
			m_pieces.clear();
		}
		if (!m_root.IsValid()) {
			ImGui::TextWrapped("Select an effect in the scene: an entity with the EffectLife script, or anything under one.");
			ImGui::End();
			return;
		}
		if (!m_running) {
			// Read afresh while nothing runs, so that an edit to a delay or a length is taken up by the next Play.
			m_pieces.clear();
			Gather(world, m_root, 0.0f, 0.0f, true);
			m_length = LengthOf(m_pieces, effectSeconds);
		}

		const EntityName* name = world.GetComponent<EntityName>(m_root);
		ImGui::Text("%s", name ? name->name.c_str() : "Effect");
		ImGui::SameLine();
		ImGui::TextDisabled("(%d pieces, %.2f s)", static_cast<int>(m_pieces.size()), m_length);

		bool startOver = false;
		// Play starts it running. Restart goes back to the start and keeps Pause as it is, so a paused
		// effect waits at its first moment.
		if (ImGui::Button(m_running ? "Restart" : "Play")) {
			if (!m_running) { m_paused = false; }
			m_running = true; m_time = 0.0f; startOver = true;
		}
		ImGui::SameLine();
		ImGui::BeginDisabled(!m_running);
		if (ImGui::Button(m_paused ? "Resume" : "Pause")) { m_paused = !m_paused; }
		ImGui::SameLine();
		const bool stop = ImGui::Button("Stop");
		ImGui::EndDisabled();
		ImGui::SameLine();
		ImGui::Checkbox("Loop", &m_loop);

		// The time bar: shows where the effect is, and can be dragged to any moment. Ahead: the effect
		// is run on to there. Back: it is started over and run on to there (particles are simulated,
		// not recorded, so that is the only way back). Dragged while nothing runs, it starts a run
		// that is paused on that moment: the way to step through an effect by hand.
		float jumped = 0.0f;
		float bar = m_time;
		ImGui::SetNextItemWidth(-1.0f);
		if (ImGui::SliderFloat("##time", &bar, 0.0f, m_length, "%.2f s", ImGuiSliderFlags_AlwaysClamp) && bar != m_time) {
			if (!m_running) { m_running = true; m_paused = true; startOver = true; jumped = bar; }
			else if (bar > m_time) { jumped = bar - m_time; }
			else { startOver = true; jumped = bar; }
			m_time = bar;
		}
		ImGui::TextDisabled("Drag the bar to any moment (Pause first to step through). Sounds, shakes and flashes play in the game only.");

		if (stop && m_running) {
			WriteReset();
			m_running = false; m_paused = false; m_time = 0.0f;
			ImGui::End();
			return;
		}
		if (m_running) {
			if (!m_paused && !startOver && jumped <= 0.0f) { m_time += std::max(dt, 0.0f); }
			if (m_time >= m_length) {
				if (m_loop) { m_time = 0.0f; startOver = true; jumped = 0.0f; }
				else { m_time = m_length; m_paused = true; }       // holds on the last moment; Restart or Stop
			}
			Write(jumped, startOver);
		}
		ImGui::End();
	}

}   // namespace Crucible
