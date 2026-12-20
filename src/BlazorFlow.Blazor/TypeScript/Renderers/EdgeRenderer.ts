import type {
  EdgeSnapshot,
  EdgeType,
  NodeExecutionState,
  PortAlignment,
  PreviewWire,
  Rect,
  Viewport,
} from "../Types";

export interface ResolvedEdge {
  edge: EdgeSnapshot;
  srcX: number;
  srcY: number;
  tgtX: number;
  tgtY: number;
  srcAlign: PortAlignment;
  tgtAlign: PortAlignment;
  executionState: NodeExecutionState;
  path: Path2D;
  bounds: Rect;
  midX: number;
  midY: number;
}

/**
 * Derives a domain-agnostic visual execution state for a cable from its endpoint node states.
 */
export function resolveEdgeExecutionState(
  srcState: NodeExecutionState | undefined,
  tgtState: NodeExecutionState | undefined
): NodeExecutionState {
  const src = srcState ?? "Idle";
  const tgt = tgtState ?? "Idle";

  if (src === "Error") return "Error";
  if (src === "Running" || tgt === "Running") return "Running";
  if (src === "Completed" && tgt === "Error") return "Error";
  if (src === "Completed" && tgt === "Completed") return "Completed";
  if (src === "Completed" && tgt === "Queued") return "Queued";
  if (src === "Stale" || tgt === "Stale") return "Stale";
  return "Idle";
}

/**
 * Computes a cubic Bezier SVG path string supporting all four port alignments (RT-07).
 */
export function computeBezierPath(
  srcX: number,
  srcY: number,
  tgtX: number,
  tgtY: number,
  srcAlign: PortAlignment,
  tgtAlign: PortAlignment
): string {
  const dx = Math.max(Math.abs(tgtX - srcX) * 0.5, 48);
  const dy = Math.max(Math.abs(tgtY - srcY) * 0.5, 48);

  let c1x = srcX;
  let c1y = srcY;
  let c2x = tgtX;
  let c2y = tgtY;

  switch (srcAlign) {
    case "Right":
      c1x += dx;
      break;
    case "Left":
      c1x -= dx;
      break;
    case "Bottom":
      c1y += dy;
      break;
    case "Top":
      c1y -= dy;
      break;
  }

  switch (tgtAlign) {
    case "Left":
      c2x -= dx;
      break;
    case "Right":
      c2x += dx;
      break;
    case "Top":
      c2y -= dy;
      break;
    case "Bottom":
      c2y += dy;
      break;
  }

  return `M ${srcX} ${srcY} C ${c1x} ${c1y}, ${c2x} ${c2y}, ${tgtX} ${tgtY}`;
}

/**
 * Computes a clean orthogonal SmoothStep SVG path with rounded corners.
 */
export function computeSmoothStepPath(
  srcX: number,
  srcY: number,
  tgtX: number,
  tgtY: number,
  srcAlign: PortAlignment,
  tgtAlign: PortAlignment,
  stub = 24,
  radius = 10
): string {
  const startStub = offsetPoint(srcX, srcY, srcAlign, stub);
  const endStub = offsetPoint(tgtX, tgtY, tgtAlign, stub);

  const isSrcHorizontal = srcAlign === "Left" || srcAlign === "Right";
  const points: Array<{ x: number; y: number }> = [{ x: srcX, y: srcY }, startStub];

  if (isSrcHorizontal) {
    const midX = (startStub.x + endStub.x) * 0.5;
    if (
      (srcAlign === "Right" && endStub.x >= startStub.x) ||
      (srcAlign === "Left" && endStub.x <= startStub.x)
    ) {
      points.push({ x: midX, y: startStub.y });
      points.push({ x: midX, y: endStub.y });
    } else {
      const midY = (startStub.y + endStub.y) * 0.5;
      points.push({ x: startStub.x, y: midY });
      points.push({ x: endStub.x, y: midY });
    }
  } else {
    const midY = (startStub.y + endStub.y) * 0.5;
    if (
      (srcAlign === "Bottom" && endStub.y >= startStub.y) ||
      (srcAlign === "Top" && endStub.y <= startStub.y)
    ) {
      points.push({ x: startStub.x, y: midY });
      points.push({ x: endStub.x, y: midY });
    } else {
      const midX = (startStub.x + endStub.x) * 0.5;
      points.push({ x: midX, y: startStub.y });
      points.push({ x: midX, y: endStub.y });
    }
  }

  points.push(endStub, { x: tgtX, y: tgtY });

  let d = `M ${points[0]!.x} ${points[0]!.y}`;
  for (let i = 1; i < points.length - 1; i++) {
    const prev = points[i - 1]!;
    const curr = points[i]!;
    const next = points[i + 1]!;

    const v1x = curr.x - prev.x;
    const v1y = curr.y - prev.y;
    const v2x = next.x - curr.x;
    const v2y = next.y - curr.y;

    const len1 = Math.hypot(v1x, v1y);
    const len2 = Math.hypot(v2x, v2y);

    if (len1 < 0.5 || len2 < 0.5) {
      d += ` L ${curr.x} ${curr.y}`;
      continue;
    }

    const r = Math.min(radius, len1 * 0.5, len2 * 0.5);
    const bx = curr.x - (v1x / len1) * r;
    const by = curr.y - (v1y / len1) * r;
    const ax = curr.x + (v2x / len2) * r;
    const ay = curr.y + (v2y / len2) * r;

    d += ` L ${bx} ${by} Q ${curr.x} ${curr.y} ${ax} ${ay}`;
  }

  const last = points[points.length - 1]!;
  d += ` L ${last.x} ${last.y}`;
  return d;
}

