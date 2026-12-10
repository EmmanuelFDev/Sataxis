import { describe, expect, it } from 'vitest';
import type { DataTableColDef } from '../DataTable.types';
import { applyPinnedColumnLayout, pinnedColumnsWidth } from './pinnedColumns';

describe('pinnedColumns', () => {
  it('calcula offsets estables y límites para ambos lados', () => {
    const columns: DataTableColDef[] = [
      { field: 'fecha', width: 120, pinned: 'left' },
      { field: 'accion', minWidth: 180, pinned: 'left' },
      { field: 'detalle', minWidth: 240 },
      { field: 'motivo', minWidth: 200 },
      { field: 'resultado', width: 130, pinned: 'right' },
    ];

    const result = applyPinnedColumnLayout(columns) as DataTableColDef[];

    expect(result[0]).toMatchObject({ width: 120, pinnedOffset: 0, pinnedBoundary: false, resizable: false });
    expect(result[1]).toMatchObject({ width: 180, pinnedOffset: 120, pinnedBoundary: true, resizable: false });
    expect(result[4]).toMatchObject({ width: 130, pinnedOffset: 0, pinnedBoundary: true, resizable: false });
    expect(pinnedColumnsWidth(result, 'left')).toBe(300);
    expect(pinnedColumnsWidth(result, 'right')).toBe(130);
  });

  it('lleva los identificadores fijados al frente y el estado al final', () => {
    const columns: DataTableColDef[] = [
      { field: 'fecha', width: 120 },
      { field: 'detalle', minWidth: 240 },
      { field: 'identificador', width: 180, pinned: 'left' },
      { field: 'estado', width: 130, pinned: 'right' },
      { field: 'motivo', minWidth: 200 },
    ];

    const result = applyPinnedColumnLayout(columns) as DataTableColDef[];

    expect(result.map(column => column.field)).toEqual([
      'identificador',
      'fecha',
      'detalle',
      'motivo',
      'estado',
    ]);
    expect(result[0]).toMatchObject({ pinned: 'left', pinnedOffset: 0, pinnedBoundary: true });
    expect(result.at(-1)).toMatchObject({ pinned: 'right', pinnedOffset: 0, pinnedBoundary: true });
  });
});
