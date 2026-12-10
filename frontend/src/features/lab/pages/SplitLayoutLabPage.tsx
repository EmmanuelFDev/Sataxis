import { StatusIndicatorPill } from '@/components/PriorityPill';
import { DeleteButton, EditButton, ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import Button from '@/components/ui/AxisButton/Button';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { HoverActions } from '@/shared/ui/HoverActions';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { Pill } from '@/shared/ui/Pill/Pill';
import { type SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import type { GridColDef } from '@mui/x-data-grid';
import { Copy, Pencil, Plus } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { LabItemCreate, LabItemEdit, LabItemForm } from '../components';
import { useLabItemDelete } from '../hooks/useLabItemDelete';
import { useLabItemsQuery, type LabItem } from '../hooks/useLabItemsQuery';
import type { LabItemFormState } from '../types/labItem.types';

export { LabItemCreate, LabItemEdit, LabItemForm };
export type { LabItem, LabItemFormState };

const STATUS_OPTIONS = [
  { label: 'Todos', value: 'all' },
  { label: 'Activos', value: 'Active' },
  { label: 'Inactivos', value: 'Inactive' },
];

export interface SplitLayoutLabPageProps {
  pageSize?: number;
}

const LAYOUT_MODE_LABELS = {
  drawer: 'Cajón lateral',
  modal: 'Modal',
  panel: 'Panel',
  split: 'Dividido',
  fullscreen: 'Pantalla completa',
} as const;

type LabLayoutMode = keyof typeof LAYOUT_MODE_LABELS;

export function SplitLayoutLabPage({ pageSize = 15 }: SplitLayoutLabPageProps = {}) {
  const modalManager = useModalManager<LabItem>();
  const query = useLabItemsQuery({ initialPageSize: pageSize });
  const [layoutMode, setLayoutMode] = useState<LabLayoutMode>('drawer');
  /*   const multiSelection = useMultiSelection();
   */
  const { handleDelete } = useLabItemDelete({
    onDeleted: (deletedItem) => {
      query.removeItem(deletedItem.id);
      if (modalManager.selectedItem?.id === deletedItem.id) {
        modalManager.closeModal(true);
      }
    },
  });

  // 1. Columnas compactas (Modo Triage / Panel lateral: 1 columna rica + menú de acciones)
  const columns = useMemo<GridColDef<LabItem>[]>(() => [
    {
      field: 'title',
      headerName: 'Tarea',
      flex: 1,
      renderCell: (params) => (
        <div className="flex items-center justify-between gap-2 h-full w-full pr-2" title={params.row.title}>
          <CellTextStack
            primary={params.row.title}
            secondary={params.row.subtitle}
          />
        </div>
      ),
    },
    {
      field: 'actions',
      headerName: '',
      sortable: false,
      width: 44,
      minWidth: 40,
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

  // 2. Columnas extendidas (Modo Auditoría / Tabla completa: columnas proporcionales)
  const expandedColumns = useMemo<GridColDef<LabItem>[]>(() => [
    {
      field: 'title',
      headerName: 'Tarea',
      flex: 2,
      minWidth: 240,
      renderCell: (params) => (
        <div className="flex items-center justify-between gap-2 h-full w-full pr-2" title={params.row.title}>
          <CellTextStack
            primary={params.row.title}
            secondary={params.row.subtitle}
          />
        </div>
      ),
    },
    {
      field: 'priority',
      headerName: 'Prioridad',
      flex: 1,
      minWidth: 120,
      renderCell: (params) => (
        <Pill variant="slate">
          {params.row.priority}
        </Pill>
      ),
    },
    {
      field: 'badge',
      headerName: 'Categoría',
      flex: 1,
      minWidth: 140,
      renderCell: (params) => (
        <span className="text-xs font-medium text-secondary-color">
          {params.row.badge}
        </span>
      ),
    },
    {
      field: 'status',
      headerName: 'Estado',
      flex: 1,
      minWidth: 120,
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
      width: 44,
      minWidth: 44,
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

  // 3. Slot de Header de Página (Acción principal visible en la vista a pantalla completa)
  const pageHeaderSlot = useMemo(() => (
    <PageHeader
      title="Lab · Split Layout"
      description="Página de prueba — layout dividido con detalle lateral y vista a pantalla completa"
      actions={
        <Button
          className="py-1"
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

  // 4. Slot de Búsqueda
  const searchSlot = useMemo(() => (
    <SearchInput
      value={query.search}
      onSearchChange={query.setSearch}
      placeholder="Buscar tareas..."
    />
  ), [query.search, query.setSearch]);

  // 5. Slot de Filtros
  const filterSlot = useMemo(() => (
    <PillGroup
      groups={{
        id: 'status',
        name: '',
        options: STATUS_OPTIONS,
        value: query.statusFilter,
        onChange: (val) => query.setStatusFilter(val as 'all' | 'Active' | 'Inactive'),
      }}
    />
  ), [query.statusFilter, query.setStatusFilter]);

  // 6. Slot de Herramientas de Lista (Utilidades de grilla)
  const actionsSlot = useMemo(() => (
    <div className="flex items-center gap-1">
      <HoverActions
        align="end"
        ariaLabel="Acciones rápidas de demostración"
        leadingContent="Demo"
        trigger={(
          <Button variant="muted" size="sm" className="h-8 px-3">
            Acciones al hover
          </Button>
        )}
        actions={[
          {
            id: 'copy-demo',
            label: 'Copiar',
            content: <Copy className="size-3.5" />,
            onClick: () => { },
          },
          {
            id: 'edit-demo',
            label: 'Editar',
            content: <Pencil className="size-3.5" />,
            onClick: () => { },
          },
        ]}
      />
      <RefreshButton
        onRefresh={query.refresh}
        loading={query.loading}
      />
    </div>
  ), [query.refresh, query.loading]);


  // 6. Acciones Masivas Flotantes
  const selectionActions = useCallback(
    ({ selectedIds, clearSelection }: { selectedIds: (string | number)[]; clearSelection: () => void }): SelectionActionOption[] => [
      {
        id: 'status_group',
        label: 'Acciones',
        children: [
          {
            id: 'activate_all',
            label: 'Activar seleccionados',
            variant: 'ghost',
            requiresConfirmation: false,
            onClick: () => {
              clearSelection();
            },
          },
          {
            id: 'deactivate_all',
            label: 'Desactivar seleccionados',
            variant: 'ghost',
            requiresConfirmation: false,
            onClick: () => {
              clearSelection();
            },
          },
        ],
      },
      {
        id: 'delete_batch',
        label: `Eliminar seleccionados`,
        variant: 'default',
        separator: true,
        maxSelections: 10,
        requiresConfirmation: true,
        confirmLabel: 'Eliminar',
        confirmationMessage: `¿Confirmas eliminar ${selectedIds.length === 1 ? 'esta tarea' : `estas ${selectedIds.length} tareas`}?`,
        onConfirm: () => {
          selectedIds.forEach((id) => query.removeItem(Number(id)));
          clearSelection();
        },
      },
      {
        id: 'sort_group',
        label: 'Ordenar por',
        secondaryText: 'Nombre',
        minSelections: 0,
        children: [
          { id: 'sort_name', label: 'Nombre', minSelections: 0, onClick: () => { } },
          { id: 'sort_created', label: 'Fecha de creación', minSelections: 0, onClick: () => { } },
          { id: 'sort_status', label: 'Estado', minSelections: 0, onClick: () => { } },
        ],
      },
      {
        id: 'view_group',
        label: 'Opciones de vista',
        secondaryText: LAYOUT_MODE_LABELS[layoutMode],
        minSelections: 0,
        children: (Object.entries(LAYOUT_MODE_LABELS) as [LabLayoutMode, string][]).map(([mode, label]) => ({
          id: `layout_${mode}`,
          label,
          selected: mode === layoutMode,
          minSelections: 0,
          onClick: () => setLayoutMode(mode),
        })),
      },
      {
        id: 'delete_all',
        label: 'Eliminar todas',
        minSelections: 0,
        variant: 'default',
        requiresConfirmation: true,
        confirmationMode: 'dialog',
        confirmationTitle: 'Eliminar todas las tareas',
        confirmLabel: 'Eliminar todo',
        confirmationMessage: '¿Confirmas eliminar todas las tareas del listado? Esta acción no se puede deshacer.',
        onConfirm: () => {
          query.removeAllItems();
          clearSelection();
        },
      },
    ],
    [layoutMode, query.removeItem, query.removeAllItems]
  );

  // 7. Slot de Creación
  const createSlot = useMemo(
    () => (
      <LabItemCreate
        onCreated={(newItem) => {
          query.addItem(newItem);
          modalManager.closeModal(true);
        }}
        onCancel={modalManager.closeModal}
      />
    ),
    [query.addItem, modalManager.closeModal]
  );

  return (
    <PageContainer>
      <SplitLayout<LabItem>
        layoutMode={layoutMode}
        title="Tareas"
        pageHeader={pageHeaderSlot}
        searchSlot={searchSlot}
        filterSlot={filterSlot}
        actionsSlot={actionsSlot}
        columns={columns}
        expandedColumns={expandedColumns}
        getRowId={(row: LabItem) => row.id}
        query={query}
        manager={modalManager}
        enableMultiSelection={true}
        showNavigationInDetailHeader
        selectionActions={selectionActions}
        selectionActionsDisplay="context-header-menu"
        selectionActionsMenuSide="right"
        createSlot={createSlot}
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
