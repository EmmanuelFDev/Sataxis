import type { EntityId } from '@/shared/entityId';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import type { DataTableRowGrouping } from '@/shared/ui/DataTable';
import { DataTableGroupingControl } from '@/shared/ui/DataTable';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { RemovableFilterPill } from '@/shared/ui/FilterBar/RemovableFilterPill';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import {
  createCriticalityTableFilter,
  TableFilters,
  type TableFilterDefinition,
} from '@/shared/ui/TableFilters';
import { AppWindow, Boxes, CalendarDays, ClipboardCheck, ListFilter, UserRound } from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';
import { notifyError } from '@/shared/hooks/useToastNotification';
import { useRememberedViewState } from '@/shared/hooks/useRememberedViewState';
import { useAccessDeviationQuery } from '../hooks/useAccessDeviationQuery';
import {
  ACCESS_DEVIATION_STATUSES,
  type AccessDeviationStatusFilter,
} from '../domain/accessDeviationStatus';
import type { AccessDeviation, AccessDeviationResolutionAction } from '../domain/accessDeviationTypes';
import { accessDeviationTitle } from '../domain/accessDeviationPresentation';
import type {
  AccessDeviationsPageController,
} from '../hooks/useAccessDeviationsPage';
import { AccessDeviationDetailView } from './AccessDeviationDetailContainer';
import { AccessDeviationResolutionModal } from './AccessDeviationResolutionModal';
import { getAccessDeviationColumns } from './accessDeviationColumns';
import {
  ACCESS_DEVIATION_CRITICALITY_GROUPS,
  ACCESS_DEVIATION_GROUPING_OPTIONS,
  ACCESS_DEVIATION_STATUS_GROUPS,
  resolveAccessDeviationCriticality,
  resolveAccessDeviationStatus,
  type AccessDeviationGroupingMode,
} from './accessDeviationGrouping';
import {
  ACCESS_DEVIATION_CATEGORY_FILTER_OPTIONS,
} from '../domain/accessDeviationFilterOptions';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { reportPeriodPresets } from '@/features/reports-catalog/reportPeriodPresets';
import { accessDeviationListColumns } from '@/features/reports-catalog/report-columns/governanceAndCertificationListColumns';
import {
  useAccessDeviationApplicationFilterCatalog,
  useAccessDeviationCampaignFilterCatalog,
  useAccessDeviationPersonFilterCatalog,
} from '../hooks/useAccessDeviationFilterCatalogs';

interface AccessDeviationExecutionFilter {
  name: string;
  deviationCount: number;
  onClear: () => void;
}

interface AccessDeviationsCatalogProps {
  controller: AccessDeviationsPageController;
  selectedDeviationId?: EntityId | null;
  onSelectDeviation: (deviationId: EntityId) => void;
  onCloseDeviation: () => void;
  executionFilter?: AccessDeviationExecutionFilter;
}

