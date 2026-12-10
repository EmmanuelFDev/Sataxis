import { useState } from 'react';
import { AssignmentListBody, type AssignmentSelectorProps } from '@/shared/ui/ItemListSelector/AssignmentListBody';
import { useSysRoleAssignmentOptions } from '../hooks/useSysRoleAssignmentOptions';

export function SysRoleAssignmentSelector(props: AssignmentSelectorProps) {
  const [search, setSearch] = useState('');
  const options = useSysRoleAssignmentOptions(search);
  return <AssignmentListBody {...props}
    items={options.items} search={search} onSearchChange={setSearch}
    availableLabel="Roles disponibles" addedLabel="Roles asignados"
    emptyCreateAction="sysRole"
    isLoading={options.isLoading} isRefreshing={options.rawQuery.isFetching} isError={options.isError}
    hasNextPage={options.hasNextPage} isFetchingNextPage={options.isFetchingNextPage} fetchNextPage={options.fetchNextPage}
    onRefresh={() => { void options.refetch(); }} onFetchAll={options.fetchAll}
  />;
}
