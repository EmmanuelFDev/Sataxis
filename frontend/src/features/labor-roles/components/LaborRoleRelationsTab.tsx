import { useState } from 'react';
import { BriefcaseBusiness, Building2, Users } from 'lucide-react';
import type { EntityId } from '@/shared/entityId';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { ListSelector } from '@/shared/ui/ItemListSelector';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { LaborRoleRelationKind } from '../api/laborRoleRelationsRepository';
import { useLaborRoleRelationsInfiniteQuery } from '../hooks/useLaborRoleRelationsInfiniteQuery';

interface LaborRoleRelationsTabProps {
  laborRoleId: EntityId;
  kind: LaborRoleRelationKind;
}

const ignoreSelectionChange = () => undefined;

const presentation = {
  positions: {
    title: 'Posiciones',
    subtitle: 'Solo lectura. Muestra las Posiciones que asignan este Rol laboral como Rol general.',
    placeholder: 'Buscar posición',
    icon: BriefcaseBusiness,
  },
  'unit-positions': {
    title: 'Unidades–Posiciones',
    subtitle: 'Solo lectura. Muestra dónde está asignado este Rol laboral de forma contextual.',
    placeholder: 'Buscar unidad o posición',
    icon: Building2,
  },
  identities: {
    title: 'Identidades',
    subtitle: 'Solo lectura. Muestra qué Identidades reciben este Rol laboral e indica cada origen.',
    placeholder: 'Buscar por nombre, email o legajo',
    icon: Users,
  },
} satisfies Record<LaborRoleRelationKind, {
  title: string;
  subtitle: string;
  placeholder: string;
  icon: typeof Users;
}>;

export function LaborRoleRelationsTab({ laborRoleId, kind }: LaborRoleRelationsTabProps) {
  const [search, setSearch] = useState('');
  const [activeBucket, setActiveBucket] = useState<TemporalRelationBucket>('current');
  const isTemporalKind = kind === 'unit-positions' || kind === 'identities';

  const singleQuery = useLaborRoleRelationsInfiniteQuery(
    laborRoleId,
    kind,
    search,
    undefined,
    !isTemporalKind,
  );
  const currentQuery = useLaborRoleRelationsInfiniteQuery(
    laborRoleId,
    kind,
    search,
    'current',
    isTemporalKind && activeBucket === 'current',
  );
  const scheduledQuery = useLaborRoleRelationsInfiniteQuery(
    laborRoleId,
    kind,
    search,
    'scheduled',
    isTemporalKind && activeBucket === 'scheduled',
  );
  const historyQuery = useLaborRoleRelationsInfiniteQuery(
    laborRoleId,
    kind,
    search,
    'history',
    isTemporalKind && activeBucket === 'history',
  );

  const copy = presentation[kind];
  const EmptyIcon = copy.icon;

  const renderList = (
    label: string,
    query: typeof singleQuery,
    hideSearch: boolean,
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
      hideSearch={hideSearch}
      remoteSearch
      searchPlaceholder={copy.placeholder}
      search={search}
      onSearchChange={setSearch}
      maxHeight="auto"
      emptyIcon={<EmptyIcon className="h-6 w-6 text-placeholder-color opacity-50" />}
      hasNextPage={query.hasNextPage}
      isFetchingNextPage={query.isFetchingNextPage}
      fetchNextPage={query.fetchNextPage}
      isLoading={query.isLoading}
      error={query.error}
    />
  );

  if (!isTemporalKind) {
    return (
      <AssignmentSectionLayout
        title={copy.title}
        subtitle={copy.subtitle}
        className="h-full min-h-0 flex-1 overflow-hidden"
      >
        {renderList('Vigentes', singleQuery, false)}
      </AssignmentSectionLayout>
    );
  }

  return (
    <AssignmentSectionLayout
      title={copy.title}
      subtitle={copy.subtitle}
      className="h-full min-h-0 flex-1 overflow-hidden"
      controls={(
        <SelectorSearchInput
          value={search}
          onChange={setSearch}
          onClear={() => setSearch('')}
          placeholder={copy.placeholder}
        />
      )}
    >
      <Tabs
        value={activeBucket}
        onValueChange={setActiveBucket}
        ariaLabel={`${copy.title} por vigencia`}
        className="flex min-h-0 flex-1 flex-col"
        headerClassName="mb-2 mx-[-0.8rem] px-0 shrink-0"
        contentClassName="flex min-h-0 flex-1 flex-col overflow-hidden"
        tabClassName="p-0 pt-1"
      >
        <Tab name="current" label="Vigentes">
          {renderList('Vigentes', currentQuery, true)}
        </Tab>
        <Tab name="scheduled" label="Programados">
          {renderList('Programados', scheduledQuery, true)}
        </Tab>
        <Tab name="history" label="Historial">
          {renderList('Historial', historyQuery, true)}
        </Tab>
      </Tabs>
    </AssignmentSectionLayout>
  );
}
