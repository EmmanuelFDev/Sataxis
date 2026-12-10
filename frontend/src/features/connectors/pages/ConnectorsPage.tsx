import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { workerOperationNavigation } from '@/features/worker-operations/domain/workerOperationsNavigation';
import { Plug } from 'lucide-react';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import type { SplitLayoutManager } from '@/shared/ui/SplitLayout/types';
import { ConnectorDialogs } from '../components/ConnectorDialogs';
import { ConnectorRunNavigationDetail } from '../components/ConnectorRunNavigationDetail';
import { ConnectorEditorForm } from '../components/ConnectorEditorForm';
import { useConnectorCatalogTable, type CatalogRow } from '../components/useConnectorCatalogTable';
import type { Connector } from '../connectorTypes';
import { useConnectorsPage } from '../hooks/useConnectorsPage';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { connectorListColumns } from '@/features/reports-catalog/report-columns/technicalAccessListColumns';
import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { isActiveConfiguredStatus } from '@/shared/status/configuredStatus';

export function ConnectorsPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps) {
  const permissions = useCatalogPermissions('Connector');
  if (!permissions.read) {
    return <PageContainer><p role="status">No tenés permiso para consultar conectores.</p></PageContainer>;
  }
  return <ConnectorsCatalog pageSize={pageSize} permissions={permissions} />;
}

