import type { ReactNode } from 'react';
import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { WRAP_TEXT_COLUMN } from '@/shared/ui/DataTable/wrapTextColumns';
import { GovernedOperationStatusCell } from './GovernedOperationStatusCell';
import type { GovernedQueryReadiness } from '@/shared/governed-operations/governedEntityState';

export interface GovernanceTasksColumnOptions<Row extends GridValidRowModel> {
  getOperations: (row: Row) => readonly GovernedOperationSummary[] | undefined;
  getDeletionPending?: (row: Row) => boolean | undefined;
  getDeletionTaskId?: (row: Row) => string | number | null | undefined;
  renderFallback?: (row: Row) => ReactNode;
  multipleOperationsPresentation?: 'first-and-count' | 'bundle';
  readiness?: GovernedQueryReadiness;
  columnWidth?: number;
}

export function createGovernanceTasksColumn<Row extends GridValidRowModel>({
  getOperations,
  getDeletionPending,
  getDeletionTaskId,
  renderFallback,
  multipleOperationsPresentation,
  columnWidth = 235,
}: GovernanceTasksColumnOptions<Row>): GridColDef<Row> {
  return {
    ...WRAP_TEXT_COLUMN,
    field: 'governance',
    headerName: 'Tareas pendientes',
    minWidth: columnWidth,
    flex: 0,
    sortable: false,
    filterable: false,
    disableColumnMenu: true,
    renderCell: ({ row }) => {
      const operations = getOperations(row) ?? [];
      if (operations.length === 0) {
        const fallback = renderFallback?.(row);
        if (fallback) return fallback;
      }

      return (
        <GovernedOperationStatusCell
          operations={operations}
          deletionPending={getDeletionPending?.(row)}
          deletionTaskId={getDeletionTaskId?.(row)}
          multipleOperationsPresentation={multipleOperationsPresentation}
        />
      );
    },
  };
}
