/*!
* @file			ImGuiPanel_UIView.cpp
* @author		(your name)
* @date			18 October 2026
*
* @brief		The editor's UI view. See the header.
*/

#include "ImGui/Panels/ImGuiPanel_UIView.h"
#include "ImGui/Panels/ImGuiPanel_Inspector.h"
#include "ImGui/Panels/ImGuiPanel_Hierarchy.h"   // sibling order (Bring to Front, ...)
#include "ImGui/EditorWidgets.h"
#include "ImGui/UISnapping.h"
#include "SceneVisibility.h"
#include "ECS/World.h"
#include "Undo/EntityCommands.h"
#include "Undo/UndoHistory.h"   // GroupCommand: a multi-element drag is one undo step

#include <imgui_internal.h>   // ImGuiSettingsHandler, MarkIniSettingsDirty (the grid choice is kept in imgui.ini)

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <memory>

namespace {
	struct ResolutionOption { char const* name; float width; float height; };

	// The page you lay out on. Should match your UICanvas::referenceResolution; later the toolbar
	// could default to the selected canvas's reference resolution instead.
	constexpr ResolutionOption kResolutions[] = {
		{ "1920 x 1080 (16:9)",  1920.0f, 1080.0f },
		{ "1280 x 720 (16:9)",   1280.0f,  720.0f },
		{ "2560 x 1440 (16:9)",  2560.0f, 1440.0f },
		{ "1920 x 1200 (16:10)", 1920.0f, 1200.0f },
		{ "1024 x 768 (4:3)",    1024.0f,  768.0f },
		{ "1080 x 1920 (Portrait)", 1080.0f, 1920.0f },
	};
	constexpr int kResolutionCount = static_cast<int>(sizeof(kResolutions) / sizeof(kResolutions[0]));

	constexpr float kMinZoom = 0.05f;
	constexpr float kMaxZoom = 8.0f;
	constexpr float kCheckerCell = 32.0f;   // canvas pixels

	// Gizmo, in screen pixels (independent of zoom, like the Scene view's).
	constexpr float kGizmoLength   = 80.0f;   // move arrows and scale handles
	constexpr float kGizmoPick     = 6.0f;    // how close to a line counts as on it
	constexpr float kFreeHalf      = 8.0f;    // centre square (free move / uniform scale)
	constexpr float kScaleBoxHalf  = 6.0f;    // box at the end of a scale handle
	constexpr float kRingRadius    = 70.0f;   // rotate ring

	// The grid: moving snaps to it while it is on (Ctrl: the other way round). Kept in imgui.ini:
	// [UIEditor][Grid]
	// On=1
	// Step=10
	// Align=1
	bool g_gridOn   = false;
	bool g_alignOn  = true;                   // moving lines up with the page, the parent and its neighbours
	int  g_gridStep = 10;                     // reference pixels
	constexpr int kGridSteps[] = { 5, 10, 20, 50 };
	constexpr int kMaxGridStep = 500;

	void* GridReadOpen(ImGuiContext*, ImGuiSettingsHandler*, char const* name) { return std::strcmp(name, "Grid") == 0 ? &g_gridStep : nullptr; }
	void GridReadLine(ImGuiContext*, ImGuiSettingsHandler*, void*, char const* line) {
		int value = 0;
		if (std::sscanf(line, "On=%d", &value) == 1)        { g_gridOn = value != 0; }
		else if (std::sscanf(line, "Step=%d", &value) == 1) { g_gridStep = std::clamp(value, 1, kMaxGridStep); }
		else if (std::sscanf(line, "Align=%d", &value) == 1) { g_alignOn = value != 0; }
	}
	void GridWriteAll(ImGuiContext*, ImGuiSettingsHandler* handler, ImGuiTextBuffer* out) {
		out->appendf("[%s][Grid]\nOn=%d\nStep=%d\nAlign=%d\n\n", handler->TypeName, g_gridOn ? 1 : 0, g_gridStep, g_alignOn ? 1 : 0);
	}

	// Ctrl-snap steps of the other tools, like the Scene view's (15 degrees / 0.1).
	constexpr float kRotateSnap = 15.0f;      // degrees
	constexpr float kScaleSnap  = 0.1f;       // factor

	constexpr float kAlignReach = 6.0f;       // screen pixels: how close counts as lined up
	constexpr ImU32 kGuide     = IM_COL32(255, 70, 200, 255);

	constexpr ImU32 kGizmoX    = IM_COL32(230, 70, 70, 255);
	constexpr ImU32 kGizmoY    = IM_COL32(110, 200, 90, 255);
	constexpr ImU32 kGizmoFree = IM_COL32(80, 140, 255, 255);
	constexpr ImU32 kGizmoHot  = IM_COL32(255, 220, 0, 255);

	// Scroll views: the whole content, the window the player sees, and the part outside it.
	constexpr ImU32 kScrollContent = IM_COL32(64, 90, 230, 255);
	constexpr ImU32 kScrollWindow  = IM_COL32(255, 140, 0, 255);
	constexpr ImU32 kScrollDim     = IM_COL32(18, 18, 22, 150);

	float DistanceToSegment(glm::vec2 p, glm::vec2 a, glm::vec2 b) {
		glm::vec2 const ab = b - a;
		float const t = std::clamp(glm::dot(p - a, ab) / std::max(glm::dot(ab, ab), 1.0e-6f), 0.0f, 1.0f);
		return glm::length(p - (a + ab * t));
	}

	// Screen angle in degrees, counter-clockwise from "right" (screen y points down, hence -y).
	float ScreenAngle(glm::vec2 v) { return glm::degrees(std::atan2(-v.y, v.x)); }

	using Crucible::UISnapping::ToStep;

	ImVec2 ToImVec(glm::vec2 v) { return ImVec2(v.x, v.y); }

	constexpr uint32_t kCheckerLight = Crucible::PackUIColour(92, 92, 92);
	constexpr uint32_t kCheckerDark  = Crucible::PackUIColour(72, 72, 72);
	constexpr uint32_t kPageFlat     = Crucible::PackUIColour(80, 80, 80);
}

void Crucible::UIView::Init() {
	m_panelName = "UI Editor";

	ImGuiSettingsHandler handler;   // before the first frame, which is when imgui.ini is read
	handler.TypeName   = "UIEditor";
	handler.TypeHash   = ImHashStr("UIEditor");
	handler.ReadOpenFn = GridReadOpen;
	handler.ReadLineFn = GridReadLine;
	handler.WriteAllFn = GridWriteAll;
	ImGui::AddSettingsHandler(&handler);

	// Same dock node as the Scene and Game views, so it becomes their third tab.
	m_docked = true;
	m_dockArea = DockArea::Center;

	m_flags = ImGuiWindowFlags_NoScrollbar | ImGuiWindowFlags_NoScrollWithMouse;

	// Outside the page. Opaque on purpose: the page background is drawn INTO the UI image (see
	// SubmitPreview) instead of by ImGui behind a transparent image, so semi-transparent UI is
	// blended by UIPass exactly as in the game. (Drawing a transparent UI image over an ImGui
	// checkerboard would darken soft edges: the image's colour is already multiplied by alpha.)
	m_viewport.SetClearColour(glm::vec4(0.11f, 0.11f, 0.12f, 1.0f));
}

glm::vec2 Crucible::UIView::GetDesignResolution() const {
	return { kResolutions[m_resolutionIndex].width, kResolutions[m_resolutionIndex].height };
}

glm::vec2 Crucible::UIView::ScreenToCanvas(ImVec2 screen) const {
	return (glm::vec2(screen.x - m_imageMin.x, screen.y - m_imageMin.y) - m_pan) / m_zoom;
}

ImVec2 Crucible::UIView::CanvasToScreen(glm::vec2 canvas) const {
	glm::vec2 const p = canvas * m_zoom + m_pan;
	return ImVec2(m_imageMin.x + p.x, m_imageMin.y + p.y);
}

