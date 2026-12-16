import { CanvasRenderer } from "./CanvasRenderer";
import { CoordinateSystem } from "./CoordinateSystem";
import { DomSync } from "./DomSync";
import { SpatialIndex } from "./SpatialIndex";
import type {
  BackgroundOptions,
  DotNetObjectRef,
  EngineOptions,
  GraphBatch,
  NodeMovedPayload,
  NodeResizedPayload,
  NodeSnapshot,
  SnapOptions,
  Viewport,
} from "./Types";

interface DraggedNodeState {
  id: string;
  startX: number;
  startY: number;
  currentX: number;
  currentY: number;
}

interface DragSession {
  pointerId: number;
  startClientX: number;
  startClientY: number;
  hasMoved: boolean;
  nodes: Map<string, DraggedNodeState>;
}

const INTERACTIVE_SELECTOR =
  ".bf-hud-layer, .bf-nodrag, input, textarea, select, button, a, label, [contenteditable='true']";

class FlowEngine {
  private readonly container: HTMLElement;
  private readonly nodesLayer: HTMLElement | null;
  private readonly dotNetRef: DotNetObjectRef;
  private readonly coords: CoordinateSystem;
  private readonly renderer: CanvasRenderer;
  private readonly spatialIndex = new SpatialIndex(256);
  private readonly domSync: DomSync | null;
  private readonly resizeObserver: ResizeObserver;

  private readonly nodes = new Map<string, NodeSnapshot>();
  private readonly selectedIds = new Set<string>();

  private background: BackgroundOptions;
  private snap: SnapOptions;
  private rafId: number | null = null;
  private isDirty = true;
  private isDisposed = false;

  // Panning state
  private isPanning = false;
  private panPointerId: number | null = null;
  private panStartClientX = 0;
  private panStartClientY = 0;
  private lastPointerX = 0;
  private lastPointerY = 0;
  private panMoved = false;
  private isSpacePressed = false;
  private wheelNotifyTimer: number | null = null;

  // Node dragging state
  private dragSession: DragSession | null = null;

  constructor(
    container: HTMLElement,
    canvas: HTMLCanvasElement,
    nodesLayer: HTMLElement | null,
    dotNetRef: DotNetObjectRef,
    options: EngineOptions
  ) {
    this.container = container;
    this.nodesLayer = nodesLayer;
    this.dotNetRef = dotNetRef;
    this.coords = new CoordinateSystem(
      options.viewport,
      options.minZoom,
      options.maxZoom
    );
    this.background = { ...options.background };
    this.snap = { ...options.snap };
    this.renderer = new CanvasRenderer(canvas);

    this.domSync = nodesLayer
      ? new DomSync(nodesLayer, this.handleNodesResized)
      : null;

    this.resizeObserver = new ResizeObserver((entries) => {
      const entry = entries[0];
      if (!entry) return;
      const { width, height } = entry.contentRect;
      if (this.renderer.resize(width, height)) {
        this.requestRender();
      }
    });
    this.resizeObserver.observe(this.container);

    const rect = this.container.getBoundingClientRect();
    this.renderer.resize(rect.width, rect.height);

    this.attachEvents();
    this.syncNodesLayerTransform();
    this.requestRender();
  }

