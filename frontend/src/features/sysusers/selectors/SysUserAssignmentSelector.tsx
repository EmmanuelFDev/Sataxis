import { useState } from 'react';
import { AssignmentListBody, type AssignmentSelectorProps } from '@/shared/ui/ItemListSelector/AssignmentListBody';
import { useSysUserAssignmentOptions } from '../hooks/useSysUserAssignmentOptions';

export function SysUserAssignmentSelector(props: AssignmentSelectorProps) {
  const [search, setSearch] = useState('');
  const options = useSysUserAssignmentOptions(search);
  return <AssignmentListBody {...props}
    items={options.items} search={search} onSearchChange={setSearch}
    availableLabel="Usuarios disponibles" addedLabel="Usuarios asignados"
    emptyCreateAction="sysUser"
    isLoading={options.isLoading} isRefreshing={options.rawQuery.isFetching} isError={options.isError}
    hasNextPage={options.hasNextPage} isFetchingNextPage={options.isFetchingNextPage} fetchNextPage={options.fetchNextPage}
    onRefresh={() => { void options.refetch(); }} onFetchAll={options.fetchAll}
  />;
}
