import type { NodeResizedPayload } from "./Types";

export type NodesResizedHandler = (updates: NodeResizedPayload[]) => void;

/**
 * Synchronizes mounted Razor node DOM elements inside .bf-nodes-layer with the Hot Path engine.
 * - Uses CSS custom properties (--bf-x, --bf-y) to prevent RenderTree transform flicker (RT-01).
 * - Uses a shared ResizeObserver + MutationObserver to track dynamic Razor node sizes (RT-03).
 */
export class DomSync {
  private readonly nodesLayer: HTMLElement;
  private readonly onNodesResized: NodesResizedHandler;
  private readonly elements = new Map<string, HTMLElement>();
  private readonly elementToId = new WeakMap<Element, string>();
  private readonly lastSizes = new Map<string, { width: number; height: number }>();
  private readonly pendingResizes = new Map<string, { width: number; height: number }>();

  private readonly resizeObserver: ResizeObserver;
  private readonly mutationObserver: MutationObserver;
  private flushRafId: number | null = null;
  private isDisposed = false;

  constructor(nodesLayer: HTMLElement, onNodesResized: NodesResizedHandler) {
    this.nodesLayer = nodesLayer;
    this.onNodesResized = onNodesResized;

    this.resizeObserver = new ResizeObserver((entries) => {
      if (this.isDisposed) return;

      for (const entry of entries) {
        const id = this.elementToId.get(entry.target);
        if (!id) continue;
        this.recordElementSize(id, entry.target as HTMLElement);
      }

      this.scheduleResizeFlush();
    });

    this.mutationObserver = new MutationObserver(() => {
      if (this.isDisposed) return;
      this.scanMountedNodes();
    });

    this.mutationObserver.observe(this.nodesLayer, { childList: true });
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
    }

    for (const [id, el] of this.elements.entries()) {
      if (!foundIds.has(id)) {
        this.resizeObserver.unobserve(el);
        this.elements.delete(id);
        this.lastSizes.delete(id);
        this.pendingResizes.delete(id);
      }
    }

    if (this.pendingResizes.size > 0) {
      this.scheduleResizeFlush();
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

  public dispose(): void {
    if (this.isDisposed) return;
    this.isDisposed = true;

    this.mutationObserver.disconnect();
    this.resizeObserver.disconnect();
    this.elements.clear();
    this.lastSizes.clear();
    this.pendingResizes.clear();

    if (this.flushRafId !== null) {
      cancelAnimationFrame(this.flushRafId);
      this.flushRafId = null;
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