  public applyBatch(batch: GraphBatch): void {
    if (this.isDisposed) return;

    if (batch.viewport) {
      this.coords.viewport = {
        x: batch.viewport.x,
        y: batch.viewport.y,
        zoom: this.coords.clampZoom(batch.viewport.zoom),
      };
      this.syncNodesLayerTransform();
    }

    if (batch.nodes) {
      this.domSync?.scanMountedNodes();

      const incomingIds = new Set<string>();
      this.selectedIds.clear();

      for (const incoming of batch.nodes) {
        incomingIds.add(incoming.id);
        const existing = this.nodes.get(incoming.id);
        const isActivelyDragged = this.dragSession?.nodes.has(incoming.id) ?? false;

        const nextNode: NodeSnapshot = isActivelyDragged && existing
          ? {
              ...incoming,
              x: existing.x,
              y: existing.y,
              width: existing.width,
              height: existing.height,
            }
          : {
              ...incoming,
              width: existing && existing.width > 0 ? existing.width : incoming.width,
              height: existing && existing.height > 0 ? existing.height : incoming.height,
            };

        this.nodes.set(incoming.id, nextNode);

        if (nextNode.isSelected) {
          this.selectedIds.add(incoming.id);
        }

        if (!isActivelyDragged) {
          this.domSync?.setNodePosition(nextNode.id, nextNode.x, nextNode.y);
        }
        this.domSync?.setNodeSelected(nextNode.id, nextNode.isSelected);
        this.spatialIndex.upsert(
          nextNode.id,
          nextNode.x,
          nextNode.y,
          nextNode.width,
          nextNode.height
        );
      }

      for (const existingId of Array.from(this.nodes.keys())) {
        if (!incomingIds.has(existingId)) {
          this.nodes.delete(existingId);
          this.spatialIndex.remove(existingId);
        }
      }
    }

    this.requestRender();
  }

  public setViewport(viewport: Viewport): void {
    if (this.isDisposed) return;

    this.coords.viewport = {
      x: viewport.x,
      y: viewport.y,
      zoom: this.coords.clampZoom(viewport.zoom),
    };
    this.syncNodesLayerTransform();
    this.requestRender();
  }

  public setBackground(options: BackgroundOptions): void {
    if (this.isDisposed) return;
    this.background = { ...options };
    this.requestRender();
  }

  public setSnap(options: SnapOptions): void {
    if (this.isDisposed) return;
    this.snap = { ...options };
  }

  public zoomBy(factor: number): Viewport {
    const rect = this.container.getBoundingClientRect();
    const centerX = rect.width * 0.5;
    const centerY = rect.height * 0.5;

    if (this.coords.zoomAtLocalPoint(factor, centerX, centerY)) {
      this.syncNodesLayerTransform();
      this.requestRender();
      this.notifyViewportChanged();
    }

    return { ...this.coords.viewport };
  }

  public resetViewport(): Viewport {
    const rect = this.container.getBoundingClientRect();
    this.coords.viewport = {
      x: Math.round(rect.width * 0.5),
      y: Math.round(rect.height * 0.5),
      zoom: 1.0,
    };
    this.syncNodesLayerTransform();
    this.requestRender();
    this.notifyViewportChanged();
    return { ...this.coords.viewport };
  }

  public dispose(): void {
    if (this.isDisposed) return;
    this.isDisposed = true;

    this.detachEvents();
    this.domSync?.dispose();
    this.resizeObserver.disconnect();
    this.spatialIndex.clear();
    this.nodes.clear();
    this.selectedIds.clear();

    if (this.rafId !== null) {
      cancelAnimationFrame(this.rafId);
      this.rafId = null;
    }

    if (this.wheelNotifyTimer !== null) {
      window.clearTimeout(this.wheelNotifyTimer);
      this.wheelNotifyTimer = null;
    }
  }

  private attachEvents(): void {
    this.container.addEventListener("pointerdown", this.onPointerDown);
    this.container.addEventListener("pointermove", this.onPointerMove);
    this.container.addEventListener("pointerup", this.onPointerUp);
    this.container.addEventListener("pointercancel", this.onPointerUp);
    this.container.addEventListener("wheel", this.onWheel, { passive: false });
    window.addEventListener("keydown", this.onKeyDown);
    window.addEventListener("keyup", this.onKeyUp);
  }

  private detachEvents(): void {
    this.container.removeEventListener("pointerdown", this.onPointerDown);
    this.container.removeEventListener("pointermove", this.onPointerMove);
    this.container.removeEventListener("pointerup", this.onPointerUp);
    this.container.removeEventListener("pointercancel", this.onPointerUp);
    this.container.removeEventListener("wheel", this.onWheel);
    window.removeEventListener("keydown", this.onKeyDown);
    window.removeEventListener("keyup", this.onKeyUp);
  }