void Crucible::UIView::Update(float) {
	ImGui::PushStyleVar(ImGuiStyleVar_WindowPadding, ImVec2(0.0f, 0.0f));
	bool const visible = ImGui::Begin(m_panelName.c_str(), nullptr, m_flags);
	ImGui::PopStyleVar();

	// Hidden tab: stop rendering into it (SetActive is cheap to call every frame).
	m_viewport.SetActive(visible);
	if (!visible) {
		m_hovered = false;
		ImGui::End();
		return;
	}

	DrawToolbar();

	ImVec2 const avail = ImGui::GetContentRegionAvail();
	ImVec2 const regionMin = ImGui::GetCursorScreenPos();
	ImVec2 const regionMax(regionMin.x + avail.x, regionMin.y + avail.y);
	ImVec2 const buttonSize(std::max(avail.x, 1.0f), std::max(avail.y, 1.0f));
	m_imageMin = regionMin;
	m_imageSize = avail;

	// Unlike the Game view, the image fills the whole panel: the page's size on screen is set by
	// the zoom, not by letterboxing. One viewport pixel = one ImGui unit, like the other views.
	m_viewport.Resize(static_cast<uint32_t>(std::max(avail.x, 0.0f)), static_cast<uint32_t>(std::max(avail.y, 0.0f)));

	if (!m_viewport.IsValid()) {
		ImGui::GetWindowDrawList()->AddRectFilled(regionMin, regionMax, IM_COL32(0, 0, 0, 255));
		ImGui::SetCursorScreenPos(regionMin);
		ImGui::InvisibleButton("##UIViewport", buttonSize);
		m_hovered = ImGui::IsItemHovered();
		ImGui::End();
		return;
	}

	if (m_fitPending) { FitCanvas(); }

	CountCanvases();

	// This frame's canvas, and how canvas pixels map onto the image.
	SubmitPreview();
	HandleFrameRequest();   // needs this frame's layout; changes zoom / pan before they are used
	m_viewport.SetUITransform(glm::vec2(m_zoom), m_pan);

	ImGui::SetCursorScreenPos(regionMin);
	m_viewport.DrawImage(avail);

	// One invisible item over the whole image takes every button, so panning and dragging keep
	// working when the mouse leaves the panel mid-drag (IsItemActive stays true until release).
	ImGui::SetCursorScreenPos(regionMin);
	ImGui::InvisibleButton("##UIViewport", buttonSize,
		ImGuiButtonFlags_MouseButtonLeft | ImGuiButtonFlags_MouseButtonRight | ImGuiButtonFlags_MouseButtonMiddle);
	m_hovered = ImGui::IsItemHovered();
	bool const active = ImGui::IsItemActive();

	HandlePanZoom(m_hovered, active);
	HandleSelection(m_hovered, active);

	ImDrawList* drawList = ImGui::GetWindowDrawList();
	drawList->PushClipRect(regionMin, regionMax, true);
	DrawOverlay(drawList);
	if (m_screenCanvases == 0) { DrawNoCanvasMessage(drawList, regionMin, regionMax); }
	drawList->PopClipRect();

	ImGui::End();
}

void Crucible::UIView::DrawToolbar() {
	EditorWidgets::BeginToolbarRow();

	// The gizmo tool, same buttons and keys as the Scene view.
	auto const ToolbarToggle = [](char const* label, bool active) { return EditorWidgets::ToolbarToggle(label, active, true); };   // as tall as the rest of this row
	if (ToolbarToggle("Move", m_gizmoMode == GizmoMode::Move))     m_gizmoMode = GizmoMode::Move;
	ImGui::SameLine();
	if (ToolbarToggle("Rotate", m_gizmoMode == GizmoMode::Rotate)) m_gizmoMode = GizmoMode::Rotate;
	ImGui::SameLine();
	if (ToolbarToggle("Scale", m_gizmoMode == GizmoMode::Scale))   m_gizmoMode = GizmoMode::Scale;
	if (ImGui::IsItemHovered()) { ImGui::SetTooltip("W / E / R. Hold Ctrl while dragging to snap (the grid step, 15 degrees, 0.1)."); }

	// W / E / R / F while this tab is focused and no text box is active (the Scene view's rule).
	// Not mid-drag, so a tool can't change under the mouse.
	if (ImGui::IsWindowFocused(ImGuiFocusedFlags_RootAndChildWindows) && !ImGui::GetIO().WantTextInput && !m_dragEntity.IsValid()) {
		if (ImGui::IsKeyPressed(ImGuiKey_W, false)) m_gizmoMode = GizmoMode::Move;
		if (ImGui::IsKeyPressed(ImGuiKey_E, false)) m_gizmoMode = GizmoMode::Rotate;
		if (ImGui::IsKeyPressed(ImGuiKey_R, false)) m_gizmoMode = GizmoMode::Scale;
		if (ImGui::IsKeyPressed(ImGuiKey_F, false)) {
			// The Scene view's F: frame the selection - here the selected UI element, else the page.
			auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR);
			Entity const selected = inspector ? inspector->GetSelectedEntity() : kNullEntity;
			if (selected.IsValid()) { FrameEntity(selected); } else { m_fitPending = true; }
		}
		// Ctrl+] / Ctrl+[ (+Shift): draw order, the Hierarchy's keys (later sibling = on top).
		Hierarchy::OrderMove move{};
		if (Hierarchy::OrderShortcutPressed(move)) {
			if (auto hierarchy = EditorManager::GetInstance().GetPanel<Hierarchy>(ImguiPanels::HIERARCHY)) { hierarchy->ReorderSelection(move); }
		}
	}

	ImGui::SameLine();
	if (ToolbarToggle("Grid", g_gridOn)) { g_gridOn = !g_gridOn; ImGui::MarkIniSettingsDirty(); }
	ImGui::SetItemTooltip(g_gridOn ? "Moving snaps the element's left and top edges to the grid. Hold Ctrl or Alt to move freely.\nZoomed out, only some of the lines are drawn; it still snaps to every step."
	                               : "Show the grid and snap to it. While it is off, hold Ctrl to snap.");
	ImGui::SameLine();
	char step[16];
	std::snprintf(step, sizeof(step), "%d px", g_gridStep);
	ImGui::SetNextItemWidth(80.0f);
	if (ImGui::BeginCombo("##GridStep", step)) {
		int chosen = g_gridStep;
		for (int const option : kGridSteps) {
			char label[16];
			std::snprintf(label, sizeof(label), "%d px", option);
			if (ImGui::Selectable(label, option == g_gridStep)) { chosen = option; }
		}
		ImGui::Separator();
		ImGui::SetNextItemWidth(110.0f);
		ImGui::InputInt("Custom", &chosen);
		chosen = std::clamp(chosen, 1, kMaxGridStep);
		if (chosen != g_gridStep) { g_gridStep = chosen; ImGui::MarkIniSettingsDirty(); }
		ImGui::EndCombo();
	}
	ImGui::SameLine();
	if (ToolbarToggle("Align", g_alignOn)) { g_alignOn = !g_alignOn; ImGui::MarkIniSettingsDirty(); }
	ImGui::SetItemTooltip("Moving lines the element up with the page, its parent and the elements next to it:\n"
	                      "edges with edges, middles with middles. Wins over the grid. Hold Alt to move freely.");

	ImGui::SameLine();
	ImGui::TextDisabled("|");
	ImGui::SameLine();
	ImGui::SetNextItemWidth(170.0f);
	if (ImGui::BeginCombo("##Resolution", kResolutions[m_resolutionIndex].name)) {
		for (int i = 0; i < kResolutionCount; ++i) {
			bool const selected = (i == m_resolutionIndex);
			if (ImGui::Selectable(kResolutions[i].name, selected) && !selected) {
				m_resolutionIndex = i;
				m_fitPending = true;
			}
			if (selected) ImGui::SetItemDefaultFocus();
		}
		ImGui::EndCombo();
	}

	ImGui::SameLine();
	if (ImGui::Button("Fit")) { m_fitPending = true; }
	ImGui::SameLine();
	if (ImGui::Button("1:1")) {
		// Actual pixels, keeping the page's centre where it is.
		glm::vec2 const centre = ScreenToCanvas(ImVec2(m_imageMin.x + m_imageSize.x * 0.5f, m_imageMin.y + m_imageSize.y * 0.5f));
		m_zoom = 1.0f;
		m_pan = glm::vec2(m_imageSize.x, m_imageSize.y) * 0.5f - centre;
	}
	ImGui::SameLine();
	ImGui::Checkbox("Checkerboard", &m_checkerboard);

	ImGui::SameLine();
	ImGui::TextDisabled("|  %.0f%%", m_zoom * 100.0f);
	if (m_hovered) {
		glm::vec2 const c = ScreenToCanvas(ImGui::GetIO().MousePos);
		ImGui::SameLine();
		ImGui::TextDisabled("|  %.0f, %.0f", c.x, c.y);
	}

	EditorWidgets::EndToolbarRow();
}

void Crucible::UIView::FitCanvas() {
	if (m_imageSize.x <= 0.0f || m_imageSize.y <= 0.0f) { return; }   // no size yet: try again next frame
	glm::vec2 const page = GetDesignResolution();
	glm::vec2 const area(m_imageSize.x, m_imageSize.y);
	m_zoom = std::clamp(std::min(area.x / page.x, area.y / page.y) * 0.9f, kMinZoom, kMaxZoom);   // 10% margin
	m_pan = (area - page * m_zoom) * 0.5f;
	m_fitPending = false;
}

void Crucible::UIView::HandlePanZoom(bool hovered, bool active) {
	ImGuiIO& io = ImGui::GetIO();

	// Wheel: zoom about the cursor, so the canvas point under it stays under it.
	if (hovered && io.MouseWheel != 0.0f) {
		glm::vec2 const local(io.MousePos.x - m_imageMin.x, io.MousePos.y - m_imageMin.y);
		glm::vec2 const canvasPoint = (local - m_pan) / m_zoom;
		m_zoom = std::clamp(m_zoom * std::pow(1.1f, io.MouseWheel), kMinZoom, kMaxZoom);
		m_pan = local - canvasPoint * m_zoom;
	}

	// Middle or right drag: pan.
	if (active && (ImGui::IsMouseDown(ImGuiMouseButton_Middle) || ImGui::IsMouseDown(ImGuiMouseButton_Right))) {
		m_pan += glm::vec2(io.MouseDelta.x, io.MouseDelta.y);
	}
}

