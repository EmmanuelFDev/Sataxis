import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useMemo } from 'react';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import type { GridColDef } from '@mui/x-data-grid';
import { Network, Power } from 'lucide-react';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { canToggleConfiguredStatus, configuredStatusActionLabel } from '@/shared/status/configuredStatus';
import { useChapterStatusMutation } from '../hooks/useChapterStatusMutation';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import {
  DeleteButton,
  EditButton,
  ViewDetailButton,
} from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { AgileStatusFilter } from '../../../shared/components/AgileStatusFilter';
import { AgileCatalogExportAction } from '../../../shared/components/AgileCatalogExportAction';
import { agileChapterListColumns } from '@/features/reports-catalog/report-columns/agileListColumns';
import { ChapterCreate } from '../components/ChapterCreate';
import { ChapterEdit } from '../components/ChapterEdit';
import type { ChapterSummary } from '../domain/chapter.types';
import { PersonCountCell } from '@/shared/ui/PersonCountCell';
import { useChapterDelete } from '../hooks/useChapterDelete';
import { useChaptersQuery } from '../hooks/useChaptersQuery';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { useAgileModalManager } from '../../../shared/hooks/useAgileModalManager';

export function ChaptersPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps) {
  const permissions = useCatalogPermissions('AgileChapter');
  if (!permissions.read) {
    return <PageContainer><p role="status">No tenés permiso para consultar Chapters.</p></PageContainer>;
  }
  return <ChaptersPageCatalog pageSize={pageSize} permissions={permissions} />;
}

