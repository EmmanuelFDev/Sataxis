import { StatusIndicatorPill } from '@/components/PriorityPill';
import { DeleteButton, EditButton, ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import Button from '@/components/ui/AxisButton/Button';
import { useMultiSelection } from '@/shared/ui/Buttons/MultiSelectToggleButton';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { Pill } from '@/shared/ui/Pill/Pill';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import type { GridColDef } from '@mui/x-data-grid';
import { Download, Plus, Trash2 } from 'lucide-react';
import { useMemo } from 'react';
import { LabItemCreate, LabItemEdit, LabItemForm } from '../components';
import { useLabItemDelete } from '../hooks/useLabItemDelete';
import { useLabItemsQuery, type LabItem } from '../hooks/useLabItemsQuery';
import type { LabItemFormState } from '../types/labItem.types';

export { LabItemCreate, LabItemEdit, LabItemForm };
export type { LabItem, LabItemFormState };

export interface DrawerLayoutLabPageProps {
  pageSize?: number;
}

export function DrawerLayoutLabPage({ pageSize = 10 }: DrawerLayoutLabPageProps = {}) {
  const modalManager = useModalManager<LabItem>();
  const query = useLabItemsQuery({ initialPageSize: pageSize });
  const multiSelection = useMultiSelection();

  const { handleDelete } = useLabItemDelete({
    onDeleted: (deletedItem) => {
      query.removeItem(deletedItem.id);
      if (modalManager.selectedItem?.id === deletedItem.id) {
        modalManager.closeModal(true);
      }
    },
  });

  const columns = useMemo<GridColDef<LabItem>[]>(() => [
    {
      field: 'title',
      headerName: 'Tarea',
      flex: 1,
      minWidth: 320,
      renderCell: (params) => (
        <div className="flex items-center justify-between gap-3 h-full min-w-0 w-full pr-2">
          <CellTextStack
            primary={params.row.title}
            secondary={params.row.subtitle}
          />
          <div className="hidden xl:flex items-center gap-1.5 shrink-0 flex-nowrap">
            {params.row.tags?.map((tag) => (
              <Pill type="muted" key={tag}>
                {tag}
              </Pill>
            ))}
          </div>
        </div>
      ),
    },
    {
      field: 'status',
      headerName: 'Estado',
      width: 120,
      minWidth: 100,
      renderCell: (params) => (
        <StatusIndicatorPill
          value={params.row.status === 'Active' ? 'Activo' : 'Inactivo'}
          minimal={false}
        />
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
              onClick={() => modalManager.openView(params.row)}
            />,
            <EditButton
              key="edit"
              onClick={() => modalManager.openEdit(params.row)}
            />,
            <DeleteButton
              key="delete"
              onClick={() => void handleDelete(params.row)}
            />,
          ]}
        />
      ),
    },
  ], [modalManager, handleDelete]);

  const pageHeaderSlot = useMemo(() => (
    <PageHeader
      title="Lab · Drawer Layout"
      description="Página de prueba — layout con tabla principal y panel lateral Drawer emergente"
      actions={
        <Button
          className=' py-1'
          onClick={modalManager.openModal}
        >
          <Plus className="size-4 shrink-0" />
          Nueva tarea
        </Button>
      }
      icon={
        <UserCardIconBadge
          textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
          bgColor="bg-[#e4eafd]"
        />
      }
    />
  ), [modalManager.openModal]);

  const leftSlotContent = useMemo(() => (
    <PillGroup
      groups={{
        id: 'status',
        name: '',
        options: [
          { label: 'Todos', value: 'all' },
          { label: 'Activos', value: 'Active' },
          { label: 'Inactivos', value: 'Inactive' },
        ],
        value: query.statusFilter,
        onChange: (val) => query.setStatusFilter(val as 'all' | 'Active' | 'Inactive'),
      }}
    />
  ), [query.statusFilter, query.setStatusFilter]);

  const searchSlotContent = useMemo(() => (
    <SearchInput
      value={query.search}
      onSearchChange={query.setSearch}
      placeholder="Buscar tareas..."
    />
  ), [query.search, query.setSearch]);

  const rightSlotContent = useMemo(() => (
    <div className="flex items-center gap-1">
      <multiSelection.ToggleButton />
      <RefreshButton
        onRefresh={query.refresh}
        loading={query.loading}
      />
    </div>
  ), [query.refresh, query.loading, multiSelection.ToggleButton]);

  return (
    <PageContainer>
      <SplitLayout<LabItem>
        layoutMode="drawer"
        title="Tareas"
        pageHeader={pageHeaderSlot}
        searchSlot={searchSlotContent}
        filterSlot={leftSlotContent}
        actionsSlot={rightSlotContent}
        columns={columns}
        getRowId={(row) => row.id}
        query={query}
        manager={modalManager}
        getChildren={(row) => row.children}
        enableMultiSelection={multiSelection.enabled}
        showSelectionColumn={multiSelection.enabled}
        showNavigationInDetailHeader
        selectionActions={({ selectedIds, clearSelection }) => [
          {
            id: 'export_csv',
            label: 'Exportar',
            icon: <Download className="size-3.5" />,
            variant: 'outline',
            onClick: () => {
              alert(`Exportando ${selectedIds.length} tarea(s) seleccionada(s)...`);
              clearSelection();
            },
          },
          {
            id: 'actions',
            label: 'Acciones',
            children: [
              {
                id: 'activation',
                label: 'Activación',
                variant: 'outline',
                children: [
                  {
                    id: 'activate_all',
                    label: 'Activar seleccionados',
                    variant: 'ghost',
                    requiresConfirmation: true,
                    onClick: () => {
                      clearSelection();
                    },
                  },
                  {
                    id: 'deactivate_all',
                    label: 'Desactivar seleccionados',
                    variant: 'ghost',
                    requiresConfirmation: true,
                    onClick: () => {
                      clearSelection();
                    },
                  },
                ],
              },
              {
                id: 'delete_batch',
                label: `Eliminar (${selectedIds.length})`,
                icon: <Trash2 className="size-3.5" />,
                variant: 'danger',
                requiresConfirmation: true,
                confirmLabel: 'Eliminar',
                confirmationMessage: `¿Confirmas eliminar ${selectedIds.length === 1 ? 'esta tarea' : `estas ${selectedIds.length} tareas`}?`,
                onConfirm: () => {
                  selectedIds.forEach((id) => query.removeItem(Number(id)));
                  clearSelection();
                },
              },
            ],
          },
        ]}
        createSlot={() => (
          <LabItemCreate
            onCreated={(newItem) => {
              query.addItem(newItem);
              modalManager.closeModal(true);
            }}
            onCancel={modalManager.closeModal}
          />
        )}
        editSlot={(item) => (
          <LabItemEdit
            key={item.id}
            item={item}
            isEditing={modalManager.isEditing}
            onIsEditingChange={modalManager.setIsEditing}
            onDelete={handleDelete}
          />
        )}
      />
    </PageContainer>
  );
}
