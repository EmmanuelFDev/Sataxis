import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import type { GridColDef } from '@mui/x-data-grid';
import { Server, UserRound } from 'lucide-react';
import { ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import type { Account } from '../api/accountContracts';
import {
  accountPlatformLabel,
  accountStatusLabel,
  accountTypeLabel,
  type AccountSortColumn,
  type AccountStatusFilter,
} from '../domain/accountModel';
import type { ReactNode } from 'react';
import type { useAccountsTableQuery } from '../hooks/useAccountsTableQuery';
import { AccountPrivilegePill } from './AccountPrivilegePill';

interface AccountsTableProps {
  controller: ReturnType<typeof useAccountsTableQuery>;
  onView: (account: Account) => void;
  pageHeader?: ReactNode;
  breadcrumbActionsSlot?: ReactNode;
}

export function AccountsTable({ controller, onView, pageHeader, breadcrumbActionsSlot }: AccountsTableProps) {
  const sort = { field: controller.sortBy, direction: controller.sortDir };
  const header = (field: AccountSortColumn, label: string) => (
    <SortableColumnButton
      label={label}
      field={field}
      sort={sort}
      onSort={() => controller.toggleSort(field)}
      canClear={false}
    />
  );
  const columns: GridColDef<Account>[] = [
    {
      field: 'username', headerName: 'Nombre', flex: 1, minWidth: 160, sortable: false,
      renderHeader: () => header('username', 'Nombre'),
      renderCell: ({ row }) => (
        <CellTextStack
          primary={row.username}
          secondary={row.personEmployeeNumber ? `Legajo ${row.personEmployeeNumber}` : undefined}
        />
      ),
    },
    {
      field: 'technicalPlatform', headerName: 'Plataforma Técnica', minWidth: 190, flex: 1.15, sortable: false,
      renderHeader: () => header('technicalPlatform', 'Plataforma Técnica'),
      renderCell: ({ row }) => (
        <CellTextStack
          primary={accountPlatformLabel(row) || 'Sin plataforma'}
          secondary={row.technicalPlatformCode || undefined}
          primaryClassName="text-sm font-normal text-primary-color truncate"
        />
      ),
    },
    {
      field: 'accountType', headerName: 'Tipo', minWidth: 105, flex: 0.6, sortable: false,
      renderHeader: () => header('accountType', 'Tipo'),
      renderCell: ({ row }) => <span className="text-sm font-normal text-primary-color truncate">{accountTypeLabel(row.accountType)}</span>,
    },
    {
      field: 'domain', headerName: 'Dominio', flex: 0.8, sortable: false,
      renderHeader: () => header('domain', 'Dominio'),
      renderCell: ({ row }) => <span className="text-sm font-normal text-primary-color truncate">{row.domain || 'Sin dominio'}</span>,
    },
    {
      field: 'person', headerName: 'Persona', flex: 1, sortable: false,
      renderHeader: () => header('person', 'Persona'),
      renderCell: ({ row }) => <span className="text-sm font-normal text-primary-color truncate">{row.personId ? (row.personName || 'Sin dato') : 'Sin asociar'}</span>,
    },
    {
      field: 'isPrivileged', headerName: 'Clasificación', minWidth: 145, flex: 0.75, sortable: false,
      renderHeader: () => header('isPrivileged', 'Clasificación'),
      renderCell: ({ row }) => <AccountPrivilegePill isPrivileged={row.isPrivileged} />,
    },
    createGovernanceTasksColumn<Account>({
      getOperations: row => visibleEntityOperations(row),
      getDeletionPending: row => row.deletionPending,
      getDeletionTaskId: row => row.deletionTaskId,
    }),
    {
      field: 'status', headerName: 'Estado', minWidth: 110, width: 110, sortable: false,
      renderHeader: () => header('status', 'Estado'),
      renderCell: ({ row }) => <StatusIndicatorPill value={accountStatusLabel(row.status)} minimal={false} />,
    },
    {
      field: 'actions', headerName: '', minWidth: 48, width: 48, sortable: false,
      filterable: false, disableColumnMenu: true,
      renderCell: ({ row }) => (
        <div className="flex w-full items-center justify-center">
          <TableButtonDropdown headerMode="none" buttons={[
            <ViewDetailButton key="view" onClick={() => onView(row)} />,
          ]} />
        </div>
      ),
    },
  ];

  return (
    <SplitLayout<Account>
      pageHeader={pageHeader}
      breadcrumbActionsSlot={breadcrumbActionsSlot}
      rows={controller.rows}
      loading={controller.loading}
      columns={columns}
      getRowId={(row) => row.id}
      getItemTitle={(row) => row.username}
      total={controller.total}
      page={controller.page}
      pageSize={controller.pageSize}
      pageSizeOptions={[10, 20, 50]}
      onPageChange={(page, pageSize) => {
        if (pageSize !== controller.pageSize) controller.setPageSize(pageSize);
        else controller.setPage(page);
      }}
      selected={null}
      onRowClick={(row) => { onView(row); return false; }}
      layoutMode="modal"
      modalMinHeight="standard"
      modalHeight="auto"
      modalWidth="wide"
      expandedMaxWidth="wide"
      entitySingular="Cuenta"
      entityPlural="Cuentas"
      paginationMode="normal"
      searchSlot={
        <SearchInput
          value={controller.searchValue}
          onSearchChange={controller.setSearchValue}
          onSearch={controller.searchNow}
          placeholder="Buscar cuenta, dominio o persona..."
        />
      }
      filterSlot={
        <div className="flex flex-nowrap items-center gap-2">
          <PillGroup
            groups={{
              id: 'status',
              options: [
                { label: 'Todos', value: 'All' },
                { label: 'Activos', value: 'Active' },
                { label: 'Inactivos', value: 'Inactive' },
              ],
              value: controller.statusFilter,
              onChange: (value) => controller.setStatusFilter(value as AccountStatusFilter),
            }}
          />
          <TableFilters filters={[
            {
              kind: 'single-select',
              id: 'technical-platform',
              label: 'Plataforma técnica',
              icon: <Server />,
              value: controller.technicalPlatformId,
              emptyValue: '',
              options: controller.technicalPlatformOptions,
              onValueChange: controller.setTechnicalPlatformId,
              buscador: true,
              searchPlaceholder: 'Buscar plataforma...',
              disabled: controller.technicalPlatformsLoading,
            } satisfies TableFilterDefinition,
            {
              kind: 'single-select',
              id: 'person',
              label: 'Identidad',
              icon: <UserRound />,
              value: controller.personId,
              emptyValue: '',
              options: controller.personOptions,
              onValueChange: controller.setPersonId,
              buscador: true,
              searchPlaceholder: 'Buscar identidad...',
              disabled: controller.peopleLoading,
            } satisfies TableFilterDefinition,
          ]} />
        </div>
      }
      actionsSlot={
        <div className="flex items-center gap-1">
          {/* Exportación CSV retirada temporalmente de la tabla de Cuentas. */}
          <RefreshButton
            onRefresh={() => void controller.refresh()}
            loading={controller.loading}
          />
        </div>
      }
      showColumnHeaders
      showListHeader={false}
    />
  );
}
