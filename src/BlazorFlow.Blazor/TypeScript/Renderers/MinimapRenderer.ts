import type {
  MinimapOptions,
  NodeExecutionState,
  NodeSnapshot,
  Rect,
  Viewport,
} from "../Types";

export type MinimapNavigateHandler = (worldX: number, worldY: number, isFinal: boolean) => void;

/**
 * Interactive HiDPI Canvas minimap synchronized with the Hot Path at 60-120 FPS.
 * Clicking or dragging anywhere on the minimap pans the main viewport smoothly.
 */
export class MinimapRenderer {
  private readonly canvas: HTMLCanvasElement;
  private readonly ctx: CanvasRenderingContext2D;
  private readonly onNavigate: MinimapNavigateHandler;
  private readonly resizeObserver: ResizeObserver;

  private options: MinimapOptions;
  private cssWidth = 200;
  private cssHeight = 136;
  private dpr = 1;

  // Cached transform from last render for pointer -> world conversion
  private lastWorldBounds: Rect = { minX: -400, minY: -300, maxX: 400, maxY: 300 };
  private lastScale = 0.2;
  private lastOffsetX = 0;
  private lastOffsetY = 0;

  private isDragging = false;
  private activePointerId: number | null = null;
  private isDisposed = false;

  constructor(
    canvas: HTMLCanvasElement,
    options: MinimapOptions,
    onNavigate: MinimapNavigateHandler
  ) {
    this.canvas = canvas;
    const context = canvas.getContext("2d");
    if (!context) {
      throw new Error("BlazorFlow: Could not initialize 2D context for Minimap.");
    }
    this.ctx = context;
    this.options = { ...options };
    this.onNavigate = onNavigate;

    this.resizeObserver = new ResizeObserver((entries) => {
      const entry = entries[0];
      if (!entry) return;
      this.resize(entry.contentRect.width, entry.contentRect.height);
    });
    this.resizeObserver.observe(this.canvas);

    const rect = this.canvas.getBoundingClientRect();
    this.resize(rect.width || 200, rect.height || 136);

    this.canvas.addEventListener("pointerdown", this.onPointerDown);
    this.canvas.addEventListener("pointermove", this.onPointerMove);
    this.canvas.addEventListener("pointerup", this.onPointerUp);
    this.canvas.addEventListener("pointercancel", this.onPointerUp);
  }

  public setOptions(options: MinimapOptions): void {
    this.options = { ...options };
  }

  public resize(width: number, height: number): void {
    const safeW = Math.max(40, Math.floor(width));
    const safeH = Math.max(30, Math.floor(height));
    const dpr = Math.min(window.devicePixelRatio || 1, 3);

    if (safeW === this.cssWidth && safeH === this.cssHeight && dpr === this.dpr) {
      return;
    }

    this.cssWidth = safeW;
    this.cssHeight = safeH;
    this.dpr = dpr;
    this.canvas.width = Math.round(safeW * dpr);
    this.canvas.height = Math.round(safeH * dpr);
  }

