import type { GridColDef } from '@mui/x-data-grid';
import { ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { ExpandableResultCell } from '@/shared/ui/ExpandableResultCell/ExpandableResultCell';
import { AuditResultPill } from './AuditPills';
import {
  displayUser,
  formatAction,
  formatCategory,
  formatEntity,
  formatModule,
  friendlyMessage,
  type AuditLog,
} from '../auditModel';

interface AuditColumnsOptions {
  sort: ColumnSort | null;
  onSort: (field: string) => void;
  onView: (row: AuditLog) => void;
}

const sortableHeader = (label: string, field: string, options: AuditColumnsOptions) => (
  <SortableColumnButton label={label} field={field} sort={options.sort} onSort={options.onSort} />
);

export function createAuditColumns(options: AuditColumnsOptions): GridColDef<AuditLog>[] {
  return [
    {
      field: 'timestamp',
      headerName: 'Fecha',
      renderHeader: () => sortableHeader('Fecha', 'timestamp', options),
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }) => <TableDateCell value={row.timestamp} />,
    },
    {
      field: 'action',
      headerName: 'Acción',
      renderHeader: () => sortableHeader('Acción', 'action', options),
      minWidth: 245,
      flex: 1.2,
      renderCell: ({ row }) => (
        <CellTextStack primary={formatAction(row.action, row.isPersonCreationReservation)} secondary={row.eventCode || undefined} />
      ),
    },
    {
      field: 'username',
      headerName: 'Usuario',
      renderHeader: () => sortableHeader('Usuario', 'username', options),
      minWidth: 190,
      flex: 0.9,
      renderCell: ({ row }) => (
        <CellTextStack primary={displayUser(row.username)} secondary={row.ipAddress?.trim() || 'Sin IP'} />
      ),
    },
    {
      field: 'category',
      headerName: 'Categoría',
      renderHeader: () => sortableHeader('Categoría', 'category', options),
      minWidth: 190,
      flex: 0.85,
      renderCell: ({ row }) => (
        <CellTextStack primary={formatCategory(row.category)} secondary={formatModule(row.module)} />
      ),
    },
    {
      field: 'targetEntityType',
      headerName: 'Entidad',
      renderHeader: () => sortableHeader('Entidad', 'targetEntityType', options),
      minWidth: 220,
      flex: 1,
      renderCell: ({ row }) => {
        const entity = formatEntity(row.targetEntityType);
        return <CellTextStack
          primary={entity}
          secondary={row.targetEntityPublicId ? `ID: ${row.targetEntityPublicId}` : 'Sin identificador público'}
          primaryClassName="text-sm font-normal text-primary-color"
        />;
      },
    },
    /* {
      field: 'severity',
      headerName: 'Severidad',
      renderHeader: () => sortableHeader('Severidad', 'severity', options),
      minWidth: 135,
      width: 135,
      renderCell: ({ row }) => <AuditSeverityPill severity={row.severity} />,
    }, */
    {
      field: 'message',
      headerName: 'Cambio y motivo',
      minWidth: 320,
      flex: 1.45,
      sortable: false,
      renderCell: ({ row }) => {
        const summary = row.changeSummary?.trim() || friendlyMessage(row);
        const reason = row.justification?.trim()
          ? `Motivo: ${row.justification.trim()}`
          : row.changeSummary ? 'Sin motivo registrado' : '';
        return <ExpandableResultCell lines={[summary, reason].filter(Boolean)} />;
      },
    },
    {
      field: 'result',
      headerName: 'Resultado',
      renderHeader: () => sortableHeader('Resultado', 'result', options),
      minWidth: 135,
      width: 135,
      renderCell: ({ row }) => <AuditResultPill result={row.result} />,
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
              onClick={() => options.onView(row)}
            />,
          ]}
        />
      ),
    },
  ];
}
