import { EyeOff } from 'lucide-react';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import type { DataTableColDef, DataTableRenderCellParams } from '@/shared/ui/DataTable/DataTable.types';
import type { ReportSortDirection, ReportSortState } from '../../reportsCatalogTypes';
import { renderReportCell } from './reportCellPresenters';
import type { ReportDisplayColumn, ReportTableRow } from './reportTableTypes';

interface ReportTableInteractions {
  sort: ReportSortState;
  onSortChange: (field: string, direction: ReportSortDirection | null) => void;
  onHideColumns?: (keys: string[]) => void;
}

export function reportDataTableColumns(
  columns: ReportDisplayColumn[],
  interactions: ReportTableInteractions,
): DataTableColDef<ReportTableRow>[] {
  return columns.map(column => ({
    field: column.key,
    headerName: column.label,
    minWidth: column.minWidth,
    width: column.width,
    flex: column.flex,
    pinned: column.pinned,
    align: column.align,
    headerAlign: column.align,
    sortable: column.sortable !== false,
    renderHeader: () => <SortableColumnButton
      label={column.label}
      field={column.key}
      align={column.align}
      sort={interactions.sort}
      onSort={column.sortable === false
        ? undefined
        : field => interactions.onSortChange(
          field,
          interactions.sort?.field === field && interactions.sort.direction === 'asc' ? 'desc' : 'asc',
        )}
      menuActions={interactions.onHideColumns
        ? [{
          id: 'hide-column',
          label: 'Ocultar columna',
          icon: <EyeOff className="size-3.5" aria-hidden="true" />,
          disabled: column.required === true || columns.length <= 1,
          onSelect: () => interactions.onHideColumns?.([...column.sourceKeys]),
        }]
        : []}
    />,
    renderCell: (params: DataTableRenderCellParams<ReportTableRow>) => renderReportCell(column, params.row),
  }));
}
