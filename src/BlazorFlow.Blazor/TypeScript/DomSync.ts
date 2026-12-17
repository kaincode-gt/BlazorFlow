import type { NodeResizedPayload, NodeSnapshot, Point, PortAlignment } from "./Types";

export type NodesResizedHandler = (updates: NodeResizedPayload[]) => void;
export type NodesMountedHandler = (mountedIds: string[]) => void;
export type PortsUpdatedHandler = (nodeIds: string[]) => void;
export type PortVisualState = "none" | "active" | "valid" | "invalid" | "snap";

interface PortOffset {
  offsetX: number;
  offsetY: number;
  alignment: PortAlignment;
}

/**
 * Synchronizes mounted Razor node DOM elements and their FlowHandle ports inside .bf-nodes-layer.
 * - Uses CSS custom properties (--bf-x, --bf-y) to prevent RenderTree transform flicker (RT-01).
 * - Uses ResizeObserver + coalesced MutationObserver to track dynamic node sizes and port anchors (RT-03).
 * - Preserves measured port offsets and node sizes across virtualized unmount/remount cycles (RT-02).
 */
export class DomSync {
  private readonly nodesLayer: HTMLElement;
  private readonly onNodesResized: NodesResizedHandler;
  private readonly getZoom: () => number;
  private readonly onNodesMounted?: NodesMountedHandler;
  private readonly onPortsUpdated?: PortsUpdatedHandler;

  private readonly elements = new Map<string, HTMLElement>();
  private readonly elementToId = new WeakMap<Element, string>();
  private readonly portElements = new Map<string, HTMLElement>();
  private readonly portOffsets = new Map<string, PortOffset>();
  private readonly portIdsByNode = new Map<string, Set<string>>();
  private readonly lastSizes = new Map<string, { width: number; height: number }>();
  private readonly pendingResizes = new Map<string, { width: number; height: number }>();

  private readonly resizeObserver: ResizeObserver;
  private readonly mutationObserver: MutationObserver;
  private readonly pendingPortScanIds = new Set<string>();
  private pendingFullScan = false;
  private microtaskScheduled = false;
  private flushRafId: number | null = null;
  private isDisposed = false;

  constructor(
    nodesLayer: HTMLElement,
    onNodesResized: NodesResizedHandler,
    getZoom: () => number,
    onNodesMounted?: NodesMountedHandler,
    onPortsUpdated?: PortsUpdatedHandler
  ) {
    this.nodesLayer = nodesLayer;
    this.onNodesResized = onNodesResized;
    this.getZoom = getZoom;
    this.onNodesMounted = onNodesMounted;
    this.onPortsUpdated = onPortsUpdated;

    this.resizeObserver = new ResizeObserver((entries) => {
      if (this.isDisposed) return;

      const updatedPortNodes: string[] = [];
      for (const entry of entries) {
        const id = this.elementToId.get(entry.target);
        if (!id) continue;
        const el = entry.target as HTMLElement;
        this.recordElementSize(id, el);
        if (this.measurePortsForNode(id, el)) {
          updatedPortNodes.push(id);
        }
      }

      if (updatedPortNodes.length > 0) {
        this.onPortsUpdated?.(updatedPortNodes);
      }

      this.scheduleResizeFlush();
    });

    this.mutationObserver = new MutationObserver((records) => {
      if (this.isDisposed) return;

      for (const record of records) {
        if (record.target === this.nodesLayer) {
          this.pendingFullScan = true;
          continue;
        }

        // Ignore text-only edits inside nodes; only re-measure ports if elements were added/removed
        let hasElementChange = false;
        for (const node of record.addedNodes) {
          if (node.nodeType === Node.ELEMENT_NODE) {
            hasElementChange = true;
            break;
          }
        }
        if (!hasElementChange) {
          for (const node of record.removedNodes) {
            if (node.nodeType === Node.ELEMENT_NODE) {
              hasElementChange = true;
              break;
            }
          }
        }

        if (hasElementChange && record.target instanceof Element) {
          const nodeEl = record.target.closest<HTMLElement>("[data-bf-node-id]");
          const nodeId = nodeEl?.dataset.bfNodeId;
          if (nodeId) {
            this.pendingPortScanIds.add(nodeId);
          }
        }
      }

      if (this.pendingFullScan || this.pendingPortScanIds.size > 0) {
        this.scheduleMutationFlush();
      }
    });

    this.mutationObserver.observe(this.nodesLayer, { childList: true, subtree: true });
    this.scanMountedNodes();
  }

