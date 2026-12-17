import type { Rect } from "./Types";

interface SpatialEntry {
  id: string;
  minX: number;
  minY: number;
  maxX: number;
  maxY: number;
  cells: string[];
}

/**
 * Spatial Hash Grid (RT-08) providing O(1) amortized updates when dragging nodes
 * and fast AABB queries for hit-testing, marquee selection, and frustum culling.
 */
export class SpatialIndex {
  private readonly cellSize: number;
  private readonly cells = new Map<string, Set<string>>();
  private readonly entries = new Map<string, SpatialEntry>();

  constructor(cellSize = 256) {
    this.cellSize = Math.max(32, cellSize);
  }

  public get size(): number {
    return this.entries.size;
  }

  public upsert(id: string, x: number, y: number, width: number, height: number): void {
    const minX = x;
    const minY = y;
    const maxX = x + Math.max(1, width);
    const maxY = y + Math.max(1, height);

    const existing = this.entries.get(id);
    if (existing) {
      if (
        existing.minX === minX &&
        existing.minY === minY &&
        existing.maxX === maxX &&
        existing.maxY === maxY
      ) {
        return;
      }
      this.removeFromCells(existing);
    }

    const startCol = Math.floor(minX / this.cellSize);
    const endCol = Math.floor(maxX / this.cellSize);
    const startRow = Math.floor(minY / this.cellSize);
    const endRow = Math.floor(maxY / this.cellSize);

    const cellKeys: string[] = [];
    for (let col = startCol; col <= endCol; col++) {
      for (let row = startRow; row <= endRow; row++) {
        const key = `${col}:${row}`;
        cellKeys.push(key);
        let bucket = this.cells.get(key);
        if (!bucket) {
          bucket = new Set<string>();
          this.cells.set(key, bucket);
        }
        bucket.add(id);
      }
    }

    this.entries.set(id, { id, minX, minY, maxX, maxY, cells: cellKeys });
  }

  public remove(id: string): void {
    const existing = this.entries.get(id);
    if (!existing) return;
    this.removeFromCells(existing);
    this.entries.delete(id);
  }

  public queryRect(rect: Rect): string[] {
    if (this.entries.size === 0) {
      return [];
    }

    const startCol = Math.floor(rect.minX / this.cellSize);
    const endCol = Math.floor(rect.maxX / this.cellSize);
    const startRow = Math.floor(rect.minY / this.cellSize);
    const endRow = Math.floor(rect.maxY / this.cellSize);

    // At very low zoom levels a viewport spans thousands of grid cells;
    // scanning entries directly avoids allocating thousands of cell key strings.
    const cellCount = (endCol - startCol + 1) * (endRow - startRow + 1);
    if (cellCount > this.entries.size) {
      const results: string[] = [];
      for (const entry of this.entries.values()) {
        if (
          entry.maxX >= rect.minX &&
          entry.minX <= rect.maxX &&
          entry.maxY >= rect.minY &&
          entry.minY <= rect.maxY
        ) {
          results.push(entry.id);
        }
      }
      return results;
    }

    const matched = new Set<string>();

    for (let col = startCol; col <= endCol; col++) {
      for (let row = startRow; row <= endRow; row++) {
        const bucket = this.cells.get(`${col}:${row}`);
        if (!bucket) continue;

        for (const id of bucket) {
          if (matched.has(id)) continue;
          const entry = this.entries.get(id);
          if (!entry) continue;

          if (
            entry.maxX >= rect.minX &&
            entry.minX <= rect.maxX &&
            entry.maxY >= rect.minY &&
            entry.minY <= rect.maxY
          ) {
            matched.add(id);
          }
        }
      }
    }

    return Array.from(matched);
  }

  public queryPoint(x: number, y: number): string[] {
    return this.queryRect({ minX: x, minY: y, maxX: x, maxY: y });
  }

  public clear(): void {
    this.cells.clear();
    this.entries.clear();
  }

  private removeFromCells(entry: SpatialEntry): void {
    for (const key of entry.cells) {
      const bucket = this.cells.get(key);
      if (!bucket) continue;
      bucket.delete(entry.id);
      if (bucket.size === 0) {
        this.cells.delete(key);
      }
    }
  }
}