export function computeEdgePathString(
  edgeType: EdgeType,
  srcX: number,
  srcY: number,
  tgtX: number,
  tgtY: number,
  srcAlign: PortAlignment,
  tgtAlign: PortAlignment
): string {
  switch (edgeType) {
    case "Straight":
      return `M ${srcX} ${srcY} L ${tgtX} ${tgtY}`;
    case "SmoothStep":
      return computeSmoothStepPath(srcX, srcY, tgtX, tgtY, srcAlign, tgtAlign);
    default:
      return computeBezierPath(srcX, srcY, tgtX, tgtY, srcAlign, tgtAlign);
  }
}

export function buildResolvedEdge(
  edge: EdgeSnapshot,
  srcX: number,
  srcY: number,
  tgtX: number,
  tgtY: number,
  srcAlign: PortAlignment,
  tgtAlign: PortAlignment,
  executionState: NodeExecutionState = "Idle"
): ResolvedEdge {
  const pathStr = computeEdgePathString(
    edge.type,
    srcX,
    srcY,
    tgtX,
    tgtY,
    srcAlign,
    tgtAlign
  );

  const margin = 64;
  return {
    edge,
    srcX,
    srcY,
    tgtX,
    tgtY,
    srcAlign,
    tgtAlign,
    executionState,
    path: new Path2D(pathStr),
    bounds: {
      minX: Math.min(srcX, tgtX) - margin,
      minY: Math.min(srcY, tgtY) - margin,
      maxX: Math.max(srcX, tgtX) + margin,
      maxY: Math.max(srcY, tgtY) + margin,
    },
    midX: (srcX + tgtX) * 0.5,
    midY: (srcY + tgtY) * 0.5,
  };
}

