// @vitest-environment jsdom
import { cleanup, fireEvent, render, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { DataTable } from './DataTable';
import type { DataTableColDef } from './DataTable.types';

type Row = { id: string; name: string; detail: string };

const columns: DataTableColDef<Row>[] = [
  { field: 'name', headerName: 'Nombre', flex: 1, minWidth: 120 },
  { field: 'detail', headerName: 'Detalle', flex: 1, minWidth: 120 },
];

const rows: Row[] = [{ id: '1', name: 'Elemento', detail: 'Texto extenso que no debe modificar el ancho total' }];

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe('DataTable layout', () => {
  it('fija el contenido al ancho del contenedor cuando el scroll horizontal está deshabilitado', () => {
    const { container } = render(
      <div style={{ height: 300, width: 700 }}>
        <DataTable rows={rows} columns={columns} virtualization="off" disableHorizontalScroll />
      </div>,
    );

    const content = container.querySelector('.overflow-x-hidden > .relative');
    expect((content as HTMLElement | null)?.style.width).toBe('100%');
    expect(content?.classList.contains('w-max')).toBe(false);
  });

  it('deriva un ancho mínimo estable de las columnas cuando permite scroll horizontal', () => {
    const { container, rerender } = render(
      <div style={{ height: 300, width: 700 }}>
        <DataTable rows={rows} columns={columns} virtualization="off" />
      </div>,
    );

    const content = container.querySelector('.overflow-auto > .relative');
    expect((content as HTMLElement | null)?.style.width).toBe('max(100%, 240px)');
    expect(content?.classList.contains('w-max')).toBe(false);

    rerender(
      <div style={{ height: 300, width: 700 }}>
        <DataTable rows={[]} columns={columns} virtualization="off" />
      </div>,
    );
    expect((container.querySelector('.overflow-auto > .relative') as HTMLElement | null)?.style.width)
      .toBe('max(100%, 240px)');
  });

  it('centra el estado vacío contra el viewport visible en la navegación horizontal', () => {
    const { getByTestId } = render(
      <div style={{ height: 300, width: 700 }}>
        <DataTable
          rows={[]}
          columns={columns}
          virtualization="off"
          horizontalNavigation="viewport"
        />
      </div>,
    );

    const overlay = getByTestId('data-table-viewport-empty-overlay');
    expect(overlay.classList.contains('absolute')).toBe(true);
    expect(overlay.classList.contains('inset-x-0')).toBe(true);
    expect(overlay.classList.contains('bottom-0')).toBe(true);
    expect(overlay.style.top).toBe('40px');
  });

  it('reserva la rueda vertical para el desplazamiento vertical y acepta gestos horizontales explícitos', () => {
    const { container } = render(
      <div style={{ height: 300, width: 300 }}>
        <DataTable rows={rows} columns={columns} virtualization="off" horizontalNavigation="viewport" />
      </div>,
    );
    const viewport = container.querySelector('[role="region"]') as HTMLDivElement;
    const header = container.querySelector('.MuiDataGrid-columnHeaders') as HTMLElement;
    const body = container.querySelector('.MuiDataGrid-row') as HTMLElement;
    Object.defineProperty(viewport, 'clientWidth', { configurable: true, value: 300 });
    Object.defineProperty(viewport, 'scrollWidth', { configurable: true, value: 900 });

    fireEvent.wheel(header, { deltaY: 80 });
    expect(viewport.scrollLeft).toBe(0);

    fireEvent.wheel(body, { deltaY: 60 });
    expect(viewport.scrollLeft).toBe(0);

    fireEvent.wheel(body, { deltaX: 50 });
    expect(viewport.scrollLeft).toBe(50);

    fireEvent.wheel(body, { deltaY: 40, shiftKey: true });
    expect(viewport.scrollLeft).toBe(90);
  });

  it('no inicia navegación horizontal desde una columna fija', () => {
    const pinnedColumns: DataTableColDef<Row>[] = [
      { field: 'name', headerName: 'Nombre', width: 120, pinned: 'left' },
      { field: 'detail', headerName: 'Detalle', width: 400 },
    ];
    const { container } = render(
      <div style={{ height: 300, width: 300 }}>
        <DataTable rows={rows} columns={pinnedColumns} virtualization="off" horizontalNavigation="viewport" />
      </div>,
    );
    const viewport = container.querySelector('[role="region"]') as HTMLDivElement;
    const pinnedHeader = container.querySelector('.data-table-pinned-header') as HTMLElement;
    Object.defineProperty(viewport, 'clientWidth', { configurable: true, value: 300 });
    Object.defineProperty(viewport, 'scrollWidth', { configurable: true, value: 520 });

    fireEvent.wheel(pinnedHeader, { deltaY: 80 });
    fireEvent.mouseDown(pinnedHeader, { button: 1, clientX: 50, clientY: 30 });

    expect(viewport.scrollLeft).toBe(0);
    expect(document.documentElement.classList.contains('data-table-middle-auto-scroll-active')).toBe(false);
  });

  it('desplaza al final sólo cuando se agrega una columna y la opción está habilitada', async () => {
    const initialColumns = columns.slice(0, 1);
    const { container, rerender } = render(
      <div style={{ height: 300, width: 300 }}>
        <DataTable
          rows={rows}
          columns={initialColumns}
          virtualization="off"
          horizontalNavigation="viewport"
          scrollToEndOnColumnAdd
        />
      </div>,
    );
    const viewport = container.querySelector('[role="region"]') as HTMLDivElement;
    Object.defineProperty(viewport, 'clientWidth', { configurable: true, value: 300 });
    Object.defineProperty(viewport, 'scrollWidth', { configurable: true, value: 620 });
    const scrollTo = vi.fn();
    viewport.scrollTo = scrollTo;

    rerender(
      <div style={{ height: 300, width: 300 }}>
        <DataTable
          rows={rows}
          columns={columns}
          virtualization="off"
          horizontalNavigation="viewport"
          scrollToEndOnColumnAdd
        />
      </div>,
    );

    await waitFor(() => expect(scrollTo).toHaveBeenCalledWith({ left: 320, behavior: 'smooth' }));
  });
});
