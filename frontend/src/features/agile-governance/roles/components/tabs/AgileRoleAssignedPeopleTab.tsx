import { useState } from 'react';
import type { AgileEntityReference } from '../../../shared/domain/agileCommon.types';
import { AgileAssignedPeopleTabContent } from '../../../assignments/components/AgileAssignedPeopleTabContent';
import { useAgileRoleAssignedPeopleQuery } from '../../hooks/useAgileRoleAssignedPeopleQuery';

export function AgileRoleAssignedPeopleTab({
  role,
  canManage,
}: {
  role: AgileEntityReference;
  canManage: boolean;
}) {
  const [search, setSearch] = useState('');
  const query = useAgileRoleAssignedPeopleQuery(role.id, search);

  return (
    <AgileAssignedPeopleTabContent
      target={{ scope: 'role', role }}
      items={query.items}
      navigation={query}
      isLoading={query.isLoading}
      refreshing={query.refreshing}
      error={query.error?.message}
      search={search}
      onSearchChange={setSearch}
      canManage={canManage}
      showStructure
      emptyMessage="Este Rol Agile todavía no tiene asignaciones registradas."
    />
  );
}
