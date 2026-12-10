import { useState } from 'react';
import type { AgileRoleConfigurationStructureReference } from '../../../../role-configurations/domain/agileRoleConfiguration.types';
import { AgileAssignedPeopleTabContent } from '../../../../assignments/components/AgileAssignedPeopleTabContent';
import { useTribeAssignedPeopleQuery } from '../../hooks/useTribeAssignedPeopleQuery';

export function TribeAssignedPeopleTab({
  structure,
  canManage,
}: {
  structure: AgileRoleConfigurationStructureReference;
  canManage: boolean;
}) {
  const [search, setSearch] = useState('');
  const query = useTribeAssignedPeopleQuery(structure.id, search);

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
      emptyMessage="Esta Tribe todavía no tiene identidades asignadas."
    />
  );
}