  public scanMountedNodes(): void {
    if (this.isDisposed) return;

    const foundIds = new Set<string>();
    const newlyMountedIds: string[] = [];
    const nodeElements = this.nodesLayer.querySelectorAll<HTMLElement>(":scope > [data-bf-node-id]");

    // Pass 1: Register mounted elements and perform DOM writes before reading layout metrics
    for (const el of nodeElements) {
      const id = el.dataset.bfNodeId;
      if (!id) continue;

      foundIds.add(id);

      const previous = this.elements.get(id);
      if (previous !== el) {
        if (previous) {
          this.resizeObserver.unobserve(previous);
        }

        this.elements.set(id, el);
        this.elementToId.set(el, id);
        this.applyInitialPositionFromDataset(el);
        this.resizeObserver.observe(el);
        newlyMountedIds.push(id);
      }
    }

    // Detach unmounted DOM elements while keeping cached port offsets & lastSizes for virtualized offscreen nodes
    for (const [id, el] of this.elements.entries()) {
      if (!foundIds.has(id)) {
        this.resizeObserver.unobserve(el);
        this.elements.delete(id);
        this.pendingResizes.delete(id);
        this.detachPortElementsForNode(id);
      }
    }

    // Let Engine sync authoritative TS coordinates/selection onto newly mounted elements before layout reads
    if (newlyMountedIds.length > 0) {
      this.onNodesMounted?.(newlyMountedIds);
    }

    // Pass 2: Read dimensions and port offsets only for newly mounted or explicitly invalidated nodes
    const nodesToMeasure = new Set<string>(newlyMountedIds);
    for (const id of this.pendingPortScanIds) {
      if (this.elements.has(id)) {
        nodesToMeasure.add(id);
      }
    }
    this.pendingPortScanIds.clear();

    const updatedPortNodes: string[] = [];
    for (const id of nodesToMeasure) {
      const el = this.elements.get(id);
      if (!el) continue;
      this.recordElementSize(id, el);
      if (this.measurePortsForNode(id, el)) {
        updatedPortNodes.push(id);
      }
    }

    if (updatedPortNodes.length > 0) {
      this.onPortsUpdated?.(updatedPortNodes);
    }

    if (this.pendingResizes.size > 0) {
      this.scheduleResizeFlush();
    }
  }

  public measureAllPorts(): void {
    const updatedPortNodes: string[] = [];
    for (const [id, el] of this.elements.entries()) {
      if (this.measurePortsForNode(id, el)) {
        updatedPortNodes.push(id);
      }
    }
    if (updatedPortNodes.length > 0) {
      this.onPortsUpdated?.(updatedPortNodes);
    }
  }

  /**
   * Permanently removes cached size and port offset data for a node deleted from the graph.
   */
  public purgeNodeCache(nodeId: string): void {
    const el = this.elements.get(nodeId);
    if (el) {
      this.resizeObserver.unobserve(el);
      this.elements.delete(nodeId);
    }
    this.lastSizes.delete(nodeId);
    this.pendingResizes.delete(nodeId);
    this.pendingPortScanIds.delete(nodeId);

    const portIds = this.portIdsByNode.get(nodeId);
    if (portIds) {
      for (const portId of portIds) {
        this.portElements.delete(portId);
        this.portOffsets.delete(portId);
      }
      this.portIdsByNode.delete(nodeId);
    }
  }

