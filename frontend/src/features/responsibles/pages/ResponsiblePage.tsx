import { StatusIndicatorPill } from '@/components/PriorityPill';
import { EditButton, ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { useCatalogEntityNavigation } from '@/shared/hooks/useCatalogEntityNavigation';
import { useCatalogModalCoordinator } from '@/shared/hooks/useCatalogModalNavigation';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import CriticidadIndicator from '@/shared/ui/Pill/CriticidadIndicator';
import { Pill } from '@/shared/ui/Pill/Pill';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import type { GridColDef } from '@mui/x-data-grid';
import { Users } from 'lucide-react';
import { useEffect, useMemo } from 'react';
import { ResponsibleEdit } from '../components/ResponsibleEdit';
import { RESPONSIBLE_OWNER_FIELD_LABELS } from '../constants';
import type { ResponsibleRow } from '../domain/types/responsibleTypes';
import { useResponsibleQuery, useResponsibleRowQuery } from '../hooks/useResponsibleQuery';
import { useCanReadResponsibles, useResponsibleEditPermissions } from '../hooks/useResponsiblePermissions';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';

export function ResponsiblePage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps) {
  if (!useCanReadResponsibles())
    return <PageContainer><p role="status">No tenés permiso para consultar el listado de responsables.</p></PageContainer>;

  return <ResponsibleCatalog pageSize={pageSize} />;
}

