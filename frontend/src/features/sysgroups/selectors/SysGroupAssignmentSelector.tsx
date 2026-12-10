import { useState } from 'react';
import { AssignmentListBody, type AssignmentSelectorProps } from '@/shared/ui/ItemListSelector/AssignmentListBody';
import { useSysGroupAssignmentOptions } from '../hooks/useSysGroupAssignmentOptions';

export function SysGroupAssignmentSelector(props: AssignmentSelectorProps & { internalOnly?: boolean }) {
  const [search, setSearch] = useState('');
  const options = useSysGroupAssignmentOptions(search, true, props.internalOnly);
  return <AssignmentListBody {...props}
    items={options.items} search={search} onSearchChange={setSearch}
    availableLabel="Grupos disponibles" addedLabel="Grupos asignados"
    emptyCreateAction="sysGroup"
    isLoading={options.isLoading} isRefreshing={options.rawQuery.isFetching} isError={options.isError}
    hasNextPage={options.hasNextPage} isFetchingNextPage={options.isFetchingNextPage} fetchNextPage={options.fetchNextPage}
    onRefresh={() => { void options.refetch(); }} onFetchAll={options.fetchAll}
  />;
}