function ChaptersPageCatalog({ pageSize, permissions }: {
  pageSize: number;
  permissions: ReturnType<typeof useCatalogPermissions>;
}) {
  const query = useChaptersQuery(pageSize);
  const { manager } = useAgileModalManager<ChapterSummary>('chapterId', {
    items: query.items,
    ready: !query.loading,
    canEdit: permissions.update,
    canCreate: permissions.create,
  });
  const statusMutation = useChapterStatusMutation();
  const deletion = useChapterDelete(() => {
    void manager.closeModalReplacing(true);
  });

  const columns = useMemo<GridColDef<ChapterSummary>[]>(
    () => [
      {
        field: 'name',
        headerName: 'Nombre',
        renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={query.sort} onSort={query.changeSort} />,
        flex: 1,
        minWidth: 240,
        renderCell: params => (
          <CellTextStack
            primary={params.row.name}
            secondary={params.row.code}
          />
        ),
      },
      {
        field: 'ownerName',
        headerName: 'Responsable',
        renderHeader: () => <SortableColumnButton label="Responsable" field="ownerName" sort={query.sort} onSort={query.changeSort} />,
        flex: 1,
        minWidth: 190,
        renderCell: params => (
          <CellTextStack
            primary={params.row.ownerName || 'Sin responsable'}
            primaryClassName="font-normal text-primary-color text-sm truncate"
            secondary={params.row.ownerName ? params.row.parentName || 'Responsable Asignado' : null}
          />
        ),
      },
      {
        field: 'memberCount',
        headerName: 'Identidades vigentes',
        renderHeader: () => <SortableColumnButton label="Identidades vigentes" field="memberCount" sort={query.sort} onSort={query.changeSort} />,
        flex: 1,
        minWidth: 100,
        renderCell: params => <PersonCountCell count={params.row.memberCount} />,
      },
      createGovernanceTasksColumn<ChapterSummary>({ getOperations: row => row.pendingOperations ?? row.governedOperations }),
      {
        field: 'status',
        headerName: 'Estado',
        renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={query.sort} onSort={query.changeSort} />,
        width: 140,
        renderCell: params => (
          <StatusIndicatorPill value={params.row.status} minimal={false} />
        ),
      },
      {
        field: 'actions',
        headerName: '',
        width: 90,
        sortable: false,
        filterable: false,
        renderCell: params => {
          const blocked = params.row.governedOperations.some(
            hasActiveGovernedOperationWork,
          );

          return (
            <TableButtonDropdown
              headerMode="none"
              buttons={[
                <ViewDetailButton
                  key="view"
                  onClick={() => void manager.openView(params.row)}
                />,
                ...((permissions.update) ? [<EditButton
                  key="edit"
                  disabled={blocked || statusMutation.pendingId === params.row.id}
                  onClick={() => void manager.openEdit(params.row)}
                />] : []),
                ...((configuredStatusActionLabel(params.row.status) === 'Activar' ? permissions.activate : permissions.deactivate) ? [<DropdownListItem
                  key="status"
                  icon={<Power className="h-4 w-4" />}
                  label={configuredStatusActionLabel(params.row.status)}
                  isDisabled={blocked || statusMutation.pendingId !== null || deletion.pendingId === params.row.id
                    || !canToggleConfiguredStatus(params.row.status)}
                  onClick={() => void statusMutation.handleToggle(params.row)}
                />] : []),
                ...((permissions.delete) ? [<DeleteButton
                  key="delete"
                  disabled={blocked || deletion.pendingId === params.row.id || statusMutation.pendingId === params.row.id}
                  onClick={() => {
                    void deletion.handleDelete(params.row);
                  }}
                />] : []),
              ]}
            />
          );
        },
      },
    ],
    [deletion.handleDelete, deletion.pendingId, manager, statusMutation, query.sort, query.changeSort, permissions],
  );

  return (
    <PageContainer>
      <SplitLayout<ChapterSummary>
        pageHeader={(
          <PageHeader
            title="Chapters"
            description="Administración de comunidades de especialidad y sus responsables."
            icon={(
              <UserCardIconBadge
                icon={<Network size={20} />}
                textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            )}
          />
        )}
        breadcrumbActionsSlot={(
          <AgileCatalogExportAction
            reportCode="LIST_AGILE_CHAPTERS"
            title="Listado de Chapters"
            columns={agileChapterListColumns}
            total={query.total}
            loading={query.loading}
            filters={query.reportContext}
          />
        )}
        rows={query.items}
        loading={query.loading}
        columns={columns}
        getRowId={row => row.id}
        getItemTitle={row => row.name}
        total={query.total}
        page={query.page}
        pageSize={query.pageSize}
        onPageChange={query.onPageChange}
        manager={manager}
        createAction={permissions.create ? { label: 'Crear', tooltip: 'Crear Chapter' } : undefined}
        layoutMode="modal"
        modalMinHeight="small"
        modalHeight="auto"
        modalWidth="medium"
        hasTabs
        expandedMaxWidth="wide"
        entitySingular="Chapter"
        entityPlural="Chapters"
        paginationMode="normal"
        searchSlot={(
          <SearchInput
            value={query.search}
            onSearchChange={query.setSearch}
            placeholder="Buscar chapters..."
          />
        )}
        filterSlot={(
          <AgileStatusFilter
            value={query.statusFilter}
            onChange={query.setStatusFilter}
          />
        )}
        hasActiveFilters={query.statusFilter !== 'all'}
        onClearFilters={() => {
          query.setSearch('');
          query.setStatusFilter('all');
        }}
        actionsSlot={(
          <RefreshButton
            onRefresh={query.refresh}
            loading={query.refreshing}
          />
        )}
        showColumnHeaders
        showListHeader={false}
        createSlot={permissions.create ? (
          <ChapterCreate
            onCreated={() => {
              void manager.closeModalReplacing(true);
            }}
            onCancel={() => {
              void manager.closeModal();
            }}
          />
        ) : undefined}
        editSlot={item => (
          <ChapterEdit
            key={item.id}
            id={item.id}
            isEditing={manager.isEditing}
            onIsEditingChange={manager.setIsEditing}
            onDelete={permissions.delete ? detail => {
              void deletion.handleDelete(detail);
            } : undefined}
          />
        )}
      />
    </PageContainer>
  );
}

export default ChaptersPage;