void Crucible::UIView::HandleSelection(bool hovered, bool active) {
	ImGuiIO& io = ImGui::GetIO();
	auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR);
	Entity const selected = inspector ? inspector->GetSelectedEntity() : kNullEntity;
	UI::LayoutItem const* selectedItem = selected.IsValid() ? FindItem(selected) : nullptr;

	// Which gizmo handle is under the mouse (frozen while a drag is running).
	if (!m_dragEntity.IsValid()) {
		m_hotHandle = (hovered && selectedItem) ? HitTestContentHandles(*selectedItem, io.MousePos) : GizmoHandle::None;
		if (m_hotHandle == GizmoHandle::None && hovered && selectedItem) { m_hotHandle = HitTestGizmo(*selectedItem, io.MousePos); }
		if (m_hotHandle == GizmoHandle::None && hovered && selectedItem) { m_hotHandle = HitTestAnchors(*selectedItem, io.MousePos); }
		if (IsAnchorHandle(m_hotHandle)) { ImGui::SetTooltip("Drag to change the anchors (Shift: all together, Ctrl: don't stick).\nThe element stays where it is."); }
	}

	if (hovered && ImGui::IsMouseClicked(ImGuiMouseButton_Left)) {
		m_clickCollapseTo = {};
		if (m_hotHandle != GizmoHandle::None) {
			// On a gizmo handle: drag it. The selection stays as it is.
			BeginDrag(selected, m_hotHandle);
		}
		else {
			// Same rules as SceneView::Select - Ctrl toggles, Shift adds, and with either held a
			// click on empty page keeps the selection. A plain click selects just what was hit -
			// except on an element that is already part of a multi-selection: that keeps the
			// selection (making it the active one) so the group can be dragged together, and only
			// narrows to it if the mouse comes back up without moving.
			Entity const hit = PickElement(ScreenToCanvas(io.MousePos));
			if (inspector) {
				if (io.KeyCtrl)       { if (hit.IsValid()) { inspector->ToggleSelected(hit); } }
				else if (io.KeyShift) { if (hit.IsValid()) { inspector->AddToSelection(hit); } }
				else if (hit.IsValid() && inspector->IsSelected(hit) && inspector->SelectionCount() > 1) {
					inspector->SetSelection(inspector->GetSelection(), hit);
					m_clickCollapseTo = hit;
				}
				else                  { inspector->SetSelectedEntity(hit); }
			}
			// A plain click on an element can also drag it by its body (free move, any tool).
			if (hit.IsValid() && !io.KeyCtrl && !io.KeyShift) { BeginDrag(hit, GizmoHandle::MoveFree); }
		}
	}

	// Right-click (without dragging - a right drag pans): select the element under the mouse and
	// open its menu - draw order for now, the same as the Hierarchy's Order menu.
	if (hovered && ImGui::IsMouseReleased(ImGuiMouseButton_Right) && !m_dragEntity.IsValid()) {
		bool const dragged = io.MouseDragMaxDistanceSqr[ImGuiMouseButton_Right] > io.MouseDragThreshold * io.MouseDragThreshold;
		if (!dragged) {
			m_contextEntity = PickElement(ScreenToCanvas(io.MousePos));
			if (m_contextEntity.IsValid() && inspector && !inspector->IsSelected(m_contextEntity)) { inspector->SetSelectedEntity(m_contextEntity); }
			ImGui::OpenPopup("##UIElementMenu");
		}
	}
	if (ImGui::BeginPopup("##UIElementMenu")) {
		if (!m_contextEntity.IsValid() || !m_world.IsAlive(m_contextEntity)) {
			ImGui::TextDisabled("No UI element here");
		} else {
			ImGui::TextDisabled("Draw order");
			bool const orderable = m_world.GetParent(m_contextEntity).IsValid();
			Hierarchy::OrderMove move{};
			if (Hierarchy::DrawOrderMenuItems(move, orderable)) {
				if (auto hierarchy = EditorManager::GetInstance().GetPanel<Hierarchy>(ImguiPanels::HIERARCHY)) { hierarchy->ReorderSelection(move); }
			}
		}
		ImGui::EndPopup();
	}

	// Dragging. Snapshot before the first movement, so a click alone pushes no undo step.
	if (m_dragEntity.IsValid() && active && ImGui::IsMouseDown(ImGuiMouseButton_Left) && m_world.IsAlive(m_dragEntity)) {
		bool const moved = io.MouseDelta.x != 0.0f || io.MouseDelta.y != 0.0f;
		// Pressing / releasing Ctrl or Alt mid-drag re-applies at once, so snapping shows without a wiggle.
		bool const keyChanged = ImGui::IsKeyPressed(ImGuiKey_LeftCtrl, false) || ImGui::IsKeyReleased(ImGuiKey_LeftCtrl) ||
		                         ImGui::IsKeyPressed(ImGuiKey_RightCtrl, false) || ImGui::IsKeyReleased(ImGuiKey_RightCtrl) ||
		                         ImGui::IsKeyPressed(ImGuiKey_LeftAlt, false) || ImGui::IsKeyReleased(ImGuiKey_LeftAlt) ||
		                         ImGui::IsKeyPressed(ImGuiKey_RightAlt, false) || ImGui::IsKeyReleased(ImGuiKey_RightAlt);
		if (moved || (m_dragMoved && keyChanged)) {
			if (!m_dragMoved) {
				for (DragMover& mover : m_dragMovers) { mover.before = EntityState::Capture(m_world, mover.entity); }
				m_dragMoved = true;
			}
			ApplyDrag(io.MousePos);
		}
		// What the drag is doing, next to the mouse.
		if (m_dragMoved) {
			if (UIRect const* rect = m_world.Read<UIRect>(m_dragEntity)) {
				switch (m_dragHandle) {
					case GizmoHandle::Rotate:
						ImGui::SetTooltip("Rotation %.1f", rect->rotation); break;
					case GizmoHandle::ScaleX: case GizmoHandle::ScaleY: case GizmoHandle::ScaleUniform:
						ImGui::SetTooltip("Size %.0f x %.0f", rect->size.x, rect->size.y); break;
					case GizmoHandle::ContentX: case GizmoHandle::ContentY: case GizmoHandle::ContentXY:
						if (UIScrollView const* scroll = m_world.Read<UIScrollView>(m_dragEntity)) {
							if (m_dragHandle == GizmoHandle::ContentX)      { ImGui::SetTooltip("Content width %.0f", scroll->contentSize.x); }
							else if (m_dragHandle == GizmoHandle::ContentY) { ImGui::SetTooltip("Content height %.0f", scroll->contentSize.y); }
							else                                            { ImGui::SetTooltip("Content %.0f x %.0f", scroll->contentSize.x, scroll->contentSize.y); }
						}
						break;
					case GizmoHandle::AnchorAll: case GizmoHandle::AnchorTL: case GizmoHandle::AnchorTR: case GizmoHandle::AnchorBL: case GizmoHandle::AnchorBR:
						ImGui::SetTooltip("Anchors  X %.1f%% - %.1f%%   Y %.1f%% - %.1f%%", rect->anchorMin.x * 100.0f, rect->anchorMax.x * 100.0f,
							rect->anchorMin.y * 100.0f, rect->anchorMax.y * 100.0f); break;
					default:
						ImGui::SetTooltip("Position %.0f, %.0f", rect->position.x,   // y as the Inspector shows it (+y up, display only)
							EditorManager::GetInstance().GetUIPositionYUp() ? -rect->position.y : rect->position.y); break;
				}
			}
		}
	}

	// Release: one undo step for the whole drag (the Scene view's gizmo does the same).
	if (ImGui::IsMouseReleased(ImGuiMouseButton_Left)) {
		// A click (no movement) on a member of a multi-selection: now select just it.
		if (m_clickCollapseTo.IsValid() && !m_dragMoved && inspector && m_world.IsAlive(m_clickCollapseTo)) {
			inspector->SetSelectedEntity(m_clickCollapseTo);
		}
		m_clickCollapseTo = {};
		if (m_dragEntity.IsValid()) { EndDrag(); }
	}
}

