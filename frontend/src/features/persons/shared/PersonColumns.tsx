import type { GridColDef } from '@mui/x-data-grid';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import {
  DeleteButton,
  EditButton,
  ViewDetailButton,
} from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { ShieldCheck } from 'lucide-react';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { Pill } from '@/shared/ui/Pill/Pill';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { hasActiveGovernedEntityWork } from '@/shared/governed-operations/governedEntityState';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { Person } from '../domain/types/personTypes';
import { formatPersonFullName, formatPersonStatus } from '../form/domain/personPresentation';
import { PersonEmploymentStatusIcon } from '../form/presentation/PersonEmploymentStatusIcon';

export interface GetPersonColumnsOptions {
  layout?: 'default' | 'embedded';
  sort?: ColumnSort | null;
  onSort?: (field: string) => void;
  onView: (person: Person) => void;
  onEdit?: (person: Person) => void;
  onDelete?: (person: Person) => void;
  onApplyAccessModel?: (person: Person) => void;
  isDeleteDisabled?: (person: Person) => boolean;
}

export function getPersonColumns({
  layout = 'default',
  sort,
  onSort,
  onView,
  onEdit,
  onDelete,
  onApplyAccessModel,
  isDeleteDisabled,
}: GetPersonColumnsOptions): GridColDef<Person>[] {
  const embedded = layout === 'embedded';

  return [
    {
      field: 'visibleName',
      headerName: 'Nombre',
      renderHeader: () => (
        <SortableColumnButton
          label="Nombre"
          field="visibleName"
          sort={sort}
          onSort={onSort}
        />
      ),
      flex: embedded ? 1.35 : 1.2,
      minWidth: embedded ? 220 : 240,
      renderCell: (params) => (
        <CellTextStack
          primary={formatPersonFullName(params.row)}
          secondary={params.row.notes || ''}
        />
      ),
    },
    {
      field: 'primaryPosition',
      headerName: 'Posición laboral principal',
      renderHeader: () => (
        <SortableColumnButton
          label="Posición laboral principal"
          field="primaryPosition"
          sort={sort}
          onSort={onSort}
        />
      ),
      flex: embedded ? 1.05 : 1,
      minWidth: embedded ? 190 : 220,
      renderCell: (params) => (
        <Pill variant="slate" type="muted" size="sm">
          {params.row.primaryPosition?.name || 'Sin posición principal'}
        </Pill>
      ),
    },
    {
      field: 'employeeNumber',
      headerName: 'Legajo',
      renderHeader: () => (
        <SortableColumnButton
          label="Legajo"
          field="employeeNumber"
          sort={sort}
          onSort={onSort}
        />
      ),
      flex: embedded ? 0.7 : 0.8,
      minWidth: embedded ? 135 : 140,
      renderCell: (params) => (
        <span className="text-secondary-color text-normal font-normal text-sm truncate">
          {params.row.employeeNumber || 'Sin legajo'}
        </span>
      ),
    },
    {
      field: 'email',
      headerName: 'Email',
      renderHeader: () => (
        <SortableColumnButton
          label="Email"
          field="email"
          sort={sort}
          onSort={onSort}
        />
      ),
      flex: embedded ? 1.15 : 0.85,
      minWidth: embedded ? 180 : 200,
      renderCell: (params) => (
        <span className="text-primary-color text-normal font-normal text-sm truncate">
          {params.row.email || '—'}
        </span>
      ),
    },
    {
      ...createGovernanceTasksColumn<Person>({
        getOperations: row => row.pendingOperations,
        getDeletionPending: row => row.deletionPending,
        getDeletionTaskId: row => row.deletionTaskId,
      }),
      minWidth: embedded ? 180 : 260,
      flex: embedded ? 0.8 : 1.25,
    },
    {
      field: 'employmentStatus',
      headerName: 'Estado',
      renderHeader: () => (
        <SortableColumnButton
          label="Estado"
          field="employmentStatus"
          sort={sort}
          onSort={onSort}
        />
      ),
      minWidth: embedded ? 130 : 150,
      ...(embedded ? { width: 120 } : {}),
      flex: 0,
      sortable: false,
      renderCell: (params) => (
        <StatusIndicatorPill
          value={formatPersonStatus(params.row.employmentStatus)}
          icon={<PersonEmploymentStatusIcon status={params.row.employmentStatus} />}
          minimal={false}
        />
      ),
    },
    {
      field: 'actions',
      headerName: '',
      minWidth: embedded ? 48 : 100,
      width: embedded ? 48 : 100,
      flex: 0,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      renderCell: (params) => {
        const governedWorkActive = hasActiveGovernedEntityWork(params.row);
        const governedMutationBlocked = params.row.deletionPending || governedWorkActive;
        const deleteDisabled = governedMutationBlocked
          || Boolean(isDeleteDisabled?.(params.row));
        return (
          <TableButtonDropdown
            headerMode="none"
            buttons={[
              <ViewDetailButton
                key="view"
                onClick={() => onView(params.row)}
              />,
              ...(onEdit ? [<EditButton
                key="edit"
                disabled={governedMutationBlocked}
                onClick={() => onEdit(params.row)}
              />] : []),
              ...(onDelete ? [<DeleteButton
                key="delete"
                disabled={deleteDisabled}
                isDanger
                onClick={() => onDelete(params.row)}
              />] : []),
              ...(onApplyAccessModel ? [<DropdownListItem
                key="apply-access-model"
                label="Sincronizar accesos"
                icon={<ShieldCheck className="size-4" />}
                isDisabled={params.row.deletionPending}
                onClick={() => onApplyAccessModel(params.row)}
              />] : []),
            ]}
          />
        );
      },
    },
  ];
}
