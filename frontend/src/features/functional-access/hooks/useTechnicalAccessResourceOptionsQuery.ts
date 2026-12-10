import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import type { TechnicalAccessResourceOption } from '../functionalAccessTypes';
import { governedOperationArrayQueryMeta } from '@/shared/governed-operations/governedOperationQuery';

type ResourceResponse = Omit<TechnicalAccessResourceOption, 'externalScope' | 'resourcePath' | 'resolvedExternalReference' | 'resolvedExternalReferenceType' | 'resolvedResourcePath'> & {
  externalScope: string | null;
  resourcePath: string | null;
  resolvedExternalReference: string | null;
  resolvedExternalReferenceType: string | null;
  resolvedResourcePath: string | null;
};

export function useTechnicalAccessResourceOptionsQuery(connectorId: EntityId | null | undefined,
  applicationId: EntityId | null | undefined, action: string, enabled = true) {
  return useQuery({
    ...DOMAIN_QUERIES.technicalAccessResources.select,
    meta: governedOperationArrayQueryMeta<TechnicalAccessResourceOption>('TechnicalAccessResource'),
    queryKey: [...DOMAIN_QUERIES.technicalAccessResources.keys.select, connectorId, applicationId, action],
    enabled: enabled && Boolean(connectorId && action),
    queryFn: async ({ signal }): Promise<TechnicalAccessResourceOption[]> => {
      const parameters = new URLSearchParams({ connectorId: connectorId!, action });
      if (applicationId) parameters.set('businessApplicationId', applicationId);
      const resources = await api.raw<ResourceResponse[]>(`/api/technicalaccessmodels/resources?${parameters}`, { signal: signal });
      return resources.map(resource => ({ ...resource,
        externalScope: resource.externalScope ?? '', resourcePath: resource.resourcePath ?? '',
        resolvedExternalReference: resource.resolvedExternalReference ?? '',
        resolvedExternalReferenceType: resource.resolvedExternalReferenceType ?? '',
        resolvedResourcePath: resource.resolvedResourcePath ?? '',
      }));
    },
  });
}
