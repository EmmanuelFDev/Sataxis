import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import type { GridColDef } from '@mui/x-data-grid';
import { Download } from 'lucide-react';
import { ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import {
  formatLabel,
  hasDownloadableEvidence,
} from '../domain/reportRunPresentation';
import type { ReportRun } from '../domain/reportRunTypes';
import { ReportRunStatusPill } from './ReportRunStatusPill';
import { Pill } from '@/shared/ui/Pill/Pill';

interface ReportsHistoryColumnsOptions {
  sort: ColumnSort | null;
  onSort: (field: string) => void;
  onView: (row: ReportRun) => void;
  onDownload?: (row: ReportRun) => void;
  downloadingId: string | null;
}

const sortableHeader = (label: string, field: string, options: ReportsHistoryColumnsOptions) => (
  <SortableColumnButton label={label} field={field} sort={options.sort} onSort={options.onSort} />
);

export function createReportsHistoryColumns(options: ReportsHistoryColumnsOptions): GridColDef<ReportRun>[] {
  return [
    {
      field: 'reportCode',
      headerName: 'Reporte',
      renderHeader: () => sortableHeader('Reporte', 'report', options),
      minWidth: 250,
      flex: 1.2,
      renderCell: ({ row }) => (
        <CellTextStack primary={row.reportName} secondary={row.runNumber} />
      ),
    },
    {
      field: 'entityType',
      headerName: 'Pertenece a',
      renderHeader: () => sortableHeader('Pertenece a', 'context', options),
      minWidth: 230,
      flex: 1.05,
      valueGetter: (_value, row) => row.entityLabel,
      renderCell: ({ row }) => <span className="text-sm font-normal text-primary-color">{row.entityLabel}</span>,
    },
    {
      field: 'requestedAt',
      headerName: 'Solicitado',
      renderHeader: () => sortableHeader('Solicitado', 'requestedAt', options),
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }) => <TableDateCell value={row.requestedAt} fallback="-" />,
    },
    {
      field: 'completedAt',
      headerName: 'Finalizado',
      renderHeader: () => sortableHeader('Finalizado', 'completedAt', options),
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }) => <TableDateCell value={row.completedAt} fallback="-" />,
    },
    {
      field: 'format',
      headerName: 'Formato',
      renderHeader: () => sortableHeader('Formato', 'format', options),
      minWidth: 125,
      width: 125,
      renderCell: ({ row }) => (
        <Pill >
          {formatLabel(row.format, row.contentType)}
        </Pill>
      ),
    },
    createGovernanceTasksColumn<ReportRun>({ getOperations: row => visibleEntityOperations(row) }),
    {
      field: 'status',
      headerName: 'Estado',
      renderHeader: () => sortableHeader('Estado', 'status', options),
      minWidth: 155,
      width: 155,
      renderCell: ({ row }) => <ReportRunStatusPill status={row.status} />,
    },
    {
      field: 'actions',
      headerName: '',
      width: 64,
      minWidth: 64,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      renderCell: ({ row }) => (
        <TableButtonDropdown
          headerMode="none"
          buttons={[
            <ViewDetailButton
              key="view"
              label="Ver detalle"
              onClick={event => {
                event?.stopPropagation();
                options.onView(row);
              }}
            />,
            ...(options.onDownload ? [
              <DropdownListItem
                key="download"
                icon={<Download className="size-4" />}
                label={options.downloadingId === row.id ? 'Descargando…' : 'Descargar archivo'}
                isDisabled={!hasDownloadableEvidence(row) || options.downloadingId !== null}
                onClick={event => {
                  event?.stopPropagation();
                  options.onDownload?.(row);
                }}
              />,
            ] : []),
          ]}
        />
      ),
    },
  ];
}
