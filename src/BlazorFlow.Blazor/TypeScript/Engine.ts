import { CanvasRenderer } from "./CanvasRenderer";
import { CoordinateSystem } from "./CoordinateSystem";
import { DomSync } from "./DomSync";
import { buildResolvedEdge, type ResolvedEdge } from "./Renderers/EdgeRenderer";
import { MinimapRenderer } from "./Renderers/MinimapRenderer";
import { SpatialIndex } from "./SpatialIndex";
import type {
  BackgroundOptions,
  ConnectionOptions,
  ConnectionPayload,
  DeleteSelectionPayload,
  DotNetObjectRef,
  EdgeSnapshot,
  EngineOptions,
  GraphBatch,
  MinimapOptions,
  NodeMovedPayload,
  NodeResizedPayload,
  NodeSnapshot,
  Point,
  PortAlignment,
  PortSnapshot,
  PreviewWire,
  Rect,
  SelectionPayload,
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

interface ConnectionCandidate {
  node: NodeSnapshot;
  port: PortSnapshot;
  anchor: Point;
  isValid: boolean;
}

interface ConnectionSession {
  pointerId: number;
  originNode: NodeSnapshot;
  originPort: PortSnapshot;
  originAnchor: Point;
  candidates: ConnectionCandidate[];
  snappedTarget: ConnectionCandidate | null;
  hoveredInvalidTarget: ConnectionCandidate | null;
  cursorWorld: Point;
}

interface MarqueeSession {
  pointerId: number;
  startLocalX: number;
  startLocalY: number;
  currentLocalX: number;
  currentLocalY: number;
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
  private minimap: MinimapRenderer | null = null;
  private containerWidth = 1;
  private containerHeight = 1;

  private readonly nodes = new Map<string, NodeSnapshot>();
  private readonly edges = new Map<string, EdgeSnapshot>();
  private readonly selectedNodeIds = new Set<string>();
  private readonly selectedEdgeIds = new Set<string>();

  private resolvedEdges: ResolvedEdge[] = [];
  private edgesDirty = true;
  private hoveredEdgeId: string | null = null;

  private background: BackgroundOptions;
  private snap: SnapOptions;
  private connectionOptions: ConnectionOptions;

  private rafId: number | null = null;
  private isDirty = true;
  private isDisposed = false;
  private dashOffset = 0;
  private lastAnimTime = 0;
  private hasAnimatedEdges = false;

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

  // Active gesture sessions
  private dragSession: DragSession | null = null;
  private connectionSession: ConnectionSession | null = null;
  private marqueeSession: MarqueeSession | null = null;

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
    this.connectionOptions = { ...options.connection };
    this.renderer = new CanvasRenderer(canvas);

    this.domSync = nodesLayer
      ? new DomSync(nodesLayer, this.handleNodesResized, () => this.coords.viewport.zoom)
      : null;

    this.resizeObserver = new ResizeObserver((entries) => {
      const entry = entries[0];
      if (!entry) return;
      const { width, height } = entry.contentRect;
      this.containerWidth = Math.max(1, width);
      this.containerHeight = Math.max(1, height);
      if (this.renderer.resize(width, height)) {
        this.requestRender();
      }
    });
    this.resizeObserver.observe(this.container);

    const rect = this.container.getBoundingClientRect();
    this.containerWidth = Math.max(1, rect.width);
    this.containerHeight = Math.max(1, rect.height);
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
      this.selectedNodeIds.clear();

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
          this.selectedNodeIds.add(incoming.id);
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

      this.edgesDirty = true;
    }

    if (batch.edges) {
      this.edges.clear();
      this.selectedEdgeIds.clear();
      this.hasAnimatedEdges = false;

      for (const edge of batch.edges) {
        this.edges.set(edge.id, { ...edge });
        if (edge.isSelected) {
          this.selectedEdgeIds.add(edge.id);
        }
        if (edge.animated) {
          this.hasAnimatedEdges = true;
        }
      }

      if (this.hoveredEdgeId && !this.edges.has(this.hoveredEdgeId)) {
        this.hoveredEdgeId = null;
      }

      this.edgesDirty = true;
    }

    this.domSync?.measureAllPorts();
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

  public setConnectionOptions(options: ConnectionOptions): void {
    if (this.isDisposed) return;
    this.connectionOptions = { ...options };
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

  public fitView(padding = 48): Viewport {
    if (this.nodes.size === 0) {
      return this.resetViewport();
    }

    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;

    for (const node of this.nodes.values()) {
      if (node.x < minX) minX = node.x;
      if (node.y < minY) minY = node.y;
      if (node.x + node.width > maxX) maxX = node.x + node.width;
      if (node.y + node.height > maxY) maxY = node.y + node.height;
    }

    const rect = this.container.getBoundingClientRect();
    const availW = Math.max(1, rect.width - padding * 2);
    const availH = Math.max(1, rect.height - padding * 2);
    const boundsW = Math.max(1, maxX - minX);
    const boundsH = Math.max(1, maxY - minY);

    const fitZoom = this.coords.clampZoom(
      Math.min(availW / boundsW, availH / boundsH, 1.35)
    );
    const centerWorldX = (minX + maxX) * 0.5;
    const centerWorldY = (minY + maxY) * 0.5;

    this.coords.viewport = {
      x: Math.round((rect.width * 0.5 - centerWorldX * fitZoom) * 100) / 100,
      y: Math.round((rect.height * 0.5 - centerWorldY * fitZoom) * 100) / 100,
      zoom: Math.round(fitZoom * 1000) / 1000,
    };

    this.syncNodesLayerTransform();
    this.requestRender();
    this.notifyViewportChanged();
    return { ...this.coords.viewport };
  }

  public attachMinimap(canvas: HTMLCanvasElement, options: MinimapOptions): void {
    this.detachMinimap();
    this.minimap = new MinimapRenderer(canvas, options, (worldX, worldY, isFinal) => {
      const zoom = this.coords.viewport.zoom;
      this.coords.viewport.x = this.containerWidth * 0.5 - worldX * zoom;
      this.coords.viewport.y = this.containerHeight * 0.5 - worldY * zoom;
      this.syncNodesLayerTransform();
      this.requestRender();
      if (isFinal) {
        this.notifyViewportChanged();
      }
    });
    this.requestRender();
  }

  public updateMinimapOptions(options: MinimapOptions): void {
    this.minimap?.setOptions(options);
    this.requestRender();
  }

  public detachMinimap(): void {
    if (this.minimap) {
      this.minimap.dispose();
      this.minimap = null;
    }
  }

  public dispose(): void {
    if (this.isDisposed) return;
    this.isDisposed = true;

    this.detachEvents();
    this.detachMinimap();
    this.domSync?.dispose();
    this.resizeObserver.disconnect();
    this.spatialIndex.clear();
    this.nodes.clear();
    this.edges.clear();
    this.selectedNodeIds.clear();
    this.selectedEdgeIds.clear();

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

    // If clicking outside any editable input, explicitly blur the currently focused input
    // so keyboard shortcuts (Ctrl+Z, Ctrl+Y, Delete, Space) work immediately even when
    // preventDefault() is called for pan/drag/connect gestures.
    if (!target?.closest("input, textarea, select, [contenteditable='true']")) {
      const active = document.activeElement as HTMLElement | null;
      if (active?.matches("input, textarea, select, [contenteditable='true']")) {
        active.blur();
      }
    }

    // 1. Check port handle FIRST (even though handles carry .bf-nodrag)
    const portEl = target?.closest<HTMLElement>("[data-bf-port-id]") ?? null;
    if (event.button === 0 && portEl && !this.isSpacePressed) {
      const portId = portEl.dataset.bfPortId;
      const nodeId = portEl.dataset.bfNodeId ?? portEl.closest<HTMLElement>("[data-bf-node-id]")?.dataset.bfNodeId;
      if (portId && nodeId) {
        this.beginConnectionDrag(event, nodeId, portId);
        return;
      }
    }

    // 2. Ignore HUD overlay controls and interactive inputs inside nodes (RT-06)
    if (target?.closest(INTERACTIVE_SELECTOR)) {
      return;
    }

    const isMiddleButton = event.button === 1;
    const isSpacePan = event.button === 0 && this.isSpacePressed;

    if (isMiddleButton || isSpacePan) {
      this.beginPan(event);
      return;
    }

    // 3. Node click / drag
    const nodeEl = target?.closest<HTMLElement>("[data-bf-node-id]") ?? null;
    if (event.button === 0 && nodeEl) {
      const nodeId = nodeEl.dataset.bfNodeId;
      if (nodeId && this.nodes.has(nodeId)) {
        this.beginNodeInteraction(event, nodeId);
      }
      return;
    }

    // 4. Shift + Left Drag on empty canvas -> Marquee box selection
    if (event.button === 0 && event.shiftKey) {
      this.beginMarqueeSelection(event);
      return;
    }

    // 5. Edge click hit-testing on canvas background
    if (event.button === 0) {
      this.ensureResolvedEdges();
      const rect = this.container.getBoundingClientRect();
      const world = this.coords.screenToWorld(event.clientX, event.clientY, rect);
      const hitEdgeId = this.renderer.hitTestEdge(
        this.coords.viewport,
        this.resolvedEdges,
        world.x,
        world.y
      );

      if (hitEdgeId) {
        this.handleEdgeClick(event, hitEdgeId);
        return;
      }

      // 6. Left-click drag on empty background pans the viewport
      this.beginPan(event);
    }
  };

  private beginConnectionDrag(event: PointerEvent, nodeId: string, portId: string): void {
    const originNode = this.nodes.get(nodeId);
    const originPort = originNode?.ports.find((p) => p.id === portId);
    if (!originNode || !originPort) return;

    event.preventDefault();
    event.stopPropagation();

    this.domSync?.measureAllPorts();
    const originAnchor = this.getPortAnchor(originNode, originPort);
    const rect = this.container.getBoundingClientRect();
    const cursorWorld = this.coords.screenToWorld(event.clientX, event.clientY, rect);

    // Precompute forbidden nodes ONCE on pointerdown for zero-latency DAG validation (RT-05)
    const forbiddenNodes = this.connectionOptions.preventCycles
      ? this.computeCycleForbiddenNodes(originNode.id, originPort.type)
      : new Set<string>([originNode.id]);

    const originConnCount = this.countPortConnections(originNode.id, originPort.id, originPort.type);
    const originHasCapacity = originConnCount < originPort.maxConnections;

    const candidates: ConnectionCandidate[] = [];
    for (const node of this.nodes.values()) {
      for (const port of node.ports) {
        if (node.id === originNode.id && port.id === originPort.id) continue;

        const isOppositeType = port.type !== originPort.type;
        const isValid =
          originHasCapacity &&
          isOppositeType &&
          node.id !== originNode.id &&
          !forbiddenNodes.has(node.id) &&
          this.areDataTypesCompatible(originPort.dataType, port.dataType) &&
          this.countPortConnections(node.id, port.id, port.type) < port.maxConnections &&
          !this.edgeAlreadyExists(originNode.id, originPort.id, originPort.type, node.id, port.id);

        const anchor = this.getPortAnchor(node, port);
        candidates.push({ node, port, anchor, isValid });

        if (isValid) {
          this.domSync?.setPortState(port.id, "valid");
        }
      }
    }

    this.domSync?.setPortState(originPort.id, "active");

    this.connectionSession = {
      pointerId: event.pointerId,
      originNode,
      originPort,
      originAnchor,
      candidates,
      snappedTarget: null,
      hoveredInvalidTarget: null,
      cursorWorld,
    };

    this.container.setPointerCapture(event.pointerId);
    this.container.classList.add("bf-connecting");
    this.requestRender();
  }

  private updateConnectionDrag(event: PointerEvent): void {
    const session = this.connectionSession;
    if (!session) return;

    const rect = this.container.getBoundingClientRect();
    const cursorWorld = this.coords.screenToWorld(event.clientX, event.clientY, rect);
    session.cursorWorld = cursorWorld;

    const snapRadiusWorld = 26 / this.coords.viewport.zoom;
    let bestValid: ConnectionCandidate | null = null;
    let bestValidDist = snapRadiusWorld;
    let bestInvalid: ConnectionCandidate | null = null;
    let bestInvalidDist = 18 / this.coords.viewport.zoom;

    for (const candidate of session.candidates) {
      const dist = Math.hypot(
        candidate.anchor.x - cursorWorld.x,
        candidate.anchor.y - cursorWorld.y
      );

      if (candidate.isValid && dist < bestValidDist) {
        bestValid = candidate;
        bestValidDist = dist;
      } else if (!candidate.isValid && candidate.port.type !== session.originPort.type && dist < bestInvalidDist) {
        bestInvalid = candidate;
        bestInvalidDist = dist;
      }
    }

    if (session.snappedTarget && session.snappedTarget !== bestValid) {
      this.domSync?.setPortState(session.snappedTarget.port.id, "valid");
    }
    if (session.hoveredInvalidTarget && session.hoveredInvalidTarget !== bestInvalid) {
      this.domSync?.setPortState(session.hoveredInvalidTarget.port.id, "none");
    }

    session.snappedTarget = bestValid;
    session.hoveredInvalidTarget = bestValid ? null : bestInvalid;

    if (bestValid) {
      this.domSync?.setPortState(bestValid.port.id, "snap");
    } else if (session.hoveredInvalidTarget) {
      this.domSync?.setPortState(session.hoveredInvalidTarget.port.id, "invalid");
    }

    this.requestRender();
  }

  private endConnectionDrag(event: PointerEvent): void {
    const session = this.connectionSession;
    if (!session) return;

    this.connectionSession = null;
    this.container.classList.remove("bf-connecting");
    this.domSync?.clearAllPortStates();

    if (this.container.hasPointerCapture(event.pointerId)) {
      this.container.releasePointerCapture(event.pointerId);
    }

    const chosenTarget = session.snappedTarget ?? session.hoveredInvalidTarget;

    if (chosenTarget && !this.isDisposed) {
      // Normalize direction so Output is always Source and Input is always Target
      const payload: ConnectionPayload =
        session.originPort.type === "Output"
          ? {
              sourceNodeId: session.originNode.id,
              sourcePortId: session.originPort.id,
              targetNodeId: chosenTarget.node.id,
              targetPortId: chosenTarget.port.id,
            }
          : {
              sourceNodeId: chosenTarget.node.id,
              sourcePortId: chosenTarget.port.id,
              targetNodeId: session.originNode.id,
              targetPortId: session.originPort.id,
            };

      void this.dotNetRef.invokeMethodAsync("OnClientEdgeConnected", payload);
    }

    this.requestRender();
  }

  private beginMarqueeSelection(event: PointerEvent): void {
    event.preventDefault();
    const rect = this.container.getBoundingClientRect();
    const localX = event.clientX - rect.left;
    const localY = event.clientY - rect.top;

    this.marqueeSession = {
      pointerId: event.pointerId,
      startLocalX: localX,
      startLocalY: localY,
      currentLocalX: localX,
      currentLocalY: localY,
    };

    this.container.setPointerCapture(event.pointerId);
    this.requestRender();
  }

  private updateMarqueeSelection(event: PointerEvent): void {
    const session = this.marqueeSession;
    if (!session) return;

    const rect = this.container.getBoundingClientRect();
    session.currentLocalX = event.clientX - rect.left;
    session.currentLocalY = event.clientY - rect.top;
    this.requestRender();
  }

  private endMarqueeSelection(event: PointerEvent): void {
    const session = this.marqueeSession;
    if (!session) return;

    this.marqueeSession = null;
    if (this.container.hasPointerCapture(event.pointerId)) {
      this.container.releasePointerCapture(event.pointerId);
    }

    const screenRect = this.getMarqueeScreenRect(session);
    const zoom = this.coords.viewport.zoom;
    const worldRect: Rect = {
      minX: (screenRect.minX - this.coords.viewport.x) / zoom,
      minY: (screenRect.minY - this.coords.viewport.y) / zoom,
      maxX: (screenRect.maxX - this.coords.viewport.x) / zoom,
      maxY: (screenRect.maxY - this.coords.viewport.y) / zoom,
    };

    const hitNodeIds = new Set(this.spatialIndex.queryRect(worldRect));

    for (const prevId of Array.from(this.selectedNodeIds)) {
      if (!hitNodeIds.has(prevId)) {
        this.setNodeSelectionFlag(prevId, false);
      }
    }
    for (const id of hitNodeIds) {
      this.setNodeSelectionFlag(id, true);
    }

    // Select edges whose both endpoints are inside the marquee selection
    for (const edge of this.edges.values()) {
      const selectEdge =
        hitNodeIds.has(edge.sourceNodeId) && hitNodeIds.has(edge.targetNodeId);
      this.setEdgeSelectionFlag(edge.id, selectEdge);
    }

    this.notifySelectionChanged();
    this.requestRender();
  }

  private handleEdgeClick(event: PointerEvent, edgeId: string): void {
    event.preventDefault();
    const isMulti = event.ctrlKey || event.metaKey || event.shiftKey;

    if (isMulti) {
      this.setEdgeSelectionFlag(edgeId, !this.selectedEdgeIds.has(edgeId));
    } else {
      for (const nodeId of Array.from(this.selectedNodeIds)) {
        this.setNodeSelectionFlag(nodeId, false);
      }
      for (const prevEdgeId of Array.from(this.selectedEdgeIds)) {
        if (prevEdgeId !== edgeId) {
          this.setEdgeSelectionFlag(prevEdgeId, false);
        }
      }
      this.setEdgeSelectionFlag(edgeId, true);
    }

    this.notifySelectionChanged();
    this.requestRender();
  }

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
      this.setNodeSelectionFlag(nodeId, !this.selectedNodeIds.has(nodeId));
      selectionChanged = true;
    } else if (!this.selectedNodeIds.has(nodeId)) {
      for (const prevId of Array.from(this.selectedNodeIds)) {
        this.setNodeSelectionFlag(prevId, false);
      }
      for (const prevEdgeId of Array.from(this.selectedEdgeIds)) {
        this.setEdgeSelectionFlag(prevEdgeId, false);
      }
      this.setNodeSelectionFlag(nodeId, true);
      selectionChanged = true;
    }

    if (selectionChanged) {
      this.notifySelectionChanged();
      this.requestRender();
    }

    if (!this.selectedNodeIds.has(nodeId)) {
      return;
    }

    const draggedNodes = new Map<string, DraggedNodeState>();
    for (const id of this.selectedNodeIds) {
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
    if (this.connectionSession && event.pointerId === this.connectionSession.pointerId) {
      this.updateConnectionDrag(event);
      return;
    }

    if (this.marqueeSession && event.pointerId === this.marqueeSession.pointerId) {
      this.updateMarqueeSelection(event);
      return;
    }

    if (this.dragSession && event.pointerId === this.dragSession.pointerId) {
      this.updateNodeDrag(event);
      return;
    }

    if (this.isPanning && event.pointerId === this.panPointerId) {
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
      return;
    }

    // Idle hover hit-testing for edges
    this.updateEdgeHover(event);
  };

  private updateEdgeHover(event: PointerEvent): void {
    const target = event.target as HTMLElement | null;
    if (target?.closest("[data-bf-node-id], .bf-hud-layer")) {
      if (this.hoveredEdgeId !== null) {
        this.hoveredEdgeId = null;
        this.container.classList.remove("bf-edge-hover");
        this.requestRender();
      }
      return;
    }

    if (this.edges.size === 0) return;

    this.ensureResolvedEdges();
    const rect = this.container.getBoundingClientRect();
    const world = this.coords.screenToWorld(event.clientX, event.clientY, rect);
    const hitId = this.renderer.hitTestEdge(
      this.coords.viewport,
      this.resolvedEdges,
      world.x,
      world.y
    );

    if (hitId !== this.hoveredEdgeId) {
      this.hoveredEdgeId = hitId;
      this.container.classList.toggle("bf-edge-hover", hitId !== null);
      this.requestRender();
    }
  }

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
    let anyMoved = false;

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
      anyMoved = true;

      const node = this.nodes.get(item.id);
      if (node) {
        node.x = nextX;
        node.y = nextY;
        this.spatialIndex.upsert(node.id, node.x, node.y, node.width, node.height);
      }

      this.domSync?.setNodePosition(item.id, nextX, nextY);
    }

    if (anyMoved) {
      this.edgesDirty = true;
      this.requestRender();
    }
  }

  private readonly onPointerUp = (event: PointerEvent): void => {
    if (this.connectionSession && event.pointerId === this.connectionSession.pointerId) {
      this.endConnectionDrag(event);
      return;
    }

    if (this.marqueeSession && event.pointerId === this.marqueeSession.pointerId) {
      this.endMarqueeSelection(event);
      return;
    }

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
    } else if (
      (this.selectedNodeIds.size > 0 || this.selectedEdgeIds.size > 0) &&
      event.button === 0
    ) {
      for (const prevId of Array.from(this.selectedNodeIds)) {
        this.setNodeSelectionFlag(prevId, false);
      }
      for (const prevEdgeId of Array.from(this.selectedEdgeIds)) {
        this.setEdgeSelectionFlag(prevEdgeId, false);
      }
      this.notifySelectionChanged();
      this.requestRender();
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
    const active = document.activeElement as HTMLElement | null;
    const isTypingInControl = active?.matches("input, textarea, select, [contenteditable='true']") ?? false;

    if (isTypingInControl) {
      if (event.key === "Escape") {
        active?.blur();
      }
      return;
    }

    if (event.code === "Space") {
      this.isSpacePressed = true;
      this.container.classList.add("bf-space-pan");
      return;
    }

    if (event.key === "Delete" || event.key === "Backspace") {
      if (this.selectedNodeIds.size > 0 || this.selectedEdgeIds.size > 0) {
        event.preventDefault();
        const payload: DeleteSelectionPayload = {
          nodeIds: Array.from(this.selectedNodeIds),
          edgeIds: Array.from(this.selectedEdgeIds),
        };
        void this.dotNetRef.invokeMethodAsync("OnClientDeleteSelection", payload);
      }
      return;
    }

    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "a") {
      event.preventDefault();
      for (const id of this.nodes.keys()) {
        this.setNodeSelectionFlag(id, true);
      }
      for (const id of this.edges.keys()) {
        this.setEdgeSelectionFlag(id, true);
      }
      this.notifySelectionChanged();
      this.requestRender();
      return;
    }

    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "z") {
      event.preventDefault();
      if (event.shiftKey) {
        void this.dotNetRef.invokeMethodAsync("OnClientRedo");
      } else {
        void this.dotNetRef.invokeMethodAsync("OnClientUndo");
      }
      return;
    }

    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "y") {
      event.preventDefault();
      void this.dotNetRef.invokeMethodAsync("OnClientRedo");
    }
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

    this.edgesDirty = true;
    if (changed.length > 0) {
      void this.dotNetRef.invokeMethodAsync("OnClientNodesResized", changed);
      this.requestRender();
    }
  };

  private computeCycleForbiddenNodes(originNodeId: string, originPortType: "Input" | "Output"): Set<string> {
    // If dragging from Output -> Target, any ancestor of originNodeId would create a cycle.
    // If dragging from Input -> Source, any descendant of originNodeId would create a cycle.
    const adjacency = new Map<string, string[]>();

    for (const edge of this.edges.values()) {
      const from = originPortType === "Output" ? edge.targetNodeId : edge.sourceNodeId;
      const to = originPortType === "Output" ? edge.sourceNodeId : edge.targetNodeId;
      let list = adjacency.get(from);
      if (!list) {
        list = [];
        adjacency.set(from, list);
      }
      list.push(to);
    }

    const forbidden = new Set<string>([originNodeId]);
    const queue: string[] = [originNodeId];

    while (queue.length > 0) {
      const current = queue.shift()!;
      const neighbors = adjacency.get(current);
      if (!neighbors) continue;
      for (const next of neighbors) {
        if (!forbidden.has(next)) {
          forbidden.add(next);
          queue.push(next);
        }
      }
    }

    return forbidden;
  }

  private areDataTypesCompatible(a: string, b: string): boolean {
    const la = a.toLowerCase();
    const lb = b.toLowerCase();
    return la === "any" || lb === "any" || la === "*" || lb === "*" || la === lb;
  }

  private countPortConnections(nodeId: string, portId: string, type: "Input" | "Output"): number {
    let count = 0;
    for (const edge of this.edges.values()) {
      if (type === "Output" && edge.sourceNodeId === nodeId && edge.sourcePortId === portId) {
        count++;
      } else if (type === "Input" && edge.targetNodeId === nodeId && edge.targetPortId === portId) {
        count++;
      }
    }
    return count;
  }

  private edgeAlreadyExists(
    originNodeId: string,
    originPortId: string,
    originPortType: "Input" | "Output",
    otherNodeId: string,
    otherPortId: string
  ): boolean {
    const srcNode = originPortType === "Output" ? originNodeId : otherNodeId;
    const srcPort = originPortType === "Output" ? originPortId : otherPortId;
    const tgtNode = originPortType === "Output" ? otherNodeId : originNodeId;
    const tgtPort = originPortType === "Output" ? otherPortId : originPortId;

    for (const edge of this.edges.values()) {
      if (
        edge.sourceNodeId === srcNode &&
        edge.sourcePortId === srcPort &&
        edge.targetNodeId === tgtNode &&
        edge.targetPortId === tgtPort
      ) {
        return true;
      }
    }
    return false;
  }

  private getPortAnchor(node: NodeSnapshot, port: PortSnapshot): Point {
    if (this.domSync) {
      return this.domSync.getPortWorldAnchor(node, port.id, port.alignment);
    }
    return { x: node.x + node.width * 0.5, y: node.y + node.height * 0.5 };
  }

  private ensureResolvedEdges(): void {
    if (!this.edgesDirty) return;
    this.edgesDirty = false;

    const list: ResolvedEdge[] = [];
    for (const edge of this.edges.values()) {
      const srcNode = this.nodes.get(edge.sourceNodeId);
      const tgtNode = this.nodes.get(edge.targetNodeId);
      if (!srcNode || !tgtNode) continue;

      const srcPort = srcNode.ports.find((p) => p.id === edge.sourcePortId);
      const tgtPort = tgtNode.ports.find((p) => p.id === edge.targetPortId);
      const srcAlign: PortAlignment = srcPort?.alignment ?? "Right";
      const tgtAlign: PortAlignment = tgtPort?.alignment ?? "Left";

      const srcAnchor = srcPort
        ? this.getPortAnchor(srcNode, srcPort)
        : this.domSync?.getPortWorldAnchor(srcNode, edge.sourcePortId, srcAlign) ?? {
            x: srcNode.x + srcNode.width,
            y: srcNode.y + srcNode.height * 0.5,
          };

      const tgtAnchor = tgtPort
        ? this.getPortAnchor(tgtNode, tgtPort)
        : this.domSync?.getPortWorldAnchor(tgtNode, edge.targetPortId, tgtAlign) ?? {
            x: tgtNode.x,
            y: tgtNode.y + tgtNode.height * 0.5,
          };

      list.push(
        buildResolvedEdge(
          edge,
          srcAnchor.x,
          srcAnchor.y,
          tgtAnchor.x,
          tgtAnchor.y,
          srcAlign,
          tgtAlign
        )
      );
    }

    this.resolvedEdges = list;
  }

  private buildPreviewWire(): PreviewWire | null {
    const session = this.connectionSession;
    if (!session) return null;

    const targetCandidate = session.snappedTarget ?? session.hoveredInvalidTarget;
    const endPoint = targetCandidate ? targetCandidate.anchor : session.cursorWorld;
    const inferredOpposite = oppositeAlignment(session.originPort.alignment);

    const status: PreviewWire["status"] = session.snappedTarget
      ? "valid"
      : session.hoveredInvalidTarget
      ? "invalid"
      : "neutral";

    if (session.originPort.type === "Output") {
      return {
        srcX: session.originAnchor.x,
        srcY: session.originAnchor.y,
        tgtX: endPoint.x,
        tgtY: endPoint.y,
        srcAlign: session.originPort.alignment,
        tgtAlign: targetCandidate ? targetCandidate.port.alignment : inferredOpposite,
        edgeType: this.connectionOptions.defaultEdgeType,
        status,
      };
    }

    return {
      srcX: endPoint.x,
      srcY: endPoint.y,
      tgtX: session.originAnchor.x,
      tgtY: session.originAnchor.y,
      srcAlign: targetCandidate ? targetCandidate.port.alignment : inferredOpposite,
      tgtAlign: session.originPort.alignment,
      edgeType: this.connectionOptions.defaultEdgeType,
      status,
    };
  }

  private getMarqueeScreenRect(session: MarqueeSession): Rect {
    return {
      minX: Math.min(session.startLocalX, session.currentLocalX),
      minY: Math.min(session.startLocalY, session.currentLocalY),
      maxX: Math.max(session.startLocalX, session.currentLocalX),
      maxY: Math.max(session.startLocalY, session.currentLocalY),
    };
  }

  private setNodeSelectionFlag(nodeId: string, selected: boolean): void {
    if (selected) {
      this.selectedNodeIds.add(nodeId);
    } else {
      this.selectedNodeIds.delete(nodeId);
    }

    const node = this.nodes.get(nodeId);
    if (node) {
      node.isSelected = selected;
    }

    this.domSync?.setNodeSelected(nodeId, selected);
  }

  private setEdgeSelectionFlag(edgeId: string, selected: boolean): void {
    if (selected) {
      this.selectedEdgeIds.add(edgeId);
    } else {
      this.selectedEdgeIds.delete(edgeId);
    }

    const edge = this.edges.get(edgeId);
    if (edge) {
      edge.isSelected = selected;
    }
  }

  private syncNodesLayerTransform(): void {
    if (!this.nodesLayer) return;
    const { x, y, zoom } = this.coords.viewport;
    // Use 2D translate() + scale() without permanent will-change: transform so Chromium
    // re-rasterizes vector text and borders sharply at any zoom level instead of scaling a stale bitmap.
    this.nodesLayer.style.transform = `translate(${x}px, ${y}px) scale(${zoom})`;
  }

  private requestRender(): void {
    this.isDirty = true;
    if (this.rafId !== null || this.isDisposed) {
      return;
    }
    this.lastAnimTime = performance.now();
    this.rafId = requestAnimationFrame(this.renderFrame);
  }

  private readonly renderFrame = (now: number): void => {
    this.rafId = null;
    if (this.isDisposed) return;

    const needsContinuousAnimation =
      this.hasAnimatedEdges || this.connectionSession !== null;

    if (needsContinuousAnimation) {
      const dt = Math.min((now - this.lastAnimTime) / 1000, 0.05);
      this.lastAnimTime = now;
      this.dashOffset = (this.dashOffset + dt * 34) % 1000;
      this.isDirty = true;
    }

    if (this.isDirty) {
      this.isDirty = false;
      this.ensureResolvedEdges();

      const previewWire = this.buildPreviewWire();
      const marqueeRect = this.marqueeSession
        ? this.getMarqueeScreenRect(this.marqueeSession)
        : null;

      this.renderer.render(
        this.coords.viewport,
        this.background,
        this.resolvedEdges,
        this.hoveredEdgeId,
        previewWire,
        marqueeRect,
        this.dashOffset
      );

      this.minimap?.render(
        this.nodes.values(),
        this.coords.viewport,
        this.containerWidth,
        this.containerHeight
      );
    }

    if (needsContinuousAnimation && !this.isDisposed) {
      this.rafId = requestAnimationFrame(this.renderFrame);
    }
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
    const payload: SelectionPayload = {
      nodeIds: Array.from(this.selectedNodeIds),
      edgeIds: Array.from(this.selectedEdgeIds),
    };
    void this.dotNetRef.invokeMethodAsync("OnClientSelectionChanged", payload);
  }
}