  private readonly onPointerDown = (event: PointerEvent): void => {
    const target = event.target as HTMLElement | null;

    // Ignore HUD overlay controls and interactive inputs inside nodes (RT-06)
    if (target?.closest(INTERACTIVE_SELECTOR)) {
      return;
    }

    const isMiddleButton = event.button === 1;
    const isSpacePan = event.button === 0 && this.isSpacePressed;

    if (isMiddleButton || isSpacePan) {
      this.beginPan(event);
      return;
    }

    const nodeEl = target?.closest<HTMLElement>("[data-bf-node-id]") ?? null;
    if (event.button === 0 && nodeEl) {
      const nodeId = nodeEl.dataset.bfNodeId;
      if (nodeId && this.nodes.has(nodeId)) {
        this.beginNodeInteraction(event, nodeId);
      }
      return;
    }

    // Left-click drag on empty background pans the viewport
    if (event.button === 0 && !event.shiftKey) {
      this.beginPan(event);
    }
  };

  private beginPan(event: PointerEvent): void {
    event.preventDefault();
    this.isPanning = true;
    this.panPointerId = event.pointerId;
    this.panStartClientX = event.clientX;
    this.panStartClientY = event.clientY;
    this.lastPointerX = event.clientX;
    this.lastPointerY = event.clientY;
    this.panMoved = false;

    this.container.setPointerCapture(event.pointerId);
    this.container.classList.add("bf-panning");
  }

  private beginNodeInteraction(event: PointerEvent, nodeId: string): void {
    event.preventDefault();

    const isMultiModifier = event.ctrlKey || event.metaKey || event.shiftKey;
    let selectionChanged = false;

    if (isMultiModifier) {
      if (this.selectedIds.has(nodeId)) {
        this.setSelectionFlag(nodeId, false);
      } else {
        this.setSelectionFlag(nodeId, true);
      }
      selectionChanged = true;
    } else if (!this.selectedIds.has(nodeId)) {
      for (const prevId of Array.from(this.selectedIds)) {
        this.setSelectionFlag(prevId, false);
      }
      this.setSelectionFlag(nodeId, true);
      selectionChanged = true;
    }

    if (selectionChanged) {
      this.notifySelectionChanged();
    }

    // Only start dragging if the clicked node is part of the active selection
    if (!this.selectedIds.has(nodeId)) {
      return;
    }

    const draggedNodes = new Map<string, DraggedNodeState>();
    for (const id of this.selectedIds) {
      const node = this.nodes.get(id);
      if (!node) continue;
      draggedNodes.set(id, {
        id,
        startX: node.x,
        startY: node.y,
        currentX: node.x,
        currentY: node.y,
      });
    }

    this.dragSession = {
      pointerId: event.pointerId,
      startClientX: event.clientX,
      startClientY: event.clientY,
      hasMoved: false,
      nodes: draggedNodes,
    };

    this.container.setPointerCapture(event.pointerId);
  }

  private readonly onPointerMove = (event: PointerEvent): void => {
    if (this.dragSession && event.pointerId === this.dragSession.pointerId) {
      this.updateNodeDrag(event);
      return;
    }

    if (!this.isPanning || event.pointerId !== this.panPointerId) {
      return;
    }

    const dx = event.clientX - this.lastPointerX;
    const dy = event.clientY - this.lastPointerY;
    this.lastPointerX = event.clientX;
    this.lastPointerY = event.clientY;

    if (
      !this.panMoved &&
      (Math.abs(event.clientX - this.panStartClientX) > 3 ||
        Math.abs(event.clientY - this.panStartClientY) > 3)
    ) {
      this.panMoved = true;
    }

    if (dx !== 0 || dy !== 0) {
      this.coords.panBy(dx, dy);
      this.syncNodesLayerTransform();
      this.requestRender();
    }
  };

