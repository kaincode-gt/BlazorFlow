import { EdgeRenderer, type ResolvedEdge } from "./Renderers/EdgeRenderer";
import type {
  BackgroundOptions,
  NodeExecutionState,
  NodeSnapshot,
  PreviewWire,
  Rect,
  Viewport,
} from "./Types";

export interface LodNodePalette {
  background: string;
  header: string;
  border: string;
  selectedBorder: string;
  selectedGlow: string;
  portFill: string;
}

const DEFAULT_LOD_PALETTE: LodNodePalette = {
  background: "#1e293b",
  header: "rgba(148, 163, 184, 0.16)",
  border: "#334155",
  selectedBorder: "#38bdf8",
  selectedGlow: "rgba(56, 189, 248, 0.32)",
  portFill: "#38bdf8",
};

export class CanvasRenderer {
  private readonly canvas: HTMLCanvasElement;
  private readonly ctx: CanvasRenderingContext2D;
  private readonly edgeRenderer = new EdgeRenderer();
  private cssWidth = 0;
  private cssHeight = 0;
  private dpr = 1;

  constructor(canvas: HTMLCanvasElement) {
    this.canvas = canvas;
    const context = canvas.getContext("2d");
    if (!context) {
      throw new Error("BlazorFlow: Could not initialize 2D canvas context.");
    }
    this.ctx = context;
  }

  public resize(width: number, height: number): boolean {
    const safeWidth = Math.max(1, Math.floor(width));
    const safeHeight = Math.max(1, Math.floor(height));
    const dpr = Math.min(window.devicePixelRatio || 1, 3);

    if (
      safeWidth === this.cssWidth &&
      safeHeight === this.cssHeight &&
      dpr === this.dpr
    ) {
      return false;
    }

    this.cssWidth = safeWidth;
    this.cssHeight = safeHeight;
    this.dpr = dpr;

    this.canvas.width = Math.round(safeWidth * dpr);
    this.canvas.height = Math.round(safeHeight * dpr);
    return true;
  }

  public render(
    viewport: Viewport,
    background: BackgroundOptions,
    edges: readonly ResolvedEdge[],
    hoveredEdgeId: string | null,
    previewWire: PreviewWire | null,
    marqueeRect: Rect | null,
    dashOffset: number,
    lodNodes: Iterable<NodeSnapshot> | null = null,
    lodPalette: LodNodePalette = DEFAULT_LOD_PALETTE
  ): void {
    const ctx = this.ctx;
    ctx.setTransform(this.dpr, 0, 0, this.dpr, 0, 0);
    ctx.clearRect(0, 0, this.cssWidth, this.cssHeight);

    if (background.variant !== "None" && background.gap > 0) {
      this.drawGrid(ctx, viewport, background);
    }

    if (background.showOrigin !== false) {
      this.drawOriginAxes(ctx, viewport, background.color);
    }

    this.edgeRenderer.renderEdges(
      ctx,
      viewport,
      this.cssWidth,
      this.cssHeight,
      edges,
      hoveredEdgeId,
      dashOffset
    );

    if (lodNodes) {
      this.drawLodNodes(ctx, viewport, lodNodes, lodPalette);
    }

    if (previewWire) {
      this.edgeRenderer.renderPreviewWire(ctx, viewport, previewWire, dashOffset);
    }

    if (marqueeRect) {
      this.edgeRenderer.renderMarquee(ctx, marqueeRect);
    }
  }

  public hitTestEdge(
    viewport: Viewport,
    edges: readonly ResolvedEdge[],
    worldX: number,
    worldY: number
  ): string | null {
    return this.edgeRenderer.hitTestEdge(this.ctx, viewport, edges, worldX, worldY);
  }

