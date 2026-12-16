export interface Viewport {
  x: number;
  y: number;
  zoom: number;
}

export type BackgroundVariant = "Dots" | "Lines" | "Cross" | "None";

export interface BackgroundOptions {
  variant: BackgroundVariant;
  gap: number;
  color: string;
  showOrigin?: boolean;
}

export interface NodeSnapshot {
  id: string;
  x: number;
  y: number;
  width: number;
  height: number;
  isSelected: boolean;
}

export interface EdgeSnapshot {
  id: string;
  sourceNodeId: string;
  sourcePortId: string;
  targetNodeId: string;
  targetPortId: string;
  type: string;
  animated: boolean;
  isSelected: boolean;
}

export interface GraphBatch {
  version: number;
  viewport?: Viewport | null;
  nodes?: NodeSnapshot[] | null;
  edges?: EdgeSnapshot[] | null;
}

export interface EngineOptions {
  viewport: Viewport;
  background: BackgroundOptions;
  minZoom: number;
  maxZoom: number;
}

export interface DotNetObjectRef {
  invokeMethodAsync<T = unknown>(methodName: string, ...args: unknown[]): Promise<T>;
}

export interface Point {
  x: number;
  y: number;
}
