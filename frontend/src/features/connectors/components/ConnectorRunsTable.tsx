import { useMemo } from 'react';
import type { GridValidRowModel } from '@mui/x-data-grid';
import { t } from '@/utils/display';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { DataTable } from '@/shared/ui/DataTable/DataTable';
import type {
  DataTableColDef,
  DataTableRenderCellParams,
} from '@/shared/ui/DataTable/DataTable.types';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { Pagination, type PaginationProps } from '@/shared/ui/Pagination/Pagination';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { ViewDetailButton } from '@/components/shared/actions/TableActions';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { ExpandableResultCell } from '@/shared/ui/ExpandableResultCell/ExpandableResultCell';
import { connectorExecutionSummary } from '@/shared/diagnostics/externalOperationDiagnostic';
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip';
import { Ban, CircleCheck, CircleHelp, CircleX, Clock3, Loader2, TriangleAlert } from 'lucide-react';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import type { ConnectorRunWarning } from '../connectorTypes';

export interface ConnectorRunRow extends GridValidRowModel {
  id?: unknown;
  runNumber?: string;
  status?: string;
  recordsRead?: number;
  recordsNormalized?: number;
  errorCount?: number;
  warningCount?: number;
  warnings?: readonly ConnectorRunWarning[] | null;
  summary?: string;
  startedAt?: string;
  finishedAt?: string | null;
}

export interface ConnectorRunsTableProps<T extends ConnectorRunRow> {
  runs: T[];
  onOpenOutput: (run: T) => void;
  sort?: ColumnSort | null;
  onSort?: (field: string) => void;
  loading?: boolean;
  pagination?: PaginationProps;
  search?: string;
  onSearchChange?: (value: string) => void;
  status?: string;
  onStatusChange?: (value: string) => void;
}

export type ConnectorRunStatusGroupType = 'failed' | 'running' | 'warning' | 'completed' | 'other';

export function resolveStatusGroup(
  status?: string,
  errorCount?: number,
  warningCount?: number,
): ConnectorRunStatusGroupType {
  const s = (status ?? '').toLowerCase().trim();
  if (s === 'failed' || s === 'error' || s === 'fallida' || s === 'fallido' || s === 'falladas') return 'failed';
  if (s === 'running' || s === 'queued' || s === 'pending' || s === 'en ejecución' || s === 'ejecutando' || s === 'encolada') return 'running';
  if (
    s === 'completedwithwarnings' ||
    s === 'warning' ||
    s === 'advertencia' ||
    s === 'completadaconadvertencias' ||
    s === 'completada con advertencias' ||
    ((typeof errorCount === 'number' && errorCount > 0) || (typeof warningCount === 'number' && warningCount > 0))
      && (s === 'completed' || s === 'completada' || s === 'success')
  ) {
    return 'warning';
  }
  if (s === 'completed' || s === 'success' || s === 'completada' || s === 'exitosa') return 'completed';
  return 'other';
}

const PRIMARY_CLASS = 'text-sm font-normal text-primary-color';
const SECONDARY_CLASS = 'text-xs font-normal text-secondary-color';
const formatCount = (count: number, singular: string, plural: string) => `${count} ${count === 1 ? singular : plural}`;

function ConnectorRunsNoRowsOverlay({ search }: { search?: string }) {
  const term = search?.trim();
  return (
    <div className="flex h-full min-h-[160px] w-full items-center justify-center p-6 text-center">
      <p className="m-0 text-sm font-normal text-secondary-color">
        {term ? `No se encontraron ejecuciones para “${term}”.` : 'No hay ejecuciones para mostrar.'}
      </p>
    </div>
  );
}

const CONNECTOR_RUN_STATUS_FILTER_OPTIONS = [
  { value: '', label: 'Todos los estados' },
  { value: 'Pending', label: 'Pendiente', icon: <Clock3 className="size-3.5 text-info" /> },
  { value: 'Running', label: 'En ejecución', icon: <Loader2 className="size-3.5 text-info" /> },
  { value: 'Completed', label: 'Completada', icon: <CircleCheck className="size-3.5 text-success" /> },
  { value: 'CompletedWithWarnings', label: 'Completada con advertencias', icon: <TriangleAlert className="size-3.5 text-amber-500 dark:text-amber-400" /> },
  { value: 'Failed', label: 'Fallida', icon: <CircleX className="size-3.5 text-destructive" /> },
  { value: 'Cancelled', label: 'Cancelada', icon: <Ban className="size-3.5 text-secondary-color" /> },
] as const;

