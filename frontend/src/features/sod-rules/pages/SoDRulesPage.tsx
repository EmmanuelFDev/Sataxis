import { useCatalogPermissions, canChangeCatalogStatus } from '@/features/auth/useCatalogPermissions';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { useEffect, useMemo } from 'react';
import type { GridColDef } from '@mui/x-data-grid';
import { ShieldAlert } from 'lucide-react';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { useCatalogModalNavigation } from '@/shared/hooks/useCatalogModalNavigation';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import type { SoDRuleTableRow } from '../api/sodRuleContracts';
import { SoDRuleEditor } from '../components/SoDRuleEditor';
import { getSoDRulesColumns } from '../components/sodRulesColumns';
import type { SoDRuleStatusFilter } from '../domain/sodRuleModel';
import { useSoDRuleMutations } from '../hooks/useSoDRuleMutations';
import { useSoDRulesTableQuery } from '../hooks/useSoDRulesTableQuery';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';

export function SoDRulesPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps) {
  const canRead = useResourcePermission('SoDRule.Read');
  return canRead ? <AuthorizedSoDRulesPage pageSize={pageSize} /> : <PageContainer><p className="p-4 text-secondary-color">No tenés permiso para consultar las reglas SoD.</p></PageContainer>;
}

function AuthorizedSoDRulesPage({ pageSize }: { pageSize: number }) {
  const permissions = useCatalogPermissions('SoDRule');
  const manager = useModalManager<SoDRuleTableRow>();
  const table = useSoDRulesTableQuery({ initialPageSize: pageSize });
  const mutations = useSoDRuleMutations();
  const { notifyError } = useToastNotification();
  const {
    selectEntity,
    clearSelection,
    manager: navigationManager,
    setEditing: handleEditingChange,
    closeModal,
  } = useCatalogModalNavigation('sodRuleId', manager);

  useEffect(() => {
    if (table.error) notifyError(table.error, 'No se pudieron cargar las reglas SoD');
  }, [notifyError, table.error]);

  const sort = useMemo(() => ({ field: table.sortBy, direction: table.sortDir }), [table.sortBy, table.sortDir]);
  const columns = useMemo<GridColDef<SoDRuleTableRow>[]>(() => getSoDRulesColumns({
    sort,
    onSort: table.handleSort,
    onView: row => selectEntity(row.id, 'view'),
    onEdit: permissions.update ? row => selectEntity(row.id, 'edit') : undefined,
    canToggleStatus: row => canChangeCatalogStatus(row, permissions),
    onToggleStatus: row => { void mutations.toggleStatus(row); },
    onDelete: permissions.delete ? row => { void mutations.deleteRule(row); } : undefined,
    isMutatingStatus: mutations.isTogglingStatus,
  }), [mutations, permissions, selectEntity, sort, table.handleSort]);

  return <PageContainer>
    <SplitLayout<SoDRuleTableRow>
      pageHeader={
        <PageHeader title="Reglas SoD"
          description="Administración de incompatibilidades y segregación de funciones."
          icon={<IconBadge icon={<ShieldAlert size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" className="rounded-lg shrink-0" />}

        />
      }
      rows={table.items} columns={columns} loading={table.loading}
      getRowId={row => row.id} getItemTitle={row => row.name}
      total={table.total} page={table.page} pageSize={table.pageSize}
      pageSizeOptions={[10, 20, 25, 50, 100]}
      onPageChange={(page, pageSize) => { table.setPageSize(pageSize); table.setPage(page); }}
      manager={navigationManager}
      onSelect={item => { if (item) selectEntity(item.id, 'view'); else clearSelection(); }}
      createAction={permissions.create ? { label: 'Crear', tooltip: 'Crear regla SoD' } : undefined}
      layoutMode="modal" modalMinHeight="small" modalHeight="auto" modalWidth="wide" expandedMaxWidth="wide" hasTabs
      entitySingular="regla SoD" entityPlural="reglas SoD" paginationMode="normal"
      showColumnHeaders showListHeader={false}
      searchSlot={<SearchInput value={table.searchValue} onSearchChange={table.handleSearch} placeholder="Buscar por código o nombre..." />}
      filterSlot={<PillGroup groups={{
        id: 'status', options: [
          { label: 'Todos', value: 'All' }, { label: 'Activos', value: 'Active' }, { label: 'Inactivos', value: 'Inactive' },
        ], value: table.statusFilter, onChange: value => table.setStatusFilter(value as SoDRuleStatusFilter)
      }} />}
      hasActiveFilters={table.statusFilter !== 'All' || Boolean(table.submittedSearch)}
      onClearFilters={() => { table.handleSearch(''); table.setStatusFilter('All'); }}
      actionsSlot={<div className="flex items-center gap-2">
        {/* Exportación CSV retirada temporalmente de la tabla de Reglas SoD. */}
        <RefreshButton onRefresh={() => { void table.refetch(); }} loading={table.isFetching} />
      </div>}
      createSlot={permissions.create ? <SoDRuleEditor creating onClose={() => { void closeModal(); }} /> : undefined}
      editSlot={item => <SoDRuleEditor
        key={String(manager.selectedId ?? item.id)} id={manager.selectedId ?? item.id} initialRule={item}
        isEditing={permissions.update && manager.isEditing} onIsEditingChange={handleEditingChange}
        onClose={() => { void closeModal(); }}
      />}
    />
  </PageContainer>;
}
