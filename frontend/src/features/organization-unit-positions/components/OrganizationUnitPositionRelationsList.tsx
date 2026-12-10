import { useState } from 'react';
import { BriefcaseBusiness, Building2 } from 'lucide-react';
import type { OrganizationUnitPositionRelationScope } from '../api/organizationUnitPositionsRepository';
import { useOrganizationUnitPositionRelationsInfiniteQuery } from '../hooks/useOrganizationUnitPositionRelationsInfiniteQuery';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { ListSelector } from '@/shared/ui/ItemListSelector';

interface OrganizationUnitPositionRelationsListProps {
  scope: OrganizationUnitPositionRelationScope;
  title: string;
  subtitle: string;
}

const ignoreSelectionChange = () => undefined;

/** Consulta las relaciones Unidad–Posición sin exponer acciones de asignación. */
export function OrganizationUnitPositionRelationsList({
  scope,
  title,
  subtitle,
}: OrganizationUnitPositionRelationsListProps) {
  const [search, setSearch] = useState('');
  const query = useOrganizationUnitPositionRelationsInfiniteQuery(scope, search);
  const isUnitScope = scope.kind === 'organizationUnit';

  return (
    <AssignmentSectionLayout
      title={title}
      subtitle={subtitle}
      className="h-full min-h-0 flex-1 overflow-hidden"
    >
      <ListSelector
        className="h-full min-h-0 flex-1"
        panelLabel="Asignados"
        panelCount={query.total}
        items={query.items}
        selectedIds={[]}
        onSelectionChange={ignoreSelectionChange}
        readOnly
        hideActions
        hideSelectionIndicator
        remoteSearch
        searchPlaceholder={isUnitScope
          ? 'Buscar por posición o rol laboral'
          : 'Buscar por unidad o rol laboral'}
        search={search}
        onSearchChange={setSearch}
        maxHeight="auto"
        emptyIcon={isUnitScope
          ? <BriefcaseBusiness className="h-6 w-6 text-placeholder-color opacity-50" />
          : <Building2 className="h-6 w-6 text-placeholder-color opacity-50" />}
        hasNextPage={query.hasNextPage}
        isFetchingNextPage={query.isFetchingNextPage}
        fetchNextPage={query.fetchNextPage}
        isLoading={query.isLoading}
        error={query.error}
      />
    </AssignmentSectionLayout>
  );
}
