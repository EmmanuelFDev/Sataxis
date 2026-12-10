import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useMemo } from 'react';
import type { GridColDef } from '@mui/x-data-grid';
import { Power } from 'lucide-react';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DeleteButton, EditButton, ViewDetailButton } from '@/components/shared/actions/TableActions';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import CriticidadIndicator from '@/shared/ui/Pill/CriticidadIndicator';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import type { TechnicalPlatform } from '../api/technicalPlatformContracts';
import { platformOwnerLabel, platformTypeLabel, type TechnicalPlatformSortColumn } from '../domain/technicalPlatformModel';

export interface TechnicalPlatformColumnsOptions {
  sortBy: TechnicalPlatformSortColumn;
  sortDir: 'asc' | 'desc';
  onSort: (column: TechnicalPlatformSortColumn) => void;
  pendingId: string | null;
  deleteReady: boolean;
  onView: (item: TechnicalPlatform) => void;
  onEdit: (item: TechnicalPlatform) => boolean;
  onEditItem: (item: TechnicalPlatform) => void;
  canToggleStatus: (item: TechnicalPlatform) => boolean;
  onToggleStatus: (item: TechnicalPlatform) => void;
  onDelete?: (item: TechnicalPlatform) => void;
}
export function useTechnicalPlatformColumns(options: TechnicalPlatformColumnsOptions) {
  return useMemo<GridColDef<TechnicalPlatform>[]>(() => {
    const header = (field: TechnicalPlatformSortColumn, label: string) => ({
      field, headerName: label, sortable: false,
      renderHeader: () => <SortableColumnButton label={label} field={field}
        sort={{ field: options.sortBy, direction: options.sortDir }}
        onSort={() => options.onSort(field)} />,
    });
    return [
      {
        ...header('name', 'Nombre'), minWidth: 210, flex: 1.2,
        renderCell: ({ row }) => <CellTextStack primary={row.name} secondary={row.code} />
      },
      {
        ...header('type', 'Tipo'), minWidth: 150, flex: 0.8,
        renderCell: ({ row }) => <span className="text-sm font-normal text-primary-color truncate">{platformTypeLabel(row.type)}</span>
      },
      ...(['technical', 'functional', 'security'] as const).map((owner) => ({
        ...header(`${owner}OwnerPersonId`, { technical: 'Responsable técnico', functional: 'Responsable funcional', security: 'Responsable de seguridad' }[owner]),
        minWidth: 210, flex: 1,
        renderCell: ({ row }: { row: TechnicalPlatform }) => <span className="text-sm font-normal text-primary-color truncate">{platformOwnerLabel(row, owner)}</span>,
      })),
      {
        ...header('criticality', 'Criticidad'), minWidth: 130,
        renderCell: ({ row }) => <CriticidadIndicator value={row.criticality} />
      },
      createGovernanceTasksColumn<TechnicalPlatform>({
        getOperations: row => visibleEntityOperations(row),
        getDeletionPending: row => row.deletionPending,
        getDeletionTaskId: row => row.deletionTaskId,
      }),
      {
        ...header('status', 'Estado'), width: 120,
        renderCell: ({ row }) => <StatusIndicatorPill value={row.status === 'Active' ? 'Activo' : 'Inactivo'} minimal={false} />
      },
      {
        field: 'actions', headerName: '', width: 80, sortable: false, filterable: false, disableColumnMenu: true,
        renderCell: ({ row }) => {
          const blocked = row.deletionPending || row.governedOperations.some(hasActiveGovernedOperationWork) || options.pendingId === row.id;
          return <TableButtonDropdown headerMode="none" buttons={[
            <ViewDetailButton key="view" label="Ver" onClick={() => options.onView(row)} />,
            options.onEdit(row) && <EditButton key="edit" disabled={blocked} onClick={() => options.onEditItem(row)} />,
            options.canToggleStatus(row) && <DropdownListItem key="status" icon={<Power className="h-4 w-4" />}
              label={row.status === 'Active' ? 'Desactivar' : 'Activar'} isDisabled={blocked || options.pendingId !== null}
              onClick={() => options.onToggleStatus(row)} />,
            options.onDelete && <DeleteButton key="delete" isDanger disabled={blocked || options.pendingId !== null || !options.deleteReady}
              onClick={() => options.onDelete?.(row)} />,
          ]} />;
        }
      },
    ];
  }, [options.sortBy, options.sortDir, options.onSort, options.pendingId, options.deleteReady,
  options.onView, options.onEdit, options.onEditItem, options.canToggleStatus, options.onToggleStatus, options.onDelete]);
}
