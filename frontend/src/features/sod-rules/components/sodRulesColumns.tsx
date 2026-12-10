import type { GridColDef } from '@mui/x-data-grid';
import { Ban, CheckCircle2, Eye, Pencil, Trash2 } from 'lucide-react';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { CriticidadIndicator } from '@/shared/ui/Pill/CriticidadIndicator';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import type { SoDRuleTableRow } from '../api/sodRuleContracts';
import { sodPlatformLabel, sodStatusLabel, type SoDRuleSortColumn } from '../domain/sodRuleModel';
import { StatusIndicatorPill } from '@/components/PriorityPill';

export interface SoDRulesColumnsOptions {
  sort: ColumnSort | null;
  onSort: (field: string) => void;
  onView: (rule: SoDRuleTableRow) => void;
  onEdit?: (rule: SoDRuleTableRow) => void;
  canToggleStatus?: (rule: SoDRuleTableRow) => boolean;
  onToggleStatus: (rule: SoDRuleTableRow) => void;
  onDelete?: (rule: SoDRuleTableRow) => void;
  isMutatingStatus?: boolean;
}

export function getSoDRulesColumns({
  sort, onSort, onView, onEdit, canToggleStatus, onToggleStatus, onDelete, isMutatingStatus = false,
}: SoDRulesColumnsOptions): GridColDef<SoDRuleTableRow>[] {
  const ordering = (field: SoDRuleSortColumn, label: string): Partial<GridColDef<SoDRuleTableRow>> => ({
    sortable: false,
    renderHeader: () => <SortableColumnButton label={label} field={field} sort={sort} onSort={onSort} />,
  });

  return [
    {
      field: 'name', headerName: 'Nombre', ...ordering('name', 'Nombre'), minWidth: 240, flex: 1.4,
      renderCell: ({ row }) => <CellTextStack primary={row.name} secondary={row.description || undefined} />,
    },
    {
      field: 'technicalPlatform', headerName: 'Plataforma Técnica', ...ordering('technicalPlatform', 'Plataforma Técnica'),
      flex: 1,
      minWidth: 180,
      renderCell: ({ row }) => (
        <span className="text-sm text-primary-color font-normal">
          {sodPlatformLabel(row)}
        </span>
      ),
    },
    {
      field: 'validFrom', headerName: 'Desde', ...ordering('validFrom', 'Desde'), ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }) => <TableDateCell value={row.validFrom} fallback="Sin fecha" />,
    },
    {
      field: 'validTo', headerName: 'Hasta', ...ordering('validTo', 'Hasta'), ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }) => <TableDateCell value={row.validTo} fallback="Sin fecha" />,
    },
    {
      field: 'severity', headerName: 'Criticidad', ...ordering('severity', 'Criticidad'), minWidth: 120,
      renderCell: ({ row }) => <CriticidadIndicator value={row.severity} size="sm" />,
    },
    createGovernanceTasksColumn<SoDRuleTableRow>({
      getOperations: row => row.governedOperations,
      getDeletionPending: row => row.deletionPending,
      getDeletionTaskId: row => row.deletionTaskId,
    }),
    {
      field: 'status', headerName: 'Estado', ...ordering('status', 'Estado'), minWidth: 150,
      renderCell: ({ row }) => <StatusIndicatorPill value={sodStatusLabel(row)} />,
    },
    {
      field: 'actions', headerName: '', width: 80, sortable: false, filterable: false, disableColumnMenu: true,
      renderCell: ({ row }) => {
        const locked = row.deletionPending || (row.governedOperations ?? []).some(hasActiveGovernedOperationWork);
        const active = row.status === 'Active';
        return <TableButtonDropdown headerMode="none" buttons={[
          <DropdownListItem key="view" icon={<Eye className="size-4" />} label="Ver" onClick={() => onView(row)} />,
          ...(onEdit ? [<DropdownListItem key="edit" icon={<Pencil className="size-4" />} label="Editar" isDisabled={locked} onClick={() => onEdit(row)} />] : []),
          ...((!canToggleStatus || canToggleStatus(row)) ? [<DropdownListItem key="status" icon={active ? <Ban className="size-4" /> : <CheckCircle2 className="size-4" />} label={active ? 'Desactivar' : 'Activar'} isDisabled={locked || isMutatingStatus} onClick={() => onToggleStatus(row)} />] : []),
          ...(onDelete ? [<DropdownListItem key="delete" icon={<Trash2 className="size-4 text-red-600" />} label="Eliminar" className="text-red-600 hover:text-red-700" isDisabled={locked} onClick={() => onDelete(row)} />] : []),
        ]} />;
      },
    },
  ];
}
