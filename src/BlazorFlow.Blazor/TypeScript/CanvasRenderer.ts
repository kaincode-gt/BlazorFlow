import { EdgeRenderer, type ResolvedEdge } from "./Renderers/EdgeRenderer";
import type { BackgroundOptions, PreviewWire, Rect, Viewport } from "./Types";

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
    dashOffset: number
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
}
