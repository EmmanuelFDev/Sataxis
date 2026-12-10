import { useCallback } from 'react';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { listSquads } from '../../squads/api/squadsRepository';
import type { SquadSummary } from '../../squads/domain/squad.types';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';

export function mapSquadToSelectorItem(squad: SquadSummary): ListSelectorItem {
  return {
    id: String(squad.id),
    name: squad.name,
    secondaryText: [squad.code, squad.productOwnerName].filter(Boolean).join(' · '),
    statusIndicator: <StatusIndicatorPill value={squad.status} minimal={false} />,
    navigationTargets: [entityNavigationTarget('squad', squad.id)],
  };
}

export function useTribeSquadsQuery(tribeId: EntityId, search: string, bucket: TemporalRelationBucket) {
  const mapSquad = useCallback(mapSquadToSelectorItem, []);

  return useSelectorAppendQuery<SquadSummary, ListSelectorItem>({
    queryKeyPrefix: [...DOMAIN_QUERIES.agileSquads.keys.list, 'tribe', String(tribeId)],
    fetchPage: (page, pageSize, query, signal) => listSquads({
      tribeId,
      page,
      pageSize,
      search: query,
      validityBucket: bucket,
      sortBy: 'name',
      sortDir: 'asc',
    }, signal),
    mapToSelectorItem: mapSquad,
    pageSize: 20,
    search,
    staleTime: DOMAIN_QUERIES.agileSquads.list.staleTime,
    gcTime: DOMAIN_QUERIES.agileSquads.list.gcTime,
  });
}
