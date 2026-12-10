import { IconBadge } from '@/components/svgIcon/svgIcon';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { ModelActionReasonModal } from '@/shared/governed-operations/ModelActionReasonModal';
import { Server } from 'lucide-react';
import { useEffect, useMemo } from 'react';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { technicalPlatformListColumns } from '@/features/reports-catalog/report-columns/technicalAccessListColumns';
import type { TechnicalPlatform } from '../api/technicalPlatformContracts';
import { TechnicalPlatformDefinition } from '../components/TechnicalPlatformDefinition';
import { useTechnicalPlatformColumns } from '../components/TechnicalPlatformsTable';
import type { TechnicalPlatformStatusFilter } from '../domain/technicalPlatformModel';
import { useTechnicalPlatforms } from '../hooks/useTechnicalPlatforms';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { useResourcePermission } from '@/features/auth/AuthContext';

export function TechnicalPlatformsPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps) {
  if (!useResourcePermission('TechnicalPlatform.Read'))
    return <PageContainer><p role="status">No tenés permiso para consultar Plataformas técnicas.</p></PageContainer>;
  return <TechnicalPlatformsCatalog pageSize={pageSize} />;
}

function TechnicalPlatformsCatalog({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps) {
  const platforms = useTechnicalPlatforms(pageSize);
  const { notifyError } = useToastNotification();
  useEffect(() => {
    if (platforms.error) notifyError(platforms.error, 'No se pudieron cargar las plataformas técnicas');
  }, [platforms.error, notifyError]);
  const columns = useTechnicalPlatformColumns({
    sortBy: platforms.sortBy, sortDir: platforms.sortDir, onSort: platforms.toggleSort,
    pendingId: platforms.pendingId, deleteReady: platforms.deleteReady,
    onView: platforms.openView, onEdit: platforms.canEdit, onEditItem: platforms.openEdit,
    canToggleStatus: platforms.canToggleStatus,
    onToggleStatus: platforms.toggleStatus, onDelete: platforms.permissions.delete ? platforms.remove : undefined,
  });
  const reportContext = useMemo<Readonly<Record<string, string>>>(() => ({
    search: platforms.search.trim(),
    status: platforms.statusFilter === 'All' ? '' : platforms.statusFilter,
    sortBy: platforms.sortBy,
    sortDir: platforms.sortDir,
  }), [platforms.search, platforms.sortBy, platforms.sortDir, platforms.statusFilter]);
  return <PageContainer>
    <SplitLayout<TechnicalPlatform>
      pageHeader={<PageHeader title="Plataformas técnicas" description="Definición, responsables y capacidades de las plataformas."
        icon={<IconBadge icon={<Server size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" className="rounded-lg shrink-0" />} />}
      breadcrumbActionsSlot={
        <CatalogReportExportAction
          reportCode="LIST_TECHNICAL_PLATFORMS"
          title="Listado de Plataformas técnicas"
          columns={technicalPlatformListColumns}
          total={platforms.total}
          loading={platforms.loading}
          filters={reportContext}
        />
      }
      rows={platforms.rows} columns={columns} loading={platforms.loading} getRowId={row => row.id} getItemTitle={row => row.name}
      total={platforms.total} page={platforms.page} pageSize={platforms.pageSize} onPageChange={platforms.onPageChange}
      pageSizeOptions={[10, 20, 25, 50, 100]} manager={platforms.manager}
      onSelect={item => {
        if (item) platforms.selectTechnicalPlatform(item.id, 'view');
        else platforms.clearTechnicalPlatformSelection();
      }}
      createAction={platforms.permissions.create ? { label: 'Crear', tooltip: 'Crear plataforma técnica' } : undefined}
      layoutMode="modal" modalMinHeight="compact" modalHeight="auto" modalWidth="medium" expandedMaxWidth="wide" hasTabs
      entitySingular="plataforma técnica" entityPlural="plataformas técnicas" paginationMode="normal"
      showColumnHeaders showListHeader={false}
      searchSlot={<SearchInput value={platforms.search} onSearchChange={platforms.setSearch} placeholder="Buscar por código, nombre o tipo..." />}
      filterSlot={<PillGroup groups={{
        id: 'status', options: [
          { label: 'Todos', value: 'All' }, { label: 'Activos', value: 'Active' }, { label: 'Inactivos', value: 'Inactive' },
        ], value: platforms.statusFilter, onChange: value => platforms.setStatusFilter(value as TechnicalPlatformStatusFilter)
      }} />}
      hasActiveFilters={platforms.statusFilter !== 'All'}
      onClearFilters={() => { platforms.setSearch(''); platforms.setStatusFilter('All'); }}
      actionsSlot={<div className="flex items-center gap-2">
        {/*         <TooltipIconButton tooltipText="Exportar página a CSV" onClick={platforms.exportCsv} disabled={platforms.rows.length === 0}><Download size={16} /></TooltipIconButton>
 */}        <RefreshButton onRefresh={() => { void platforms.refresh(); }} loading={platforms.refreshing} />
      </div>}
      createSlot={platforms.permissions.create ? <TechnicalPlatformDefinition key="create" controller={platforms} creating /> : undefined}
      editSlot={item => <TechnicalPlatformDefinition key={item.id} controller={platforms} item={item} />}
    />
    {platforms.actionTarget && <ModelActionReasonModal item={platforms.actionTarget.item}
      entityType="TechnicalPlatform" entityLabel="plataforma técnica" entityArticle="la"
      action={platforms.actionTarget.kind === 'delete' ? 'Delete' : 'Status'}
      onClose={platforms.closeAction} onSave={(_, reason) => platforms.confirmAction(reason)} />}
  </PageContainer>;
}