export function ConnectorRunWarningsSummary({ warnings = [], warningCount }: {
  warnings?: readonly ConnectorRunWarning[] | null;
  warningCount: number;
}) {
  if (warningCount <= 0) return null;
  const firstWarning = warnings?.[0];
  const additionalCount = Math.max(warningCount, warnings?.length ?? 0) - 1;
  const label = firstWarning
    ? `${firstWarning.title}${additionalCount > 0 ? ` +${additionalCount}` : ''}`
    : formatCount(warningCount, 'advertencia', 'advertencias');

  if (!warnings?.length) return <span>{label}</span>;
  return (
    <Tooltip>
      <TooltipTrigger render={(
        <span className="inline-flex min-w-0 cursor-help items-center text-amber-600 dark:text-amber-400">
          <span className="truncate">{label}</span>
        </span>
      )} />
      <TooltipContent side="top" className="max-w-96 p-3">
        <div className="flex max-h-64 flex-col gap-2 overflow-y-auto overscroll-contain">
          {warnings.map((warning, index) => (
            <div key={`${warning.code}-${index}`} className="min-w-0">
              <p className="text-xs font-semibold">{warning.title}</p>
              {warning.message && <p className="mt-0.5 text-xs font-normal opacity-80">{warning.message}</p>}
            </div>
          ))}
        </div>
      </TooltipContent>
    </Tooltip>
  );
}

function ConnectorRunStatusIcon({ status, errorCount, warningCount }: {
  status?: string;
  errorCount?: number;
  warningCount?: number;
}) {
  const normalized = (status ?? '').toLowerCase().trim();
  const group = resolveStatusGroup(status, errorCount, warningCount);
  const presentation = group === 'failed'
    ? { label: 'Fallida', Icon: CircleX, className: 'text-destructive' }
    : group === 'warning'
      ? { label: 'Completada con advertencias', Icon: TriangleAlert, className: 'text-amber-500 dark:text-amber-400' }
      : group === 'completed'
        ? { label: 'Completada', Icon: CircleCheck, className: 'text-success' }
        : group === 'running' && normalized === 'running'
          ? { label: 'En ejecución', Icon: Loader2, className: 'animate-spin text-info' }
          : group === 'running'
            ? { label: normalized === 'queued' ? 'En cola' : 'Pendiente', Icon: Clock3, className: 'text-info' }
            : normalized === 'cancelled' || normalized === 'canceled' || normalized === 'cancelada'
              ? { label: 'Cancelada', Icon: Ban, className: 'text-secondary-color' }
              : { label: 'Estado no reconocido', Icon: CircleHelp, className: 'text-secondary-color' };
  const { label, Icon, className } = presentation;

  return (
    <Tooltip>
      <TooltipTrigger render={(
        <span className="inline-flex size-5 shrink-0 items-center justify-center" aria-label={label}>
          <Icon className={`size-4 ${className}`} aria-hidden="true" />
        </span>
      )} />
      <TooltipContent side="top">{label}</TooltipContent>
    </Tooltip>
  );
}

