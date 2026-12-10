import { useState } from 'react';
import { AppWindow, Network } from 'lucide-react';
import type { EntityId } from '@/shared/entityId';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { ListSelector } from '@/shared/ui/ItemListSelector';
import type { BusinessProcessRelationKind } from '../api/businessProcessRelationsRepository';
import { useBusinessProcessRelationsInfiniteQuery } from '../hooks/useBusinessProcessRelationsInfiniteQuery';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';

interface BusinessProcessRelationsTabProps {
  businessProcessId: EntityId;
  kind: BusinessProcessRelationKind;
}

const ignoreSelectionChange = () => undefined;

export function BusinessProcessRelationsTab({
  businessProcessId,
  kind,
}: BusinessProcessRelationsTabProps) {
  const [search, setSearch] = useState('');
  const isApplications = kind === 'applications';
  const [bucket, setBucket] = useState<TemporalRelationBucket>('current');
  const query = useBusinessProcessRelationsInfiniteQuery(
    businessProcessId,
    kind,
    search,
    isApplications ? undefined : bucket,
  );

  const relationList = (label: string) => (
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
      remoteSearch
      searchPlaceholder={isApplications ? 'Buscar aplicación' : 'Buscar Tribe'}
      search={search}
      onSearchChange={setSearch}
      maxHeight="auto"
      emptyIcon={isApplications
        ? <AppWindow className="h-6 w-6 text-placeholder-color opacity-50" />
        : <Network className="h-6 w-6 text-placeholder-color opacity-50" />}
      hasNextPage={query.hasNextPage}
      isFetchingNextPage={query.isFetchingNextPage}
      fetchNextPage={query.fetchNextPage}
      isLoading={query.isLoading}
      error={query.error}
    />
  );

  return (
    <AssignmentSectionLayout
      title={isApplications ? 'Aplicaciones' : 'Tribes'}
      subtitle={isApplications
        ? 'Solo lectura. Muestra las Aplicaciones relacionadas con este Proceso de negocio.'
        : 'Solo lectura. Muestra las Tribes relacionadas con este Proceso de negocio.'}
      className="h-full min-h-0 flex-1 overflow-hidden"
    >
      {isApplications ? relationList('Asignados') : (
        <Tabs<TemporalRelationBucket>
          value={bucket}
          onValueChange={setBucket}
          ariaLabel="Tribes por vigencia"
          className="flex min-h-0 flex-1 flex-col"
          headerClassName="mb-2 mx-[-0.8rem] px-0 shrink-0"
          contentClassName="flex min-h-0 flex-1 flex-col overflow-hidden mt-[-5px]"
          tabClassName="px-0"
        >
          <Tab name="current" label="Vigentes">
            {relationList('Vigentes')}
          </Tab>
          <Tab name="scheduled" label="Programados">
            {relationList('Programados')}
          </Tab>
          <Tab name="history" label="Historial">
            {relationList('Historial')}
          </Tab>
        </Tabs>
      )}
    </AssignmentSectionLayout>
  );
}
