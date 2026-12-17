export interface Viewport {
  x: number;
  y: number;
  zoom: number;
}

export type BackgroundVariant = "Dots" | "Lines" | "Cross" | "None";
export type PortType = "Input" | "Output";
export type PortAlignment = "Left" | "Right" | "Top" | "Bottom";
export type EdgeType = "Bezier" | "SmoothStep" | "Straight";
export type NodeExecutionState =
  | "Idle"
  | "Queued"
  | "Running"
  | "Completed"
  | "Error"
  | "Stale";

export interface BackgroundOptions {
  variant: BackgroundVariant;
  gap: number;
  color: string;
  showOrigin?: boolean;
}

export interface SnapOptions {
  enabled: boolean;
  gridSize: number;
}

export interface ConnectionOptions {
  preventCycles: boolean;
  defaultEdgeType: EdgeType;
}

export interface MinimapOptions {
  nodeColor: string;
  selectedNodeColor: string;
  maskColor: string;
  viewportStrokeColor: string;
}

export interface VirtualizationOptions {
  enabled: boolean;
  bufferPx: number;
  lodZoomThreshold: number;
  maxMountedNodes: number;
}

export interface VisibilityChangedPayload {
  nodeIds: string[];
  isLodActive: boolean;
  totalNodes: number;
}

export interface PortSnapshot {
  id: string;
  nodeId: string;
  type: PortType;
  alignment: PortAlignment;
  dataType: string;
  maxConnections: number;
}

export interface NodeSnapshot {
  id: string;
  x: number;
  y: number;
  width: number;
  height: number;
  isSelected: boolean;
  ports: PortSnapshot[];
  executionState?: NodeExecutionState;
  executionProgress?: number | null;
}

export interface EdgeSnapshot {
  id: string;
  sourceNodeId: string;
  sourcePortId: string;
  targetNodeId: string;
  targetPortId: string;
  type: EdgeType;
  animated: boolean;
  isSelected: boolean;
  label?: string | null;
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
  snap: SnapOptions;
  connection: ConnectionOptions;
  virtualization?: VirtualizationOptions;
  minZoom: number;
  maxZoom: number;
}

export interface NodeMovedPayload {
  id: string;
  newX: number;
  newY: number;
}

export interface NodeResizedPayload {
  id: string;
  width: number;
  height: number;
}

export interface ConnectionPayload {
  sourceNodeId: string;
  sourcePortId: string;
  targetNodeId: string;
  targetPortId: string;
}

export interface SelectionPayload {
  nodeIds: string[];
  edgeIds: string[];
}

export interface DeleteSelectionPayload {
  nodeIds: string[];
  edgeIds: string[];
}

export interface PreviewWire {
  srcX: number;
  srcY: number;
  tgtX: number;
  tgtY: number;
  srcAlign: PortAlignment;
  tgtAlign: PortAlignment;
  edgeType: EdgeType;
  status: "neutral" | "valid" | "invalid";
}

export interface DotNetObjectRef {
  invokeMethodAsync<T = unknown>(methodName: string, ...args: unknown[]): Promise<T>;
}

export interface Point {
  x: number;
  y: number;
}

export interface Rect {
  minX: number;
  minY: number;
  maxX: number;
  maxY: number;
}