export class EdgeRenderer {
  public renderEdges(
    ctx: CanvasRenderingContext2D,
    viewport: Viewport,
    viewWidth: number,
    viewHeight: number,
    edges: readonly ResolvedEdge[],
    hoveredEdgeId: string | null,
    dashOffset: number
  ): void {
    if (edges.length === 0) return;

    const worldBounds: Rect = {
      minX: -viewport.x / viewport.zoom,
      minY: -viewport.y / viewport.zoom,
      maxX: (viewWidth - viewport.x) / viewport.zoom,
      maxY: (viewHeight - viewport.y) / viewport.zoom,
    };

    ctx.save();
    ctx.translate(viewport.x, viewport.y);
    ctx.scale(viewport.zoom, viewport.zoom);
    ctx.lineCap = "round";
    ctx.lineJoin = "round";

    const drawDetails = viewport.zoom >= 0.35;
    const stateStyled: ResolvedEdge[] = [];
    const highlighted: ResolvedEdge[] = [];

    // Pass 1: Batch normal idle edges with uniform stroke state to minimize Canvas state churn
    ctx.strokeStyle = "#525866";
    ctx.lineWidth = 1.25;

    for (const item of edges) {
      // Frustum culling: skip edges completely outside the visible viewport
      if (
        item.bounds.maxX < worldBounds.minX ||
        item.bounds.minX > worldBounds.maxX ||
        item.bounds.maxY < worldBounds.minY ||
        item.bounds.minY > worldBounds.maxY
      ) {
        continue;
      }

      if (item.edge.isSelected || item.edge.id === hoveredEdgeId) {
        highlighted.push(item);
        continue;
      }

      if (item.executionState !== "Idle") {
        stateStyled.push(item);
        continue;
      }

      ctx.stroke(item.path);

      if (item.edge.animated) {
        ctx.save();
        ctx.strokeStyle = "#8ba4c0";
        ctx.lineWidth = 1.35;
        ctx.setLineDash([5, 6]);
        ctx.lineDashOffset = -dashOffset;
        ctx.stroke(item.path);
        ctx.restore();
      }

      if (drawDetails) {
        this.drawArrowhead(ctx, item.tgtX, item.tgtY, item.tgtAlign, "#6e7685");
        if (item.edge.label) {
          this.drawEdgeLabel(ctx, item.midX, item.midY, item.edge.label, false);
        }
      }
    }

    // Pass 1b: Execution-state illuminated edges
    for (const item of stateStyled) {
      const style = getExecutionEdgeStyle(item.executionState);

      if (style.glow) {
        ctx.save();
        ctx.strokeStyle = style.glow;
        ctx.lineWidth = 4;
        ctx.stroke(item.path);
        ctx.restore();
      }

      ctx.strokeStyle = style.stroke;
      ctx.lineWidth = style.lineWidth;
      ctx.stroke(item.path);

      if (item.executionState === "Running" || item.edge.animated) {
        ctx.save();
        ctx.strokeStyle = style.dashColor;
        ctx.lineWidth = 1.4;
        ctx.setLineDash([5, 6]);
        ctx.lineDashOffset = -dashOffset;
        ctx.stroke(item.path);
        ctx.restore();
      }

      if (drawDetails) {
        this.drawArrowhead(ctx, item.tgtX, item.tgtY, item.tgtAlign, style.stroke);
        if (item.edge.label) {
          this.drawEdgeLabel(ctx, item.midX, item.midY, item.edge.label, false);
        }
      }
    }

    // Pass 2: Draw hovered and selected edges on top so focus highlights are never occluded
    for (const item of highlighted) {
      const isSelected = item.edge.isSelected;
      const isHovered = item.edge.id === hoveredEdgeId;

      ctx.save();
      ctx.strokeStyle = isSelected
        ? "rgba(139, 164, 192, 0.24)"
        : "rgba(161, 170, 184, 0.16)";
      ctx.lineWidth = isSelected ? 4.5 : 3.5;
      ctx.stroke(item.path);
      ctx.restore();

      ctx.strokeStyle = isSelected ? "#8ba4c0" : "#9ca3af";
      ctx.lineWidth = isSelected ? 1.75 : 1.5;
      ctx.stroke(item.path);

      if (item.edge.animated || item.executionState === "Running") {
        ctx.save();
        ctx.strokeStyle = isSelected ? "#d4e0ec" : "#8ba4c0";
        ctx.lineWidth = 1.4;
        ctx.setLineDash([5, 6]);
        ctx.lineDashOffset = -dashOffset;
        ctx.stroke(item.path);
        ctx.restore();
      }

      if (drawDetails || isSelected || isHovered) {
        this.drawArrowhead(
          ctx,
          item.tgtX,
          item.tgtY,
          item.tgtAlign,
          isSelected ? "#8ba4c0" : "#9ca3af"
        );
      }

      if (drawDetails && item.edge.label) {
        this.drawEdgeLabel(ctx, item.midX, item.midY, item.edge.label, isSelected);
      }
    }

    ctx.restore();
  }

  public renderPreviewWire(
    ctx: CanvasRenderingContext2D,
    viewport: Viewport,
    preview: PreviewWire,
    dashOffset: number
  ): void {
    const pathStr = computeEdgePathString(
      preview.edgeType,
      preview.srcX,
      preview.srcY,
      preview.tgtX,
      preview.tgtY,
      preview.srcAlign,
      preview.tgtAlign
    );
    const path = new Path2D(pathStr);

    const color =
      preview.status === "valid"
        ? "#5ba383"
        : preview.status === "invalid"
        ? "#c46b76"
        : "#8ba4c0";

    ctx.save();
    ctx.translate(viewport.x, viewport.y);
    ctx.scale(viewport.zoom, viewport.zoom);
    ctx.lineCap = "round";

    ctx.strokeStyle =
      preview.status === "valid"
        ? "rgba(91, 163, 131, 0.2)"
        : preview.status === "invalid"
        ? "rgba(196, 107, 118, 0.2)"
        : "rgba(139, 164, 192, 0.18)";
    ctx.lineWidth = 4;
    ctx.stroke(path);

    ctx.strokeStyle = color;
    ctx.lineWidth = 1.4;
    ctx.setLineDash([5, 4]);
    ctx.lineDashOffset = -dashOffset;
    ctx.stroke(path);

    ctx.setLineDash([]);
    ctx.fillStyle = color;
    ctx.beginPath();
    ctx.arc(preview.tgtX, preview.tgtY, 3.2, 0, Math.PI * 2);
    ctx.fill();

    ctx.restore();
  }

  public renderMarquee(ctx: CanvasRenderingContext2D, rect: Rect): void {
    const width = rect.maxX - rect.minX;
    const height = rect.maxY - rect.minY;
    if (width < 2 && height < 2) return;

    ctx.save();
    ctx.fillStyle = "rgba(139, 164, 192, 0.09)";
    ctx.strokeStyle = "rgba(139, 164, 192, 0.72)";
    ctx.lineWidth = 1;
    ctx.setLineDash([4, 3]);
    ctx.fillRect(rect.minX, rect.minY, width, height);
    ctx.strokeRect(rect.minX + 0.5, rect.minY + 0.5, width, height);
    ctx.restore();
  }

