import { useMemo } from 'react';
import { FileText } from 'lucide-react';
import { DataTable } from '@/shared/ui/DataTable/DataTable';
import type { DataTableRowGrouping } from '@/shared/ui/DataTable/DataTable.types';
import type { DataTableHorizontalNavigation } from '@/shared/ui/DataTable/DataTable.types';
import type { ReportSortDirection, ReportSortState } from '../../reportsCatalogTypes';
import { reportDataTableColumns } from './reportDataTableColumns';
import type { ReportDisplayColumn, ReportTableRow } from './reportTableTypes';

const REPORT_HORIZONTAL_NAVIGATION_TOUR = {
  storageKey: 'sataxis:reports:horizontal-navigation-tour:v1',
} as const;

export function ReportNoRowsOverlay() {
  return <div className="flex min-h-[300px] w-full min-w-0 flex-1 flex-col items-center justify-center bg-muted/20 p-12 text-center">
    <FileText className="mb-2 size-8 text-secondary-color/50" />
    <strong className="text-sm text-primary-color">No se encontraron registros en el rango seleccionado</strong>
    <p className="mt-1 text-xs text-secondary-color">Modificá los filtros de búsqueda o ampliá el rango de fechas para ver resultados.</p>
  </div>;
}

export function ReportDataTable({
  rows,
  columns,
  loading,
  sort,
  onSortChange,
  onHideColumns,
  onRowClick,
  rowGrouping,
  horizontalNavigation = 'native',
}: {
  rows: ReportTableRow[];
  columns: ReportDisplayColumn[];
  loading: boolean;
  sort: ReportSortState;
  onSortChange: (field: string, direction: ReportSortDirection | null) => void;
  onHideColumns?: (keys: string[]) => void;
  onRowClick?: (row: ReportTableRow) => void;
  rowGrouping?: DataTableRowGrouping<ReportTableRow>;
  horizontalNavigation?: DataTableHorizontalNavigation;
}) {
  const tableColumns = useMemo(
    () => reportDataTableColumns(columns, { sort, onSortChange, onHideColumns }),
    [columns, onHideColumns, onSortChange, sort],
  );

  return <div className="flex h-full min-h-[300px] min-w-0 flex-1 overflow-hidden">
    <DataTable
      rows={rows}
      columns={tableColumns}
      getRowId={row => row._rowId}
      loading={loading}
      rowHeight="auto"
      rowDividers
      rowGrouping={rowGrouping}
      onRowClick={onRowClick}
      size="full"
      disableHorizontalScroll={false}
      horizontalNavigation={horizontalNavigation}
      scrollToEndOnColumnAdd
      horizontalNavigationTour={horizontalNavigation === 'viewport'
        ? REPORT_HORIZONTAL_NAVIGATION_TOUR
        : undefined}
      slots={{ noRowsOverlay: ReportNoRowsOverlay }}
      className="h-full min-h-0 flex-1 !rounded-none !border-0 !bg-transparent"
    />
  </div>;
}