function ResponsibleCatalog({ pageSize }: { pageSize: number }) {
  const canEdit = useResponsibleEditPermissions();
  const modalManager = useModalManager<ResponsibleRow>();
  const {
    filter,
    setFilter,
    search,
    setSearch,
    loading,
    pagedRows,
    pagination,
    refresh,
    sort,
    changeSort,
  } = useResponsibleQuery(pageSize);

  const {
    navigation,
    selectEntity: selectResponsible,
    replaceSelection: replaceResponsibleSelection,
    clearSelection: clearResponsibleSelection,
  } = useCatalogEntityNavigation('responsibleId');
  const selectedResponsibleId = navigation.id ? String(navigation.id) : null;
  const responsibleRowQuery = useResponsibleRowQuery(selectedResponsibleId);

  const selectionManager = useMemo(() => ({
    openViewById: async (id: string | number) => {
      if (String(modalManager.selectedId) === String(id)) {
        modalManager.setIsEditing(false);
        return true;
      }
      if (!responsibleRowQuery.row || String(responsibleRowQuery.row.id) !== String(id)) return false;
      return modalManager.openView(responsibleRowQuery.row);
    },
    openEditById: async (id: string | number) => {
      const row = String(modalManager.selectedId) === String(id) ? modalManager.selectedItem : responsibleRowQuery.row;
      if (!row || String(row.id) !== String(id)) return false;
      return canEdit[row.scope] ? modalManager.openEdit(row) : modalManager.openView(row);
    },
    closeModal: () => modalManager.closeModal(),
  }), [canEdit, modalManager, responsibleRowQuery.row]);

  const {
    manager: navigationManager,
    setEditing: handleEditingChange,
  } = useCatalogModalCoordinator(
    {
      navigation,
      selectEntity: selectResponsible,
      replaceSelection: replaceResponsibleSelection,
      clearSelection: clearResponsibleSelection,
    },
    modalManager,
    {
      selectionManager,
      ready: !selectedResponsibleId || Boolean(responsibleRowQuery.row),
    },
  );

  useEffect(() => {
    if (!selectedResponsibleId || !responsibleRowQuery.isError) return;
    void modalManager.closeModal(true);
    clearResponsibleSelection();
  }, [clearResponsibleSelection, modalManager, responsibleRowQuery.isError, selectedResponsibleId]);

  const columns = useMemo<GridColDef<ResponsibleRow>[]>(() => [
    {
      field: 'objectName',
      headerName: 'Elemento',
      renderHeader: () => <SortableColumnButton label="Elemento" field="objectName" sort={sort} onSort={changeSort} />,
      flex: 1,
      minWidth: 220,
      renderCell: (params) => (
        <CellTextStack
          primary={params.row.objectName}
          secondary={params.row.objectCode}
        />
      ),
    },
    {
      field: 'scope',
      headerName: 'Alcance',
      renderHeader: () => <SortableColumnButton label="Alcance" field="scope" sort={sort} onSort={changeSort} />,
      minWidth: 220,
      renderCell: (params) => <Pill variant="slate">{params.value}</Pill>,
    },
    {
      field: 'personName',
      headerName: 'Responsable',
      renderHeader: () => <SortableColumnButton label="Responsable" field="personName" sort={sort} onSort={changeSort} />,
      flex: 1,
      minWidth: 220,
      renderCell: (params) =>
        params.row.hasOwner ? (
          <CellTextStack
            primary={params.row.personName}
            secondary={params.row.personEmail || '-'}
          />
        ) : (
          <Pill variant="slate">Sin asignar</Pill>
        ),
    },
    {
      field: 'responsibility',
      headerName: 'Tipo de responsable',
      renderHeader: () => <SortableColumnButton label="Tipo de responsable" field="responsibility" sort={sort} onSort={changeSort} />,
      flex: 1,
      minWidth: 190,
      valueGetter: (_value, row) =>
        RESPONSIBLE_OWNER_FIELD_LABELS[row.ownerField] ?? row.responsibility,
    },
    {
      field: 'criticality',
      headerName: 'Criticidad',
      renderHeader: () => <SortableColumnButton label="Criticidad" field="criticality" sort={sort} onSort={changeSort} />,
      flex: 0,
      minWidth: 130,
      renderCell: (params) => <CriticidadIndicator value={params.value} />,
    },
    {
      field: 'status',
      headerName: 'Estado',
      renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={sort} onSort={changeSort} />,
      minWidth: 130,
      flex: 0,
      sortable: false,
      renderCell: (params) => (
        <StatusIndicatorPill value={params.value} minimal={false} />
      ),
    },
    {
      field: 'actions',
      headerName: '',
      sortable: false,
      minWidth: 50,
      flex: 0,
      filterable: false,
      disableColumnMenu: true,
      renderCell: (params) => (
        <TableButtonDropdown
          headerMode="none"
          buttons={[
            <ViewDetailButton
              key="view"
              onClick={() => selectResponsible(params.row.id, 'view')}
            />,
            canEdit[params.row.scope] && <EditButton
              key="edit"
              label={params.row.hasOwner ? 'Editar' : 'Asignar'}
              onClick={() => selectResponsible(params.row.id, 'edit')}
            />,
          ]}
        />
      ),
    },
  ], [canEdit, changeSort, selectResponsible, sort]);

  return (
    <PageContainer>
      <SplitLayout<ResponsibleRow>
        pageHeader={
          <PageHeader
            title="Responsables"
            description="Administración y asignación de responsables sobre plataformas, aplicaciones y recursos corporativos."
            icon={
              <UserCardIconBadge
                icon={<Users size={20} />}
                textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        }
        rows={pagedRows}
        loading={loading}
        columns={columns}
        getRowId={(row) => row.id}
        total={pagination.total}
        page={pagination.page}
        pageSize={pagination.pageSize}
        search={search}
        onSearchChange={setSearch}
        searchPlaceholder="Buscar por elemento o responsable..."
        onPageChange={pagination.onPageChange}
        manager={navigationManager}
        onSelect={(item) => {
          if (item) selectResponsible(item.id, 'view');
          else clearResponsibleSelection();
        }}
        layoutMode="modal"

        expandedMaxWidth="wide"
        modalHeight={'compact'}
        filterSlot={
          <PillGroup
            groups={{
              id: 'assignment-filter',
              options: [
                { label: 'Asignados', value: 'assigned' },
                { label: 'Sin asignar', value: 'missing' },
                { label: 'Todos', value: 'all' },
              ],
              value: filter,
              onChange: (val) => setFilter(val as any),
            }}
          />
        }
        refreshSlot={
          <RefreshButton
            onRefresh={() => void refresh()}
            loading={loading}
          />
        }
        showColumnHeaders={true}
        showListHeader={false}
        editSlot={(item) => {
          const targetId = String(modalManager.selectedId ?? item.id);
          const selectedItem = responsibleRowQuery.row
            ?? (modalManager.selectedItem?.id === targetId
              ? modalManager.selectedItem
              : null);

          if (!selectedItem) {
            return (
              <EditableDetailPanel<ResponsibleRow>
                item={null}
                isLoading={responsibleRowQuery.isLoading}
                isError={responsibleRowQuery.isError}
                errorMessage="No se pudo cargar el responsable seleccionado. Es posible que ya no exista."
              >
                {() => null}
              </EditableDetailPanel>
            );
          }

          return (
            <ResponsibleEdit
              key={selectedItem.id}
              item={selectedItem}
              canEdit={canEdit[selectedItem.scope]}
              isEditing={modalManager.isEditing}
              onIsEditingChange={handleEditingChange}
              onSuccess={() => {
                void modalManager.closeModal(true);
                clearResponsibleSelection();
              }}
            />
          );
        }}
      />
    </PageContainer>
  );
}

export default ResponsiblePage;
