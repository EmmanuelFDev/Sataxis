import { cn } from '@/lib/utils';
import type { EntityId } from '@/shared/entityId';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import {
  DataTable,
  DATA_TABLE_GROUP_BACKGROUNDS,
  type DataTableColDef,
  type DataTableGroupDefinition,
  type DataTableRowGrouping,
  type DataTableRenderCellParams,
} from '@/shared/ui/DataTable';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { Pill } from '@/shared/ui/Pill/Pill';
import { DetailPanelError } from '@/shared/ui/SplitLayout/DetailPanelError';
import { DetailPanelLoading } from '@/shared/ui/SplitLayout/DetailPanelLoading';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { GridRenderCellParams } from '@mui/x-data-grid';
import {
  Activity,
  AlertCircle,
  Ban,
  CalendarClock,
  CheckCircle2,
  Clock,
  GitBranch,
  History,
  Layers,
  Lock,
  Pause,
  RotateCcw,
  UserCheck,
  Users,
  XCircle,
  Zap,
} from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { executionQueueTraceNavigation } from '../domain/executionQueueTraceNavigation';
import { workerOperationNavigation } from '../domain/workerOperationsNavigation';
import { remediationOperationLabel, remediationStatusLabel } from '../../access-change-tasks/domain/accessRemediationTask.presentation';
import { getWorkerStatusMeta } from '../domain/workerOperationStatus';
import type { ExecutionQueueTraceItem, ExecutionQueueTraceSection } from '../executionQueueTraceTypes';
import { useExecutionQueueTrace } from '../hooks/useExecutionQueueTrace';
import { translateStatus } from '../workerOperationsUtils';
import { translateJobType } from '../domain/workerOperationPresentation';
import { motion } from 'framer-motion';
import { horizontalTransformTemplate } from '@/shared/ui/DataTable/DataTable';
import WorkerOperationDateCell from './WorkerOperationDateCell';
import { COMPACT_DATE_COLUMN_PROPS } from '@/shared/ui/DateCell/DateCell';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { TableFilters } from '@/shared/ui/TableFilters/TableFilters';
import type { TableFilterDefinition } from '@/shared/ui/TableFilters/tableFilterTypes';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { TRACE_BATCH_LIMIT, traceJobSelectable, useTraceJobSelection, type TraceQueueAction } from '../hooks/useTraceJobSelection';
import { useWorkerOperationActions } from '../hooks/useWorkerOperationActions';
import { TraceJobSelectionToolbar } from './TraceJobSelection';
import { TraceJobActionDialog } from './TraceJobActionDialog';
import { createSelectionColumn } from '@/shared/ui/TableSelection/SelectionColumn';
import { TableSelectionProvider } from '@/shared/ui/TableSelection/TableSelectionContext';

const TRACE_ROW_HEIGHT = 52;
const traceJobSelectionColumn = createSelectionColumn<ExecutionQueueTraceItem>(row => row.id);

