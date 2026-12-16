import { CanvasRenderer } from "./CanvasRenderer";
import { CoordinateSystem } from "./CoordinateSystem";
import type {
  BackgroundOptions,
  DotNetObjectRef,
  EngineOptions,
  GraphBatch,
  Viewport,
} from "./Types";

class FlowEngine {
  private readonly container: HTMLElement;
  private readonly nodesLayer: HTMLElement | null;
  private readonly dotNetRef: DotNetObjectRef;
  private readonly coords: CoordinateSystem;
  private readonly renderer: CanvasRenderer;
  private readonly resizeObserver: ResizeObserver;

  private background: BackgroundOptions;
  private rafId: number | null = null;
  private isDirty = true;
  private isDisposed = false;

  // Panning state
  private isPanning = false;
  private activePointerId: number | null = null;
  private lastPointerX = 0;
  private lastPointerY = 0;
  private isSpacePressed = false;
  private wheelNotifyTimer: number | null = null;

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
    this.renderer = new CanvasRenderer(canvas);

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
    this.resizeObserver.disconnect();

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

    // Ignore HUD overlay controls and interactive elements (RT-06)
    if (target?.closest(".bf-hud-layer, .bf-nodrag, input, textarea, select, button, a, [contenteditable='true']")) {
      return;
    }

    const isMiddleButton = event.button === 1;
    const isSpacePan = event.button === 0 && this.isSpacePressed;
    const isBackgroundDrag =
      event.button === 0 &&
      !event.shiftKey &&
      !target?.closest(".bf-node");

    if (!isMiddleButton && !isSpacePan && !isBackgroundDrag) {
      return;
    }

    event.preventDefault();
    this.isPanning = true;
    this.activePointerId = event.pointerId;
    this.lastPointerX = event.clientX;
    this.lastPointerY = event.clientY;

    this.container.setPointerCapture(event.pointerId);
    this.container.classList.add("bf-panning");
  };

  private readonly onPointerMove = (event: PointerEvent): void => {
    if (!this.isPanning || event.pointerId !== this.activePointerId) {
      return;
    }

    const dx = event.clientX - this.lastPointerX;
    const dy = event.clientY - this.lastPointerY;
    this.lastPointerX = event.clientX;
    this.lastPointerY = event.clientY;

    if (dx !== 0 || dy !== 0) {
      this.coords.panBy(dx, dy);
      this.syncNodesLayerTransform();
      this.requestRender();
    }
  };

  private readonly onPointerUp = (event: PointerEvent): void => {
    if (!this.isPanning || event.pointerId !== this.activePointerId) {
      return;
    }

    this.isPanning = false;
    this.activePointerId = null;
    this.container.classList.remove("bf-panning");

    if (this.container.hasPointerCapture(event.pointerId)) {
      this.container.releasePointerCapture(event.pointerId);
    }

    this.notifyViewportChanged();
  };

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