function oppositeAlignment(align: PortAlignment): PortAlignment {
  switch (align) {
    case "Left":
      return "Right";
    case "Right":
      return "Left";
    case "Top":
      return "Bottom";
    case "Bottom":
      return "Top";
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

export function setConnectionOptions(engineId: string, options: ConnectionOptions): void {
  engines.get(engineId)?.setConnectionOptions(options);
}

export function zoomBy(engineId: string, factor: number): Viewport | null {
  return engines.get(engineId)?.zoomBy(factor) ?? null;
}

export function resetViewport(engineId: string): Viewport | null {
  return engines.get(engineId)?.resetViewport() ?? null;
}

export function fitView(engineId: string, padding = 48): Viewport | null {
  return engines.get(engineId)?.fitView(padding) ?? null;
}

export function attachMinimap(
  engineId: string,
  canvas: HTMLCanvasElement,
  options: MinimapOptions
): void {
  engines.get(engineId)?.attachMinimap(canvas, options);
}

export function updateMinimapOptions(engineId: string, options: MinimapOptions): void {
  engines.get(engineId)?.updateMinimapOptions(options);
}

export function detachMinimap(engineId: string): void {
  engines.get(engineId)?.detachMinimap();
}

export function disposeEngine(engineId: string): void {
  const existing = engines.get(engineId);
  if (existing) {
    existing.dispose();
    engines.delete(engineId);
  }
}
