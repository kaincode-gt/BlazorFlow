import type { NodeResizedPayload, NodeSnapshot, Point, PortAlignment } from "./Types";

export type NodesResizedHandler = (updates: NodeResizedPayload[]) => void;
export type PortVisualState = "none" | "active" | "valid" | "invalid" | "snap";

interface PortOffset {
  offsetX: number;
  offsetY: number;
  alignment: PortAlignment;
}

/**
 * Synchronizes mounted Razor node DOM elements and their FlowHandle ports inside .bf-nodes-layer.
 * - Uses CSS custom properties (--bf-x, --bf-y) to prevent RenderTree transform flicker (RT-01).
 * - Uses ResizeObserver + MutationObserver to track dynamic node sizes and port anchors (RT-03).
 */
export class DomSync {
  private readonly nodesLayer: HTMLElement;
  private readonly onNodesResized: NodesResizedHandler;
  private readonly getZoom: () => number;

  private readonly elements = new Map<string, HTMLElement>();
  private readonly elementToId = new WeakMap<Element, string>();
  private readonly portElements = new Map<string, HTMLElement>();
  private readonly portOffsets = new Map<string, PortOffset>();
  private readonly lastSizes = new Map<string, { width: number; height: number }>();
  private readonly pendingResizes = new Map<string, { width: number; height: number }>();

  private readonly resizeObserver: ResizeObserver;
  private readonly mutationObserver: MutationObserver;
  private flushRafId: number | null = null;
  private isDisposed = false;

  constructor(
    nodesLayer: HTMLElement,
    onNodesResized: NodesResizedHandler,
    getZoom: () => number
  ) {
    this.nodesLayer = nodesLayer;
    this.onNodesResized = onNodesResized;
    this.getZoom = getZoom;

    this.resizeObserver = new ResizeObserver((entries) => {
      if (this.isDisposed) return;

      for (const entry of entries) {
        const id = this.elementToId.get(entry.target);
        if (!id) continue;
        const el = entry.target as HTMLElement;
        this.recordElementSize(id, el);
        this.measurePortsForNode(id, el);
      }

      this.scheduleResizeFlush();
    });

    this.mutationObserver = new MutationObserver(() => {
      if (this.isDisposed) return;
      this.scanMountedNodes();
    });

    this.mutationObserver.observe(this.nodesLayer, { childList: true, subtree: true });
    this.scanMountedNodes();
  }

  public scanMountedNodes(): void {
    const foundIds = new Set<string>();
    const nodeElements = this.nodesLayer.querySelectorAll<HTMLElement>(":scope > [data-bf-node-id]");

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
        this.recordElementSize(id, el);
      }

      this.measurePortsForNode(id, el);
    }

    for (const [id, el] of this.elements.entries()) {
      if (!foundIds.has(id)) {
        this.resizeObserver.unobserve(el);
        this.elements.delete(id);
        this.lastSizes.delete(id);
        this.pendingResizes.delete(id);
        this.clearPortsForNode(id);
      }
    }

    if (this.pendingResizes.size > 0) {
      this.scheduleResizeFlush();
    }
  }

  public measureAllPorts(): void {
    for (const [id, el] of this.elements.entries()) {
      this.measurePortsForNode(id, el);
    }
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
    this.lastSizes.clear();
    this.pendingResizes.clear();

    if (this.flushRafId !== null) {
      cancelAnimationFrame(this.flushRafId);
      this.flushRafId = null;
    }
  }

  private measurePortsForNode(nodeId: string, nodeEl: HTMLElement): void {
    const handles = nodeEl.querySelectorAll<HTMLElement>("[data-bf-port-id]");
    if (handles.length === 0) return;

    const zoom = Math.max(this.getZoom(), 0.01);
    const nodeRect = nodeEl.getBoundingClientRect();

    for (const handle of handles) {
      const portId = handle.dataset.bfPortId;
      if (!portId) continue;

      this.portElements.set(portId, handle);
      const portRect = handle.getBoundingClientRect();

      if (portRect.width === 0 && portRect.height === 0) continue;

      const offsetX = (portRect.left + portRect.width * 0.5 - nodeRect.left) / zoom;
      const offsetY = (portRect.top + portRect.height * 0.5 - nodeRect.top) / zoom;
      const alignment = (handle.dataset.bfPortAlign as PortAlignment | undefined) ?? "Right";

      this.portOffsets.set(portId, { offsetX, offsetY, alignment });
      handle.dataset.bfNodeId = nodeId;
    }
  }

  private clearPortsForNode(nodeId: string): void {
    for (const [portId, el] of this.portElements.entries()) {
      if (el.dataset.bfNodeId === nodeId) {
        this.portElements.delete(portId);
        this.portOffsets.delete(portId);
      }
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
