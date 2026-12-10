import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { SplitLayout, type SplitLayoutProps } from '@/shared/ui/SplitLayout/SplitLayout';
import { useMemo } from 'react';
import type { Person } from '../domain/types/personTypes';
import { formatPersonFullName } from '../form/domain/personPresentation';
import type { usePersonsQuery } from '../hooks/usePersonsQuery';
import { PersonListFilters } from './PersonListFilters';
import { getPersonColumns, type GetPersonColumnsOptions } from './PersonColumns';

export type PersonsTableActions = Omit<GetPersonColumnsOptions, 'sort' | 'onSort'>;

type PersonsTableProps = Omit<SplitLayoutProps<Person>,
  | 'query' | 'rows' | 'loading' | 'getRowId' | 'getItemTitle'
  | 'total' | 'page' | 'pageSize' | 'onPageChange'
  | 'searchSlot' | 'filterSlot' | 'actionsSlot' | 'columns'
> & {
  listQuery: ReturnType<typeof usePersonsQuery>;
  actions: PersonsTableActions;
  columnLayout?: 'default' | 'embedded';
};

/** Listado canónico de Personas, compartido por el catálogo y el Organigrama. */
export function PersonsTable({ listQuery, actions, columnLayout = 'default', ...layoutProps }: PersonsTableProps) {
  const { onView, onEdit, onDelete, onApplyAccessModel, isDeleteDisabled } = actions;
  const columns = useMemo(() => getPersonColumns({
    layout: columnLayout,
    sort: listQuery.sort,
    onSort: listQuery.changeSort,
    onView,
    onEdit,
    onDelete,
    onApplyAccessModel,
    isDeleteDisabled,
  }), [columnLayout, listQuery.sort, listQuery.changeSort, onView, onEdit, onDelete, onApplyAccessModel, isDeleteDisabled]);

  return (
    <SplitLayout<Person>
      layoutMode="modal"
      modalMinHeight={610}
      modalHeight="auto"
      modalWidth="medium"
      expandedMaxWidth="wide"
      hasTabs
      entitySingular="identidad"
      entityPlural="identidades"
      paginationMode="normal"
      showColumnHeaders
      showListHeader={false}
      {...layoutProps}
      columns={columns}
      rows={listQuery.items}
      loading={listQuery.loading}
      getRowId={(row) => row.id}
      getItemTitle={(row) => formatPersonFullName(row)}
      total={listQuery.total}
      page={listQuery.page}
      pageSize={listQuery.pageSize}
      onPageChange={listQuery.onPageChange}
      searchSlot={
        <SearchInput
          value={listQuery.search}
          onSearchChange={listQuery.setSearch}
          placeholder="Buscar por nombre, apellido, legajo o email..."
        />
      }
      filterSlot={
        <PersonListFilters
          statusFilter={listQuery.statusFilter}
          onStatusFilterChange={listQuery.setStatusFilter}
          primaryPositionId={listQuery.primaryPositionId}
          onPrimaryPositionChange={listQuery.setPrimaryPositionId}
        />
      }
      actionsSlot={
        <RefreshButton onRefresh={listQuery.refresh} loading={listQuery.loading} />
      }
    />
  );
}