  private updateNodeDrag(event: PointerEvent): void {
    const session = this.dragSession;
    if (!session) return;

    const screenDx = event.clientX - session.startClientX;
    const screenDy = event.clientY - session.startClientY;

    if (!session.hasMoved) {
      if (Math.abs(screenDx) < 2 && Math.abs(screenDy) < 2) {
        return;
      }
      session.hasMoved = true;
      for (const id of session.nodes.keys()) {
        this.domSync?.setNodeDragging(id, true);
      }
    }

    const zoom = this.coords.viewport.zoom;
    const worldDx = screenDx / zoom;
    const worldDy = screenDy / zoom;
    const snapEnabled = this.snap.enabled && this.snap.gridSize > 0;
    const gridSize = this.snap.gridSize;

    for (const item of session.nodes.values()) {
      const rawX = item.startX + worldDx;
      const rawY = item.startY + worldDy;

      const nextX = snapEnabled
        ? Math.round(rawX / gridSize) * gridSize
        : Math.round(rawX * 100) / 100;
      const nextY = snapEnabled
        ? Math.round(rawY / gridSize) * gridSize
        : Math.round(rawY * 100) / 100;

      if (nextX === item.currentX && nextY === item.currentY) {
        continue;
      }

      item.currentX = nextX;
      item.currentY = nextY;

      const node = this.nodes.get(item.id);
      if (node) {
        node.x = nextX;
        node.y = nextY;
        this.spatialIndex.upsert(node.id, node.x, node.y, node.width, node.height);
      }

      this.domSync?.setNodePosition(item.id, nextX, nextY);
    }

    this.requestRender();
  }

  private readonly onPointerUp = (event: PointerEvent): void => {
    if (this.dragSession && event.pointerId === this.dragSession.pointerId) {
      this.endNodeDrag(event);
      return;
    }

    if (!this.isPanning || event.pointerId !== this.panPointerId) {
      return;
    }

    this.isPanning = false;
    this.panPointerId = null;
    this.container.classList.remove("bf-panning");

    if (this.container.hasPointerCapture(event.pointerId)) {
      this.container.releasePointerCapture(event.pointerId);
    }

    if (this.panMoved) {
      this.notifyViewportChanged();
    } else if (this.selectedIds.size > 0 && event.button === 0) {
      // Plain click on empty background clears node selection
      for (const prevId of Array.from(this.selectedIds)) {
        this.setSelectionFlag(prevId, false);
      }
      this.notifySelectionChanged();
    }
  };

  private endNodeDrag(event: PointerEvent): void {
    const session = this.dragSession;
    if (!session) return;

    this.dragSession = null;

    if (this.container.hasPointerCapture(event.pointerId)) {
      this.container.releasePointerCapture(event.pointerId);
    }

    const movedPayload: NodeMovedPayload[] = [];

    for (const item of session.nodes.values()) {
      this.domSync?.setNodeDragging(item.id, false);
      if (item.currentX !== item.startX || item.currentY !== item.startY) {
        movedPayload.push({
          id: item.id,
          newX: Math.round(item.currentX * 100) / 100,
          newY: Math.round(item.currentY * 100) / 100,
        });
      }
    }

    if (movedPayload.length > 0 && !this.isDisposed) {
      void this.dotNetRef.invokeMethodAsync("OnClientNodesMoved", movedPayload);
    }
  }

  private readonly onWheel = (event: WheelEvent): void => {
    const target = event.target as HTMLElement | null;
    if (target?.closest(".bf-nowheel, .bf-hud-layer")) {
      return;
    }

    event.preventDefault();
    const rect = this.container.getBoundingClientRect();
    if (this.coords.zoomFromWheel(event, rect)) {
      this.syncNodesLayerTransform();
      this.requestRender();
      this.scheduleWheelViewportNotify();
    }
  };

  private readonly onKeyDown = (event: KeyboardEvent): void => {
    if (event.code !== "Space") return;
    const active = document.activeElement as HTMLElement | null;
    if (active?.matches("input, textarea, select, [contenteditable='true']")) {
      return;
    }
    this.isSpacePressed = true;
    this.container.classList.add("bf-space-pan");
  };

  private readonly onKeyUp = (event: KeyboardEvent): void => {
    if (event.code !== "Space") return;
    this.isSpacePressed = false;
    this.container.classList.remove("bf-space-pan");
  };

