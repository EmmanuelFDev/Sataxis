import { useState } from 'react';
import type { AgileRoleConfigurationStructureReference } from '../../../../role-configurations/domain/agileRoleConfiguration.types';
import { AgileAssignedPeopleTabContent } from '../../../../assignments/components/AgileAssignedPeopleTabContent';
import { useGuildAssignedPeopleQuery } from '../../hooks/useGuildAssignedPeopleQuery';

export function GuildAssignedPeopleTab({
  structure,
  canManage,
}: {
  structure: AgileRoleConfigurationStructureReference;
  canManage: boolean;
}) {
  const [search, setSearch] = useState('');
  const query = useGuildAssignedPeopleQuery(structure.id, search);

  return (
    <AgileAssignedPeopleTabContent
      target={{ scope: 'structure', structure }}
      items={query.items}
      navigation={query}
      isLoading={query.isLoading}
      refreshing={query.refreshing}
      error={query.error?.message}
      search={search}
      onSearchChange={setSearch}
      canManage={canManage}
      emptyMessage="Este Guild todavía no tiene asignaciones registradas."
    />
  );
}
