import { useState } from 'react';
import { Users } from 'lucide-react';
import type { RelatedIdentityScope } from '../api/relatedIdentityAssignmentsRepository';
import { useRelatedIdentitiesInfiniteQuery } from '../hooks/useRelatedIdentitiesInfiniteQuery';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { ListSelector } from '@/shared/ui/ItemListSelector';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';

interface RelatedIdentitiesListProps {
  scope: RelatedIdentityScope;
  subtitle: string;
}

const ignoreSelectionChange = () => undefined;

type RelatedIdentityTab = 'assigned' | 'scheduled' | 'history';

/** Listado consultable de asignaciones formales; no modifica Identidades ni relaciones. */
export function RelatedIdentitiesList({
  scope,
  subtitle,
}: RelatedIdentitiesListProps) {
  const [search, setSearch] = useState('');
  const [activeTab, setActiveTab] = useState<RelatedIdentityTab>('assigned');
  const assignedQuery = useRelatedIdentitiesInfiniteQuery(
    scope,
    search,
    'assigned',
    20,
    activeTab === 'assigned',
  );
  const scheduledQuery = useRelatedIdentitiesInfiniteQuery(
    scope,
    search,
    'scheduled',
    20,
    activeTab === 'scheduled',
  );
  const historyQuery = useRelatedIdentitiesInfiniteQuery(
    scope,
    search,
    'history',
    20,
    activeTab === 'history',
  );

  const renderList = (
    label: string,
    query: typeof assignedQuery,
  ) => (
    <ListSelector
      className="h-full min-h-0 flex-1"
      panelLabel={label}
      panelCount={query.total}
      items={query.items}
      selectedIds={[]}
      onSelectionChange={ignoreSelectionChange}
      readOnly
      hideActions
      hideSelectionIndicator
      hideSearch
      remoteSearch
      search={search}
      onSearchChange={setSearch}
      maxHeight="auto"
      emptyIcon={<Users className="h-6 w-6 text-placeholder-color opacity-50" />}
      hasNextPage={query.hasNextPage}
      isFetchingNextPage={query.isFetchingNextPage}
      fetchNextPage={query.fetchNextPage}
      isLoading={query.isLoading}
      error={query.error}
    />
  );

  return (
    <AssignmentSectionLayout
      title="Identidades"
      subtitle={subtitle}
      className="h-full min-h-0 flex-1 overflow-hidden"
      controls={(
        <SelectorSearchInput
          value={search}
          onChange={setSearch}
          onClear={() => setSearch('')}
          placeholder="Buscar por nombre, email o legajo"
        />
      )}
    >
      <Tabs
        value={activeTab}
        onValueChange={setActiveTab}
        ariaLabel="Asignaciones de Identidades"
        className="flex min-h-0 flex-1 flex-col"
        headerClassName="mb-2 mx-[-0.8rem] px-0 shrink-0"
        contentClassName="flex min-h-0 flex-1 flex-col overflow-hidden"
        tabClassName="p-0 pt-1"
      >
        <Tab name="assigned" label="Vigentes">
          {renderList('Vigentes', assignedQuery)}
        </Tab>
        <Tab name="scheduled" label="Programados">
          {renderList('Programados', scheduledQuery)}
        </Tab>
        <Tab name="history" label="Historial">
          {renderList('Historial', historyQuery)}
        </Tab>
      </Tabs>
    </AssignmentSectionLayout>
  );
}
