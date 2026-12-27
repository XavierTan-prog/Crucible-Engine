#pragma once
/*************************************************************************
* \file:         RenderExtractSystem.h
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          30 September 2026
* \version       1.1
* \brief
*                ECS -> Renderer bridge: the "POPULATE RENDER QUEUE" step
*                RenderSystem.h's Renderer::Update() comment refers to.
*
* \details
*                Queries every entity with a WorldTransform + MeshRenderer
*                and calls Renderer::Submit(mesh, worldMatrix) for each
*                visible, loaded one; likewise every enabled Light
*                (Renderer::SubmitLight) and the scene's Skybox
*                (Renderer::SetEnvironment). Deliberately the ONLY place that
*                depends on both the ECS and the Renderer at once - Renderer
*                itself stays entirely unaware the ECS exists (see
*                RenderSystem.h/.cpp), and the ECS's Components.h only
*                depends on the small, Vulkan-free Graphics/MeshHandle.h.
*
*                Reads WorldTransform, NOT Transform: WorldTransform is the
*                already-hierarchy-composed parent*local matrix
*                (HierarchyTransformSystem.h), which is what actually needs
*                to reach the GPU. Runs in SystemStage::PreRender, after
*                HierarchyTransformSystem - see that file's header comment
*                ("Runs FIRST in PreRender ... PreRender systems that read
*                WorldTransform should declare RunAfter<HierarchyTransformSystem>()")
*                and the SystemStage::PreRender comment in IECSSystems.h
*                ("transform propagation (first), then render extraction"),
*                which this system is that second half of.
*
*                Registered once, from Core::RegisterEngineSystems(), with
*                a reference to Core's already-owned Renderer:
*                    m_systems.RegisterSystem<RenderExtractSystem>(*m_renderer);
*                Core::Run() already calls m_systems.Update(*m_world) (which
*                runs this system, filling the Renderer's per-frame render
*                queue via Submit()) BEFORE m_renderer->Update(dt) (which
*                drains that queue via DrawFrame()), so no change to the
*                frame loop's ordering is needed.
*
*                THE EFFECT CLOCK. Every entity with a MeshRenderer gets an
*                age and a seed for shader graphs (the Effect Age and Effect
*                Seed nodes), with no component and no script: this system
*                notes the Renderer's effect clock (Renderer::GetEffectTime)
*                when it first sees the entity and draws a number between 0
*                and 1 for it, and hands both to the entity's render proxies
*                (Renderer::SetRenderProxyEffect). The age counts Playing
*                time only: this system holds the effect clock still while
*                the simulation is not running (Edit, Pause), so an object
*                placed in a scene is at age 0 until Play, and a paused
*                game's effects hold still. Each machine keeps its own -
*                nothing of it is saved or sent over the network.
*
*                FADED OBJECTS. FadeThisFrame draws an entity's meshes partly
*                see-through (C#: MeshRenderer.FadeThisFrame). It has to be
*                asked for every frame, so an object can never stay faded
*                because the script that faded it is gone. Held in Pause.
*
* \history
*    -v1.0       initial implementation
*    -v1.1       the effect clock (age and seed per MeshRenderer entity)
*    -v1.2       FadeThisFrame: obstacles near the camera (Hugo)
*
**************************************************************************/

#include <optional>

#include "EngineExport.h"
#include "ECS/Components/Components.h"
#include "ECS/Systems/IECSSystems.h"
#include "ECS/Systems/Query.h"
#include "Graphics/RenderSystem.h"
#include "Resources/RenderedModel.h"

namespace Crucible
{
	class ResourceManager;   // Resources/ResourceManager.h - only the .cpp needs the full type
	class ECSSystemManager;  // ECS/Systems/ECSSystemManager.h - the same

#ifdef _MSC_VER
#pragma warning(push)
#pragma warning(disable : 4251 4275)   // STL members; IECSSystem is a header-only interface
#endif

