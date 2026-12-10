import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { DataTableHeader } from './DataTableHeader';
import type { DataTableColDef } from '../DataTable.types';

describe('DataTableHeader', () => {
  it('mantiene dentro de la tabla el separador de la última columna', () => {
    const columns: DataTableColDef[] = [
      { field: 'primera', headerName: 'Primera', minWidth: 120 },
      { field: 'ultima', headerName: 'Última', minWidth: 120 },
    ];

    const html = renderToStaticMarkup(
      <DataTableHeader columns={columns} gridTemplateColumns="1fr 1fr" />,
    );

    expect(html).toContain('right-[-7px]');
    expect(html).toContain('right-0');
    expect(html.indexOf('right-[-7px]')).toBeLessThan(html.indexOf('right-0'));
  });

  it('integra la navegación horizontal en los límites de las columnas fijas', () => {
    const columns: DataTableColDef[] = [
      { field: 'fecha', headerName: 'Fecha', width: 120, pinned: 'left', pinnedOffset: 0 },
      { field: 'accion', headerName: 'Acción', width: 180, pinned: 'left', pinnedOffset: 120, pinnedBoundary: true },
      { field: 'detalle', headerName: 'Detalle', minWidth: 200 },
      { field: 'resultado', headerName: 'Resultado', width: 120, pinned: 'right', pinnedOffset: 0, pinnedBoundary: true },
    ];

    const html = renderToStaticMarkup(
      <DataTableHeader
        columns={columns}
        gridTemplateColumns="120px 180px 200px 120px"
        horizontalNavigation={{
          canNavigateLeft: true,
          canNavigateRight: true,
          onNavigateLeft: () => undefined,
          onNavigateRight: () => undefined,
        }}
      />,
    );

    expect(html).toContain('aria-label="Ver columnas anteriores"');
    expect(html).toContain('aria-label="Ver más columnas"');
    expect(html).toContain('data-horizontal-navigation-tour-arrow="previous"');
    expect(html).toContain('data-horizontal-navigation-tour-arrow="next"');
    expect(html).toContain('data-horizontal-navigation-pointer-shield');
    expect(html).toContain('z-[120]');
    expect(html).toContain('data-table-pinned-boundary-left');
    expect(html).toContain('data-table-pinned-boundary-right');
    expect(html).toContain('text-[var(--table-header-color)]');
  });
});
