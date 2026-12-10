import { IconBadge } from '@/components/svgIcon/svgIcon';
import { Button } from '@/components/ui/button';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { AlertCircle, Network, RefreshCw } from 'lucide-react';
import { useCallback, useMemo } from 'react';
import { Link } from 'react-router-dom';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
import type { OrgTreeNode } from '../domain/orgTreeTypes';
import { orgTreeCatalogNavigation } from '../domain/orgTreeNavigation';
import { useOrgTreeExplorer } from '../hooks/useOrgTreeExplorer';
import { OrgTreeNodeDetail } from './detail/OrgTreeNodeDetail';
import { getOrgTreeColumns, getOrgTreeExpandedColumns } from './tree/orgTreeColumns';

export function OrgTreeWorkspace() {
  const navigateEntity = useEntityNavigation();
  const {
    filteredTree,
    searchQuery,
    setSearchQuery,
    statusFilter,
    setStatusFilter,
    selectedNode,
    setSelectedNode,
    expandedRowIds,
    setExpandedRowIds,
    refetch,
    refresh,
    refreshing,
    isLoading,
    isError,
    error,
  } = useOrgTreeExplorer();

  const handleOpenNode = useCallback((node: OrgTreeNode) => {
    setSelectedNode(node);
  }, [setSelectedNode]);

  const handleOpenCatalog = useCallback((node: OrgTreeNode) => {
    const target = orgTreeCatalogNavigation(node.id);
    navigateEntity(
      { strategy: 'route', pathname: target.to },
      { state: target.state },
    );
  }, [navigateEntity]);

  const treeColumns = useMemo(
    () => getOrgTreeColumns(handleOpenNode, handleOpenCatalog),
    [handleOpenCatalog, handleOpenNode]
  );

  const treeExpandedColumns = useMemo(
    () => getOrgTreeExpandedColumns(handleOpenNode, handleOpenCatalog),
    [handleOpenCatalog, handleOpenNode]
  );

  const pageHeaderSlot = useMemo(
    () => {
      const selectedOrganizationUnitId = selectedNode?.sourceType === 'organizationUnit'
        ? selectedNode.id
        : undefined;
      return (
        <PageHeader
          icon={<IconBadge
            icon={<Network size={20} />}
            textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
            bgColor="bg-[#e4eafd]"
            className="rounded-lg shrink-0"
          />}
          title="Organigrama de la empresa"
          description="Estructura jerárquica de dependencias, direcciones, gerencias y unidades operativas."
          actions={(
            <Link className="ghostButton" {...orgTreeCatalogNavigation(selectedOrganizationUnitId)}>
              {selectedOrganizationUnitId ? 'Ir al catálogo' : 'Ir al catálogo de unidades'}
            </Link>
          )}
        />
      );
    },
    [selectedNode]
  );

  const searchSlot = useMemo(
    () => (
      <SearchInput
        value={searchQuery}
        onSearchChange={setSearchQuery}
        placeholder="Buscar en el organigrama..."
      />
    ),
    [searchQuery, setSearchQuery]
  );

  const filterSlot = useMemo(
    () => (
      <PillGroup
        groups={{
          id: 'status',
          options: [
            { label: 'Todos', value: 'all' },
            { label: 'Activos', value: 'Active' },
            { label: 'Inactivos', value: 'Inactive' },
          ],
          value: statusFilter,
          onChange: (val) => setStatusFilter(val as 'all' | 'Active' | 'Inactive'),
        }}
      />
    ),
    [statusFilter, setStatusFilter]
  );

  const actionsSlot = useMemo(
    () => (
      <RefreshButton
        onRefresh={() => void refresh()}
        loading={refreshing}
      />
    ),
    [refresh, refreshing]
  );

  if (isError) {
    return (
      <div className="flex flex-col items-center justify-center h-full p-8 text-center">
        <AlertCircle className="w-12 h-12 stroke-1 text-destructive mb-3" />
        <h3 className="text-base font-semibold text-primary-color mb-1">
          Error al cargar el organigrama
        </h3>
        <p className="text-xs text-secondary-color max-w-md mb-4">
          {error instanceof Error ? error.message : 'No se pudo conectar con el servidor para consultar el árbol de la empresa.'}
        </p>
        <Button onClick={() => void refetch()} variant="outline" size="sm">
          <RefreshCw size={14} className="mr-1.5" />
          Reintentar
        </Button>
      </div>
    );
  }

  return (
    <PageContainer >
      <SplitLayout<OrgTreeNode>
        layoutMode="panel"
        panelRowDividers={false}
        scrollMask
        disableHorizontalScroll
        title="Estructura"
        pageHeader={pageHeaderSlot}
        searchSlot={searchSlot}
        filterSlot={filterSlot}
        actionsSlot={actionsSlot}
        rows={filteredTree}
        columns={treeColumns}
        expandedColumns={treeExpandedColumns}
        getRowId={(row) => row.key}
        getChildren={(row) => row.children}
        getItemTitle={(row) => row.name}
        selected={selectedNode}
        onSelect={(node) => setSelectedNode(node)}
        expandedRowIds={expandedRowIds}
        onExpandedRowIdsChange={setExpandedRowIds}
        showPagination={false}
        loading={isLoading}
        detailSlot={<OrgTreeNodeDetail node={selectedNode} />}
      />
    </PageContainer>
  );
}