void Crucible::UIView::BeginDrag(Entity lead, GizmoHandle handle) {
	UIRect const* leadRect = m_world.Read<UIRect>(lead);
	UI::LayoutItem const* leadItem = FindItem(lead);
	if (!leadRect || !leadItem) { return; }

	auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR);
	if (inspector) { inspector->CommitPendingEdit(); }   // a pending Inspector edit stays its own undo step

	m_dragEntity = lead;
	m_dragHandle = handle;
	m_dragMoved = false;
	m_dragStartMouse = ImGui::GetIO().MousePos;
	m_dragStartRect = *leadRect;
	m_dragStartItem = *leadItem;
	m_dragStartPivot = leadItem->ToScreen(leadItem->pivot);
	m_dragStartContent = glm::vec2(leadItem->content.z - leadItem->content.x, leadItem->content.w - leadItem->content.y) / std::max(leadItem->scale, 1.0e-6f);

	// Movers: every selected element laid out on this page, minus those with a selected ancestor
	// (the parent carries them; moving both would move the child twice). SceneView's GizmoMovers.
	std::vector<Entity> selection = inspector ? inspector->GetSelection() : std::vector<Entity>{};
	if (std::find(selection.begin(), selection.end(), lead) == selection.end()) { selection.push_back(lead); }
	auto const isSelected = [&](Entity e) { return std::find(selection.begin(), selection.end(), e) != selection.end(); };

	m_dragMovers.clear();
	m_guides.clear();
	for (Entity const e : selection) {
		if (!m_world.IsAlive(e)) { continue; }
		UIRect const* rect = m_world.Read<UIRect>(e);
		UI::LayoutItem const* item = FindItem(e);
		if (!rect || !item) { continue; }   // not a screen-space UI element on this page
		bool covered = false;
		for (Entity p = m_world.GetParent(e); p.IsValid(); p = m_world.GetParent(p)) {
			if (isSelected(p)) { covered = true; break; }
		}
		if (covered) { continue; }

		glm::mat2 const parentLinear(item->parentToScreen);
		DragMover mover;
		mover.entity = e;
		mover.startRect = *rect;
		mover.startPivot = item->ToScreen(item->pivot);
		mover.canvasToParent = std::abs(glm::determinant(parentLinear)) > 1.0e-9f ? glm::inverse(parentLinear) : glm::mat2(0.0f);
		mover.scale = std::max(item->scale, 1.0e-6f);
		m_dragMovers.push_back(std::move(mover));
	}
}

void Crucible::UIView::EndDrag() {
	if (m_dragMoved) {
		char const* noun = "UI Element";
		std::string verb = "Move";
		if (m_dragHandle == GizmoHandle::Rotate) { verb = "Rotate"; }
		if (m_dragHandle == GizmoHandle::ScaleX || m_dragHandle == GizmoHandle::ScaleY || m_dragHandle == GizmoHandle::ScaleUniform) { verb = "Scale"; }
		if (m_dragHandle == GizmoHandle::ContentX || m_dragHandle == GizmoHandle::ContentY || m_dragHandle == GizmoHandle::ContentXY) { verb = "Resize"; noun = "Scroll Content"; }
		if (IsAnchorHandle(m_dragHandle)) { verb = "Anchor"; }

		// One EntityStateCommand per element that changed, pushed as one undo step.
		UndoHistory& history = EditorManager::GetInstance().GetHistory();
		std::vector<std::unique_ptr<EditorCommand>> parts;
		for (DragMover& mover : m_dragMovers) {
			if (mover.before.empty() || !m_world.IsAlive(mover.entity)) { continue; }
			std::string after = EntityState::Capture(m_world, mover.entity);
			if (after != mover.before) {
				parts.push_back(std::make_unique<EntityStateCommand>(history.KeyOf(mover.entity), std::move(mover.before), std::move(after), verb + " " + noun));
			}
		}
		// The lead last, so it is the active one again after an undo / redo.
		std::stable_partition(parts.begin(), parts.end(), [&](auto const& part) { return !(part->Target() == history.KeyOf(m_dragEntity)); });

		if (!parts.empty()) {
			std::string const label = parts.size() == 1 ? verb + " " + noun : verb + " " + std::to_string(parts.size()) + " UI Elements";
			history.Push(GroupCommand::Make(std::move(parts), label));
		}
	}
	m_dragEntity = {};
	m_dragHandle = GizmoHandle::None;
	m_dragMoved = false;
	m_dragMovers.clear();
	m_guides.clear();
}

// ------------------------------------------------------------------------------------------------ //
//  GIZMO
// ------------------------------------------------------------------------------------------------ //

Crucible::UIView::GizmoFrame Crucible::UIView::MakeGizmoFrame(UI::LayoutItem const& item) const {
	ImVec2 const origin = CanvasToScreen(item.ToScreen(item.pivot));
	GizmoFrame frame{ glm::vec2(origin.x, origin.y), glm::vec2(1.0f, 0.0f), glm::vec2(0.0f, -1.0f) };

	// Move uses the screen's axes; Scale uses the element's own (it resizes along them).
	// Rotate has no axes, only the ring.
	if (m_gizmoMode == GizmoMode::Scale) {
		glm::mat2 const linear(item.toScreen);
		glm::vec2 const x = linear * glm::vec2(1.0f, 0.0f);
		glm::vec2 const down = linear * glm::vec2(0.0f, 1.0f);
		if (glm::dot(x, x) > 1.0e-12f)       { frame.x = glm::normalize(x); }
		if (glm::dot(down, down) > 1.0e-12f) { frame.yUp = -glm::normalize(down); }
	}
	return frame;
}

Crucible::UIView::GizmoHandle Crucible::UIView::HitTestGizmo(UI::LayoutItem const& item, ImVec2 mouse) const {
	GizmoFrame const f = MakeGizmoFrame(item);
	glm::vec2 const m(mouse.x, mouse.y);
	glm::vec2 const fromOrigin = m - f.origin;

	switch (m_gizmoMode) {
		case GizmoMode::Move:
			if (std::abs(fromOrigin.x) <= kFreeHalf + 2.0f && std::abs(fromOrigin.y) <= kFreeHalf + 2.0f) { return GizmoHandle::MoveFree; }
			if (DistanceToSegment(m, f.origin, f.origin + f.x * (kGizmoLength + 12.0f)) <= kGizmoPick)   { return GizmoHandle::MoveX; }
			if (DistanceToSegment(m, f.origin, f.origin + f.yUp * (kGizmoLength + 12.0f)) <= kGizmoPick) { return GizmoHandle::MoveY; }
			break;
		case GizmoMode::Rotate:
			if (std::abs(glm::length(fromOrigin) - kRingRadius) <= kGizmoPick) { return GizmoHandle::Rotate; }
			break;
		case GizmoMode::Scale:
			if (std::abs(fromOrigin.x) <= kFreeHalf + 2.0f && std::abs(fromOrigin.y) <= kFreeHalf + 2.0f) { return GizmoHandle::ScaleUniform; }
			if (glm::length(m - (f.origin + f.x * kGizmoLength)) <= kScaleBoxHalf + 4.0f ||
			    DistanceToSegment(m, f.origin, f.origin + f.x * kGizmoLength) <= kGizmoPick)   { return GizmoHandle::ScaleX; }
			if (glm::length(m - (f.origin + f.yUp * kGizmoLength)) <= kScaleBoxHalf + 4.0f ||
			    DistanceToSegment(m, f.origin, f.origin + f.yUp * kGizmoLength) <= kGizmoPick) { return GizmoHandle::ScaleY; }
			break;
	}
	return GizmoHandle::None;
}

template <typename Visit>
void Crucible::UIView::ForEachContentHandle(UI::LayoutItem const& item, Visit&& visit) const {
	UIScrollView const* scroll = item.scrollView ? m_world.Read<UIScrollView>(item.entity) : nullptr;
	if (!scroll || scroll->autoContentSize) { return; }   // fitted to the children: nothing to drag
	// On the content's far edges: the middle of the one(s) that can move, and their corner.
	glm::vec4 const& c = item.content;
	if (scroll->horizontal) { visit(GizmoHandle::ContentX, item.ToScreen({ c.z, (c.y + c.w) * 0.5f })); }
	if (scroll->vertical)   { visit(GizmoHandle::ContentY, item.ToScreen({ (c.x + c.z) * 0.5f, c.w })); }
	if (scroll->horizontal && scroll->vertical) { visit(GizmoHandle::ContentXY, item.ToScreen({ c.z, c.w })); }
}

Crucible::UIView::GizmoHandle Crucible::UIView::HitTestContentHandles(UI::LayoutItem const& item, ImVec2 mouse) const {
	GizmoHandle hit = GizmoHandle::None;
	ForEachContentHandle(item, [&](GizmoHandle handle, glm::vec2 at) {
		ImVec2 const p = CanvasToScreen(at);
		if (std::abs(mouse.x - p.x) <= kScaleBoxHalf + 3.0f && std::abs(mouse.y - p.y) <= kScaleBoxHalf + 3.0f) { hit = handle; }
	});
	return hit;
}

