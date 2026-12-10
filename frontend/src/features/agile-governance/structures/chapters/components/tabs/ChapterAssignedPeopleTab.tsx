import { useState } from 'react';
import type { AgileRoleConfigurationStructureReference } from '../../../../role-configurations/domain/agileRoleConfiguration.types';
import { AgileAssignedPeopleTabContent } from '../../../../assignments/components/AgileAssignedPeopleTabContent';
import { useChapterAssignedPeopleQuery } from '../../hooks/useChapterAssignedPeopleQuery';

export function ChapterAssignedPeopleTab({
  structure,
  canManage,
}: {
  structure: AgileRoleConfigurationStructureReference;
  canManage: boolean;
}) {
  const [search, setSearch] = useState('');
  const query = useChapterAssignedPeopleQuery(structure.id, search);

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
      emptyMessage="Este Chapter todavía no tiene asignaciones registradas."
    />
  );
}
