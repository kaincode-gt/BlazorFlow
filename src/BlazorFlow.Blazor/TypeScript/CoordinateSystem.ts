import type { Point, Viewport } from "./Types";

export class CoordinateSystem {
  public viewport: Viewport;
  public minZoom: number;
  public maxZoom: number;

  constructor(viewport: Viewport, minZoom = 0.1, maxZoom = 4.0) {
    this.viewport = { ...viewport };
    this.minZoom = minZoom;
    this.maxZoom = maxZoom;
  }

  public screenToWorld(screenX: number, screenY: number, containerRect: DOMRect): Point {
    const clientX = screenX - containerRect.left;
    const clientY = screenY - containerRect.top;
    return {
      x: (clientX - this.viewport.x) / this.viewport.zoom,
      y: (clientY - this.viewport.y) / this.viewport.zoom,
    };
  }

  public worldToScreen(worldX: number, worldY: number): Point {
    return {
      x: worldX * this.viewport.zoom + this.viewport.x,
      y: worldY * this.viewport.zoom + this.viewport.y,
    };
  }

  public panBy(deltaX: number, deltaY: number): void {
    this.viewport.x += deltaX;
    this.viewport.y += deltaY;
  }

  public zoomAtLocalPoint(factor: number, localX: number, localY: number): boolean {
    const prevZoom = this.viewport.zoom;
    const nextZoom = this.clampZoom(prevZoom * factor);

    if (Math.abs(nextZoom - prevZoom) < 1e-6) {
      return false;
    }

    const ratio = nextZoom / prevZoom;
    this.viewport.x = localX - (localX - this.viewport.x) * ratio;
    this.viewport.y = localY - (localY - this.viewport.y) * ratio;
    this.viewport.zoom = nextZoom;
    return true;
  }

  public zoomFromWheel(event: WheelEvent, containerRect: DOMRect): boolean {
    const normalizedDelta = CoordinateSystem.normalizeWheelDelta(event);
    const sensitivity = event.ctrlKey ? 0.008 : 0.0016;
    const factor = Math.exp(-normalizedDelta * sensitivity);
    const localX = event.clientX - containerRect.left;
    const localY = event.clientY - containerRect.top;
    return this.zoomAtLocalPoint(factor, localX, localY);
  }

  public clampZoom(zoom: number): number {
    return Math.min(Math.max(zoom, this.minZoom), this.maxZoom);
  }

  private static normalizeWheelDelta(event: WheelEvent): number {
    switch (event.deltaMode) {
      case WheelEvent.DOM_DELTA_LINE:
        return event.deltaY * 16;
      case WheelEvent.DOM_DELTA_PAGE:
        return event.deltaY * 800;
      default:
        return event.deltaY;
    }
  }
}
