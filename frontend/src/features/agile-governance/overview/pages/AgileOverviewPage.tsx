import { useEffect, useMemo, useState } from 'react';
import type { GridColDef } from '@mui/x-data-grid';
import { ExternalLink, Network } from 'lucide-react';
import { EditButton, ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { AgileOverviewEntityModal } from '../components/AgileOverviewEntityModal';
import { AgileOverviewKpis } from '../components/AgileOverviewKpis';
import { AgileStatusFilter } from '../../shared/components/AgileStatusFilter';
import { AgileCatalogExportAction } from '../../shared/components/AgileCatalogExportAction';
import { agileOverviewListColumns } from '@/features/reports-catalog/report-columns/agileListColumns';
import { useAgileOverview } from '../hooks/useAgileOverview';
import type { AgileOverviewNode } from '../domain/agileOverview.types';
import { useAgileModalManager } from '../../shared/hooks/useAgileModalManager';
import { AGILE_STRUCTURE_KINDS, agileStructureLabel, type AgileStructureKind } from '../../shared/domain/agileStructureKind';
import { getAgileOverviewNodePath } from '../domain/agileOverviewTree';
import { agileOverviewCatalogNavigation } from '../domain/agileOverviewNavigation';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import { Pill } from '@/shared/ui/Pill/Pill';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';

export interface AgileOverviewPageProps {
  showMetrics?: boolean;
}

function agileOverviewNodeNavigationId(node: AgileOverviewNode): string {
  return node.key;
}

function navigationNode(value: string): AgileOverviewNode | null {
  const separatorIndex = value.indexOf(':');
  if (separatorIndex <= 0 || separatorIndex === value.length - 1) return null;
  const kind = value.slice(0, separatorIndex) as AgileStructureKind;
  if (!AGILE_STRUCTURE_KINDS.includes(kind)) return null;

  return {
    key: value,
    id: value.slice(separatorIndex + 1),
    kind,
    code: '',
    name: '',
    parentKey: '',
    ownerName: '',
    status: 'Activo',
    members: 0,
    structureRoleConfigurationCount: 0,
    pendingChanges: 0,
    governedOperations: [],
  };
}

export function AgileOverviewPage({ showMetrics = true }: AgileOverviewPageProps = {}) {
  const canReadTribes = useResourcePermission('AgileTribe.Read');
  const canReadSquads = useResourcePermission('AgileSquad.Read');
  const canReadChapters = useResourcePermission('AgileChapter.Read');
  const canReadGuilds = useResourcePermission('AgileGuild.Read');
  if (!(canReadTribes && canReadSquads && canReadChapters && canReadGuilds)) {
    return <PageContainer><p role="status">Vista Agile requiere poder consultar Tribes, Squads, Chapters y Guilds.</p></PageContainer>;
  }
  return <AgileOverviewContent showMetrics={showMetrics} />;
}

function AgileOverviewContent({ showMetrics }: { showMetrics: boolean }) {
  const overview = useAgileOverview();
  const navigateEntity = useEntityNavigation();
  const { manager, navigation } = useAgileModalManager<AgileOverviewNode>('agileNodeId', {
    items: overview.data?.nodes,
    ready: !overview.isLoading,
    getItemId: agileOverviewNodeNavigationId,
  });
  const [expandedRowIds, setExpandedRowIds] = useState<ReadonlySet<string | number>>(new Set());
  const typeFilters = useMemo<TableFilterDefinition[]>(() => [{
    kind: 'single-select',
    id: 'agile-structure-type',
    label: 'Tipo',
    icon: <Network className="size-4" />,
    value: overview.kindFilter,
    emptyValue: '',
    options: AGILE_STRUCTURE_KINDS.map(kind => ({ value: kind, label: agileStructureLabel(kind) })),
    onValueChange: value => overview.setKindFilter(value as AgileStructureKind | ''),
  }], [overview.kindFilter, overview.setKindFilter]);
  const selected = useMemo(() => {
    if (!navigation.id) return null;
    const selectedKey = String(navigation.id);
    const findNode = (nodes: readonly AgileOverviewNode[]): AgileOverviewNode | null => {
      for (const node of nodes) {
        if (node.key === selectedKey) return node;
        const child = findNode(node.children ?? []);
        if (child) return child;
      }
      return null;
    };

    return findNode(overview.tree) ?? navigationNode(selectedKey);
  }, [navigation.id, overview.tree]);
  useEffect(() => {
    if (!navigation.id || overview.tree.length === 0) return;
    const ancestorKeys = getAgileOverviewNodePath(overview.tree, String(navigation.id))
      .slice(0, -1)
      .map(node => node.key);
    if (ancestorKeys.length === 0) return;
    setExpandedRowIds(previous => {
      const next = new Set(previous);
      let changed = false;
      for (const key of ancestorKeys) {
        if (next.has(key)) continue;
        next.add(key);
        changed = true;
      }
      return changed ? next : previous;
    });
  }, [navigation.id, overview.tree]);
  const columns = useMemo<GridColDef<AgileOverviewNode>[]>(() => [
    {
      field: 'name',
      headerName: 'Nombre',
      renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={overview.sort} onSort={overview.changeSort} />,
      flex: 1,
      minWidth: 0,
      renderCell: params => (
        <CellTextStack primary={params.row.name} secondary={params.row.code} />
      ),
    },
    {
      field: 'kind',
      headerName: 'Tipo',
      renderHeader: () => <SortableColumnButton label="Tipo" field="kind" sort={overview.sort} onSort={overview.changeSort} />,
      width: 120,
      renderCell: params => (
        <Pill size="sm" variant="slate">{agileStructureLabel(params.row.kind)}</Pill>
      ),
    },
    createGovernanceTasksColumn<AgileOverviewNode>({
      getOperations: row => row.pendingOperations ?? row.governedOperations,
      columnWidth: 200,
    }),
    {
      field: 'status',
      headerName: 'Estado',
      renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={overview.sort} onSort={overview.changeSort} />,
      width: 120,
      renderCell: params => <StatusIndicatorPill value={params.row.status} minimal={false} />,
    },
    {
      field: 'actions',
      headerName: '',
      width: 50,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      align: 'right',
      headerAlign: 'right',
      renderCell: ({ row }) => {
        const catalogNavigation = agileOverviewCatalogNavigation(row);
        return (
          <div onClick={(e) => e.stopPropagation()}>
            <TableButtonDropdown
              headerMode="none"
              buttons={[
                <ViewDetailButton key="view" label="Ver" onClick={() => { void manager.openView(row); }} />,
                <EditButton key="edit" label="Editar" onClick={() => { void manager.openEdit(row); }} />,
                <DropdownListItem
                  key="catalog"
                  icon={<ExternalLink className="size-4" />}
                  label="Ir al catálogo"
                  onClick={() => navigateEntity(
                    { strategy: 'route', pathname: catalogNavigation.pathname },
                    { state: catalogNavigation.state },
                  )}
                />,
              ]}
            />
          </div>
        );
      },
    },
  ], [manager, navigateEntity, overview.changeSort, overview.sort]);

  const expandedColumns = useMemo<GridColDef<AgileOverviewNode>[]>(() => [
    {
      field: 'name',
      headerName: 'Nombre',
      renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={overview.sort} onSort={overview.changeSort} />,
      flex: 1,
      minWidth: 260,
      renderCell: params => <CellTextStack primary={params.row.name} secondary={params.row.code} />,
    },
    {
      field: 'kind',
      headerName: 'Tipo',
      renderHeader: () => <SortableColumnButton label="Tipo" field="kind" sort={overview.sort} onSort={overview.changeSort} />,
      width: 120,
      renderCell: params => (
        <Pill size="sm" variant="slate">{agileStructureLabel(params.row.kind)}</Pill>
      ),
    },
    {
      field: 'code',
      headerName: 'Código',
      width: 160,
      renderCell: params => (
        <span className="text-xs text-secondary-color truncate">{params.value || '—'}</span>
      ),
    },
    createGovernanceTasksColumn<AgileOverviewNode>({ getOperations: row => row.pendingOperations ?? row.governedOperations }),
    {
      field: 'status',
      headerName: 'Estado',
      renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={overview.sort} onSort={overview.changeSort} />,
      width: 120,
      renderCell: params => <StatusIndicatorPill value={params.row.status} minimal={false} />,
    },
    {
      field: 'actions',
      headerName: '',
      width: 80,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      align: 'right',
      headerAlign: 'right',
      renderCell: ({ row }) => {
        const catalogNavigation = agileOverviewCatalogNavigation(row);
        return (
          <div onClick={(e) => e.stopPropagation()}>
            <TableButtonDropdown
              headerMode="none"
              buttons={[
                <ViewDetailButton key="view" label="Ver" onClick={() => { void manager.openView(row); }} />,
                <EditButton key="edit" label="Editar" onClick={() => { void manager.openEdit(row); }} />,
                <DropdownListItem
                  key="catalog"
                  icon={<ExternalLink className="size-4" />}
                  label="Ir al catálogo"
                  onClick={() => navigateEntity(
                    { strategy: 'route', pathname: catalogNavigation.pathname },
                    { state: catalogNavigation.state },
                  )}
                />,
              ]}
            />
          </div>
        );
      },
    },
  ], [manager, navigateEntity, overview.changeSort, overview.sort]);

  return (
    <PageContainer>
      <PageHeader
        BorderBottom={false}
        icon={<IconBadge icon={<Network size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" className="rounded-lg shrink-0" />}
        title="Vista Agile"
        description="Estructura transversal de Tribes, Squads, Chapters y Guilds."
      />
      {showMetrics && (
        <div className="shrink-0 border-b border-soft">
          <AgileOverviewKpis data={overview.data} isLoading={overview.isLoading} />
        </div>
      )}
      <SplitLayout<AgileOverviewNode>
        layoutMode="modal"
        breadcrumbActionsSlot={(
          <AgileCatalogExportAction
            reportCode="LIST_AGILE_OVERVIEW"
            title="Listado de Vista Agile"
            columns={agileOverviewListColumns}
            total={overview.total}
            loading={overview.loading}
            filters={overview.reportContext}
          />
        )}
        panelRowDividers={false}
        scrollMask
        disableHorizontalScroll
        hasTabs
        modalMinHeight="compact"
        modalHeight="auto"
        modalWidth="medium"
        expandedMaxWidth="wide"
        showDetailExpandButton={false}
        title="Estructura"
        searchSlot={<SearchInput value={overview.search} onSearchChange={overview.setSearch} placeholder="Buscar en la organización Agile..." />}
        filterSlot={<div className="flex items-center gap-2">
          <AgileStatusFilter
            value={overview.statusFilter}
            onChange={overview.setStatusFilter}
          />
          <TableFilters filters={typeFilters} />
        </div>}
        hasActiveFilters={overview.statusFilter !== 'all' || overview.kindFilter !== ''}
        onClearFilters={() => {
          overview.setSearch('');
          overview.setStatusFilter('all');
          overview.setKindFilter('');
        }}
        actionsSlot={<RefreshButton onRefresh={() => void overview.refetch()} loading={overview.isFetching} />}
        rows={overview.tree}
        total={overview.total}
        page={overview.page}
        pageSize={overview.pageSize}
        pageSizeOptions={[10, 20, 30, 50]}
        onPageChange={overview.setPage}
        columns={columns}
        expandedColumns={expandedColumns}
        getRowId={row => row.key}
        getChildren={row => row.children}
        getItemTitle={row => row.name}
        manager={manager}
        selected={selected}
        expandedRowIds={expandedRowIds}
        onExpandedRowIdsChange={setExpandedRowIds}
        showPagination
        loading={overview.loading}
        editSlot={item => (
          <AgileOverviewEntityModal
            key={item.key}
            node={item}
            isEditing={manager.isEditing}
            onIsEditingChange={manager.setIsEditing}
          />
        )}
      />
    </PageContainer>
  );
}

export default AgileOverviewPage;