  public render(
    nodes: Iterable<NodeSnapshot>,
    viewport: Viewport,
    mainWidth: number,
    mainHeight: number
  ): void {
    if (this.isDisposed) return;

    const ctx = this.ctx;
    ctx.setTransform(this.dpr, 0, 0, this.dpr, 0, 0);
    ctx.clearRect(0, 0, this.cssWidth, this.cssHeight);

    const vpMinX = -viewport.x / viewport.zoom;
    const vpMinY = -viewport.y / viewport.zoom;
    const vpMaxX = (mainWidth - viewport.x) / viewport.zoom;
    const vpMaxY = (mainHeight - viewport.y) / viewport.zoom;

    let minX = vpMinX;
    let minY = vpMinY;
    let maxX = vpMaxX;
    let maxY = vpMaxY;

    const nodeList: NodeSnapshot[] = [];
    for (const node of nodes) {
      nodeList.push(node);
      if (node.x < minX) minX = node.x;
      if (node.y < minY) minY = node.y;
      if (node.x + node.width > maxX) maxX = node.x + node.width;
      if (node.y + node.height > maxY) maxY = node.y + node.height;
    }

    const padWorld = 120;
    minX -= padWorld;
    minY -= padWorld;
    maxX += padWorld;
    maxY += padWorld;

    const worldW = Math.max(1, maxX - minX);
    const worldH = Math.max(1, maxY - minY);
    const inset = 8;
    const availW = Math.max(1, this.cssWidth - inset * 2);
    const availH = Math.max(1, this.cssHeight - inset * 2);

    const scale = Math.min(availW / worldW, availH / worldH);
    const offsetX = inset + (availW - worldW * scale) * 0.5;
    const offsetY = inset + (availH - worldH * scale) * 0.5;

    this.lastWorldBounds = { minX, minY, maxX, maxY };
    this.lastScale = scale;
    this.lastOffsetX = offsetX;
    this.lastOffsetY = offsetY;

    // 1. Draw miniature nodes
    for (const node of nodeList) {
      const x = offsetX + (node.x - minX) * scale;
      const y = offsetY + (node.y - minY) * scale;
      const w = Math.max(2.5, node.width * scale);
      const h = Math.max(2, node.height * scale);

      const execColor = getMinimapExecutionColor(node.executionState);
      ctx.fillStyle = node.isSelected
        ? this.options.selectedNodeColor
        : execColor ?? this.options.nodeColor;
      ctx.beginPath();
      ctx.roundRect(x, y, w, h, Math.min(2.5, h * 0.35));
      ctx.fill();
    }

    // 2. Draw mask outside active viewport rectangle using even-odd fill rule
    const vx = offsetX + (vpMinX - minX) * scale;
    const vy = offsetY + (vpMinY - minY) * scale;
    const vw = (vpMaxX - vpMinX) * scale;
    const vh = (vpMaxY - vpMinY) * scale;

    ctx.save();
    ctx.fillStyle = this.options.maskColor;
    ctx.beginPath();
    ctx.rect(0, 0, this.cssWidth, this.cssHeight);
    ctx.rect(vx, vy, vw, vh);
    ctx.fill("evenodd");

    ctx.strokeStyle = this.options.viewportStrokeColor;
    ctx.lineWidth = 1.5;
    ctx.strokeRect(vx + 0.5, vy + 0.5, Math.max(4, vw - 1), Math.max(4, vh - 1));
    ctx.restore();
  }

  public dispose(): void {
    if (this.isDisposed) return;
    this.isDisposed = true;
    this.resizeObserver.disconnect();
    this.canvas.removeEventListener("pointerdown", this.onPointerDown);
    this.canvas.removeEventListener("pointermove", this.onPointerMove);
    this.canvas.removeEventListener("pointerup", this.onPointerUp);
    this.canvas.removeEventListener("pointercancel", this.onPointerUp);
  }

  private readonly onPointerDown = (event: PointerEvent): void => {
    if (event.button !== 0) return;
    const active = document.activeElement as HTMLElement | null;
    if (active?.matches("input, textarea, select, [contenteditable='true']")) {
      active.blur();
    }
    event.preventDefault();
    event.stopPropagation();

    this.isDragging = true;
    this.activePointerId = event.pointerId;
    this.canvas.setPointerCapture(event.pointerId);
    this.dispatchPointerWorld(event, false);
  };

  private readonly onPointerMove = (event: PointerEvent): void => {
    if (!this.isDragging || event.pointerId !== this.activePointerId) return;
    event.preventDefault();
    event.stopPropagation();
    this.dispatchPointerWorld(event, false);
  };

  private readonly onPointerUp = (event: PointerEvent): void => {
    if (!this.isDragging || event.pointerId !== this.activePointerId) return;
    event.preventDefault();
    event.stopPropagation();

    this.isDragging = false;
    this.activePointerId = null;
    if (this.canvas.hasPointerCapture(event.pointerId)) {
      this.canvas.releasePointerCapture(event.pointerId);
    }
    this.dispatchPointerWorld(event, true);
  };

  private dispatchPointerWorld(event: PointerEvent, isFinal: boolean): void {
    const rect = this.canvas.getBoundingClientRect();
    const localX = event.clientX - rect.left;
    const localY = event.clientY - rect.top;

    const worldX = this.lastWorldBounds.minX + (localX - this.lastOffsetX) / this.lastScale;
    const worldY = this.lastWorldBounds.minY + (localY - this.lastOffsetY) / this.lastScale;
    this.onNavigate(worldX, worldY, isFinal);
  }
}

function getMinimapExecutionColor(state: NodeExecutionState | undefined): string | null {
  switch (state) {
    case "Queued":
      return "#818cf8";
    case "Running":
      return "#38bdf8";
    case "Completed":
      return "#10b981";
    case "Error":
      return "#f43f5e";
    case "Stale":
      return "#f59e0b";
    default:
      return null;
  }
}