void Crucible::UIView::DrawScrollViews(ImDrawList* drawList) const {
	auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR);
	Entity const active = inspector ? inspector->GetSelectedEntity() : kNullEntity;

	for (Entity const entity : m_editedScrollViews) {
		UI::LayoutItem const* item = FindItem(entity);
		if (!item || !item->scrollView) { continue; }

		auto points = [&](glm::vec4 const& box) {
			std::array<ImVec2, 4> out;
			auto const corners = item->CornersOf(box);
			for (int i = 0; i < 4; ++i) { out[i] = CanvasToScreen(corners[i]); }
			return out;
		};
		// The content outside the window: above, below, left and right of it.
		glm::vec4 const& c = item->content;
		glm::vec4 const& w = item->rect;
		for (glm::vec4 const& band : { glm::vec4(c.x, c.y, c.z, w.y), glm::vec4(c.x, w.w, c.z, c.w), glm::vec4(c.x, w.y, w.x, w.w), glm::vec4(w.z, w.y, c.z, w.w) }) {
			if (band.z - band.x < 0.01f || band.w - band.y < 0.01f) { continue; }
			auto const p = points(band);
			drawList->AddQuadFilled(p[0], p[1], p[2], p[3], kScrollDim);
		}
		drawList->AddPolyline(points(c).data(), 4, kScrollContent, ImDrawFlags_Closed, 2.5f);
		drawList->AddPolyline(points(w).data(), 4, kScrollWindow, ImDrawFlags_Closed, 2.0f);

		if (entity == active) {
			ForEachContentHandle(*item, [&](GizmoHandle handle, glm::vec2 at) {
				bool const lit = m_dragEntity.IsValid() ? m_dragHandle == handle : m_hotHandle == handle;
				ImVec2 const p = CanvasToScreen(at);
				ImVec2 const lo(p.x - kScaleBoxHalf, p.y - kScaleBoxHalf), hi(p.x + kScaleBoxHalf, p.y + kScaleBoxHalf);
				drawList->AddRectFilled(lo, hi, lit ? kGizmoHot : kScrollContent);
				drawList->AddRect(lo, hi, IM_COL32(255, 255, 255, 200));
			});
		}
	}
}

void Crucible::UIView::ApplyDrag(ImVec2 mouse) {
	// The lead decides the change (its snapping, its gizmo); every mover then gets the same change.
	UI::LayoutItem const* item = FindItem(m_dragEntity);
	if (!item) { return; }

	bool const snap = ImGui::GetIO().KeyCtrl;
	glm::vec2 const drag(mouse.x - m_dragStartMouse.x, mouse.y - m_dragStartMouse.y);   // screen pixels
	UIRect const& start = m_dragStartRect;

	// Moves a mover's pivot by a canvas-pixel offset from where it started (position is the
	// pivot's offset from its anchors, in the parent's possibly turned space, in reference pixels).
	auto moveBy = [](DragMover const& mover, UIRect& rect, glm::vec2 canvasDelta) {
		rect.position = mover.startRect.position + mover.canvasToParent * canvasDelta / mover.scale;
	};

	switch (m_dragHandle) {
		case GizmoHandle::MoveX:
		case GizmoHandle::MoveY:
		case GizmoHandle::MoveFree: {
			glm::vec2 screenDelta = drag;
			if (m_dragHandle == GizmoHandle::MoveX) { screenDelta.y = 0.0f; }
			if (m_dragHandle == GizmoHandle::MoveY) { screenDelta.x = 0.0f; }
			// The LEAD snaps, then everything moves by that offset - the group keeps its arrangement
			// instead of each element snapping on its own.
			glm::vec2 const canvasDelta = SnapMove(screenDelta / m_zoom);
			for (DragMover const& mover : m_dragMovers) {
				if (UIRect* rect = m_world.Write<UIRect>(mover.entity)) { moveBy(mover, *rect, canvasDelta); }
			}
			break;
		}
		case GizmoHandle::Rotate: {
			glm::vec2 const origin = MakeGizmoFrame(*item).origin;   // the lead's pivot doesn't move while turning
			glm::vec2 const startVec(m_dragStartMouse.x - origin.x, m_dragStartMouse.y - origin.y);
			glm::vec2 const nowVec(mouse.x - origin.x, mouse.y - origin.y);
			if (glm::dot(startVec, startVec) < 1.0f || glm::dot(nowVec, nowVec) < 1.0f) { break; }   // on the pivot: no angle
			float delta = ScreenAngle(nowVec) - ScreenAngle(startVec);
			delta = std::remainder(delta, 360.0f);   // -180..180: crossing "left" doesn't jump a full turn
			if (snap) { delta = ToStep(start.rotation + delta, kRotateSnap) - start.rotation; }

			// Everything turns by the same angle around the lead's pivot, like the Scene view (Unity's
			// Pivot mode): each one's rotation changes, and its pivot swings around the lead's.
			// Canvas y points down, so a counter-clockwise turn on screen is this matrix.
			float const radians = glm::radians(delta);
			float const c = std::cos(radians), s = std::sin(radians);
			for (DragMover const& mover : m_dragMovers) {
				UIRect* rect = m_world.Write<UIRect>(mover.entity);
				if (!rect) { continue; }
				rect->rotation = mover.startRect.rotation + delta;
				glm::vec2 const offset = mover.startPivot - m_dragStartPivot;
				glm::vec2 const turned(offset.x * c + offset.y * s, -offset.x * s + offset.y * c);
				moveBy(mover, *rect, turned - offset);
			}
			break;
		}
		case GizmoHandle::ScaleX:
		case GizmoHandle::ScaleY:
		case GizmoHandle::ScaleUniform: {
			// Dragging a handle by its own length doubles the size; back to the centre shrinks it to 0.
			// Each element is resized by the same factor in place, along its own axes.
			GizmoFrame const f = MakeGizmoFrame(*item);
			float along = drag.x;   // uniform: horizontal drag, like the Scene view's centre box
			if (m_dragHandle == GizmoHandle::ScaleX) { along = glm::dot(drag, f.x); }
			if (m_dragHandle == GizmoHandle::ScaleY) { along = glm::dot(drag, f.yUp); }
			float factor = 1.0f + along / kGizmoLength;
			if (snap) { factor = ToStep(factor, kScaleSnap); }
			factor = std::max(factor, 0.0f);
			for (DragMover const& mover : m_dragMovers) {
				UIRect* rect = m_world.Write<UIRect>(mover.entity);
				if (!rect) { continue; }
				glm::vec2 size = mover.startRect.size;
				if (m_dragHandle != GizmoHandle::ScaleY) { size.x = mover.startRect.size.x * factor; }
				if (m_dragHandle != GizmoHandle::ScaleX) { size.y = mover.startRect.size.y * factor; }
				rect->size = size;
			}
			break;
		}
		case GizmoHandle::ContentX:
		case GizmoHandle::ContentY:
		case GizmoHandle::ContentXY: {
			// Only the lead: how long a scroll view's content is says nothing about the others'.
			glm::mat2 const linear(item->toScreen);
			UIScrollView* scroll = std::abs(glm::determinant(linear)) > 1.0e-9f ? m_world.Write<UIScrollView>(m_dragEntity) : nullptr;
			if (!scroll) { break; }
			glm::vec2 const scale(std::max(item->scale, 1.0e-6f));
			glm::vec2 const window = glm::vec2(item->rect.z - item->rect.x, item->rect.w - item->rect.y) / scale;
			glm::vec2 size = m_dragStartContent + glm::inverse(linear) * (drag / m_zoom) / scale;
			if (IsSnapping()) { size = { ToStep(size.x, static_cast<float>(g_gridStep)), ToStep(size.y, static_cast<float>(g_gridStep)) }; }
			size = glm::max(size, window);   // it is never shown smaller than the window
			if (m_dragHandle != GizmoHandle::ContentY) { scroll->contentSize.x = size.x; }
			if (m_dragHandle != GizmoHandle::ContentX) { scroll->contentSize.y = size.y; }
			break;
		}
		case GizmoHandle::AnchorAll:
		case GizmoHandle::AnchorTL:
		case GizmoHandle::AnchorTR:
		case GizmoHandle::AnchorBL:
		case GizmoHandle::AnchorBR:
			DragAnchors(drag);   // only the lead: the others may have other parents
			break;
		case GizmoHandle::None:
			break;
	}
}

template <typename Visit>
void Crucible::UIView::ForEachAnchorMarker(UI::LayoutItem const& item, Visit&& visit) const {
	UIRect const* rect = m_world.Read<UIRect>(item.entity);
	if (!rect) { return; }
	glm::vec2 const parentMin(item.parentRect.x, item.parentRect.y);
	glm::vec2 const parentSize = glm::vec2(item.parentRect.z, item.parentRect.w) - parentMin;

	// The parent's axes on the screen, in case it is turned.
	glm::mat2 const linear(item.parentToScreen);
	if (std::abs(glm::determinant(linear)) < 1.0e-9f) { return; }
	glm::vec2 const right = glm::normalize(linear[0]), down = glm::normalize(linear[1]);

	// One per corner of the anchor box, its tip on the corner, pointing in from outside. Anchors
	// together: the four tips meet. Apart: they mark the area the element stretches with.
	for (int corner = 0; corner < 4; ++corner) {
		bool const onRight = (corner & 1) != 0, onBottom = (corner & 2) != 0;
		glm::vec2 const anchor(onRight ? rect->anchorMax.x : rect->anchorMin.x, onBottom ? rect->anchorMax.y : rect->anchorMin.y);
		ImVec2 const at = CanvasToScreen(glm::vec2(item.parentToScreen * glm::vec3(parentMin + parentSize * anchor, 1.0f)));
		glm::vec2 const tip(at.x, at.y);
		glm::vec2 const x = right * (onRight ? 1.0f : -1.0f), y = down * (onBottom ? 1.0f : -1.0f);
		// Long enough to stick out past the gizmo's centre square, which often sits on top of them.
		visit(static_cast<GizmoHandle>(static_cast<int>(GizmoHandle::AnchorTL) + corner), tip, tip + x * 20.0f + y * 8.0f, tip + x * 8.0f + y * 20.0f);
	}
}