export function ConnectorRunsTable<T extends ConnectorRunRow>({
  runs,
  onOpenOutput,
  sort,
  onSort,
  loading = false,
  pagination,
  search = '',
  onSearchChange,
  status = '',
  onStatusChange,
}: ConnectorRunsTableProps<T>) {
  const ianaTimeZone = useDisplayTimeZone();
  const filters = useMemo<TableFilterDefinition[]>(() => [{
    id: 'status',
    label: 'Estado',
    kind: 'single-select',
    value: status,
    emptyValue: '',
    showEmptyOption: true,
    options: CONNECTOR_RUN_STATUS_FILTER_OPTIONS,
    onValueChange: value => onStatusChange?.(value),
  }], [onStatusChange, status]);

  const columns = useMemo<DataTableColDef<T>[]>(() => {
    const header = (label: string, field: string) => () => (
      <SortableColumnButton label={label} field={field} sort={sort} onSort={onSort} />
    );
    const dateCell = (value?: string | null) => <TableDateCell value={value} fallback="-" timeZoneIanaId={ianaTimeZone} />;

    return [
      {
        field: 'runNumber',
        headerName: 'Ejecución',
        minWidth: 170,
        flex: 1,
        responsive: { groupId: 'identity', priority: 1 },
        renderHeader: header('Ejecución', 'runNumber'),
        renderCell: ({ row }: DataTableRenderCellParams<T>) => (
          <CellTextStack
            primary={(
              <span className="flex min-w-0 items-center gap-2">
                <ConnectorRunStatusIcon
                  status={row.status}
                  errorCount={row.errorCount}
                  warningCount={row.warningCount}
                />
                <span className="min-w-0 truncate select-text">{row.runNumber ?? 'Ejecución sin identificador'}</span>
              </span>
            )}
            secondary={resolveStatusGroup(row.status, row.errorCount, row.warningCount) === 'other' && row.status
              ? t(row.status)
              : undefined}
            primaryClassName={PRIMARY_CLASS}
            secondaryClassName={SECONDARY_CLASS}
          />
        ),
      },
      {
        field: 'summary',
        headerName: 'Resultado',
        minWidth: 220,
        flex: 1.8,
        responsive: { minContainerWidth: 480, groupId: 'content', priority: 2 },
        renderHeader: () => <span className="truncate text-xs font-medium text-secondary-color">Resultado</span>,
        renderCell: ({ row }: DataTableRenderCellParams<T>) => (
          <ExpandableResultCell
            lines={connectorExecutionSummary(row.status, row.summary, row.errorCount).split(/\r?\n/).map(line => line.trim()).filter(Boolean)}
          />
        ),
      },
      {
        field: 'records',
        headerName: 'Registros',
        minWidth: 200,
        flex: 1,
        responsive: { minContainerWidth: 640, groupId: 'content', priority: 3 },
        renderHeader: header('Registros', 'recordsRead'),
        renderCell: ({ row }: DataTableRenderCellParams<T>) => {
          const errorCount = row.errorCount ?? 0;
          const warningCount = row.warningCount ?? 0;
          if (errorCount <= 0 && warningCount <= 0) return null;
          return (
            <CellTextStack
              primary={errorCount > 0
                ? formatCount(errorCount, 'error', 'errores')
                : <ConnectorRunWarningsSummary warnings={row.warnings} warningCount={warningCount} />}
              secondary={errorCount > 0 && warningCount > 0
                ? <ConnectorRunWarningsSummary warnings={row.warnings} warningCount={warningCount} />
                : undefined}
              primaryClassName={PRIMARY_CLASS}
              secondaryClassName={SECONDARY_CLASS}
            />
          );
        },
      },
      {
        field: 'startedAt',
        headerName: 'Inicio',
        ...COMPACT_DATE_COLUMN_PROPS,
        responsive: { minContainerWidth: 800, groupId: 'timing', priority: 4 },
        renderHeader: header('Inicio', 'startedAt'),
        renderCell: ({ row }: DataTableRenderCellParams<T>) => dateCell(row.startedAt),
      },
      {
        field: 'finishedAt',
        headerName: 'Fin',
        ...COMPACT_DATE_COLUMN_PROPS,
        responsive: { minContainerWidth: 920, groupId: 'timing', priority: 5 },
        renderHeader: header('Fin', 'finishedAt'),
        renderCell: ({ row }: DataTableRenderCellParams<T>) => dateCell(row.finishedAt),
      },
      {
        field: 'actions',
        headerName: '',
        width: 52,
        sortable: false,
        filterable: false,
        disableColumnMenu: true,
        resizable: false,
        renderCell: ({ row }: DataTableRenderCellParams<T>) => (
          <TableButtonDropdown
            headerMode="none"
            buttons={[
              <ViewDetailButton key="output" label="Ver salida" onClick={() => onOpenOutput(row)} />,
            ]}
          />
        ),
      },
    ];
  }, [ianaTimeZone, onOpenOutput, onSort, sort]);

  return (
    <AssignmentSectionLayout
      title="Historial de ejecuciones"
      subtitle="Solo lectura. Muestra las ejecuciones realizadas por este Conector y su resultado."
      className="runsTable h-full min-h-0 min-w-0 flex-1 overflow-hidden"
      controls={(
        <div className="flex w-full min-w-0 items-center gap-2 pr-2">
          <SearchInput
            value={search}
            onSearchChange={onSearchChange}
            placeholder="Buscar por ejecución..."
            variant="full"
            className="min-w-48 flex-1"
          />
          <TableFilters filters={filters} showActiveFilterPills={false} className="overflow-visible py-2" />
        </div>
      )}
    >
      <div className="flex min-h-0 min-w-0 flex-1 flex-col">
        <div className="flex min-h-0 min-w-0 flex-1 flex-col overflow-hidden">
          <DataTable<T>
            size="sm"
            className="!border-0 !rounded-none !bg-transparent flex-1 min-h-0 w-full"
            rows={runs}
            columns={columns}
            getRowId={(row) => String(row.id ?? row.runNumber ?? '')}
            loading={loading}
            search={search}
            rowHeight="auto"
            rowDividers
            disableHorizontalScroll
            onRowClick={onOpenOutput}
            slots={{ noRowsOverlay: ConnectorRunsNoRowsOverlay }}
          />
        </div>
        {pagination && (
          <div className="ml-auto flex h-10 w-fit shrink-0 items-center">
            <Pagination {...pagination} itemLabel="validaciones" minimal />
          </div>
        )}
      </div>
    </AssignmentSectionLayout>
  );
}