function ConnectorsCatalog({ pageSize, permissions }: { pageSize: number; permissions: ReturnType<typeof useCatalogPermissions> }) {
  const canReadConnections = useResourcePermission('TechnicalConnection.Read');
  const canCreate = permissions.create && canReadConnections;
  const canPreview = useResourcePermission('Connector.PreviewData');
  const canReadRuns = useResourcePermission('Connector.ReadExecutionDetails');
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState<'All' | 'Active' | 'Inactive'>('All');
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'name', direction: 'asc' });
  const [pagination, setPagination] = useState({ page: 1, pageSize });
  const connectors = useConnectorsPage({
    ...pagination, search, status: statusFilter,
    sortBy: sort?.field ?? 'name', sortDir: sort?.direction ?? 'asc'
  });
  const open = (item: Connector) => void connectors.openConnector(item, 'view');
  const { rows, columns, selectedRow } = useConnectorCatalogTable({
    items: connectors.connectors, kind: 'connectors', catalog: connectors.catalog, platformMap: connectors.technicalPlatformMap,
    serverPaging: true,
    selectedId: connectors.editorMode === 'view' || connectors.editorMode === 'edit' ? connectors.selectedId : undefined,
    selectedItem: connectors.selectedConnector,
    onSelect: item => open(item as Connector), onOpen: item => open(item as Connector),
    onEdit: permissions.update ? item => void connectors.openConnector(item as Connector, 'edit') : undefined, sort,
    onToggleStatus: item => void connectors.toggleConnectorStatus(item as Connector),
    canToggleStatus: status => isActiveConfiguredStatus(status) ? permissions.deactivate : permissions.activate,
    busy: connectors.loading,
    onDelete: permissions.delete ? item => connectors.requestDelete(item as Connector) : undefined,
    onSort: field => { setSort(current => nextColumnSort(current, field)); setPagination(current => ({ ...current, page: 1 })); },
  });
  const page = connectors.page;
  const tableColumns = columns.filter(column => column.field !== 'createdAt' && column.field !== 'updatedAt');
  const manager: SplitLayoutManager<CatalogRow> = {
    selectedItem: selectedRow,
    isOpen: connectors.editorMode !== 'idle', isCreating: connectors.editorMode === 'create',
    isEditing: connectors.editorMode === 'edit',
    openView: row => connectors.openConnector(row.raw as Connector, 'view'),
    openEdit: row => connectors.openConnector(row.raw as Connector, 'edit'),
    setSelectedItem: row => {
      if (row) void connectors.openConnector(row.raw as Connector, 'view');
    },
    openModal: connectors.newConnector,
    closeModal: connectors.closeEditor,
  };
  const editor = <ConnectorEditorForm key={connectors.form.id || 'new'}
    catalog={connectors.catalog} technicalConnections={connectors.technicalConnections}
    selectedConnector={connectors.selectedConnector} editorMode={connectors.editorMode}
    editorSubtitle={connectors.editorSubtitle} form={connectors.form} validationErrors={connectors.validationErrors} runs={connectors.runs}
    runHistory={connectors.runHistory} loading={connectors.loading} testingConnection={connectors.testingConnection}
    onSubmit={connectors.saveConnector} onChooseTechnicalConnection={connectors.chooseTechnicalConnection}
    onUpdate={connectors.update} onTest={canPreview ? () => void connectors.testConnector() : undefined}
    onEdit={connectors.canEdit ? connectors.startEditing : undefined}
    onDelete={permissions.delete ? () => connectors.requestDelete() : undefined}
    beforeTaskNavigate={connectors.closeEditor}
    onCancel={connectors.cancelEditing} onClose={connectors.closeEditor} onOpenRunDetail={connectors.setRunDetail} />;

  const reportContext = useMemo<Readonly<Record<string, string>>>(() => ({
    search: search.trim(),
    status: statusFilter === 'All' ? '' : statusFilter,
    sortBy: sort?.field ?? 'name',
    sortDir: sort?.direction ?? 'asc',
  }), [search, sort?.direction, sort?.field, statusFilter]);

  return <PageContainer className="connectorCatalogPage">
    {connectors.retentionReviewReceipt && <Link className="text-sm text-primary-color underline"
      {...workerOperationNavigation(connectors.retentionReviewReceipt.id, { status: connectors.retentionReviewReceipt.status })}>
      Ver revisión de vínculos
    </Link>}
    <SplitLayout<CatalogRow>
      pageHeader={<PageHeader title="Conectores" icon={<IconBadge
        icon={<Plug className="h-5 w-5" />}
        textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
        bgColor="bg-[#e4eafd]" className="rounded-lg shrink-0" />}
        description="Configuración de conectores y operaciones que reutilizan Conexiones Técnicas." />}
      breadcrumbActionsSlot={
        <CatalogReportExportAction
          reportCode="LIST_CONNECTORS"
          title="Listado de Conectores"
          columns={connectorListColumns}
          total={connectors.total}
          loading={connectors.tableLoading}
          filters={reportContext}
        />
      }
      title="Listado" rows={rows}
      columns={tableColumns} expandedColumns={tableColumns} getRowId={row => row.id}
      getItemTitle={row => row.name || row.code || 'Conector'} loading={connectors.tableLoading}
      total={connectors.total} totalCount={connectors.totalCount} page={page} pageSize={pagination.pageSize}
      onPageChange={(nextPage, pageSize) => setPagination({ page: nextPage, pageSize })}
      manager={manager} layoutMode="modal"
      modalHeight={640}
      modalWidth="extra-wide"
      hasTabs expandedMaxWidth="wide" enableItemNavigation={!connectors.loading && connectors.editorMode === 'view'}
      onNavigateNext={manager.openView} onNavigatePrevious={manager.openView}
      createAction={canCreate ? { label: 'Crear', tooltip: 'Crear conector', disabled: connectors.loading } : undefined}
      createTitle="Nuevo conector" editTitle={connectors.editorTitle}
      entitySingular="conector" entityPlural="conectores" showColumnHeaders showListHeader={false}
      searchSlot={<SearchInput value={search} placeholder="Buscar por código, nombre o descripción..."
        onSearchChange={value => { setSearch(value); setPagination(current => ({ ...current, page: 1 })); }} />}
      filterSlot={<PillGroup groups={{
        id: 'status',
        options: [
          { label: 'Todos', value: 'All' },
          { label: 'Activos', value: 'Active' },
          { label: 'Inactivos', value: 'Inactive' },
        ],
        value: statusFilter,
        onChange: value => {
          setStatusFilter(value as 'All' | 'Active' | 'Inactive');
          setPagination(current => ({ ...current, page: 1 }));
        },
      }} />}
      actionsSlot={<RefreshButton onRefresh={() => void connectors.load()} loading={connectors.catalogLoading}
        disabled={connectors.editorMode === 'edit' || connectors.editorMode === 'create'} />}
      createSlot={canCreate ? editor : undefined} editSlot={editor} />
    <ConnectorDialogs pendingDelete={connectors.pendingDelete}
      testOutput={connectors.testOutput} runDetail={connectors.runDetail}
      onCancelDelete={() => connectors.setPendingDelete(null)}
      onConfirmDelete={reason => connectors.pendingDelete ? connectors.deleteConnector(connectors.pendingDelete, reason) : Promise.resolve(false)}
      onCloseTestOutput={() => connectors.setTestOutput(null)} onCloseRunDetail={() => connectors.setRunDetail(null)} />
    {canReadRuns && <ConnectorRunNavigationDetail />}
  </PageContainer>;
}