Crucible::UIView::GizmoHandle Crucible::UIView::HitTestAnchors(UI::LayoutItem const& item, ImVec2 mouse) const {
	UIRect const* rect = m_world.Read<UIRect>(item.entity);
	if (!rect) { return GizmoHandle::None; }
	glm::vec2 const m(mouse.x, mouse.y);
	bool const together = rect->anchorMin == rect->anchorMax;
	auto cross = [](glm::vec2 u, glm::vec2 v) { return u.x * v.y - u.y * v.x; };
	GizmoHandle hit = GizmoHandle::None;
	ForEachAnchorMarker(item, [&](GizmoHandle handle, glm::vec2 tip, glm::vec2 a, glm::vec2 b) {
		if (hit != GizmoHandle::None) { return; }
		if (together && glm::length(m - tip) <= 6.0f) { hit = GizmoHandle::AnchorAll; return; }   // where they meet
		float const d1 = cross(a - tip, m - tip), d2 = cross(b - a, m - a), d3 = cross(tip - b, m - b);
		if ((d1 >= 0.0f && d2 >= 0.0f && d3 >= 0.0f) || (d1 <= 0.0f && d2 <= 0.0f && d3 <= 0.0f)) { hit = handle; }
	});
	return hit;
}

void Crucible::UIView::DragAnchors(glm::vec2 drag) {
	UI::LayoutItem const& item = m_dragStartItem;
	glm::vec2 const parentSize(item.parentRect.z - item.parentRect.x, item.parentRect.w - item.parentRect.y);
	glm::mat2 const linear(item.parentToScreen);
	if (parentSize.x < 1.0e-3f || parentSize.y < 1.0e-3f || std::abs(glm::determinant(linear)) < 1.0e-9f) { return; }
	glm::vec2 const moved = glm::inverse(linear) * (drag / m_zoom) / parentSize;   // in fractions of the parent

	ImGuiIO const& io = ImGui::GetIO();
	bool const all = m_dragHandle == GizmoHandle::AnchorAll || io.KeyShift;
	int const corner = static_cast<int>(m_dragHandle) - static_cast<int>(GizmoHandle::AnchorTL);

	UI::AnchorChange change{ .anchorMin = m_dragStartRect.anchorMin, .anchorMax = m_dragStartRect.anchorMax, .pivot = m_dragStartRect.pivot };
	for (int axis = 0; axis < 2; ++axis) {
		float const lo = change.anchorMin[axis], hi = change.anchorMax[axis];
		float const reach = io.KeyCtrl ? 0.0f : 8.0f / (parentSize[axis] * m_zoom);   // 8 screen pixels
		// How far to nudge `value` to land on the nearest of the places it sticks to; 0 when none is close.
		auto stick = [&](float value, float other) {
			float best = reach, nudge = 0.0f;
			for (float const place : { 0.0f, 0.5f, 1.0f, other }) {
				if (std::abs(place - value) < best) { best = std::abs(place - value); nudge = place - value; }
			}
			return nudge;
		};
		auto tidy = [](float value) { return std::round(value * 1000.0f) / 1000.0f; };   // 0.1 % steps

		if (all) {
			float delta = moved[axis];
			float const atLo = stick(lo + delta, 0.0f), atHi = stick(hi + delta, 0.0f);
			delta += atLo == 0.0f || (atHi != 0.0f && std::abs(atHi) < std::abs(atLo)) ? atHi : atLo;
			delta = std::clamp(delta, std::min(-lo, 0.0f), std::max(1.0f - hi, 0.0f));   // inside the parent
			change.anchorMin[axis] = tidy(lo + delta);
			change.anchorMax[axis] = tidy(hi + delta);
		} else if ((corner >> axis) & 1) {
			float const value = hi + moved[axis];
			change.anchorMax[axis] = tidy(std::clamp(value + stick(value, lo), lo, std::max(lo, 1.0f)));   // never past the other one
		} else {
			float const value = lo + moved[axis];
			change.anchorMin[axis] = tidy(std::clamp(value + stick(value, hi), std::min(hi, 0.0f), hi));
		}
	}
	UIRect const placed = UI::WithAnchors(m_dragStartRect, item, change);
	if (UIRect* rect = m_world.Write<UIRect>(m_dragEntity)) { *rect = placed; }
}

void Crucible::UIView::DrawAnchors(ImDrawList* drawList, UI::LayoutItem const& item) const {
	GizmoHandle const lit = m_dragEntity.IsValid() ? m_dragHandle : m_hotHandle;
	if (IsAnchorHandle(lit)) {
		// The parent: what the anchors are fractions of.
		ImVec2 points[4];
		glm::vec4 const& p = item.parentRect;
		glm::vec2 const corners[4] = { { p.x, p.y }, { p.z, p.y }, { p.z, p.w }, { p.x, p.w } };
		for (int i = 0; i < 4; ++i) { points[i] = CanvasToScreen(glm::vec2(item.parentToScreen * glm::vec3(corners[i], 1.0f))); }
		drawList->AddPolyline(points, 4, IM_COL32(255, 255, 255, 150), ImDrawFlags_Closed, 1.5f);
	}
	ForEachAnchorMarker(item, [&](GizmoHandle handle, glm::vec2 tip, glm::vec2 a, glm::vec2 b) {
		bool const hot = lit == handle || lit == GizmoHandle::AnchorAll;
		drawList->AddTriangleFilled(ToImVec(tip), ToImVec(a), ToImVec(b), hot ? kGizmoHot : IM_COL32(255, 255, 255, 230));
		drawList->AddTriangle(ToImVec(tip), ToImVec(a), ToImVec(b), IM_COL32(30, 30, 34, 255), 1.0f);
	});
}

void Crucible::UIView::DrawGizmo(ImDrawList* drawList, UI::LayoutItem const& item) const {
	GizmoFrame const f = MakeGizmoFrame(item);
	auto colour = [&](GizmoHandle handle, ImU32 base) {
		bool const lit = m_dragEntity.IsValid() ? m_dragHandle == handle : m_hotHandle == handle;
		return lit ? kGizmoHot : base;
	};
	auto arrow = [&](glm::vec2 dir, ImU32 col) {
		glm::vec2 const end = f.origin + dir * kGizmoLength;
		glm::vec2 const tip = end + dir * 12.0f;
		glm::vec2 const side(-dir.y, dir.x);
		drawList->AddLine(ToImVec(f.origin), ToImVec(end), col, 3.0f);
		drawList->AddTriangleFilled(ToImVec(tip), ToImVec(end + side * 6.0f), ToImVec(end - side * 6.0f), col);
	};
	auto box = [&](glm::vec2 centre, float half, ImU32 col) {
		drawList->AddRectFilled(ImVec2(centre.x - half, centre.y - half), ImVec2(centre.x + half, centre.y + half), col);
	};

	switch (m_gizmoMode) {
		case GizmoMode::Move: {
			arrow(f.x, colour(GizmoHandle::MoveX, kGizmoX));
			arrow(f.yUp, colour(GizmoHandle::MoveY, kGizmoY));
			ImU32 const free = colour(GizmoHandle::MoveFree, kGizmoFree);
			box(f.origin, kFreeHalf, (free & 0x00FFFFFFu) | 0x60000000u);
			drawList->AddRect(ImVec2(f.origin.x - kFreeHalf, f.origin.y - kFreeHalf), ImVec2(f.origin.x + kFreeHalf, f.origin.y + kFreeHalf), free, 0.0f, 0, 1.5f);
			break;
		}
		case GizmoMode::Rotate: {
			ImU32 const ring = colour(GizmoHandle::Rotate, kGizmoFree);
			drawList->AddCircle(ToImVec(f.origin), kRingRadius, ring, 64, ring == kGizmoHot ? 3.0f : 2.0f);
			// Which way the element faces: its own X axis, out to the ring.
			glm::mat2 const linear(item.toScreen);
			glm::vec2 facing = linear * glm::vec2(1.0f, 0.0f);
			if (glm::dot(facing, facing) > 1.0e-12f) {
				facing = glm::normalize(facing);
				drawList->AddLine(ToImVec(f.origin), ToImVec(f.origin + facing * kRingRadius), kGizmoX, 2.0f);
			}
			drawList->AddCircleFilled(ToImVec(f.origin), 3.0f, ring);
			break;
		}
		case GizmoMode::Scale: {
			ImU32 const cx = colour(GizmoHandle::ScaleX, kGizmoX);
			ImU32 const cy = colour(GizmoHandle::ScaleY, kGizmoY);
			drawList->AddLine(ToImVec(f.origin), ToImVec(f.origin + f.x * kGizmoLength), cx, 3.0f);
			drawList->AddLine(ToImVec(f.origin), ToImVec(f.origin + f.yUp * kGizmoLength), cy, 3.0f);
			box(f.origin + f.x * kGizmoLength, kScaleBoxHalf, cx);
			box(f.origin + f.yUp * kGizmoLength, kScaleBoxHalf, cy);
			box(f.origin, kFreeHalf, colour(GizmoHandle::ScaleUniform, kGizmoFree));
			break;
		}
	}
}

