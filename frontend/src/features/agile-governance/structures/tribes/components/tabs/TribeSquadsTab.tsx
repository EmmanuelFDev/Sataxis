import { useState } from 'react';
import type { EntityId } from '@/shared/entityId';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { ListSelector } from '@/shared/ui/ItemListSelector';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import { useTribeSquadsQuery } from '../../hooks/useTribeSquadsQuery';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';

const ignoreSelectionChange = () => undefined;

/** Relación consultable por ID de Tribe; no permite cambiar Squads desde esta ficha. */
export function TribeSquadsTab({ tribeId }: { tribeId: EntityId }) {
  const [search, setSearch] = useState('');
  const [bucket, setBucket] = useState<TemporalRelationBucket>('current');
  const query = useTribeSquadsQuery(tribeId, search, bucket);

  const renderList = (label: string) => (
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
      maxHeight="auto"
      hasNextPage={query.hasNextPage}
      isFetchingNextPage={query.isFetchingNextPage}
      fetchNextPage={query.fetchNextPage}
      isLoading={query.isLoading}
      error={query.error}
    />
  );

  return (
    <AssignmentSectionLayout
      title="Squads"
      subtitle="Solo lectura. Muestra los Squads que pertenecen a esta Tribe."
      className="h-full min-h-0 flex-1 overflow-hidden"
      controls={(
        <SelectorSearchInput
          value={search}
          onChange={setSearch}
          onClear={() => setSearch('')}
          placeholder="Buscar Squad por nombre o código..."
        />
      )}
    >
      <Tabs<TemporalRelationBucket>
        value={bucket}
        onValueChange={setBucket}
        ariaLabel="Squads por vigencia"
        className="flex min-h-0 flex-1 flex-col"
        headerClassName="mb-2 mx-[-0.8rem] px-0 shrink-0"
        contentClassName="flex min-h-0 flex-1 flex-col overflow-hidden mt-[-5px]"
        tabClassName="px-0"
      >
        <Tab name="current" label="Vigentes">
          {renderList('Vigentes')}
        </Tab>
        <Tab name="scheduled" label="Programados">
          {renderList('Programados')}
        </Tab>
        <Tab name="history" label="Historial">
          {renderList('Historial')}
        </Tab>
      </Tabs>
    </AssignmentSectionLayout>
  );
}