export function AccessDeviationsCatalog({
  controller: deviationsQuery,
  selectedDeviationId,
  onSelectDeviation,
  onCloseDeviation,
  executionFilter,
}: AccessDeviationsCatalogProps) {
  const modalManager = useModalManager<AccessDeviation>();
  const [groupingMode, setGroupingMode] = useRememberedViewState<AccessDeviationGroupingMode>(
    `access-deviations:deviations:${deviationsQuery.view}:grouping`,
    'status',
  );
  const [resolvingDeviation, setResolvingDeviation] = useState<AccessDeviation | null>(null);
  const [openCatalog, setOpenCatalog] = useState<'person' | 'application' | 'campaign' | null>(null);
  const personCatalog = useAccessDeviationPersonFilterCatalog(
    deviationsQuery.personId,
    openCatalog === 'person',
  );
  const applicationCatalog = useAccessDeviationApplicationFilterCatalog(
    deviationsQuery.businessApplicationId,
    openCatalog === 'application',
  );
  const campaignCatalog = useAccessDeviationCampaignFilterCatalog(
    deviationsQuery.campaignId,
    openCatalog === 'campaign',
  );
  const periodPresets = useMemo(() => reportPeriodPresets(), []);
  const detailQuery = useAccessDeviationQuery(selectedDeviationId ? String(selectedDeviationId) : null);
  const selectionManager = useMemo(() => ({
    openViewById: (id: EntityId) => {
      const item = detailQuery.data;
      if (!item) return Promise.resolve(false);
      if (
        modalManager.isViewing
        && String(modalManager.selectedId) === String(id)
        && modalManager.selectedItem === item
      ) {
        return Promise.resolve(true);
      }
      return modalManager.openView(item);
    },
    openEditById: modalManager.openEditById,
    closeModal: modalManager.closeModal,
  }), [detailQuery.data, modalManager]);

  // La fila sólo elige el ID. La consulta de detalle decide qué mostrar.
  const navigationManager = useMemo(() => ({
    ...modalManager,
    openView: async (_item: AccessDeviation) => true,
  }), [modalManager]);

  useModalSelection({
    manager: selectionManager,
    id: selectedDeviationId ?? null,
    mode: selectedDeviationId ? 'view' : null,
    ready: !deviationsQuery.isLoading && !detailQuery.isFetching && !detailQuery.error,
    closeWhenUnselected: true,
  });

  useEffect(() => {
    if (deviationsQuery.error) {
      notifyError(deviationsQuery.error);
    }
  }, [deviationsQuery.error]);

  useEffect(() => {
    if (detailQuery.error) {
      notifyError('No se pudo cargar el detalle del desvío.');
    }
  }, [detailQuery.error]);

  const columns = useMemo(
    () => getAccessDeviationColumns({
      sort: deviationsQuery.sort,
      onSort: deviationsQuery.changeSort,
      onOpen: deviation => onSelectDeviation(deviation.id),
      onResolve: deviation => setResolvingDeviation(deviation),
    }),
    [
      deviationsQuery.sort,
      deviationsQuery.changeSort,
      modalManager,
      onSelectDeviation,
    ],
  );

  const rowGrouping = useMemo<DataTableRowGrouping<AccessDeviation> | undefined>(
    () => {
      switch (groupingMode) {
        case 'criticality':
          return {
            getRowType: resolveAccessDeviationCriticality,
            groups: ACCESS_DEVIATION_CRITICALITY_GROUPS,
          };
        case 'status':
          return {
            getRowType: resolveAccessDeviationStatus,
            groups: ACCESS_DEVIATION_STATUS_GROUPS,
          };
        case 'none':
          return undefined;
        case 'type':
          return {
            getRowType: row => row.category ?? 'Other', groups: [
              { type: 'Access', title: 'Desvíos de accesos' }, { type: 'Account', title: 'Desvíos de cuentas' }, { type: 'Other', title: 'Otros desvíos' },
            ]
          };
        case 'case':
          return {
            getRowType: row => row.caseId ?? row.id,
            groups: Array.from(new Map(deviationsQuery.pagedAccessDeviations.map(row => [row.caseId ?? row.id,
            { type: row.caseId ?? row.id, title: `${accessDeviationTitle(row)} · ${row.detectionCount ?? 1} detecciones históricas` }])).values())
          };
      }
    },
    [groupingMode, deviationsQuery.pagedAccessDeviations],
  );

  const handleModalResolve = async (deviationId: string, accountId: string, reason: string, rowVersion: string) => {
    await deviationsQuery.resolveRecipient(deviationId, accountId, reason, rowVersion);
    setResolvingDeviation(null);
    const closed = await modalManager.closeModal(true);
    if (closed) onCloseDeviation();
  };

  const handleModalAction = async (
    deviation: AccessDeviation,
    action: AccessDeviationResolutionAction,
    comment: string,
  ) => {
    await deviationsQuery.applyAction(deviation, action, comment);
    setResolvingDeviation(null);
    const closed = await modalManager.closeModal(true);
    if (closed) onCloseDeviation();
  };

  const tableFilters: TableFilterDefinition[] = [
    {
      kind: 'single-select',
      id: 'category',
      label: 'Tipo',
      icon: <Boxes />,
      value: deviationsQuery.category || 'all',
      emptyValue: 'all',
      options: ACCESS_DEVIATION_CATEGORY_FILTER_OPTIONS,
      onValueChange: deviationsQuery.setCategory,
    },
    createCriticalityTableFilter({
      id: 'severity',
      value: deviationsQuery.severity || 'all',
      onValueChange: deviationsQuery.setSeverity,
    }),
    {
      kind: 'single-select',
      id: 'person',
      label: 'Identidad',
      icon: <UserRound />,
      value: deviationsQuery.personId,
      emptyValue: '',
      showEmptyOption: true,
      options: personCatalog.options,
      onValueChange: deviationsQuery.setPersonId,
      buscador: true,
      searchValue: personCatalog.search,
      onSearchChange: personCatalog.setSearch,
      searchPlaceholder: 'Buscar identidad...',
      isLoading: personCatalog.isLoading,
      hasNextPage: personCatalog.hasNextPage,
      isFetchingNextPage: personCatalog.isFetchingNextPage,
      fetchNextPage: personCatalog.fetchNextPage,
      onOpenChange: open => setOpenCatalog(open ? 'person' : null),
    },
    {
      kind: 'single-select',
      id: 'application',
      label: 'Aplicación',
      icon: <AppWindow />,
      value: deviationsQuery.businessApplicationId,
      emptyValue: '',
      showEmptyOption: true,
      options: applicationCatalog.options,
      onValueChange: deviationsQuery.setBusinessApplicationId,
      buscador: true,
      searchValue: applicationCatalog.search,
      onSearchChange: applicationCatalog.setSearch,
      searchPlaceholder: 'Buscar aplicación...',
      isLoading: applicationCatalog.isLoading,
      hasNextPage: applicationCatalog.hasNextPage,
      isFetchingNextPage: applicationCatalog.isFetchingNextPage,
      fetchNextPage: applicationCatalog.fetchNextPage,
      onOpenChange: open => setOpenCatalog(open ? 'application' : null),
    },
    {
      kind: 'single-select',
      id: 'campaign',
      label: 'Campaña',
      icon: <ClipboardCheck />,
      value: deviationsQuery.campaignId,
      emptyValue: '',
      showEmptyOption: true,
      options: campaignCatalog.options,
      onValueChange: deviationsQuery.setCampaignId,
      buscador: true,
      searchValue: campaignCatalog.search,
      onSearchChange: campaignCatalog.setSearch,
      searchPlaceholder: 'Buscar campaña...',
      isLoading: campaignCatalog.isLoading,
      hasNextPage: campaignCatalog.hasNextPage,
      isFetchingNextPage: campaignCatalog.isFetchingNextPage,
      fetchNextPage: campaignCatalog.fetchNextPage,
      onOpenChange: open => setOpenCatalog(open ? 'campaign' : null),
    },
    {
      kind: 'date-range',
      id: 'detected-period',
      label: 'Período detectado',
      icon: <CalendarDays />,
      value: { from: deviationsQuery.from, to: deviationsQuery.to },
      presets: periodPresets,
      onValueChange: deviationsQuery.setDateRange,
      modalTitle: 'Período detectado',
      modalSubtitle: 'Selecciona el rango de fechas en que se detectaron los desvíos.',
    },
    ...(deviationsQuery.view === 'history' ? [
      {
        kind: 'single-select' as const,
        id: 'history-view',
        label: 'Vista histórica',
        icon: <ListFilter />,
        value: deviationsQuery.unique ? 'unique' : 'all',
        emptyValue: 'all',
        options: [
          { label: 'Todas las detecciones', value: 'all' },
          { label: 'Desvíos únicos', value: 'unique' },
        ],
        onValueChange: (value: string) => deviationsQuery.setUnique(value === 'unique'),
      },
    ] : []),
  ];

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3 ">
      {/* Header with search bar and filters */}

      <div className="flex min-h-0 flex-1 flex-col ">
        <SplitLayout<AccessDeviation>
          rows={deviationsQuery.pagedAccessDeviations}
          loading={deviationsQuery.isLoading}
          columns={columns}
          getRowId={row => row.key}
          getItemTitle={accessDeviationTitle}
          total={deviationsQuery.total}
          page={deviationsQuery.page}
          pageSize={deviationsQuery.pageSize}
          onPageChange={deviationsQuery.changePage}
          manager={navigationManager}
          onSelect={(deviation) => {
            if (deviation) onSelectDeviation(deviation.id);
            else onCloseDeviation();
          }}
          rowGrouping={rowGrouping}
          layoutMode="drawer"
          drawerWidth="wide"
          showNavigationInDetailHeader
          entitySingular="desvío"
          entityPlural="desvíos"
          breadcrumbActionsSlot={
            <CatalogReportExportAction
              reportCode="LIST_ACCESS_DEVIATIONS"
              title="Listado de Desvíos detectados"
              columns={accessDeviationListColumns}
              total={deviationsQuery.total}
              loading={deviationsQuery.isLoading}
              filters={{
                search: deviationsQuery.filter.trim(),
                status: deviationsQuery.statusFilter === 'all' ? '' : deviationsQuery.statusFilter,
                criticality: deviationsQuery.severity === 'all' ? '' : deviationsQuery.severity,
                personId: deviationsQuery.personId,
                businessApplicationId: deviationsQuery.businessApplicationId,
                campaignId: deviationsQuery.campaignId,
                column_detectado: deviationsQuery.from || deviationsQuery.to
                  ? `${deviationsQuery.from}..${deviationsQuery.to}`
                  : '',
                sortBy: deviationsQuery.sort?.field ?? 'createdAt',
                sortDir: deviationsQuery.sort?.direction ?? 'desc',
              }}
            />
          }
          paginationMode="normal"
          rowHeight="auto"
          showListHeader={false}
          searchSlot={
            <SearchInput
              value={deviationsQuery.filter}
              onSearchChange={deviationsQuery.setSearch}
              placeholder="Buscar identidad, cuenta, acceso o aplicación..."
            />
          }
          filterSlot={
            <div className="flex flex-nowrap items-center gap-2">
              <PillGroup
                maxVisible={3}
                wrap={false}
                groups={{
                  id: 'access-deviation-status',
                  options: [
                    { label: 'Todos', value: 'all' },
                    { label: 'Abiertos', value: ACCESS_DEVIATION_STATUSES.Open },
                    { label: 'En revisión', value: ACCESS_DEVIATION_STATUSES.InReview },
                    { label: 'Pendientes de remediación', value: ACCESS_DEVIATION_STATUSES.PendingRemediation },
                    { label: 'Remediados', value: ACCESS_DEVIATION_STATUSES.Remediated },
                    { label: 'Falsos positivos', value: ACCESS_DEVIATION_STATUSES.FalsePositive },
                    { label: 'Riesgo aceptado', value: ACCESS_DEVIATION_STATUSES.AcceptedRisk },
                    { label: 'Cerrados', value: ACCESS_DEVIATION_STATUSES.Closed },
                  ],
                  value: deviationsQuery.statusFilter,
                  onChange: value => deviationsQuery.setStatusFilter(
                    value as AccessDeviationStatusFilter,
                  ),
                }}
              />
              <TableFilters filters={tableFilters} />
              {executionFilter && (
                <RemovableFilterPill
                  label="Ejecución"
                  value={`${executionFilter.name} · ${executionFilter.deviationCount}`}
                  title={executionFilter.name}
                  removeLabel="Quitar filtro de ejecución"
                  onRemove={executionFilter.onClear}
                />
              )}
            </div>
          }
          actionsSlot={
            <div className="flex items-center gap-1.5">
              <DataTableGroupingControl
                value={groupingMode}
                options={ACCESS_DEVIATION_GROUPING_OPTIONS}
                onChange={setGroupingMode}
              />
              <RefreshButton onRefresh={deviationsQuery.load} loading={deviationsQuery.isFetching} />
            </div>
          }
          editTitle={modalManager.selectedItem ? accessDeviationTitle(modalManager.selectedItem) : 'Desvío de acceso'}
          editSlot={deviation => (
            <AccessDeviationDetailView
              deviationId={deviation.id}
              query={detailQuery}
              initialDeviation={deviation}
              onClose={() => {
                void modalManager.closeModal().then(closed => {
                  if (closed) onCloseDeviation();
                });
              }}
            />
          )}
        />
        <AccessDeviationResolutionModal
          open={Boolean(resolvingDeviation)}
          deviation={resolvingDeviation}
          disabled={deviationsQuery.isResolvingRecipient}
          actionDisabled={deviationsQuery.isApplyingAction}
          onResolve={handleModalResolve}
          onApplyAction={handleModalAction}
          onClose={() => setResolvingDeviation(null)}
        />
      </div>
    </div>
  );
}