bool Crucible::UIView::IsSnapping() const { return g_gridOn != ImGui::GetIO().KeyCtrl && !ImGui::GetIO().KeyAlt; }

// Ctrl asks for the opposite of the Grid button - a free move, or the grid alone - so no guides either way.
bool Crucible::UIView::IsAligning() const { return g_alignOn && !ImGui::GetIO().KeyCtrl && !ImGui::GetIO().KeyAlt; }

glm::vec2 Crucible::UIView::SnapMove(glm::vec2 canvasDelta) {
	m_guides.clear();
	bool const aligning = IsAligning(), snapping = IsSnapping();
	if (!aligning && !snapping) { return canvasDelta; }

	// Edges along the page: turned to an odd angle, an element has none, so it goes by its pivot.
	auto const upright = [](glm::mat3 const& toScreen) {
		glm::vec2 const side = glm::mat2(toScreen) * glm::vec2(1.0f, 0.0f);
		return std::min(std::abs(side.x), std::abs(side.y)) < 1.0e-3f;
	};
	glm::vec4 const box = upright(m_dragStartItem.toScreen) ? m_dragStartItem.Bounds() : glm::vec4(m_dragStartPivot, m_dragStartPivot);

	// What it can line up with: the page, its parent, and the visible elements beside it (not the ones moving with it).
	std::vector<glm::vec4> targets;
	if (aligning) {
		targets.push_back(glm::vec4(glm::vec2(0.0f), GetDesignResolution()));
		if (upright(m_dragStartItem.parentToScreen)) {
			glm::vec4 const& p = m_dragStartItem.parentRect;
			glm::vec2 const a = glm::vec2(m_dragStartItem.parentToScreen * glm::vec3(p.x, p.y, 1.0f));
			glm::vec2 const b = glm::vec2(m_dragStartItem.parentToScreen * glm::vec3(p.z, p.w, 1.0f));
			targets.push_back(glm::vec4(glm::min(a, b), glm::max(a, b)));
		}
		Entity const parent = m_world.GetParent(m_dragEntity);
		for (UI::LayoutItem const& other : m_drawLayout) {
			if (other.part != UI::LayoutItem::Part::Element || !(m_world.GetParent(other.entity) == parent) || !upright(other.toScreen)) { continue; }
			bool const moving = std::any_of(m_dragMovers.begin(), m_dragMovers.end(), [&](DragMover const& mover) { return mover.entity == other.entity; });
			if (!moving) { targets.push_back(other.Bounds()); }
		}
	}

	// Only the axes this drag moves along, so an X drag can't nudge Y.
	bool const moves[2] = { canvasDelta.x != 0.0f, canvasDelta.y != 0.0f };
	auto const along = [](glm::vec4 const& b, int axis, float by) { return UISnapping::Span{ b[axis] + by, b[axis + 2] + by }; };
	for (int axis = 0; axis < 2; ++axis) {
		if (!moves[axis]) { continue; }
		UISnapping::AlignResult best;
		for (glm::vec4 const& target : targets) { UISnapping::AlignTo(along(box, axis, canvasDelta[axis]), along(target, axis, 0.0f), kAlignReach / m_zoom, best); }
		if (best.found) { canvasDelta[axis] += best.nudge; }
		else if (snapping) { canvasDelta[axis] += UISnapping::GridNudge(box[axis] + canvasDelta[axis], static_cast<float>(g_gridStep) * m_dragStartItem.scale); }
	}

	// Everything it is lined up with where it ended up: one guide per line, reaching across all of them.
	for (int axis = 0; axis < 2; ++axis) {
		if (!moves[axis]) { continue; }
		int const across = 1 - axis;
		UISnapping::Span const reach = along(box, across, canvasDelta[across]);
		for (glm::vec4 const& target : targets) {
			UISnapping::ForEachAlignment(along(box, axis, canvasDelta[axis]), along(target, axis, 0.0f), [&](float at) {
				float const from = std::min(reach.lo, target[across]), to = std::max(reach.hi, target[across + 2]);
				for (Guide& guide : m_guides) {
					if (guide.axis == axis && std::abs(guide.at - at) < 0.1f) { guide.from = std::min(guide.from, from); guide.to = std::max(guide.to, to); return; }
				}
				m_guides.push_back({ axis, at, from, to });
			});
		}
	}
	return canvasDelta;
}

void Crucible::UIView::DrawGrid(ImDrawList* drawList) const {
	// Also while Ctrl is snapping a move with the grid off: it shows what the move sticks to.
	bool const moving = m_dragMoved && (m_dragHandle == GizmoHandle::MoveFree || m_dragHandle == GizmoHandle::MoveX || m_dragHandle == GizmoHandle::MoveY);
	if (!g_gridOn && !(moving && IsSnapping())) { return; }

	// Reference pixels of the canvas being worked on (they only differ from the page's when the
	// chosen resolution isn't the canvas's own).
	auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR);
	UI::LayoutItem const* item = inspector ? FindItem(inspector->GetSelectedEntity()) : nullptr;
	if (!item && !m_layout.empty()) { item = &m_layout.front(); }
	float const step = static_cast<float>(g_gridStep) * (item ? item->scale : 1.0f);
	int const skip = UISnapping::GridLineSkip(step * m_zoom, 5.0f);   // zoomed out: fewer lines, same snapping
	if (skip == 0) { return; }
	float const spacing = step * static_cast<float>(skip);

	// Only the part of the page that is on screen.
	glm::vec2 const page = GetDesignResolution();
	glm::vec2 const from = glm::max(ScreenToCanvas(m_imageMin), glm::vec2(0.0f));
	glm::vec2 const to   = glm::min(ScreenToCanvas(ImVec2(m_imageMin.x + m_imageSize.x, m_imageMin.y + m_imageSize.y)), page);
	if (from.x >= to.x || from.y >= to.y) { return; }
	for (int axis = 0; axis < 2; ++axis) {
		int const last = static_cast<int>(std::floor(to[axis] / spacing));
		for (int i = static_cast<int>(std::ceil(from[axis] / spacing)); i <= last; ++i) {
			glm::vec2 a = from, b = to;
			a[axis] = b[axis] = static_cast<float>(i) * spacing;
			drawList->AddLine(CanvasToScreen(a), CanvasToScreen(b), i % 10 == 0 ? IM_COL32(150, 190, 255, 110) : IM_COL32(150, 190, 255, 45));
		}
	}
}

void Crucible::UIView::DrawOverlay(ImDrawList* drawList) {
	DrawGrid(drawList);

	// The page's edge: everything outside it is off-screen in the game.
	ImVec2 const pageMin = CanvasToScreen(glm::vec2(0.0f));
	ImVec2 const pageMax = CanvasToScreen(GetDesignResolution());
	drawList->AddRect(pageMin, pageMax, IM_COL32(255, 255, 255, 110));

	DrawScrollViews(drawList);

	// Selected elements. Editor-only lines, so plain ImGui on top of the image is enough.
	auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR);
	if (!inspector) { return; }
	Entity const active = inspector->GetSelectedEntity();

	// The rest of a multi-selection: a fainter outline, no gizmo (the gizmo on the active one moves them all).
	for (Entity const e : inspector->GetSelection()) {
		if (e == active) { continue; }
		UI::LayoutItem const* other = FindItem(e);
		if (!other) { continue; }
		auto const corners = other->Corners();
		ImVec2 points[4];
		for (int i = 0; i < 4; ++i) { points[i] = CanvasToScreen(corners[i]); }
		drawList->AddPolyline(points, 4, IM_COL32(255, 140, 0, 140), ImDrawFlags_Closed, 1.5f);
	}

	UI::LayoutItem const* item = active.IsValid() ? FindItem(active) : nullptr;
	if (item) {
		// The element's real (possibly turned) outline, then the tool's gizmo on its pivot.
		auto const corners = item->Corners();
		ImVec2 points[4];
		for (int i = 0; i < 4; ++i) { points[i] = CanvasToScreen(corners[i]); }
		drawList->AddPolyline(points, 4, IM_COL32(255, 140, 0, 255), ImDrawFlags_Closed, 2.0f);
		for (Guide const& guide : m_guides) {
			bool const vertical = guide.axis == 0;
			drawList->AddLine(CanvasToScreen(vertical ? glm::vec2(guide.at, guide.from) : glm::vec2(guide.from, guide.at)),
			                  CanvasToScreen(vertical ? glm::vec2(guide.at, guide.to) : glm::vec2(guide.to, guide.at)), kGuide, 1.5f);
		}
		DrawAnchors(drawList, *item);
		DrawGizmo(drawList, *item);
	}
}