  private drawGrid(
    ctx: CanvasRenderingContext2D,
    viewport: Viewport,
    background: BackgroundOptions
  ): void {
    let worldGap = Math.max(4, background.gap);
    while (worldGap * viewport.zoom < 12) {
      worldGap *= 2;
    }

    const scaledGap = worldGap * viewport.zoom;
    const offsetX = ((viewport.x % scaledGap) + scaledGap) % scaledGap;
    const offsetY = ((viewport.y % scaledGap) + scaledGap) % scaledGap;

    ctx.save();

    if (background.variant === "Dots") {
      const radius = Math.min(Math.max(1.0, 1.35 * Math.sqrt(viewport.zoom)), 2.8);
      ctx.fillStyle = background.color;
      ctx.globalAlpha = 0.65;
      ctx.beginPath();

      for (let x = offsetX; x <= this.cssWidth + radius; x += scaledGap) {
        for (let y = offsetY; y <= this.cssHeight + radius; y += scaledGap) {
          ctx.moveTo(x + radius, y);
          ctx.arc(x, y, radius, 0, Math.PI * 2);
        }
      }

      ctx.fill();
    } else if (background.variant === "Lines") {
      ctx.strokeStyle = background.color;
      ctx.lineWidth = 1;
      ctx.globalAlpha = 0.28;
      ctx.beginPath();

      for (let x = offsetX; x <= this.cssWidth; x += scaledGap) {
        const alignedX = Math.round(x) + 0.5;
        ctx.moveTo(alignedX, 0);
        ctx.lineTo(alignedX, this.cssHeight);
      }

      for (let y = offsetY; y <= this.cssHeight; y += scaledGap) {
        const alignedY = Math.round(y) + 0.5;
        ctx.moveTo(0, alignedY);
        ctx.lineTo(this.cssWidth, alignedY);
      }

      ctx.stroke();
    } else if (background.variant === "Cross") {
      const arm = Math.min(Math.max(2.5, 3.5 * Math.sqrt(viewport.zoom)), 6);
      ctx.strokeStyle = background.color;
      ctx.lineWidth = 1;
      ctx.globalAlpha = 0.5;
      ctx.beginPath();

      for (let x = offsetX; x <= this.cssWidth + arm; x += scaledGap) {
        for (let y = offsetY; y <= this.cssHeight + arm; y += scaledGap) {
          ctx.moveTo(x - arm, y);
          ctx.lineTo(x + arm, y);
          ctx.moveTo(x, y - arm);
          ctx.lineTo(x, y + arm);
        }
      }

      ctx.stroke();
    }

    ctx.restore();
  }

  private drawOriginAxes(
    ctx: CanvasRenderingContext2D,
    viewport: Viewport,
    gridColor: string
  ): void {
    const ox = viewport.x;
    const oy = viewport.y;

    ctx.save();
    ctx.strokeStyle = gridColor;
    ctx.lineWidth = 1;
    ctx.globalAlpha = 0.45;
    ctx.setLineDash([4, 4]);
    ctx.beginPath();

    if (ox >= 0 && ox <= this.cssWidth) {
      const alignedX = Math.round(ox) + 0.5;
      ctx.moveTo(alignedX, 0);
      ctx.lineTo(alignedX, this.cssHeight);
    }

    if (oy >= 0 && oy <= this.cssHeight) {
      const alignedY = Math.round(oy) + 0.5;
      ctx.moveTo(0, alignedY);
      ctx.lineTo(this.cssWidth, alignedY);
    }

    ctx.stroke();
    ctx.setLineDash([]);

    if (ox >= -8 && ox <= this.cssWidth + 8 && oy >= -8 && oy <= this.cssHeight + 8) {
      ctx.fillStyle = gridColor;
      ctx.globalAlpha = 0.85;
      ctx.beginPath();
      ctx.arc(ox, oy, 3.5, 0, Math.PI * 2);
      ctx.fill();
    }

    ctx.restore();
  }