	/*************************************************************************
	 \brief
		Engine system that submits every visible, mesh-bearing entity's
		world matrix to the Renderer once per frame.
	 *************************************************************************/
	class ENGINE_API RenderExtractSystem final : public IECSSystem
	{
	public:
		/*********************************************************************
		 \brief  Holds the Renderer this system extracts into. The Renderer
				 is Core-owned and outlives every system (see Core.h's
				 member destruction order), so a plain reference is safe.
		 \param[in] renderer  The Core-owned Renderer to extract into.
		 \param[in] resources Resolves asset ids; may be null.
		 \param[in] systems   The Core-owned ECSSystemManager, to tell Play
		                      from Edit and Pause (IsSimulationActive): the
		                      Renderer's effect clock only runs while the
		                      simulation does. Null = it always runs.
		 *********************************************************************/
		explicit RenderExtractSystem(Renderer& renderer, ResourceManager* resources = nullptr, const ECSSystemManager* systems = nullptr)
			: m_renderer(renderer), m_resources(resources), m_systems(systems) {}

		/*********************************************************************
		 \brief  PreRender: after HierarchyTransformSystem has filled this
				 frame's WorldTransforms, before the Renderer draws them.
		 \return SystemStage::PreRender.
		 *********************************************************************/
		SystemStage Stage() const override { return SystemStage::PreRender; }

		/*********************************************************************
		 \brief  Runs after HierarchyTransformSystem's own (lowest-possible)
				 priority within PreRender, so the default (0) is fine here.
		 \return 0.
		 *********************************************************************/
		int Priority() const override { return 0; }

		/*********************************************************************
		 \brief  Editor preview (Prefab Mode): adds a neutral sun on frames
				 where the world has no enabled directional light of its own.
				 Submitted to the Renderer only; no entity exists for it.
		 \param[in] enabled Whether to add it. Off by default.
		 *********************************************************************/
		static void SetPreviewSun(bool enabled);

		/*********************************************************************
		 \brief  Declares its query's read access and its ordering
				 requirement on HierarchyTransformSystem (required: without
				 it, WorldTransform is never computed and nothing would
				 ever be drawn, so this is a hard dependency, not optional).
		 \param[in] desc The descriptor to fill in.
		 *********************************************************************/
		void Describe(SystemDesc& desc) const override;

		/*********************************************************************
		 \brief  Submits every visible, loaded entity's world matrix to the
				 Renderer's render queue for this frame, plus every enabled
				 Light and the scene's Skybox settings.
		 \param[in] world The World to query this frame's entities from.
		 \param[in] ctx   Unused by this system (accepted to satisfy
						  IECSSystem's interface).
		 *********************************************************************/
		void Update(World& world, SystemContext& ctx) override;
		void Shutdown() noexcept override;

		/*********************************************************************
		 \brief  Draws an entity's own meshes (not its children's) partly
				 see-through in the next frame drawn, and only in that one.
		 \param[in] entity The entity. It needs a MeshRenderer that has been
						   drawn before.
		 \param[in] fade   0 = solid, 1 = gone. Asked for twice in a frame,
						   the higher one counts.
		 \return false if the entity has nothing drawn yet.
		 *********************************************************************/
		bool FadeThisFrame(Entity entity, float fade);

		/*********************************************************************
		 \brief  Whether any part of an entity's own meshes, as last drawn,
				 comes within `distance` metres of the line from a to b
				 (Renderer::IsRenderProxyNear). False if nothing is drawn.
		 *********************************************************************/
		bool IsDrawnNear(Entity entity, const glm::vec3& a, const glm::vec3& b, float distance) const;

	private:
		using ExtractQuery = Query<const WorldTransform, const MeshRenderer>;
		using LightQuery   = Query<const WorldTransform, const Light>;
		using SkyboxQuery  = Query<const Skybox>;
		using CameraQuery  = Query<const WorldTransform, const CameraComponent>;
		using ParamsQuery  = Query<const MeshRenderer, const MaterialParams>;
		using WaterQuery   = Query<const WorldTransform, const Water>;
		using HiddenQuery  = Query<const SceneHidden>;