void Crucible::UIView::CountCanvases() {
	m_screenCanvases = 0;
	m_worldCanvases = 0;
	m_world.CreateQuery<const UICanvas>().ForEach([&](Entity, const UICanvas& canvas) {
		if (canvas.renderMode == UICanvas::RenderMode::ScreenSpace) { ++m_screenCanvases; }
		else                                                         { ++m_worldCanvases; }
	});
}

void Crucible::UIView::DrawNoCanvasMessage(ImDrawList* drawList, ImVec2 min, ImVec2 max) const {
	// Same wording and layout as the Game view's "No cameras rendering", plus a backdrop: the Game
	// view's message sits on black, this one sits on the checkerboard.
	bool const onlyWorld = m_worldCanvases > 0;
	char const* title = onlyWorld ? "No Screen Space Canvas found" : "No Canvas found";
	char const* hint  = onlyWorld
		? "This tab edits Screen Space canvases. Set a UICanvas's Render Mode to ScreenSpace to edit it here."
		: "Add one with Hierarchy > + > UI > Create Canvas, then put UI elements under it.";

	ImVec2 const titleSize = ImGui::CalcTextSize(title);
	ImVec2 const hintSize  = ImGui::CalcTextSize(hint);
	float const line = ImGui::GetTextLineHeightWithSpacing();
	ImVec2 const centre((min.x + max.x) * 0.5f, (min.y + max.y) * 0.5f);

	float const padding = 12.0f;
	float const width = std::max(titleSize.x, hintSize.x);
	drawList->AddRectFilled(ImVec2(centre.x - width * 0.5f - padding, centre.y - line - padding),
	                        ImVec2(centre.x + width * 0.5f + padding, centre.y + hintSize.y + padding),
	                        IM_COL32(20, 20, 22, 220), 6.0f);
	drawList->AddText(ImVec2(centre.x - titleSize.x * 0.5f, centre.y - line), ImGui::GetColorU32(ImGuiCol_Text), title);
	drawList->AddText(ImVec2(centre.x - hintSize.x * 0.5f, centre.y), ImGui::GetColorU32(ImGuiCol_TextDisabled), hint);
}

// ------------------------------------------------------------------------------------------------ //
//  PREVIEW GEOMETRY
// ------------------------------------------------------------------------------------------------ //

void Crucible::UIView::Quad(glm::vec2 min, glm::vec2 max, uint32_t colour) {
	uint32_t const base = static_cast<uint32_t>(m_vertices.size());
	m_vertices.push_back({ { min.x, min.y }, { 0.0f, 0.0f }, colour });
	m_vertices.push_back({ { max.x, min.y }, { 1.0f, 0.0f }, colour });
	m_vertices.push_back({ { max.x, max.y }, { 1.0f, 1.0f }, colour });
	m_vertices.push_back({ { min.x, max.y }, { 0.0f, 1.0f }, colour });

	uint32_t const first = static_cast<uint32_t>(m_indices.size());
	for (uint32_t i : { 0u, 1u, 2u, 0u, 2u, 3u }) { m_indices.push_back(base + i); }

	// Untextured and unclipped, so every quad joins one draw command.
	if (!m_commands.empty() && m_commands.back().firstIndex + m_commands.back().indexCount == first) {
		m_commands.back().indexCount += 6;
		return;
	}
	m_commands.push_back({ .texture = {}, .mode = UIDrawMode::Image, .firstIndex = first, .indexCount = 6 });
}

void Crucible::UIView::SubmitPreview() {
	m_vertices.clear();
	m_indices.clear();
	m_commands.clear();

	// The page background, in canvas pixels (zoom and pan are applied by the renderer).
	glm::vec2 const page = GetDesignResolution();
	if (m_checkerboard) {
		bool rowDark = false;
		for (float y = 0.0f; y < page.y; y += kCheckerCell, rowDark = !rowDark) {
			bool dark = rowDark;
			for (float x = 0.0f; x < page.x; x += kCheckerCell, dark = !dark) {
				Quad({ x, y }, { std::min(x + kCheckerCell, page.x), std::min(y + kCheckerCell, page.y) }, dark ? kCheckerDark : kCheckerLight);
			}
		}
	}
	else {
		Quad(glm::vec2(0.0f), page, kPageFlat);
	}

	BuildCanvasContent();

	m_renderer.SubmitViewportUI(m_viewport.GetHandle(), UIDrawList{ .vertices = m_vertices, .indices = m_indices, .commands = m_commands });
}

// ------------------------------------------------------------------------------------------------ //
//  THE CANVAS: drawing it, and finding / moving its elements (layout from UI/UISystem.h)
// ------------------------------------------------------------------------------------------------ //

void Crucible::UIView::BuildCanvasContent() {
	// The same layout and drawing UIRenderSystem uses for the Game view, against the design
	// resolution instead of the game screen - which is what keeps this tab and the Game view alike.
	// writeComputed = false: UIRect::computed stays the game screen's numbers.
	// The scroll views being edited show everything on them, so what is scrolled out of view can be
	// seen and moved; DrawScrollViews marks the part the player sees.
	m_editedScrollViews.clear();
	if (auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR)) {
		for (Entity const selected : inspector->GetSelection()) {
			if (!m_world.IsAlive(selected)) { continue; }
			for (Entity e = selected; e.IsValid(); e = m_world.GetParent(e)) {
				if (m_world.HasComponent<UIScrollView>(e) && std::find(m_editedScrollViews.begin(), m_editedScrollViews.end(), e) == m_editedScrollViews.end()) {
					m_editedScrollViews.push_back(e);
				}
			}
		}
	}
	UI::LayoutScreenCanvases(m_world, GetDesignResolution(), m_layout, false, m_editedScrollViews);
	// Scene visibility: this tab is the Scene view of screen-space UI, so elements hidden with the
	// Hierarchy's eye are not drawn here (the Game view, laid out by UIRenderSystem, still shows them).
	m_drawLayout.clear();
	for (UI::LayoutItem const& item : m_layout) {
		if (!IsHiddenHere(item.entity)) { m_drawLayout.push_back(item); }
	}
	UI::AppendDrawList(m_world, m_drawLayout, EditorManager::GetInstance().GetResources(), m_vertices, m_indices, m_commands);
}

bool Crucible::UIView::IsHiddenHere(Entity entity) const {
	// "Show hidden objects" (Scene view > Gizmos) shows them here too.
	return !m_renderer.GetSceneHiddenShown() && SceneVisibility::IsHidden(m_world, entity);
}

void Crucible::UIView::HandleFrameRequest() {
	if (!m_frameRequest.IsValid()) { return; }
	Entity const entity = m_frameRequest;
	m_frameRequest = {};

	// A canvas (or anything not on the page): show the whole page.
	UI::LayoutItem const* item = FindItem(entity);
	if (!item || m_imageSize.x <= 0.0f || m_imageSize.y <= 0.0f) {
		m_fitPending = true;
		FitCanvas();
		return;
	}

	// The element's upright box fills about 40% of the view, centred.
	glm::vec4 const b = item->Bounds();
	glm::vec2 const size(std::max(b.z - b.x, 1.0f), std::max(b.w - b.y, 1.0f));
	glm::vec2 const area(m_imageSize.x, m_imageSize.y);
	m_zoom = std::clamp(std::min(area.x / (size.x * 2.5f), area.y / (size.y * 2.5f)), kMinZoom, kMaxZoom);
	glm::vec2 const centre((b.x + b.z) * 0.5f, (b.y + b.w) * 0.5f);
	m_pan = area * 0.5f - centre * m_zoom;
}

Crucible::Entity Crucible::UIView::PickElement(glm::vec2 canvasPos) const {
	// Topmost element under the point: last drawn = on top, so walk the draw order backwards.
	// Turned elements are tested in their own space. Unlike the game's hit test, raycastTarget is
	// ignored: designers need to select purely decorative images too.
	// An element hidden here is not drawn, so it is clicked through.
	for (auto it = m_layout.rbegin(); it != m_layout.rend(); ++it) {
		if (!IsHiddenHere(it->entity) && it->Contains(canvasPos)) { return it->entity; }
	}
	return kNullEntity;
}

Crucible::UI::LayoutItem const* Crucible::UIView::FindItem(Entity entity) const {
	for (UI::LayoutItem const& item : m_layout) {
		if (item.entity == entity) { return &item; }
	}
	return nullptr;
}
