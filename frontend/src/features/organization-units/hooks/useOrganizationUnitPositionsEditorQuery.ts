import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  computeOrganizationUnitPositionsSnapshotKey,
  type OrganizationUnitPositionsSnapshot,
  type PersistedOrganizationUnitPosition,
} from '../domain/organizationUnitPositionsEditorTypes';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';
import {
  loadOrganizationUnitPositionsSnapshot,
  type LoadedOrganizationUnitPositionsSnapshotResult,
} from '@/features/organization-unit-positions/services/loadOrganizationUnitPositionsSnapshot';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import {
  combineGovernedOperationQueryMeta,
  governedOperationCollectionQueryMeta,
  governedOperationRefreshQueryMeta,
  governedOperationDependencyRefreshQueryMeta,
} from '@/shared/governed-operations/governedOperationQuery';
import type { GovernedEntityRecord } from '@/shared/governed-operations/governedEntityState';

interface OrganizationUnitPositionRealtimeRecord extends GovernedEntityRecord {
  id: string;
  positionId: string;
}

function snapshotGovernedOperations(snapshot: OrganizationUnitPositionsSnapshot | undefined) {
  return Object.values(snapshot?.relationsByPositionId ?? {}).flatMap(relation => [
    ...(relation.governedOperations ?? []),
    ...(relation.laborRoles ?? []).flatMap(role => role.governedOperations ?? []),
  ]);
}

const EMPTY_SNAPSHOT: OrganizationUnitPositionsSnapshot = {
  selectedPositionIds: [],
  additionalRoleIdsByPositionId: {},
  relationsByPositionId: {},
};
const EMPTY_POSITION_ITEMS: ListSelectorItem[] = [];

export async function fetchOrganizationUnitPositionsSnapshot(
  organizationUnitId: string,
): Promise<LoadedOrganizationUnitPositionsSnapshotResult> {
  return loadOrganizationUnitPositionsSnapshot(organizationUnitId);
}

export interface OrganizationUnitPositionsEditorQueryResult {
  snapshot: OrganizationUnitPositionsSnapshot;
  snapshotKey: string;
  selectedPositionIds: string[];
  additionalRoleIdsByPositionId: Record<string, string[]>;
  relationsByPositionId: Record<string, PersistedOrganizationUnitPosition>;
  discoveredPositionItems: ListSelectorItem[];
  isLoading: boolean;
  isError: boolean;
  error: unknown;
  refetch: () => Promise<unknown>;
}

export function useOrganizationUnitPositionsEditorQuery(
  organizationUnitId?: string,
  enabled = true,
): OrganizationUnitPositionsEditorQueryResult {
  const isQueryEnabled = Boolean(enabled && organizationUnitId);

  const query = useQuery({
    queryKey: [...DOMAIN_QUERIES.organizationUnitPositions.keys.list, 'editor-snapshot', organizationUnitId],
    queryFn: ({ signal }) => (organizationUnitId ? loadOrganizationUnitPositionsSnapshot(organizationUnitId, signal) : Promise.resolve({
      snapshot: EMPTY_SNAPSHOT,
      positionItems: [],
    })),
    enabled: isQueryEnabled,
    staleTime: 0,
    meta: combineGovernedOperationQueryMeta(
      governedOperationRefreshQueryMeta<LoadedOrganizationUnitPositionsSnapshotResult, GovernedEntityRecord>(
        ['OrganizationUnit'], () => [{ id: organizationUnitId }], 'item',
      ),
      governedOperationCollectionQueryMeta<
        LoadedOrganizationUnitPositionsSnapshotResult,
        OrganizationUnitPositionRealtimeRecord
      >(
        'OrganizationUnitPosition',
        data => Object.values(data.snapshot.relationsByPositionId).map(relation => ({
          id: relation.relationId,
          positionId: relation.positionId,
          governedOperations: relation.governedOperations,
        })),
        (data, positions) => {
          const byId = new Map(positions.map(position => [position.id, position]));
          let changed = false;
          const relationsByPositionId = Object.fromEntries(
            Object.entries(data.snapshot.relationsByPositionId).map(([positionId, relation]) => {
              const current = byId.get(relation.relationId);
              if (!current || current.governedOperations === relation.governedOperations) {
                return [positionId, relation];
              }
              changed = true;
              return [positionId, { ...relation, governedOperations: current.governedOperations }];
            }),
          );
          return changed
            ? { ...data, snapshot: { ...data.snapshot, relationsByPositionId } }
            : data;
        },
      ),
      governedOperationDependencyRefreshQueryMeta('OrganizationUnitPositionLaborRole', 'PositionLaborRole', 'LaborRole', 'Position'),
    ),
    refetchOnMount: (currentQuery) => governedOperationRefetchOnMount(
      snapshotGovernedOperations(currentQuery.state.data?.snapshot),
    ),
    refetchInterval: (currentQuery) => governedOperationFallbackInterval(
      snapshotGovernedOperations(currentQuery.state.data?.snapshot),
    ),
    refetchIntervalInBackground: false,
    refetchOnWindowFocus: false,
  });

  const snapshot = query.data?.snapshot ?? EMPTY_SNAPSHOT;
  const positionItems = query.data?.positionItems ?? EMPTY_POSITION_ITEMS;

  const snapshotKey = useMemo(() => {
    if (!query.data?.snapshot) return '';
    return computeOrganizationUnitPositionsSnapshotKey(query.data.snapshot);
  }, [query.data?.snapshot]);

  return {
    snapshot,
    snapshotKey,
    selectedPositionIds: snapshot.selectedPositionIds,
    additionalRoleIdsByPositionId: snapshot.additionalRoleIdsByPositionId,
    relationsByPositionId: snapshot.relationsByPositionId,
    discoveredPositionItems: positionItems,
    // Una edición nueva no puede fijar su versión con la caché anterior al Worker.
    // Una vez cargada la base, las recargas no bloquean ni sustituyen el borrador.
    isLoading: query.isLoading || (query.isFetching && !query.isFetchedAfterMount),
    isError: query.isError,
    error: query.error,
    refetch: query.refetch,
  };
}