  /**
   * Returns the node ID containing the currently focused editable control, if any.
   * Used by virtualization so an actively edited node is never unmounted mid-keystroke.
   */
  public getFocusedNodeId(): string | null {
    const active = document.activeElement;
    if (!active || !this.nodesLayer.contains(active)) {
      return null;
    }
    const nodeEl = active.closest<HTMLElement>("[data-bf-node-id]");
    return nodeEl?.dataset.bfNodeId ?? null;
  }

  public getElement(id: string): HTMLElement | undefined {
    return this.elements.get(id);
  }

  public setNodePosition(id: string, x: number, y: number): void {
    const el = this.elements.get(id);
    if (!el) return;
    el.style.setProperty("--bf-x", `${x}px`);
    el.style.setProperty("--bf-y", `${y}px`);
  }

  public setNodeDragging(id: string, isDragging: boolean): void {
    const el = this.elements.get(id);
    if (!el) return;
    el.classList.toggle("bf-node-dragging", isDragging);
    if (isDragging) {
      el.dataset.bfDragging = "true";
    } else {
      delete el.dataset.bfDragging;
    }
  }

  public setNodeSelected(id: string, isSelected: boolean): void {
    const el = this.elements.get(id);
    if (!el) return;
    el.classList.toggle("bf-node-selected", isSelected);
  }

  public getPortWorldAnchor(
    node: NodeSnapshot,
    portId: string,
    fallbackAlignment: PortAlignment = "Right"
  ): Point {
    const measured = this.portOffsets.get(portId);
    if (measured) {
      return {
        x: node.x + measured.offsetX,
        y: node.y + measured.offsetY,
      };
    }

    // Fallback to edge midpoint if FlowHandle has not been measured in DOM yet
    switch (fallbackAlignment) {
      case "Left":
        return { x: node.x, y: node.y + node.height * 0.5 };
      case "Right":
        return { x: node.x + node.width, y: node.y + node.height * 0.5 };
      case "Top":
        return { x: node.x + node.width * 0.5, y: node.y };
      case "Bottom":
        return { x: node.x + node.width * 0.5, y: node.y + node.height };
    }
  }

  public setPortState(portId: string, state: PortVisualState): void {
    const el = this.portElements.get(portId);
    if (!el) return;
    el.classList.toggle("bf-port-active", state === "active");
    el.classList.toggle("bf-port-valid", state === "valid");
    el.classList.toggle("bf-port-invalid", state === "invalid");
    el.classList.toggle("bf-port-snap", state === "snap");
  }

  public clearAllPortStates(): void {
    for (const el of this.portElements.values()) {
      el.classList.remove("bf-port-active", "bf-port-valid", "bf-port-invalid", "bf-port-snap");
    }
  }

  public dispose(): void {
    if (this.isDisposed) return;
    this.isDisposed = true;

    this.mutationObserver.disconnect();
    this.resizeObserver.disconnect();
    this.elements.clear();
    this.portElements.clear();
    this.portOffsets.clear();
    this.portIdsByNode.clear();
    this.lastSizes.clear();
    this.pendingResizes.clear();
    this.pendingPortScanIds.clear();

    if (this.flushRafId !== null) {
      cancelAnimationFrame(this.flushRafId);
      this.flushRafId = null;
    }
  }

  private scheduleMutationFlush(): void {
    if (this.microtaskScheduled || this.isDisposed) return;
    this.microtaskScheduled = true;

    queueMicrotask(() => {
      this.microtaskScheduled = false;
      if (this.isDisposed) return;

      if (this.pendingFullScan) {
        this.pendingFullScan = false;
        this.scanMountedNodes();
        return;
      }

      if (this.pendingPortScanIds.size > 0) {
        const ids = Array.from(this.pendingPortScanIds);
        this.pendingPortScanIds.clear();
        const updated: string[] = [];

        for (const id of ids) {
          const el = this.elements.get(id);
          if (!el) continue;
          this.recordElementSize(id, el);
          if (this.measurePortsForNode(id, el)) {
            updated.push(id);
          }
        }

        if (updated.length > 0) {
          this.onPortsUpdated?.(updated);
        }

        if (this.pendingResizes.size > 0) {
          this.scheduleResizeFlush();
        }
      }
    });
  }

