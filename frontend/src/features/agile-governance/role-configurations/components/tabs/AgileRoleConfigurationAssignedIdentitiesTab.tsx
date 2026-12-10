import { useMemo, useState } from 'react';
import { AppWindow, Users } from 'lucide-react';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import type { EntityId } from '@/shared/entityId';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { ListSelector } from '@/shared/ui/ItemListSelector';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import {
  classifyAgileAssignmentBucket,
  partitionTemporalRelations,
  type TemporalRelationBucket,
} from '@/shared/domain/temporalRelationBucket';
import type { AgileStructureKind } from '../../../shared/domain/agileStructureKind';
import { useAgileConfigurationAssignmentsInfiniteQuery } from '../../hooks/useAgileConfigurationAssignmentsInfiniteQuery';
import { useNestedModalNavigation } from '@/shared/hooks/useNestedModalNavigation';
import {
  AgilePersonAssignmentDetailsModal,
  type AgilePersonAssignmentDetailsItem,
} from '../../../assignments/components/AgilePersonAssignmentDetailsModal';

interface AgileRoleConfigurationAssignedIdentitiesTabProps {
  agileRoleId: EntityId;
  structureType: AgileStructureKind;
  structureId: EntityId;
}

const ignoreSelectionChange = () => undefined;

export function AgileRoleConfigurationAssignedIdentitiesTab({
  agileRoleId,
  structureType,
  structureId,
}: AgileRoleConfigurationAssignedIdentitiesTabProps) {
  const [search, setSearch] = useState('');
  const details = useNestedModalNavigation<AgilePersonAssignmentDetailsItem>(
    `agile-configuration-assignment:${String(agileRoleId)}:${structureType}:${String(structureId)}`,
  );
  const query = useAgileConfigurationAssignmentsInfiniteQuery(
    agileRoleId,
    structureType,
    structureId,
    search,
  );
  const partitionedItems = useMemo(() => {
    const byId = new Map(query.items.map(item => [item.id, item]));
    const buckets = partitionTemporalRelations(query.data, item => classifyAgileAssignmentBucket(item));
    return {
      current: buckets.current.map(item => byId.get(String(item.id))).filter((x): x is NonNullable<typeof x> => Boolean(x)),
      scheduled: buckets.scheduled.map(item => byId.get(String(item.id))).filter((x): x is NonNullable<typeof x> => Boolean(x)),
      history: buckets.history.map(item => byId.get(String(item.id))).filter((x): x is NonNullable<typeof x> => Boolean(x)),
    };
  }, [query.data, query.items]);

  const renderBucketList = (label: string, bucketItems: typeof query.items) => (
    <ListSelector
      className="h-full min-h-0 flex-1"
      panelLabel={label}
      panelCount={bucketItems.length}
      items={bucketItems}
      selectedIds={[]}
      onSelectionChange={ignoreSelectionChange}
      readOnly
      hideActions
      hideSelectionIndicator
      hideSearch
      maxHeight="auto"
      emptyIcon={<Users className="h-6 w-6 text-placeholder-color opacity-50" />}
      hasNextPage={query.hasNextPage}
      isFetchingNextPage={query.isFetchingNextPage}
      fetchNextPage={query.fetchNextPage}
      isLoading={query.isLoading}
      error={query.error}
      renderItemMenuActions={item => {
        const assignment = query.data.find(candidate => String(candidate.id) === item.id);
        if (!assignment) return [];
        return [
          <DropdownListItem
            key={`open-assignment-${item.id}`}
            icon={<AppWindow className="size-4" />}
            label="Abrir"
            onClick={() => details.openView(assignment)}
          />,
        ];
      }}
      allowItemMenuActionsWhenInactive
    />
  );

  return (
    <AssignmentSectionLayout
      title="Asignaciones"
      subtitle="Solo lectura. Muestra quiénes tienen este Rol Agile en esta estructura exacta, separados por vigencia."
      className="h-full min-h-0 flex-1 overflow-hidden"
      controls={(
        <SelectorSearchInput
          value={search}
          onChange={setSearch}
          onClear={() => setSearch('')}
          placeholder="Buscar por nombre, email o legajo..."
        />
      )}
    >
      <Tabs<TemporalRelationBucket>
        defaultValue="current"
        ariaLabel="Asignaciones por vigencia"
        className="flex min-h-0 flex-1 flex-col"
        headerClassName="mb-2 mx-[-0.8rem] px-0 shrink-0"
        contentClassName="flex min-h-0 flex-1 flex-col overflow-hidden mt-[-5px]"
        tabClassName="px-0"
      >
        <Tab name="current" label="Vigentes">
          {renderBucketList('Vigentes', partitionedItems.current)}
        </Tab>
        <Tab name="scheduled" label="Programados">
          {renderBucketList('Programados', partitionedItems.scheduled)}
        </Tab>
        <Tab name="history" label="Historial">
          {renderBucketList('Historial', partitionedItems.history)}
        </Tab>
      </Tabs>
      {details.selectedItem && (
        <AgilePersonAssignmentDetailsModal
          open={details.isViewing}
          item={details.selectedItem}
          onClose={details.close}
        />
      )}
    </AssignmentSectionLayout>
  );
}
