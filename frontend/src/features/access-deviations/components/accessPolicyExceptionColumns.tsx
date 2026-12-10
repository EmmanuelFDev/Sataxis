import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import type { GridColDef } from '@mui/x-data-grid';
import { Ban } from 'lucide-react';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { Pill } from '@/shared/ui/Pill/Pill';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { ViewDetailButton } from '@/components/shared/actions/TableActions';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import type { EntityId } from '@/shared/entityId';
import type { AccessPolicyException } from '../domain/accessPolicyExceptionTypes';
import {
  accessPolicyExceptionLifecycleLabel,
  accessPolicyExceptionLifecycleTone,
} from '../domain/accessPolicyExceptionPresentation';

export interface AccessPolicyExceptionColumnsOptions {
  busyId: EntityId | null;
  revokeReady: boolean;
  sort: ColumnSort | null;
  onSort: (field: string) => void;
  onOpen: (item: AccessPolicyException) => void;
  onRevoke: (item: AccessPolicyException) => void;
}

export function getAccessPolicyExceptionColumns({
  busyId,
  revokeReady,
  sort,
  onSort,
  onOpen,
  onRevoke,
}: AccessPolicyExceptionColumnsOptions): GridColDef<AccessPolicyException>[] {
  const ordering = (field: string, label: string): Partial<GridColDef<AccessPolicyException>> => ({
    sortable: false,
    renderHeader: () => <SortableColumnButton label={label} field={field} sort={sort} onSort={onSort} />,
  });

  return [
    {
      field: 'justification',
      headerName: 'Justificación',
      ...ordering('justification', 'Justificación'),
      flex: 2,
      minWidth: 260,
      renderCell: ({ row }) => (
        <span className="truncate text-sm font-medium text-primary-color">{row.justification || 'Sin justificación'}</span>
      ),
    },
    {
      field: 'expiresAt',
      headerName: 'Vencimiento',
      ...ordering('expiresAt', 'Vencimiento'),
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }) => <TableDateCell value={row.expiresAt} />,
    },
    createGovernanceTasksColumn<AccessPolicyException>({ getOperations: row => visibleEntityOperations(row) }),
    {
      field: 'visibleStatus',
      headerName: 'Estado',
      ...ordering('visibleStatus', 'Estado'),
      minWidth: 180,
      flex: 1,
      renderCell: ({ row }) => (
        <Pill size="xs" variant="slate" showIcon glowColor={accessPolicyExceptionLifecycleTone(row)}>
          {accessPolicyExceptionLifecycleLabel(row)}
        </Pill>
      ),
    },
    {
      field: 'actions',
      headerName: '',
      width: 70,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      align: 'right',
      headerAlign: 'right',
      renderCell: ({ row }) => {
        const governedWorkActive = (row.governedOperations ?? []).some(hasActiveGovernedOperationWork);
        const revokeDisabled = !revokeReady || !row.canRevoke || governedWorkActive || busyId === row.id;
        return (
          <div className="flex w-full justify-end" onClick={event => event.stopPropagation()}>
            <TableButtonDropdown
              headerMode="none"
              buttons={[
                <ViewDetailButton key="view" label="Ver detalle" onClick={() => onOpen(row)} />,
                <DropdownListItem
                  key="revoke"
                  icon={<Ban className="size-4 text-inherit" />}
                  label="Revocar"
                  isDanger
                  isDisabled={revokeDisabled}
                  onClick={() => onRevoke(row)}
                />,
              ]}
            />
          </div>
        );
      },
    },
  ];
}