  private measurePortsForNode(nodeId: string, nodeEl: HTMLElement): boolean {
    const handles = nodeEl.querySelectorAll<HTMLElement>("[data-bf-port-id]");
    if (handles.length === 0) return false;

    const zoom = Math.max(this.getZoom(), 0.01);
    const nodeRect = nodeEl.getBoundingClientRect();
    if (nodeRect.width === 0 && nodeRect.height === 0) return false;

    let nodePortSet = this.portIdsByNode.get(nodeId);
    if (!nodePortSet) {
      nodePortSet = new Set<string>();
      this.portIdsByNode.set(nodeId, nodePortSet);
    }

    let anyChanged = false;
    const handlesToTag: HTMLElement[] = [];

    for (const handle of handles) {
      const portId = handle.dataset.bfPortId;
      if (!portId) continue;

      this.portElements.set(portId, handle);
      nodePortSet.add(portId);
      if (handle.dataset.bfNodeId !== nodeId) {
        handlesToTag.push(handle);
      }

      const portRect = handle.getBoundingClientRect();
      if (portRect.width === 0 && portRect.height === 0) continue;

      const offsetX = (portRect.left + portRect.width * 0.5 - nodeRect.left) / zoom;
      const offsetY = (portRect.top + portRect.height * 0.5 - nodeRect.top) / zoom;
      const alignment = (handle.dataset.bfPortAlign as PortAlignment | undefined) ?? "Right";

      const prev = this.portOffsets.get(portId);
      if (
        !prev ||
        Math.abs(prev.offsetX - offsetX) > 0.25 ||
        Math.abs(prev.offsetY - offsetY) > 0.25 ||
        prev.alignment !== alignment
      ) {
        this.portOffsets.set(portId, { offsetX, offsetY, alignment });
        anyChanged = true;
      }
    }

    // Perform dataset writes AFTER reading all bounding rects to avoid layout thrashing
    for (const handle of handlesToTag) {
      handle.dataset.bfNodeId = nodeId;
    }

    return anyChanged;
  }

  private detachPortElementsForNode(nodeId: string): void {
    const portIds = this.portIdsByNode.get(nodeId);
    if (!portIds) return;
    for (const portId of portIds) {
      this.portElements.delete(portId);
    }
  }

  private applyInitialPositionFromDataset(el: HTMLElement): void {
    if (!el.style.getPropertyValue("--bf-x") && el.dataset.bfX !== undefined) {
      el.style.setProperty("--bf-x", `${el.dataset.bfX}px`);
    }
    if (!el.style.getPropertyValue("--bf-y") && el.dataset.bfY !== undefined) {
      el.style.setProperty("--bf-y", `${el.dataset.bfY}px`);
    }
  }

  private recordElementSize(id: string, el: HTMLElement): void {
    // offsetWidth / offsetHeight report unscaled world dimensions independent of CSS scale(zoom)
    const width = Math.round(el.offsetWidth);
    const height = Math.round(el.offsetHeight);
    if (width <= 0 || height <= 0) return;

    const prev = this.lastSizes.get(id);
    if (prev && Math.abs(prev.width - width) < 1 && Math.abs(prev.height - height) < 1) {
      return;
    }

    this.lastSizes.set(id, { width, height });
    this.pendingResizes.set(id, { width, height });
  }

  private scheduleResizeFlush(): void {
    if (this.flushRafId !== null || this.isDisposed) return;
    this.flushRafId = requestAnimationFrame(() => {
      this.flushRafId = null;
      if (this.isDisposed || this.pendingResizes.size === 0) return;

      const updates: NodeResizedPayload[] = [];
      for (const [id, size] of this.pendingResizes.entries()) {
        updates.push({ id, width: size.width, height: size.height });
      }
      this.pendingResizes.clear();
      this.onNodesResized(updates);
    });
  }
}
