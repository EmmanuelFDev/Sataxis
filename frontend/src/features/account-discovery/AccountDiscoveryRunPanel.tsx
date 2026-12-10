import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { cn } from '@/lib/utils';
import { ExternalOperationDiagnosticDetails } from '@/shared/diagnostics/ExternalOperationDiagnosticDetails';
import type { GridColDef, GridSortModel } from '@mui/x-data-grid';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { DataTable, type DataTableColDef, type DataTableRowGrouping } from '@/shared/ui/DataTable';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { nextColumnSort, SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { WRAP_TEXT_COLUMN } from '@/shared/ui/DataTable/wrapTextColumns';
import { DetailHeader } from '@/shared/ui/DetailHeader';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { FilterBar } from '@/shared/ui/FilterBar/FilterBar';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { Pill } from '@/shared/ui/Pill/Pill';
import { KpiCountValue, KpiStrip } from '@/shared/ui/KpiStrip';
import { SplitDetailHeader } from '@/shared/ui/SplitLayout/SplitDetailHeader';
import { SplitHeaderButton } from '@/shared/ui/SplitLayout/SplitHeaderButton';
import { Tab } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import { dateTime } from '../campaigns/domain/campaignPresentation';
import { useAccountDiscoveryCoverage, useAccountDiscoveryObservations, useAccountDiscoveryRunTable } from './useAccountDiscovery';
import { accountDiscoveryStatus, accountPolicySource } from './accountDiscoveryPresentation';
import { externalAccountIdTypeLabel } from '@/features/accounts/domain/accountConnectionModel';
import { AccountOwnershipResolutionForm } from './AccountOwnershipResolutionForm';
import { useAccountDiscoveryPermissions } from './useAccountDiscoveryPermissions';
import { useRememberedViewState } from '@/shared/hooks/useRememberedViewState';
import {
  ACCOUNT_DISCOVERY_EXECUTION_STATUSES,
  ACCOUNT_DISCOVERY_EXECUTION_STATUS_FILTER_OPTIONS,
  isAccountDiscoveryExecutionStatusFilter,
  type AccountDiscoveryCoverage,
  type AccountDiscoveryExecutionSummary,
  type AccountDiscoveryExecutionStatusFilter,
  type AccountDiscoveryObservation,
} from './accountDiscoveryTypes';
import { useTechnicalAccessScopeSelectCatalog } from '@/features/catalog/hooks/useTechnicalAccessScopeSelectCatalog';
import {
  CertificationGridNoRowsOverlay,
  CertificationTableMessage,
  CertificationTableNoRowsOverlay,
} from '../campaigns/components/CertificationTableMessage';
import {
  ArrowLeft,
  AlertCircle,
  AlertTriangle,
  Calendar,
  CheckCircle2,
  Clock,
  Database,
  Eye,
  FileCheck,
  History,
  Layers,
  SearchCheck,
  Server,
  ShieldCheck,
  Users,
} from 'lucide-react';

type DiscoveryDetailTab = 'summary' | 'coverage' | 'observations';

type ObservationDrawerTarget = {
  observation: AccountDiscoveryObservation;
  refresh: () => Promise<unknown>;
};

type ObservationAction = {
  label: 'Resolver titularidad' | 'Ver decisión' | 'Ver titulares posibles';
  drawerTitle: 'Resolver titularidad' | 'Decisión de titularidad' | 'Titularidades posibles';
};

export function accountDiscoveryObservationAction(observation: AccountDiscoveryObservation, canResolve: boolean): ObservationAction | null {
  if (observation.resolutions.length > 0) return { label: 'Ver decisión', drawerTitle: 'Decisión de titularidad' };
  if (canResolve && observation.status === 'Ambiguous' && !observation.accountId) return { label: 'Resolver titularidad', drawerTitle: 'Resolver titularidad' };
  if (observation.candidates.length > 0) return { label: 'Ver titulares posibles', drawerTitle: 'Titularidades posibles' };
  return null;
}

function statusGlow(status: string): string {
  if (status === 'Complete') return 'success';
  if (status === 'Failed') return 'danger';
  if (status === 'Incomplete' || status === 'CompletedWithWarnings') return 'warning';
  return 'info';
}

function compactCountLabel(count: number, zero: string, one: string): string {
  if (count === 0) return zero;
  if (count === 1) return one;
  return count.toLocaleString('es-AR');
}

const DISCOVERY_STATUS_ORDER = ACCOUNT_DISCOVERY_EXECUTION_STATUSES;

function discoveryStatusGroupVisual(status: string) {
  if (status === 'Failed') return {
    icon: <AlertCircle className="size-3.5 text-rose-500" />,
  };
  if (status === 'Incomplete' || status === 'CompletedWithWarnings') return {
    icon: <AlertTriangle className="size-3.5 text-amber-500" />,
  };
  if (status === 'Complete') return {
    icon: <CheckCircle2 className="size-3.5 text-emerald-500" />,
  };
  return {
    icon: <Layers className="size-3.5 text-secondary-color" />,
  };
}

type DiscoveryRunPanelProps = { runId: string; ianaTimeZone: string; tabPanel?: boolean };

export function AccountDiscoveryRunPanel(props: DiscoveryRunPanelProps) {
  const { canRead } = useAccountDiscoveryPermissions();
  return canRead ? <AccountDiscoveryRunContent {...props} /> : null;
}

function AccountDiscoveryRunContent({ runId, ianaTimeZone, tabPanel = false }: DiscoveryRunPanelProps) {
  const [selected, setSelected] = useState<AccountDiscoveryExecutionSummary | null>(null);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(100);
  const viewStateScope = `certification-run:${runId}:discovery`;
  const [search, setSearch] = useRememberedViewState(`${viewStateScope}:search`, '');
  const [statusFilter, setStatusFilter] = useRememberedViewState<AccountDiscoveryExecutionStatusFilter>(`${viewStateScope}:status`, 'all');
  const [connectorFilter, setConnectorFilter] = useRememberedViewState(`${viewStateScope}:connector`, 'all');
  const connectors = useTechnicalAccessScopeSelectCatalog('connectors', connectorFilter === 'all' ? '' : connectorFilter);
  const [sort, setSort] = useRememberedViewState<ColumnSort | null>(
    `${viewStateScope}:sort`,
    { field: 'connectorName', direction: 'asc' },
  );
  const changeSort = useCallback((field: string) => setSort(current => nextColumnSort(current, field)), [setSort]);
  const query = useAccountDiscoveryRunTable(runId, { page, pageSize, search, status: statusFilter,
    connectorId: connectorFilter === 'all' ? undefined : connectorFilter, sortBy: sort?.field ?? '',
    sortDir: sort?.direction ?? 'asc', contextId: selected?.id });
  useEffect(() => { setPage(1); }, [runId, search, statusFilter, connectorFilter, sort?.field, sort?.direction]);
  useEffect(() => { setSelected(null); }, [runId]);
  useEffect(() => {
    if (query.isPlaceholderData || !query.data) return;
    const response = query.data;
    setSelected(current => current
      ? [...response.contextItems, ...response.items].find(row => row.id === current.id) ?? current : current);
  }, [query.data, query.isPlaceholderData]);
  const connectorOptions = useMemo(() => [
    { value: 'all', label: 'Todos los conectores' },
    ...connectors.options,
  ], [connectors.options]);
  const tableFilters = useMemo<TableFilterDefinition[]>(() => [{
    kind: 'single-select',
    id: 'account-discovery-connector',
    label: 'Conector',
    icon: <Server />,
    value: connectorFilter,
    emptyValue: 'all',
    options: connectorOptions,
    buscador: true,
    searchValue: connectors.search,
    onSearchChange: connectors.setSearch,
    searchPlaceholder: 'Buscar conector...',
    isLoading: connectors.isLoading || connectors.isDebouncing,
    hasNextPage: connectors.hasNextPage,
    isFetchingNextPage: connectors.isFetchingNextPage,
    fetchNextPage: connectors.fetchNextPage,
    onValueChange: setConnectorFilter,
  }], [connectorFilter, connectorOptions, connectors, setConnectorFilter]);
  const filteredExecutions = query.data?.items ?? [];
  const hasFilters = Boolean(search.trim()) || statusFilter !== 'all' || connectorFilter !== 'all';

  const rowGrouping = useMemo<DataTableRowGrouping<AccountDiscoveryExecutionSummary>>(() => {
    const statuses = Array.from(new Set(filteredExecutions.map(execution => execution.status || 'Unknown')))
      .sort((left, right) => {
        const leftOrder = DISCOVERY_STATUS_ORDER.indexOf(left as typeof DISCOVERY_STATUS_ORDER[number]);
        const rightOrder = DISCOVERY_STATUS_ORDER.indexOf(right as typeof DISCOVERY_STATUS_ORDER[number]);
        if (leftOrder !== rightOrder) return (leftOrder < 0 ? Number.MAX_SAFE_INTEGER : leftOrder) - (rightOrder < 0 ? Number.MAX_SAFE_INTEGER : rightOrder);
        return accountDiscoveryStatus(left).localeCompare(accountDiscoveryStatus(right), 'es');
      });
    return {
      getRowType: execution => execution.status || 'Unknown',
      groups: statuses.map(status => ({
        type: status,
        title: accountDiscoveryStatus(status),
        ...discoveryStatusGroupVisual(status),
      })),
      collapsible: true,
      groupHeadersWithColumns: false,
    };
  }, [filteredExecutions]);

  const columns = useMemo<DataTableColDef<AccountDiscoveryExecutionSummary>[]>(() => {
    const ordering = (field: string, label: string): Partial<DataTableColDef<AccountDiscoveryExecutionSummary>> => ({
      sortable: false,
      renderHeader: () => <SortableColumnButton label={label} field={field} sort={sort} onSort={changeSort} />,
    });
    return [
      {
        field: 'connectorName',
        headerName: 'Conector',
        ...ordering('connectorName', 'Conector'),
        flex: 1.2,
        minWidth: 210,
        renderCell: ({ row }) => <CellTextStack primary={row.connectorName} secondary={row.externalScope || row.connectorId} />,
      },
      {
        field: 'policy',
        headerName: 'Política utilizada',
        ...ordering('policy', 'Política utilizada'),
        flex: 1,
        minWidth: 180,
        valueGetter: (_value, row) => accountPolicySource(row.policy.source),
        renderCell: ({ row }) => <CellTextStack primary={accountPolicySource(row.policy.source)} secondary={row.policy.coverageMessage} />,
      },
      {
        field: 'coverage',
        headerName: 'Cobertura',
        ...ordering('coverage', 'Cobertura'),
        flex: 0.9,
        minWidth: 170,
        renderCell: ({ row }) => <CellTextStack primary={`${row.coverageCount.toLocaleString('es-AR')} identidades`} secondary={`${row.comparedCount.toLocaleString('es-AR')} nombres comparados`} />,
      },
      {
        field: 'status',
        headerName: 'Estado',
        ...ordering('status', 'Estado'),
        flex: 0.65,
        minWidth: 125,
        renderCell: ({ row }) => <Pill size="sm" variant="slate" showIcon glowColor={statusGlow(row.status)}>{accountDiscoveryStatus(row.status)}</Pill>,
      },
      {
        field: 'startedAt',
        headerName: 'Fecha inicio',
        ...ordering('startedAt', 'Fecha inicio'),
        ...COMPACT_DATE_COLUMN_PROPS,
        renderCell: ({ row }) => <TableDateCell value={row.startedAt} timeZoneIanaId={ianaTimeZone} />,
      },
      {
        field: 'finishedAt',
        headerName: 'Fecha fin',
        ...ordering('finishedAt', 'Fecha fin'),
        ...COMPACT_DATE_COLUMN_PROPS,
        renderCell: ({ row }) => <TableDateCell value={row.finishedAt} fallback="En curso" timeZoneIanaId={ianaTimeZone} />,
      },
      {
        field: 'actions',
        headerName: '',
        width: 54,
        sortable: false,
        filterable: false,
        renderCell: ({ row }) => (
          <TableButtonDropdown
            headerMode="none"
            buttons={[
              <DropdownListItem
                key="view-detail"
                icon={<Eye className="size-4" />}
                label="Ver detalle"
                onClick={() => setSelected(row)}
              />,
            ]}
          />
        ),
      },
    ];
  }, [changeSort, ianaTimeZone, sort]);

  return (
    <section className={cn('flex h-full min-h-0 min-w-0 flex-1 flex-col', tabPanel ? 'gap-0' : 'gap-3')} aria-label="Descubrimiento de cuentas por conector">
      <FilterBar variant={tabPanel ? 'tab-header' : 'default'} className="!flex-row !items-center justify-between gap-2">
        <div className="flex min-w-0 items-center gap-2 overflow-x-auto overflow-y-hidden pb-0.5">
          <PillGroup
            maxVisible={3}
            wrap={false}
            groups={{
              id: 'account-discovery-status',
              value: statusFilter,
              onChange: value => {
                if (isAccountDiscoveryExecutionStatusFilter(value)) setStatusFilter(value);
              },
              options: ACCOUNT_DISCOVERY_EXECUTION_STATUS_FILTER_OPTIONS,
            }}
          />
          <TableFilters filters={tableFilters} />
        </div>
        <SearchInput value={search} onSearchChange={setSearch} placeholder="Buscar Conector o política..." />
      </FilterBar>

      {query.error && <CertificationTableMessage role="alert">{query.error instanceof Error ? query.error.message : 'No se pudo consultar el descubrimiento.'}</CertificationTableMessage>}
      {!query.isPending && !query.error && query.data?.total === 0 && !hasFilters && (
        <CertificationTableMessage>Esta ejecución no tiene evidencia de descubrimiento por política. Puede limitarse a Cuentas explícitas o ser anterior a esta funcionalidad.</CertificationTableMessage>
      )}
      {!query.error && (query.isPending || (query.data?.total ?? 0) > 0 || hasFilters) && (
        <div className="min-h-[280px] min-w-0 w-full flex-1">
          <DataTable
            size="full"
            rows={filteredExecutions}
            columns={columns}
            getRowId={row => row.id}
            loading={query.isPending || query.isPlaceholderData}
            rowHeight={64}
            rowDividers
            slots={{ noRowsOverlay: CertificationTableNoRowsOverlay }}
            rowGrouping={rowGrouping}
            showColumnHeaders
            emphasizedHeader={tabPanel}
            virtualization="off"
            disableHorizontalScroll
            onRowClick={row => setSelected(row)}
            className="min-h-0 flex-1 !border-0 !rounded-none !bg-transparent"
          />
        </div>
      )}

      {!query.error && (query.data?.total ?? 0) > 0 && <div className="shrink-0 px-4 pb-3 pt-2">
        <Pagination page={query.data?.page ?? page} pageSize={pageSize} total={query.data?.total ?? 0} loading={query.isFetching}
          itemLabel="Conectores" pageSizeOptions={[25, 50, 100]} onPageChange={(nextPage, size) => { setPage(nextPage); setPageSize(size); }} />
      </div>}
      <AccountDiscoveryExecutionDrawer execution={selected} ianaTimeZone={ianaTimeZone} onClose={() => setSelected(null)} />
    </section>
  );
}

function AccountDiscoveryExecutionDrawer({ execution, ianaTimeZone, onClose }: {
  execution: AccountDiscoveryExecutionSummary | null;
  ianaTimeZone: string;
  onClose: () => void;
}) {
  const [activeTab, setActiveTab] = useState<DiscoveryDetailTab>('summary');
  const [maximized, setMaximized] = useState(false);
  const [observationTarget, setObservationTarget] = useState<ObservationDrawerTarget | null>(null);
  const { canResolve } = useAccountDiscoveryPermissions();
  const beforeClose = useRef<(() => Promise<boolean>) | null>(null);
  const registerBeforeClose = useCallback((handler: (() => Promise<boolean>) | null) => { beforeClose.current = handler; }, []);
  const discardThen = async (action: () => void) => {
    if (!beforeClose.current || await beforeClose.current()) action();
  };
  const close = () => { void discardThen(onClose); };

  useEffect(() => {
    setActiveTab('summary');
    setMaximized(false);
    setObservationTarget(null);
  }, [execution?.id]);

  if (!execution) return null;

  const observationAction = observationTarget
    ? accountDiscoveryObservationAction(observationTarget.observation, canResolve)
    : null;

  return (
    <Drawer open onOpenChange={open => { if (!open) close(); }} swipeDirection="right">
      <DrawerContent
        style={{ width: maximized ? 'calc(100vw - 1rem)' : '72rem', maxWidth: maximized ? 'calc(100vw - 1rem)' : '94vw' }}
        className="m-2 flex flex-col overflow-hidden rounded-2xl border border-soft bg-[#fffefe] p-0 shadow-2xl outline-none dark:bg-background"
      >
        <SplitDetailHeader
          title={observationAction?.drawerTitle ?? 'Detalle de descubrimiento'}
          detailActions={observationTarget ? (
            <SplitHeaderButton onClick={() => { void discardThen(() => setObservationTarget(null)); }} title="Volver al descubrimiento">
              <ArrowLeft className="size-4" />
            </SplitHeaderButton>
          ) : undefined}
          isDrawer
          isMaximized={maximized}
          layoutMode={maximized ? 'split' : 'drawer'}
          onToggleExpand={() => setMaximized(value => !value)}
          onClose={close}
          borderBottom
        />
        <div className={observationTarget ? 'hidden' : 'flex min-h-0 flex-1 flex-col bg-background'}>
          <DetailHeader>
            <DetailHeader.Top>
              <DetailHeader.Identity>
                <DetailHeader.Avatar gradient="from-blue-500 via-indigo-500 to-violet-600" />
                <DetailHeader.Headings>
                  <DetailHeader.Title>{execution.connectorName}</DetailHeader.Title>
                  <DetailHeader.Subtitle><span>{execution.externalScope || 'Sin ámbito externo'} · {externalAccountIdTypeLabel(execution.externalAccountIdType)}</span></DetailHeader.Subtitle>
                </DetailHeader.Headings>
              </DetailHeader.Identity>
            </DetailHeader.Top>
            <DetailHeader.Kpis>
              <KpiStrip
                gap="gap-2.5 sm:gap-3"
                items={[
                  { id: 'enumerated', icon: <Database />, label: 'Identidades leídas', value: <KpiCountValue count={execution.enumeratedCount} copy={{ zero: 'identidades leídas', singular: 'identidad leída', plural: 'identidades leídas' }} /> },
                  { id: 'compared', icon: <SearchCheck />, label: 'Nombres comparados', value: <KpiCountValue count={execution.comparedCount} copy={{ zero: 'nombres comparados', singular: 'nombre comparado', plural: 'nombres comparados' }} /> },
                  { id: 'covered', icon: <Users />, label: 'Identidades cubiertas', value: <KpiCountValue count={execution.coverageCount} copy={{ zero: 'identidades cubiertas', singular: 'identidad cubierta', plural: 'identidades cubiertas' }} /> },
                  { id: 'duration', icon: <Clock />, label: 'Duración', value: `${(execution.elapsedMilliseconds / 1000).toLocaleString('es-AR')} s` },
                ]}
              />
            </DetailHeader.Kpis>
          </DetailHeader>

          <DrawerTabs<DiscoveryDetailTab>
            value={activeTab}
            onValueChange={setActiveTab}
            ariaLabel="Detalle del descubrimiento"
            className="min-h-0 flex-1"
            contentClassName="min-h-0 flex-1 overflow-hidden"
          >
            <Tab name="summary" label="Resumen" icon={FileCheck}>
              <DiscoveryExecutionSummary execution={execution} ianaTimeZone={ianaTimeZone} />
            </Tab>
            <Tab name="coverage" label="Cobertura por Identidad" icon={Users} contentLayout="edge-to-edge">
              <DiscoveryCoverageTable executionId={execution.id} enabled={activeTab === 'coverage'} />
            </Tab>
            <Tab name="observations" label="Cuentas observadas" icon={Database} contentLayout="edge-to-edge">
              <Observations executionId={execution.id} onOpenObservation={setObservationTarget} />
            </Tab>
          </DrawerTabs>
        </div>
        {observationTarget && (
          <AccountDiscoveryObservationView
            target={observationTarget}
            ianaTimeZone={ianaTimeZone}
            registerBeforeClose={registerBeforeClose}
          />
        )}
      </DrawerContent>
    </Drawer>
  );
}

function DiscoveryExecutionSummary({ execution, ianaTimeZone }: { execution: AccountDiscoveryExecutionSummary; ianaTimeZone: string }) {
  return (
    <div className="mx-auto flex h-full w-full max-w-[1080px] flex-col gap-6 overflow-y-auto text-sm sataxis-custom-scrollbar">
      {execution.error && !execution.diagnostic && <InlineCallout tone="danger" size="sm">{execution.error}</InlineCallout>}
      {execution.diagnostic && <ExternalOperationDiagnosticDetails diagnostic={execution.diagnostic} />}
      {execution.inheritedExecutionId && <p className="m-0 rounded-lg background-muted p-3 text-xs text-secondary-color">Fotografía conservada del descubrimiento original (ID: {execution.inheritedExecutionId}). Este reintento no agregó Cuentas ni decisiones posteriores.</p>}

      <LabelAccordion title="Política aplicada" defaultOpen className="border-b border-soft pb-5">
        <p className="m-0 mb-3 text-xs text-secondary-color">{execution.policy.coverageMessage || 'Configuración utilizada para comparar las identidades externas.'}</p>
        {execution.policy.policy ? (
          <div className="space-y-2">
            <pre className="m-0 min-h-0 whitespace-pre-wrap break-words rounded-lg border border-soft background-muted p-3 text-xs text-primary-color">{execution.policy.policy.expression}</pre>
            <p className="m-0 text-xs text-secondary-color">Mayúsculas y minúsculas: {execution.policy.policy.caseSensitive ? 'se respetan' : 'se ignoran'}; Regex puede incluir opciones propias.</p>
          </div>
        ) : <p className="m-0 text-secondary-color">No se registró una expresión de política para esta ejecución.</p>}
      </LabelAccordion>

      <AdaptiveGrid cols={{ base: 1, md: 2 }} breakpoints={{ md: 660 }} gap="gap-x-10 gap-y-6" className="items-start">
        <LabelAccordion title="Métricas de lectura" defaultOpen className="border-b border-soft pb-5 md:border-b-0 md:pb-0">
          <LinearPropertyRow label="Política utilizada" icon={<ShieldCheck className="size-3.5" />}><span>{accountPolicySource(execution.policy.source)}</span></LinearPropertyRow>
          <LinearPropertyRow label="Identidades leídas" icon={<Users className="size-3.5" />} tooltip={`${execution.batchCount} lotes consultados`}><span>{execution.enumeratedCount.toLocaleString('es-AR')} identidades</span></LinearPropertyRow>
          <LinearPropertyRow label="Nombres comparados" icon={<CheckCircle2 className="size-3.5" />}><span>{execution.comparedCount.toLocaleString('es-AR')} comparados</span></LinearPropertyRow>
          <LinearPropertyRow label="Duración de la lectura" icon={<Clock className="size-3.5" />}><span>{(execution.elapsedMilliseconds / 1000).toLocaleString('es-AR')} s</span></LinearPropertyRow>
        </LabelAccordion>
        <LabelAccordion title="Ejecución" defaultOpen>
          <LinearPropertyRow label="Inicio" icon={<Calendar className="size-3.5" />}><span>{dateTime(execution.startedAt, ianaTimeZone)}</span></LinearPropertyRow>
          <LinearPropertyRow label="Fin" icon={<Calendar className="size-3.5" />}><span>{execution.finishedAt ? dateTime(execution.finishedAt, ianaTimeZone) : 'En curso'}</span></LinearPropertyRow>
          <LinearPropertyRow label="Estado de lectura" icon={<Layers className="size-3.5" />}><span>{execution.enumerationComplete ? 'Enumeración completa' : 'Cobertura incompleta'}</span></LinearPropertyRow>
        </LabelAccordion>
      </AdaptiveGrid>

      <AdaptiveGrid cols={{ base: 1, md: 2 }} breakpoints={{ md: 660 }} gap="gap-x-10 gap-y-6" className="items-start border-t border-soft pt-5">
        <LabelAccordion title="Origen externo" defaultOpen className="border-b border-soft pb-5 md:border-b-0 md:pb-0">
          <LinearPropertyRow label="Conector" icon={<Server className="size-3.5" />}><span>{execution.connectorName}</span></LinearPropertyRow>
          <LinearPropertyRow label="Ámbito externo" alignTop icon={<Layers className="size-3.5" />} tooltip="Referencia técnica del origen de las identidades. Puede combinar el ID de la Conexión y una huella de configuración; no es el nombre del Conector."><span className="min-w-0 whitespace-normal break-all leading-relaxed">{execution.externalScope || 'No informado'}</span></LinearPropertyRow>
          <LinearPropertyRow label="Tipo de identificador" icon={<FileCheck className="size-3.5" />}><span>{externalAccountIdTypeLabel(execution.externalAccountIdType)}</span></LinearPropertyRow>
        </LabelAccordion>
        <LabelAccordion title="Revisiones de evidencia" defaultOpen>
          <LinearPropertyRow label="Revisión de política" icon={<ShieldCheck className="size-3.5" />} tooltip="Huella SHA-256 de la política utilizada. Permite detectar cambios; no es un nombre ni un número de versión."><span className="break-all">{execution.policy.revision}</span></LinearPropertyRow>
          <LinearPropertyRow label="Revisión del origen" icon={<Database className="size-3.5" />} tooltip="Huella SHA-256 de la configuración de identificación utilizada en esta ejecución."><span className="break-all">{execution.sourceRevision || 'Sin origen preparado'}</span></LinearPropertyRow>
        </LabelAccordion>
      </AdaptiveGrid>
    </div>
  );
}

function DiscoveryCoverageTable({ executionId, enabled }: { executionId: string; enabled: boolean }) {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(25);
  const [sort, setSort] = useState<GridSortModel>([]);
  const query = useAccountDiscoveryCoverage(executionId, page, pageSize, sort[0]?.field ?? '', sort[0]?.sort ?? 'asc', enabled);
  useEffect(() => { setPage(1); }, [executionId]);
  const columns = useMemo<GridColDef<AccountDiscoveryCoverage & { id: string }>[]>(() => [
    { field: 'personName', headerName: 'Identidad al ejecutar', flex: 1, minWidth: 180 },
    { field: 'status', headerName: 'Cobertura', flex: 0.8, minWidth: 150, renderCell: ({ row }) => <Pill size="sm" variant="slate" showIcon glowColor={statusGlow(row.status)}>{accountDiscoveryStatus(row.status)}</Pill> },
    {
      field: 'includedAccounts',
      headerName: 'Cuentas catalogadas',
      flex: 0.7,
      minWidth: 160,
      valueFormatter: value => compactCountLabel(Number(value), 'Ninguna', 'Una'),
    },
    {
      ...WRAP_TEXT_COLUMN,
      field: 'message',
      headerName: 'Explicación',
      flex: 1.8,
      minWidth: 280,
      renderCell: ({ row }) => <span className="whitespace-normal break-words py-2 text-sm leading-relaxed text-primary-color">{row.message || '—'}</span>,
    },
  ], []);
  const gridRows = useMemo(
    () => (query.data?.items ?? []).map(row => ({ ...row, id: row.personId })),
    [query.data],
  );

  return <div className="flex h-full min-h-0 flex-1 flex-col">
    <FilterBar variant="tab-header">
      <p className="m-0 text-xs text-secondary-color">Muestra si se completó la comparación según la política y cuántas Cuentas ya catalogadas se incluyeron por Identidad.</p>
    </FilterBar>
    {query.error && <CertificationTableMessage role="alert">{query.error instanceof Error ? query.error.message : 'No se pudo consultar la cobertura.'}</CertificationTableMessage>}
    <div className="min-h-[260px] min-w-0 w-full flex-1">
      <DataGrid size="full" rows={gridRows} columns={columns} rowHeight={64} emphasizedHeader hideFooter
        loading={query.isPending || query.isPlaceholderData} sortingMode="server" sortModel={sort}
        onSortModelChange={next => { setSort(next); setPage(1); }}
        slots={{ noRowsOverlay: CertificationGridNoRowsOverlay }}
        sx={{ '& .MuiDataGrid-row, & .MuiDataGrid-cell': { minHeight: '64px !important' } }} />
    </div>
    <div className="shrink-0 px-4 pb-3 pt-2">
      <Pagination
        page={query.data?.page ?? page}
        pageSize={pageSize}
        total={query.data?.total ?? 0}
        loading={query.isFetching}
        itemLabel="Identidades con cobertura"
        pageSizeOptions={[25, 50, 100]}
        onPageChange={(nextPage, size) => {
          setPage(nextPage);
          setPageSize(size);
        }}
      />
    </div>
  </div>;
}

function AccountDiscoveryObservationView({ target, ianaTimeZone, registerBeforeClose }: {
  target: ObservationDrawerTarget;
  ianaTimeZone: string;
  registerBeforeClose: (handler: (() => Promise<boolean>) | null) => void;
}) {
  const observation = target.observation;

  return (
    <div className="flex min-h-0 flex-1 flex-col bg-background">
      <DetailHeader>
        <DetailHeader.Top>
          <DetailHeader.Identity>
            <DetailHeader.Avatar gradient="from-blue-500 via-indigo-500 to-violet-600" />
            <DetailHeader.Headings>
              <DetailHeader.Title>{observation.accountName}</DetailHeader.Title>
              <DetailHeader.Subtitle><span>{observation.externalAccountId}</span></DetailHeader.Subtitle>
            </DetailHeader.Headings>
          </DetailHeader.Identity>
        </DetailHeader.Top>
        <DetailHeader.Kpis>
          <KpiStrip
            gap="gap-2.5 sm:gap-3"
            items={[
              { id: 'result', icon: <SearchCheck />, label: 'Resultado', value: accountDiscoveryStatus(observation.status) },
              { id: 'candidates', icon: <Users />, label: 'Titulares posibles', value: compactCountLabel(observation.candidates.length, 'Ninguno', 'Uno') },
              { id: 'history', icon: <History />, label: 'Decisiones registradas', value: compactCountLabel(observation.resolutions.length, 'Ninguna', 'Una') },
            ]}
          />
        </DetailHeader.Kpis>
      </DetailHeader>
      <div className="min-h-0 flex-1 overflow-y-auto px-4 pb-4 pt-3 sataxis-custom-scrollbar">
        <AccountOwnershipResolutionForm
          key={`${observation.id}:${observation.resolutions[0]?.id ?? ''}`}
          observation={observation}
          ianaTimeZone={ianaTimeZone}
          onRefresh={target.refresh}
          registerBeforeClose={registerBeforeClose}
        />
      </div>
    </div>
  );
}

function Observations({ executionId, onOpenObservation }: {
  executionId: string;
  onOpenObservation: (target: ObservationDrawerTarget) => void;
}) {
  const { canResolve } = useAccountDiscoveryPermissions();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(25);
  const query = useAccountDiscoveryObservations(executionId, page, pageSize);

  const openObservation = useCallback((observation: AccountDiscoveryObservation) => {
    const action = accountDiscoveryObservationAction(observation, canResolve);
    if (!action) return;

    const refresh = async (): Promise<unknown> => {
      const refreshed = await query.refetch();
      const updatedObservation = refreshed.data?.items.find(item => item.id === observation.id);
      if (updatedObservation) onOpenObservation({ observation: updatedObservation, refresh });
      return refreshed;
    };

    onOpenObservation({ observation, refresh });
  }, [canResolve, onOpenObservation, query]);

  const columns = useMemo<GridColDef<AccountDiscoveryObservation>[]>(() => [
    {
      field: 'accountName', headerName: 'Nombre original', flex: 1, minWidth: 190,
      renderCell: ({ row }) => <span className="whitespace-normal break-words py-2 text-sm leading-relaxed text-primary-color">{row.accountName || '—'}</span>
    },
    { field: 'externalAccountId', headerName: 'ID externo', flex: 1, minWidth: 170 },
    { field: 'status', headerName: 'Resultado', flex: 1.1, minWidth: 230, renderCell: ({ row }) => <Pill size="sm" variant="slate" showIcon glowColor={statusGlow(row.status)}>{accountDiscoveryStatus(row.status)}</Pill> },
    {
      ...WRAP_TEXT_COLUMN,
      field: 'message',
      headerName: 'Explicación',
      flex: 1.8,
      minWidth: 280,
      renderCell: ({ row }) => <span className="whitespace-normal break-words py-2 text-sm leading-relaxed text-primary-color">{row.message || '—'}</span>,
    },
    {
      field: 'actions',
      headerName: '',
      width: 54,
      sortable: false,
      filterable: false,
      renderCell: ({ row }) => {
        const action = accountDiscoveryObservationAction(row, canResolve);
        if (!action) return null;
        return (
          <TableButtonDropdown
            headerMode="none"
            buttons={[
              <DropdownListItem
                key="open-observation"
                icon={<Eye className="size-4" />}
                label={action.label}
                onClick={() => openObservation(row)}
              />,
            ]}
          />
        );
      },
    },
  ], [canResolve, openObservation]);

  return <div className="flex h-full min-h-0 flex-1 flex-col">
    <FilterBar variant="tab-header">
      <p className="m-0 text-xs text-secondary-color">Las ambigüedades permiten resolver la titularidad y las Cuentas con decisiones conservadas permiten consultar su historial.</p>
    </FilterBar>
    {query.error && <div className="px-4 pt-3"><CertificationTableMessage role="alert">{query.error instanceof Error ? query.error.message : 'No se pudieron cargar las observaciones.'}</CertificationTableMessage></div>}
    <div className="min-h-[260px] min-w-0 w-full flex-1">
      <DataGrid
        size="full"
        rows={query.data?.items ?? []}
        columns={columns}
        loading={query.isPending || query.isPlaceholderData}
        rowHeight={64}
        emphasizedHeader
        hideFooter
        slots={{ noRowsOverlay: CertificationGridNoRowsOverlay }}
        onRowClick={({ row }) => openObservation(row)}
        getRowClassName={({ row }) => accountDiscoveryObservationAction(row, canResolve) ? 'account-observation-actionable' : ''}
        sx={{
          '& .MuiDataGrid-row, & .MuiDataGrid-cell': { minHeight: '64px !important' },
          '& .account-observation-actionable': { cursor: 'pointer' },
        }}
      />
    </div>
    <div className="shrink-0 px-4 pb-3 pt-2">
      <Pagination page={page} pageSize={pageSize} total={query.data?.total ?? 0} loading={query.isFetching} itemLabel="Cuentas observadas" pageSizeOptions={[25, 50, 100]} onPageChange={(nextPage, size) => { setPage(nextPage); setPageSize(size); }} />
    </div>
  </div>;
}