  private readonly handleNodesResized = (updates: NodeResizedPayload[]): void => {
    if (this.isDisposed || updates.length === 0) return;

    const changed: NodeResizedPayload[] = [];
    for (const update of updates) {
      const node = this.nodes.get(update.id);
      if (node) {
        if (
          Math.abs(node.width - update.width) > 0.5 ||
          Math.abs(node.height - update.height) > 0.5
        ) {
          node.width = update.width;
          node.height = update.height;
          this.spatialIndex.upsert(node.id, node.x, node.y, node.width, node.height);
          changed.push(update);
        }
      } else {
        changed.push(update);
      }
    }

    if (changed.length > 0) {
      void this.dotNetRef.invokeMethodAsync("OnClientNodesResized", changed);
      this.requestRender();
    }
  };

  private setSelectionFlag(nodeId: string, selected: boolean): void {
    if (selected) {
      this.selectedIds.add(nodeId);
    } else {
      this.selectedIds.delete(nodeId);
    }

    const node = this.nodes.get(nodeId);
    if (node) {
      node.isSelected = selected;
    }

    this.domSync?.setNodeSelected(nodeId, selected);
  }

  private syncNodesLayerTransform(): void {
    if (!this.nodesLayer) return;
    const { x, y, zoom } = this.coords.viewport;
    this.nodesLayer.style.transform = `translate3d(${x}px, ${y}px, 0) scale(${zoom})`;
  }

  private requestRender(): void {
    this.isDirty = true;
    if (this.rafId !== null || this.isDisposed) {
      return;
    }
    this.rafId = requestAnimationFrame(this.renderFrame);
  }

  private readonly renderFrame = (): void => {
    this.rafId = null;
    if (this.isDisposed || !this.isDirty) {
      return;
    }
    this.isDirty = false;
    this.renderer.render(this.coords.viewport, this.background);
  };

  private scheduleWheelViewportNotify(): void {
    if (this.wheelNotifyTimer !== null) {
      window.clearTimeout(this.wheelNotifyTimer);
    }
    this.wheelNotifyTimer = window.setTimeout(() => {
      this.wheelNotifyTimer = null;
      this.notifyViewportChanged();
    }, 120);
  }

  private notifyViewportChanged(): void {
    if (this.isDisposed) return;
    const { x, y, zoom } = this.coords.viewport;
    void this.dotNetRef.invokeMethodAsync("OnClientViewportChanged", {
      x: Math.round(x * 100) / 100,
      y: Math.round(y * 100) / 100,
      zoom: Math.round(zoom * 1000) / 1000,
    });
  }

  private notifySelectionChanged(): void {
    if (this.isDisposed) return;
    void this.dotNetRef.invokeMethodAsync(
      "OnClientSelectionChanged",
      Array.from(this.selectedIds)
    );
  }
}

const engines = new Map<string, FlowEngine>();

export function createEngine(
  engineId: string,
  container: HTMLElement,
  canvas: HTMLCanvasElement,
  nodesLayer: HTMLElement | null,
  dotNetRef: DotNetObjectRef,
  options: EngineOptions
): void {
  disposeEngine(engineId);
  const engine = new FlowEngine(container, canvas, nodesLayer, dotNetRef, options);
  engines.set(engineId, engine);
}

export function applyBatch(engineId: string, batch: GraphBatch): void {
  engines.get(engineId)?.applyBatch(batch);
}

export function setViewport(engineId: string, viewport: Viewport): void {
  engines.get(engineId)?.setViewport(viewport);
}

export function setBackground(engineId: string, options: BackgroundOptions): void {
  engines.get(engineId)?.setBackground(options);
}

export function setSnap(engineId: string, options: SnapOptions): void {
  engines.get(engineId)?.setSnap(options);
}

export function zoomBy(engineId: string, factor: number): Viewport | null {
  return engines.get(engineId)?.zoomBy(factor) ?? null;
}

export function resetViewport(engineId: string): Viewport | null {
  return engines.get(engineId)?.resetViewport() ?? null;
}

export function disposeEngine(engineId: string): void {
  const existing = engines.get(engineId);
  if (existing) {
    existing.dispose();
    engines.delete(engineId);
  }
}