  /**
   * High-throughput Canvas Level-of-Detail node renderer engaged during dense/far-zoomed views (RT-02).
   * Draws thousands of frustum-culled node cards in < 1.5ms while keeping Blazor DOM node count near zero.
   */
  private drawLodNodes(
    ctx: CanvasRenderingContext2D,
    viewport: Viewport,
    nodes: Iterable<NodeSnapshot>,
    palette: LodNodePalette
  ): void {
    const zoom = viewport.zoom;
    const worldBounds: Rect = {
      minX: -viewport.x / zoom,
      minY: -viewport.y / zoom,
      maxX: (this.cssWidth - viewport.x) / zoom,
      maxY: (this.cssHeight - viewport.y) / zoom,
    };

    const drawRounded = zoom >= 0.16;
    const drawHeaderStrip = zoom >= 0.2;
    const drawPortDots = zoom >= 0.24;
    const strokeWidth = Math.max(1.25 / zoom, 1.5);
    const radius = 8;

    ctx.save();
    ctx.translate(viewport.x, viewport.y);
    ctx.scale(zoom, zoom);

    const selected: NodeSnapshot[] = [];

    // Pass 1: Non-selected nodes
    ctx.fillStyle = palette.background;
    ctx.strokeStyle = palette.border;
    ctx.lineWidth = strokeWidth;

    for (const node of nodes) {
      const w = Math.max(1, node.width);
      const h = Math.max(1, node.height);
      if (
        node.x + w < worldBounds.minX ||
        node.x > worldBounds.maxX ||
        node.y + h < worldBounds.minY ||
        node.y > worldBounds.maxY
      ) {
        continue;
      }

      if (node.isSelected) {
        selected.push(node);
        continue;
      }

      const execColor = getExecutionStateColor(node.executionState);
      if (execColor) {
        ctx.strokeStyle = execColor;
        ctx.lineWidth = strokeWidth * 1.5;
      }

      if (drawRounded) {
        ctx.beginPath();
        ctx.roundRect(node.x, node.y, w, h, radius);
        ctx.fill();
        ctx.stroke();
      } else {
        ctx.fillRect(node.x, node.y, w, h);
        ctx.strokeRect(node.x, node.y, w, h);
      }

      if (execColor) {
        ctx.strokeStyle = palette.border;
        ctx.lineWidth = strokeWidth;
      }

      if (drawHeaderStrip && h >= 28) {
        ctx.fillStyle = palette.header;
        ctx.fillRect(node.x + 2, node.y + 2, Math.max(0, w - 4), Math.min(18, h * 0.35));
        ctx.fillStyle = palette.background;
      }

      if (node.executionProgress != null && node.executionProgress >= 0 && h >= 14) {
        const clamped = Math.min(1, Math.max(0, node.executionProgress));
        const barH = Math.max(3, Math.min(5, h * 0.1));
        ctx.fillStyle = execColor ?? "#38bdf8";
        ctx.fillRect(node.x + 2, node.y + h - barH - 2, Math.max(0, (w - 4) * clamped), barH);
        ctx.fillStyle = palette.background;
      }

      if (drawPortDots && node.ports.length > 0) {
        ctx.fillStyle = palette.portFill;
        for (const port of node.ports) {
          let px = node.x + w;
          let py = node.y + h * 0.5;
          if (port.alignment === "Left") px = node.x;
          else if (port.alignment === "Top") {
            px = node.x + w * 0.5;
            py = node.y;
          } else if (port.alignment === "Bottom") {
            px = node.x + w * 0.5;
            py = node.y + h;
          }
          ctx.fillRect(px - 3, py - 3, 6, 6);
        }
        ctx.fillStyle = palette.background;
      }
    }

    // Pass 2: Selected nodes on top with highlight ring
    if (selected.length > 0) {
      for (const node of selected) {
        const w = Math.max(1, node.width);
        const h = Math.max(1, node.height);

        ctx.fillStyle = palette.background;
        ctx.strokeStyle = palette.selectedGlow;
        ctx.lineWidth = strokeWidth * 3.2;
        if (drawRounded) {
          ctx.beginPath();
          ctx.roundRect(node.x, node.y, w, h, radius);
          ctx.fill();
          ctx.stroke();
          ctx.strokeStyle = palette.selectedBorder;
          ctx.lineWidth = strokeWidth * 1.4;
          ctx.stroke();
        } else {
          ctx.fillRect(node.x, node.y, w, h);
          ctx.strokeStyle = palette.selectedBorder;
          ctx.lineWidth = strokeWidth * 1.6;
          ctx.strokeRect(node.x, node.y, w, h);
        }
      }
    }

    ctx.restore();
  }
}

function getExecutionStateColor(state: NodeExecutionState | undefined): string | null {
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
