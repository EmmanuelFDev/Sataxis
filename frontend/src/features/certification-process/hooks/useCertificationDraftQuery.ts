import { skipToken, useQuery } from '@tanstack/react-query';
import { certificationProcessApi } from '../services/certificationProcessApi';
import type { DraftEditResponse } from '../certificationProcessModel';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';

/**
 * Hook de consulta React Query para cargar el borrador de edición o clonación de una campaña.
 */
export function useCertificationDraftQuery(
  campaignId: EntityId | null,
  mode: 'edit' | 'clone' = 'edit'
) {
  const query = useQuery<DraftEditResponse, Error>({
    queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.draft(campaignId, mode),
    queryFn: campaignId === null
      ? skipToken
      : ({ signal }) => certificationProcessApi.fetchCampaignDraft(campaignId, mode, signal),
    ...DOMAIN_QUERIES.certificationCampaigns.draft,
    staleTime: 0,
    refetchOnMount: 'always',
    retry: false,
    refetchOnWindowFocus: false,
  });

  return {
    // Cada apertura necesita su propia lectura confirmada. La caché puede contener
    // valores y RowVersion anteriores aunque staleTime sea cero.
    draftData: query.isFetchedAfterMount && !query.isError ? query.data : undefined,
    isLoading: campaignId !== null && !query.isFetchedAfterMount && !query.isError,
    isError: query.isError,
    error: query.error,
    refetch: query.refetch,
  };
}