const TRACE_STATUS_GROUPS: readonly DataTableGroupDefinition<string>[] = [
  { type: 'Failed', title: 'Fallidos / Error', icon: <AlertCircle className="size-3.5 text-rose-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger },
  { type: 'HistoricalFailure', title: 'Errores históricos', icon: <History className="size-3.5 text-slate-500" /> },
  { type: 'Running', title: 'En ejecución', icon: <Zap className="size-3.5 text-blue-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info },
  { type: 'Pending', title: 'Pendientes', icon: <Clock className="size-3.5 text-slate-500" /> },
  { type: 'PendingExecution', title: 'Pendientes de Ejecución', icon: <Clock className="size-3.5 text-slate-500" /> },
  { type: 'Queued', title: 'En cola', icon: <Clock className="size-3.5 text-slate-500" /> },
  { type: 'Scheduled', title: 'Programados', icon: <CalendarClock className="size-3.5 text-indigo-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info },
  { type: 'Retry', title: 'Reintentos programados', icon: <RotateCcw className="size-3.5 text-amber-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning },
  { type: 'Paused', title: 'Pausados', icon: <Pause className="size-3.5 text-amber-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning },
  { type: 'Completed', title: 'Completados', icon: <CheckCircle2 className="size-3.5 text-emerald-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.success },
  { type: 'Executed', title: 'Ejecutados', icon: <CheckCircle2 className="size-3.5 text-emerald-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.success },
  { type: 'Cancelled', title: 'Cancelados', icon: <XCircle className="size-3.5 text-slate-400" /> },
  { type: 'Rejected', title: 'Rechazados', icon: <Ban className="size-3.5 text-rose-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger },
  { type: 'Other', title: 'Otros estados', icon: <Layers className="size-3.5 text-slate-400" /> },
];

const typeColumn: DataTableColDef<ExecutionQueueTraceItem> = {
  field: 'type',
  headerName: 'Operación',
  flex: 1,
  minWidth: 120,
  responsive: { minContainerWidth: 640, groupId: 'label', priority: 4 },
  renderCell: ({ row, value }: GridRenderCellParams<ExecutionQueueTraceItem>) => {
    const opLabel = row.kind === 'task' ? remediationOperationLabel(String(value)) : translateJobType(String(value));
    const target = executionQueueTraceNavigation(row);

    return (
      <CellTextStack
        primary={(
          <Link
            {...target}
            className="text-primary-color hover:underline no-underline block truncate"
            title={opLabel}
          >
            {opLabel}
          </Link>
        )}
        secondary={row.kind === 'task' ? 'Tarea de cambio' : 'Trabajo de cola'}
      />
    );
  },
};

function traceQueueStatusLabel(status: string) {
  return status === 'HistoricalFailure' ? 'Error histórico' : translateStatus(status);
}

const relationshipColumn: DataTableColDef<ExecutionQueueTraceItem> = {
  field: 'relationship',
  headerName: 'Relación',
  flex: 0.9,
  minWidth: 100,
  responsive: { minContainerWidth: 760, priority: 5 },
  renderCell: ({ value }: GridRenderCellParams<ExecutionQueueTraceItem>) => {
    if (!value) {
      return <span className="text-sm font-normal text-secondary-color">-</span>;
    }
    return (
      <span className="text-sm font-normal text-primary-color truncate" title={String(value)}>
        {String(value)}
      </span>
    );
  },
};

const statusColumn: DataTableColDef<ExecutionQueueTraceItem> = {
  field: 'status',
  headerName: 'Estado',
  flex: 0.8,
  minWidth: 100,
  responsive: { minContainerWidth: 540, groupId: 'label', priority: 3 },
  renderCell: ({ row }: DataTableRenderCellParams<ExecutionQueueTraceItem>) => {
    const meta = getWorkerStatusMeta(row.isHistoricalFailure ? 'HistoricalFailure' : row.status);
    const statusLabel = row.kind === 'task' ? remediationStatusLabel(row.status) : traceQueueStatusLabel(meta.rawStatus);

    return (
      <motion.div
        key="column-status-pill"
        layoutId={`trace-status-pill-${row.id}`}
        layout={false}
        transformTemplate={horizontalTransformTemplate}
        transition={{ duration: 0.32, ease: [0.16, 1, 0.3, 1] }}
        className="inline-flex shrink-0 z-20"
      >
        <Pill
          variant="slate"
          glowColor={meta.glowColor}
          className="text-[11px] font-semibold w-fit"
        >
          {statusLabel}
        </Pill>
      </motion.div>
    );
  },
};

function getPrimaryColumn(
  section: ExecutionQueueTraceSection
): DataTableColDef<ExecutionQueueTraceItem> {
  const headerName =
    section === 'tasks' ? 'Identidad' :
      section === 'jobs' ? 'Trabajo' :
        'Cambio asociado';

  const field = section === 'tasks' ? 'personReference' : 'label';

  return {
    field,
    headerName,
    flex: 1.2,
    minWidth: 170,
    responsive: { priority: 1 },
    renderCell: ({ row, isFieldVisible }: DataTableRenderCellParams<ExecutionQueueTraceItem>) => {
      const isStatusVisible = isFieldVisible ? isFieldVisible('status') : true;
      const isTypeVisible = isFieldVisible ? isFieldVisible('type') : true;

      const meta = getWorkerStatusMeta(row.isHistoricalFailure ? 'HistoricalFailure' : row.status);
      const statusLabel = row.kind === 'task' ? remediationStatusLabel(row.status) : traceQueueStatusLabel(meta.rawStatus);

      let primaryContent: React.ReactNode;
      let secondaryContent: string | undefined;

      if (section === 'tasks') {
        const ref = row.personReference;
        const hasPerson = Boolean(ref?.displayName || ref?.entityId);
        const name = ref?.displayName || ref?.entityId || row.label || 'Sin Identidad identificada';
        const target = ref?.entityId
          ? { to: '/persons', state: { personId: ref.entityId, mode: 'view' as const } }
          : null;

        primaryContent = target ? (
          <Link
            to={target.to}
            state={target.state}
            className="text-primary-color hover:underline no-underline block truncate"
            title={name}
          >
            {name}
          </Link>
        ) : (
          <span className={cn('block truncate', !hasPerson && 'text-secondary-color font-normal')}>
            {name}
          </span>
        );

        const opLabel = remediationOperationLabel(row.type);
        const secondaryParts = [
          ref?.secondaryText,
          !isTypeVisible ? opLabel : null,
        ].filter(Boolean);
        secondaryContent = secondaryParts.length > 0 ? secondaryParts.join(' · ') : undefined;
      } else if (section === 'jobs') {
        const jobTitle = row.label && row.label !== row.type ? row.label : translateJobType(row.type);
        primaryContent = (
          <Link
            {...executionQueueTraceNavigation(row)}
            className="text-primary-color hover:underline no-underline block truncate"
            title={jobTitle}
          >
            {jobTitle}
          </Link>
        );

        const typeLabel = translateJobType(row.type);
        const secondaryParts = [
          row.personReference?.displayName ? `Identidad: ${row.personReference.displayName}` : null,
          row.relationship,
          !isTypeVisible ? typeLabel : null,
        ].filter(Boolean);
        secondaryContent = secondaryParts.length > 0 ? secondaryParts.join(' · ') : undefined;
      } else {
        // origins
        const originTitle = row.label && row.label !== row.type ? row.label : translateJobType(row.type);
        primaryContent = (
          <Link
            {...executionQueueTraceNavigation(row)}
            className="text-primary-color hover:underline no-underline block truncate"
            title={originTitle}
          >
            {originTitle}
          </Link>
        );

        const opLabel = translateJobType(row.type);
        const secondaryParts = [
          row.personReference?.displayName ? `Identidad: ${row.personReference.displayName}` : null,
          row.relationship,
          !isTypeVisible ? opLabel : null,
        ].filter(Boolean);
        secondaryContent = secondaryParts.length > 0 ? secondaryParts.join(' · ') : undefined;
      }

      const statusPill = !isStatusVisible ? (
        <motion.div
          key="inline-status-pill"
          layoutId={`trace-status-pill-${row.id}`}
          layout={false}
          transformTemplate={horizontalTransformTemplate}
          transition={{ duration: 0.32, ease: [0.16, 1, 0.3, 1] }}
          className="inline-flex shrink-0 z-20"
        >
          <Pill
            variant="slate"
            glowColor={meta.glowColor}
            className="text-[10px] font-semibold"
          >
            {statusLabel}
          </Pill>
        </motion.div>
      ) : null;

      return (
        <CellTextStack
          primary={(
            <div className="flex items-center gap-2 min-w-0">
              <div className="min-w-0 truncate">{primaryContent}</div>
              {statusPill}
            </div>
          )}
          secondary={secondaryContent}
        />
      );
    },
  };
}

export function ExecutionQueueTracePanel({
  id,
  hideTitle = false,
  className,
}: {
  id: EntityId;
  hideTitle?: boolean;
  className?: string;
}) {
  const [section, setSection] = useState<ExecutionQueueTraceSection>('tasks');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'personReference', direction: 'asc' });
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState('');
  const [directChildrenFor, setDirectChildrenFor] = useState<EntityId | null>(null);
  const [pendingAction, setPendingAction] = useState<{ action: TraceQueueAction; ids: EntityId[] } | null>(null);
  const actions = useWorkerOperationActions();

  useEffect(() => {
    setPage(1);
    setSearch('');
    setStatus('');
    setSort({
      field: section === 'tasks' ? 'personReference' : 'type',
      direction: 'asc',
    });
  }, [id, section]);

  const directChildrenOnly = section === 'jobs' && directChildrenFor === id;
  const traceFilters = { search, status, directChildrenOnly };
  const query = useExecutionQueueTrace(id, section, page, pageSize, sort, traceFilters);
  const currentScope = query.data?.queueItemId === id && query.data.section === section && !query.isPlaceholderData;
  const rows = useMemo(() => currentScope ? query.data?.relations.items ?? [] : [], [currentScope, query.data?.relations.items]);
  const availableStatuses = currentScope ? query.data?.availableStatuses ?? [] : [];
  const selection = useTraceJobSelection(id, section, traceFilters, rows);
  const filters: TableFilterDefinition[] = [
    {
      kind: 'single-select', id: 'trace-status', label: 'Estado', value: status,
      disabled: !currentScope, emptyValue: '', showEmptyOption: true,
      options: [{ value: '', label: 'Todos los estados' },
        ...availableStatuses.map(value => ({ value, label: section === 'tasks' ? remediationStatusLabel(value) : traceQueueStatusLabel(value) }))],
      onValueChange: value => { setStatus(value); setPage(1); }
    },
    ...(section === 'jobs' ? [{
      kind: 'single-select' as const,
      id: 'trace-scope',
      label: 'Alcance',
      value: directChildrenOnly ? 'direct' : 'all',
      disabled: !currentScope,
      emptyValue: 'all',
      showEmptyOption: true,
      options: [
        { value: 'all', label: 'Todos los trabajos relacionados' },
        { value: 'direct', label: 'Sólo hijos directos' },
      ],
      onValueChange: (value: string) => {
        setDirectChildrenFor(value === 'direct' ? id : null);
        setPage(1);
        setStatus('');
      },
    }] : []),
  ];

  const handleSort = (field: string) => {
    setPage(1);
    setSort((prev) => {
      if (prev?.field !== field) return { field, direction: 'asc' };
      return prev.direction === 'asc' ? { field, direction: 'desc' } : null;
    });
  };

  const dateFields: [string, string, number][] = section === 'tasks'
    ? [['createdAt', 'Fecha creación', 880], ['executedAt', 'Fecha ejecución', 1000]]
    : [['createdAt', 'Fecha creación', 880], ['startedAt', 'Inicio', 1000], ['finishedAt', 'Fin', 1120]];

  const tableColumns = useMemo<DataTableColDef<ExecutionQueueTraceItem>[]>(() => {
    const primaryCol = getPrimaryColumn(section);

    const sortedPrimary: DataTableColDef<ExecutionQueueTraceItem> = {
      ...primaryCol,
      sortable: false,
      renderHeader: section === 'tasks' ? () => (
        <SortableColumnButton
          label={primaryCol.headerName ?? primaryCol.field}
          field={primaryCol.field}
          sort={sort}
          onSort={handleSort}
        />
      ) : undefined,
    };

    const traceTypeColumn = section === 'tasks' ? typeColumn : { ...typeColumn, headerName: 'Tipo de trabajo' };
    const remainingBase = [traceTypeColumn, relationshipColumn].map((col) => ({
      ...col,
      sortable: false,
      renderHeader: () => (
        <SortableColumnButton
          label={col.headerName ?? col.field}
          field={col.field}
          sort={sort}
          onSort={handleSort}
        />
      ),
    }));

    const sortedDates: DataTableColDef<ExecutionQueueTraceItem>[] = dateFields.map(([field, headerName, minW]) => ({
      field,
      headerName,
      ...COMPACT_DATE_COLUMN_PROPS,
      responsive: { minContainerWidth: minW, priority: 6 },
      sortable: false,
      renderHeader: () => (
        <SortableColumnButton
          label={headerName}
          field={field}
          sort={sort}
          onSort={handleSort}
        />
      ),
      renderCell: ({ value }: GridRenderCellParams<ExecutionQueueTraceItem>) => (
        <WorkerOperationDateCell
          value={value as string | Date}
          fallback="-"
        />
      ),
    }));

    const sortedStatus: DataTableColDef<ExecutionQueueTraceItem> = {
      ...statusColumn,
      sortable: false,
      renderHeader: () => (
        <SortableColumnButton
          label={statusColumn.headerName ?? statusColumn.field}
          field={statusColumn.field}
          sort={sort}
          onSort={handleSort}
        />
      ),
    };

    return [sortedPrimary, ...remainingBase, ...sortedDates, sortedStatus];
  }, [section, sort, dateFields]);

  const rowGrouping = useMemo<DataTableRowGrouping<ExecutionQueueTraceItem>>(() => ({
    getRowType: (row) => {
      if (row.isHistoricalFailure) return 'HistoricalFailure';
      const rawStatus = (row.status || '').trim();
      const matched = TRACE_STATUS_GROUPS.find((g) => g.type.toLowerCase() === rawStatus.toLowerCase());
      return matched?.type ?? 'Other';
    },
    groups: TRACE_STATUS_GROUPS,
  }), []);
  const data = query.data?.queueItemId === id ? query.data : undefined;
  const summary = data?.summary;
  const hasAnyAssociations = Boolean(
    summary && (
      summary.hasRecordedAssociations ||
      summary.taskCount > 0 ||
      summary.jobCount > 0 ||
      summary.persons > 0
    )
  );
  const hasTableItems = Boolean(
    (summary && ((summary.taskCount ?? 0) > 0 || (summary.jobCount ?? 0) > 0 || (summary.originCount ?? 0) > 0)) ||
    (data?.relations?.total ?? 0) > 0
  );

  return (
    <section aria-label="Trazabilidad del trabajo" className={cn("flex flex-col gap-3 flex-1 min-h-0", className)}>
      {pendingAction && <TraceJobActionDialog action={pendingAction.action} ids={pendingAction.ids}
        onClose={() => setPendingAction(null)} onConfirm={async reason => {
          await actions.executeBulkAction({ ids: pendingAction.ids, action: pendingAction.action, reason });
          selection.clear();
        }} />}
      {!hideTitle && (
        <div className="space-y-1 shrink-0">
          <h3 className="text-sm font-semibold text-primary-color">Trazabilidad del cambio</h3>
          <p className="text-sm text-secondary-color">
            Finalizar el trabajo de modelo sólo confirma su reconciliación. Los accesos se verifican por separado.
          </p>
        </div>
      )}
      {query.isPending && <DetailPanelLoading className="min-h-0 flex-1" message="Cargando tareas y trabajos asociados..." />}
      {query.isError && data && <p role="alert" className="text-sm text-secondary-color">
        No se pudo actualizar la trazabilidad. Se conservan los últimos datos disponibles.
      </p>}
      {query.isError && !data && (
        <DetailPanelError
          className="min-h-0 flex-1"
          message={`No se pudo actualizar la trazabilidad.${data ? ' Se muestra la última información recibida.' : ''}`}
        />
      )}
      {summary && (
        <>
          {hasAnyAssociations && (
            <LabelAccordion
              title="Resumen general de trazabilidad"
              defaultOpen
              className="shrink-0"
            >
              <div className="space-y-0.5 py-1">
                <LinearPropertyRow
                  label="Identidades alcanzadas"
                  icon={<Users className="w-3.5 h-3.5" />}
                >
                  <span>{summary.persons} {summary.persons === 1 ? 'identidad' : 'identidades'}</span>
                </LinearPropertyRow>

                <LinearPropertyRow
                  label="Operaciones"
                  icon={<GitBranch className="w-3.5 h-3.5" />}
                >
                  <span>{summary.taskCount} {summary.taskCount === 1 ? 'operación' : 'operaciones'}</span>
                </LinearPropertyRow>

                <LinearPropertyRow
                  label="Trabajos relacionados"
                  icon={<Layers className="w-3.5 h-3.5" />}
                >
                  <span>{summary.jobCount} {summary.jobCount === 1 ? 'trabajo' : 'trabajos'}</span>
                </LinearPropertyRow>

                {Object.keys(summary.accessTaskStatuses).length > 0 && (
                  <LinearPropertyRow
                    label="Accesos técnicos"
                    icon={<Lock className="w-3.5 h-3.5" />}
                    alignTop
                  >
                    <TraceStatusPills counts={summary.accessTaskStatuses} />
                  </LinearPropertyRow>
                )}

                {Object.keys(summary.identityTaskStatuses).length > 0 && (
                  <LinearPropertyRow
                    label="Resolución de identidad"
                    icon={<UserCheck className="w-3.5 h-3.5" />}
                    alignTop
                  >
                    <TraceStatusPills counts={summary.identityTaskStatuses} />
                  </LinearPropertyRow>
                )}

                {Object.keys(summary.otherTaskStatuses).length > 0 && (
                  <LinearPropertyRow
                    label="Otras operaciones"
                    icon={<Activity className="w-3.5 h-3.5" />}
                    alignTop
                  >
                    <TraceStatusPills counts={summary.otherTaskStatuses} />
                  </LinearPropertyRow>
                )}

                {Object.keys(summary.jobStatuses).length > 0 && (
                  <LinearPropertyRow
                    label="Trabajos de cola"
                    icon={<Layers className="w-3.5 h-3.5" />}
                    alignTop
                  >
                    <TraceStatusPills counts={summary.jobStatuses} queue />
                  </LinearPropertyRow>
                )}
              </div>
            </LabelAccordion>
          )}

          {hasTableItems && (
            <LabelAccordion
              title="Trazabilidad del cambio"
              defaultOpen
              hasDivider={hasAnyAssociations}
              className="flex-1 min-h-0 flex flex-col"
              contentClassName="flex-1 min-h-0 flex flex-col"
            >
              {data.parentQueueItemId && (
                <div className="py-0.5 shrink-0">
                  <Link
                    {...workerOperationNavigation(data.parentQueueItemId)}
                    className="inline-flex items-center gap-1 text-sm font-medium text-blue-600 hover:underline"
                  >
                    <span>Abrir trabajo de origen ({data.parentQueueItemId.slice(0, 8)}) →</span>
                  </Link>
                </div>
              )}

              <div className="flex items-center justify-between gap-2 mb-0 shrink-0">
                <Tabs<ExecutionQueueTraceSection>
                  value={section}
                  headerClassName="mb-1 "
                  ariaLabel="Relaciones del trabajo"
                  onValueChange={(value) => { setSection(value); setPage(1); setSort(null); }}
                >
                  <Tab name="tasks" label={`Operaciones (${summary.taskCount})`}>{null}</Tab>
                  <Tab name="jobs" label={`Trabajos (${summary.jobCount})`}>{null}</Tab>
                  <Tab name="origins" label={`Cambios asociados (${summary.originCount})`}>{null}</Tab>
                </Tabs>
              </div>

              <div className="flex flex-wrap items-center justify-between gap-2 py-2 shrink-0">
                <TableFilters filters={filters} />
                <div className="ml-auto flex items-center gap-1.5">
                  <SearchInput value={search} onSearchChange={value => { setSearch(value); setPage(1); }}
                    placeholder="Buscar por nombre, ID u operación…" expandTrigger="click" searchMode="debounce" />
                  {section === 'jobs' && <TraceJobSelectionToolbar selection={selection}
                    disabled={!currentScope || query.isFetching || actions.isProcessing}
                    onAction={action => { actions.reset(); setPendingAction({ action, ids: selection.selected.map(row => row.id) }); }} />}
                  <RefreshButton onRefresh={() => { void query.refetch(); }} loading={query.isFetching} />
                </div>
              </div>
              {(search.trim() || status || directChildrenOnly) && currentScope && <p role="status" className="text-xs text-secondary-color">
                {data.relations.total} {data.relations.total === 1 ? 'coincidencia' : 'coincidencias'} · {section === 'tasks' ? summary.taskCount : section === 'jobs' ? summary.jobCount : summary.originCount} en total
              </p>}
              <div
                aria-label="Relaciones de trazabilidad"
                className="flex min-h-[220px] w-full flex-1 flex-col"
              >
                <TableSelectionProvider<ExecutionQueueTraceItem> items={rows} getItemId={row => row.id}
                  enabled={section === 'jobs'} selectionBehavior="accumulative"
                  selectedIds={selection.selected.map(row => row.id)} onSelectedIdsChange={selection.changeSelectedIds}
                  isRowSelectable={row => !actions.isProcessing && traceJobSelectable(row)
                    && (selection.selected.some(item => item.id === row.id) || selection.selected.length < TRACE_BATCH_LIMIT)}>
                  <DataTable<ExecutionQueueTraceItem>
                    rows={rows}
                    columns={section === 'jobs' ? [traceJobSelectionColumn, ...tableColumns] : tableColumns}
                    getRowId={(row) => row.id}
                    loading={query.isPending || query.isPlaceholderData}
                    rowGrouping={rowGrouping}
                    groupHeadersWithColumns
                    rowHeight={TRACE_ROW_HEIGHT}
                    rowDividers
                    showColumnHeaders
                    disableHorizontalScroll
                    className="w-full bg-transparent flex-1 min-h-0"
                  />
                </TableSelectionProvider>
              </div>

              <div aria-label="Paginación de trazabilidad" className="mt-auto shrink-0 pt-2">
                <Pagination
                  page={data.relations.page}
                  pageSize={data.relations.pageSize}
                  total={data.relations.total}
                  loading={query.isFetching}
                  itemLabel={data.relations.total === 1 ? 'relación' : 'relaciones'}
                  selectedCount={section === 'jobs' ? selection.selected.length : undefined}
                  onPageChange={(nextPage, nextSize) => { setPage(nextPage); setPageSize(nextSize); }}
                />
              </div>
            </LabelAccordion>
          )}

          {!hasAnyAssociations && !hasTableItems && !hideTitle && (
            <p className="text-xs text-secondary-color italic py-2">
              No se registran tareas ni trabajos asociados a esta operación.
            </p>
          )}
        </>
      )}
    </section>
  );
}
function TraceStatusPills({ counts, queue = false }: { counts: Record<string, number>; queue?: boolean }) {
  if (Object.keys(counts).length === 0) return null;
  return (
    <div className="flex flex-wrap items-center gap-1.5 text-xs">
      {Object.entries(counts).sort(([a], [b]) => a.localeCompare(b)).map(([status, count]) => {
        const meta = getWorkerStatusMeta(status);
        const statusLabel = queue ? traceQueueStatusLabel(status) : remediationStatusLabel(status);
        return (
          <Pill
            key={status}
            variant="slate"
            glowColor={meta.glowColor}
            className="text-sm bg-transparent p-0 font-medium"
          >
            {statusLabel} ({count})
          </Pill>
        );
      })}
    </div>
  );
}