  public hitTestEdge(
    ctx: CanvasRenderingContext2D,
    viewport: Viewport,
    edges: readonly ResolvedEdge[],
    worldX: number,
    worldY: number
  ): string | null {
    if (edges.length === 0) return null;

    ctx.save();
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.lineWidth = Math.max(14 / viewport.zoom, 10);
    ctx.lineCap = "round";

    // Iterate top-most rendered edge first
    for (let i = edges.length - 1; i >= 0; i--) {
      const item = edges[i]!;
      if (
        worldX < item.bounds.minX ||
        worldX > item.bounds.maxX ||
        worldY < item.bounds.minY ||
        worldY > item.bounds.maxY
      ) {
        continue;
      }

      if (ctx.isPointInStroke(item.path, worldX, worldY)) {
        ctx.restore();
        return item.edge.id;
      }
    }

    ctx.restore();
    return null;
  }

  private drawArrowhead(
    ctx: CanvasRenderingContext2D,
    x: number,
    y: number,
    targetAlign: PortAlignment,
    color: string
  ): void {
    // Direction pointing INTO the target port
    let angle = 0;
    switch (targetAlign) {
      case "Left":
        angle = 0;
        break;
      case "Right":
        angle = Math.PI;
        break;
      case "Top":
        angle = Math.PI * 0.5;
        break;
      case "Bottom":
        angle = -Math.PI * 0.5;
        break;
    }

    const size = 5;
    ctx.save();
    ctx.translate(x, y);
    ctx.rotate(angle);
    ctx.fillStyle = color;
    ctx.beginPath();
    ctx.moveTo(-1, 0);
    ctx.lineTo(-size - 1, -size * 0.54);
    ctx.lineTo(-size - 1, size * 0.54);
    ctx.closePath();
    ctx.fill();
    ctx.restore();
  }

  private drawEdgeLabel(
    ctx: CanvasRenderingContext2D,
    x: number,
    y: number,
    label: string,
    isSelected: boolean
  ): void {
    ctx.save();
    ctx.font = "500 10.5px system-ui, -apple-system, sans-serif";
    const textWidth = ctx.measureText(label).width;
    const padX = 6;
    const pillW = textWidth + padX * 2;
    const pillH = 18;

    ctx.fillStyle = isSelected ? "#26303d" : "rgba(24, 25, 28, 0.92)";
    ctx.strokeStyle = isSelected ? "#8ba4c0" : "rgba(255, 255, 255, 0.12)";
    ctx.lineWidth = 1;

    ctx.beginPath();
    ctx.roundRect(x - pillW * 0.5, y - pillH * 0.5, pillW, pillH, 4);
    ctx.fill();
    ctx.stroke();

    ctx.fillStyle = "#d4d4d8";
    ctx.textAlign = "center";
    ctx.textBaseline = "middle";
    ctx.fillText(label, x, y + 0.5);
    ctx.restore();
  }
}

function getExecutionEdgeStyle(state: NodeExecutionState): {
  stroke: string;
  glow: string | null;
  dashColor: string;
  lineWidth: number;
} {
  switch (state) {
    case "Running":
      return {
        stroke: "#6fa3c7",
        glow: "rgba(111, 163, 199, 0.22)",
        dashColor: "#d4e6f2",
        lineWidth: 1.6,
      };
    case "Completed":
      return {
        stroke: "#5ba383",
        glow: "rgba(91, 163, 131, 0.16)",
        dashColor: "#b8decb",
        lineWidth: 1.45,
      };
    case "Error":
      return {
        stroke: "#c46b76",
        glow: "rgba(196, 107, 118, 0.2)",
        dashColor: "#e8bcc2",
        lineWidth: 1.55,
      };
    case "Stale":
      return {
        stroke: "#b89352",
        glow: null,
        dashColor: "#e3cfa6",
        lineWidth: 1.4,
      };
    case "Queued":
      return {
        stroke: "#7c86b5",
        glow: "rgba(124, 134, 181, 0.15)",
        dashColor: "#c7cce0",
        lineWidth: 1.4,
      };
    default:
      return {
        stroke: "#525866",
        glow: null,
        dashColor: "#8ba4c0",
        lineWidth: 1.25,
      };
  }
}

function offsetPoint(
  x: number,
  y: number,
  align: PortAlignment,
  distance: number
): { x: number; y: number } {
  switch (align) {
    case "Right":
      return { x: x + distance, y };
    case "Left":
      return { x: x - distance, y };
    case "Bottom":
      return { x, y: y + distance };
    case "Top":
      return { x, y: y - distance };
  }
}