		Renderer& m_renderer;
		ResourceManager* m_resources = nullptr;   // resolves asset ids (MeshRenderer/Skybox); may be null
		const ECSSystemManager* m_systems = nullptr;   // Play, or Edit / Pause, for the effect clock; may be null
		std::optional<ExtractQuery> m_query;         // built once, on first Update() (needs a World&)
		std::optional<LightQuery>   m_lightQuery;    // same
		std::optional<SkyboxQuery>  m_skyboxQuery;   // same
		std::optional<CameraQuery>  m_cameraQuery;   // same
		std::optional<ParamsQuery>  m_paramsQuery;   // same
		std::optional<WaterQuery>   m_waterQuery;    // same
		std::optional<HiddenQuery>  m_hiddenQuery;   // same

		// One record per MeshRenderer entity, indexed by Entity::index (a flat array, so the
		// per-frame lookup is O(1) even with tens of thousands of enemies). An entity not seen in
		// a frame (destroyed, or its MeshRenderer removed) has all its proxies destroyed in the sweep.
		struct ProxyRecord {
			RenderProxyHandle proxy;
			std::uint32_t     generation = 0;
			std::uint64_t     seenFrame  = 0;
			glm::vec4         params{ 1.0f, 0.0f, 0.0f, 0.0f };   // from a MaterialParams component, when the entity has one
			std::uint64_t     paramsFrame = 0;                    // frame `params` was last written
			std::uint64_t     hiddenFrame = 0;                    // frame the entity was last seen with a SceneHidden (editor: hidden in the Scene view)
			// A Water component on the same entity: its MeshRenderer's mesh is the water's
			// surface (waterMesh, resolved this frame) instead of an ordinary object.
			std::uint64_t     waterFrame = 0;                     // frame the entity was last seen with a Water
			MeshHandle        waterMesh;
			std::uint64_t modelAsset = 0;
			std::uint32_t modelRoot = InvalidModelIndex;
			std::shared_ptr<const RenderedModel> model;
			ModelPose restPose;
			bool restPoseValid = false;
			struct Part { uint32_t node, primitive; RenderProxyHandle proxy; };
			std::vector<Part> parts;
			// The entity's effect age and seed (see the top of this file): the time on the
			// Renderer's effect clock its age is counted from, and its seed (0..1). Set when
			// the record first sees the entity (BeginEffect).
			double effectStart = 0.0;
			float  effectSeed  = 0.0f;
			bool   effectSent  = false;   // every proxy the record has now has been given them (SendEffect)
			float  fade     = 0.0f;       // FadeThisFrame
			float  fadeSent = 0.0f;       // what every proxy the record has now has been given (SendFade)
			std::uint64_t fadeFrame = 0;  // the frame `fade` was asked for
		};
		void ReleaseDraws(ProxyRecord& record);
		void BeginEffect(ProxyRecord& record, Entity entity, double now);
		void SendEffect(ProxyRecord& record);
		void SendFade(ProxyRecord& record);
		void ExtractModel(Entity entity, const WorldTransform& transform, const MeshRenderer& renderer,
		                  const AnimatedModel* animation, ProxyRecord& record);

		// This frame's water surfaces (gathered before the MeshRenderer loop, which may hand
		// them their mesh), submitted after it.
		struct WaterItem {
			std::uint32_t entityIndex = 0;
			glm::mat4     model{ 1.0f };
			bool          sceneHidden = false;   // the entity has the SceneHidden tag (editor: hidden in the Scene view)
			WaterSettings settings;
		};
		std::vector<WaterItem> m_waterItems;
		MeshHandle             m_planeMesh;   // the built-in Plane: a Water's surface when it has no MeshRenderer
		std::vector<ProxyRecord>   m_records;
		std::vector<std::uint32_t> m_activeRecords;   // entity indices that currently own a proxy
		std::uint64_t              m_frame = 0;
	};

#ifdef _MSC_VER
#pragma warning(pop)
#endif
}   // NAMESPACE CRUCIBLE
