import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { api } from '@/services/api';
import { loadReferencePages } from '@/services/loadReferencePages';
import { listTechnicalAccessScopes } from '@/features/catalog/technicalAccessRepository';
import type {
  AccessGovernancePolicyCatalogOption,
  AccessGovernancePolicyConnectorOption,
  AccessGovernancePolicyDraft,
} from '../domain/accessGovernancePolicyModel';
import { listAccessGovernancePolicyTechnicalActions } from '../api/accessGovernancePoliciesRepository';

export function useAccessGovernancePolicyCatalogs(draft?: AccessGovernancePolicyDraft) {
  const platformsQuery = useQuery({
    ...DOMAIN_QUERIES.technicalPlatforms.select,
    queryKey: [...DOMAIN_QUERIES.technicalPlatforms.keys.select, 'access-governance-policy'],
    queryFn: ({ signal }) => loadReferencePages((page, size) => api.list<AccessGovernancePolicyCatalogOption>('technicalplatforms', page, size, undefined, { sortBy: 'name', sortDir: 'asc' }, signal), signal),
  });
  const applicationsQuery = useQuery({
    ...DOMAIN_QUERIES.businessApplications.select,
    queryKey: [...DOMAIN_QUERIES.businessApplications.keys.select, 'access-governance-policy'],
    queryFn: ({ signal }) => loadReferencePages((page, size) => api.list<AccessGovernancePolicyCatalogOption>('applications', page, size, undefined, { sortBy: 'name', sortDir: 'asc' }, signal), signal),
  });
  const connectorsQuery = useQuery({
    ...DOMAIN_QUERIES.connectors.select,
    queryKey: [...DOMAIN_QUERIES.connectors.keys.select, 'access-governance-policy'],
    queryFn: ({ signal }) => loadReferencePages((page, size) => api.list<AccessGovernancePolicyConnectorOption>('connectors/operationallist', page, size, undefined, undefined, signal), signal),
  });

  const platforms = platformsQuery.data ?? [];
  const applications = applicationsQuery.data ?? [];
  const connectors = connectorsQuery.data ?? [];

  const platformMap = useMemo(() => new Map(platforms.map(item => [item.id, item])), [platforms]);
  const applicationMap = useMemo(() => new Map(applications.map(item => [item.id, item])), [applications]);
  const connectorMap = useMemo(() => new Map(connectors.map(item => [item.id, item])), [connectors]);

  const selectedPlatformId = draft?.technicalPlatformId || null;
  const selectedApplicationId = draft?.businessApplicationId || null;
  const scopesQuery = useQuery({
    ...DOMAIN_QUERIES.businessApplications.select,
    queryKey: [...DOMAIN_QUERIES.businessApplications.keys.select, 'access-governance-policy-scopes'],
    queryFn: listTechnicalAccessScopes,
    enabled: Boolean(draft),
  });
  const applicationConnectorIds = useMemo(
    () => new Set((scopesQuery.data ?? [])
      .filter(scope => scope.businessApplicationId === selectedApplicationId)
      .map(scope => scope.connectorId)),
    [scopesQuery.data, selectedApplicationId],
  );
  const availableApplications = applications.filter(application =>
    !selectedPlatformId || application.technicalPlatformIds?.includes(selectedPlatformId));
  const connectorsInScope = connectors.filter(connector =>
    (!selectedPlatformId || connector.technicalPlatformId === selectedPlatformId)
    && (!selectedApplicationId || applicationConnectorIds.has(connector.id) || connector.id === draft?.connectorId));
  const connectorTypes = [...new Set([
    ...connectorsInScope.map(item => item.type),
    draft?.connectorType ?? '',
  ].filter(Boolean))].sort();
  const availableConnectors = connectorsInScope.filter(connector => !draft?.connectorType || connector.type === draft.connectorType);
  const actionsQuery = useQuery({
    ...DOMAIN_QUERIES.accessGovernancePolicies.select,
    queryKey: [
      ...DOMAIN_QUERIES.accessGovernancePolicies.keys.select,
      'technical-actions',
      selectedPlatformId ?? '',
      selectedApplicationId ?? '',
      draft?.connectorType ?? '',
      draft?.connectorId ?? '',
      draft?.minimumCriticality ?? '',
    ],
    queryFn: ({ signal }) => listAccessGovernancePolicyTechnicalActions({
      technicalPlatformId: selectedPlatformId,
      businessApplicationId: selectedApplicationId,
      connectorType: draft?.connectorType,
      connectorId: draft?.connectorId,
      minimumCriticality: draft?.minimumCriticality,
    }, signal),
    enabled: Boolean(draft),
  });

  return {
    platforms,
    applications,
    connectors,
    platformMap,
    applicationMap,
    connectorMap,
    availableApplications,
    availableConnectors,
    scopes: scopesQuery.data,
    connectorTypes,
    technicalActions: actionsQuery.data ?? [],
    isLoading: platformsQuery.isLoading
      || applicationsQuery.isLoading
      || connectorsQuery.isLoading
      || scopesQuery.isLoading
      || (Boolean(draft) && actionsQuery.isLoading),
  };
}

export type AccessGovernancePolicyCatalogs = ReturnType<typeof useAccessGovernancePolicyCatalogs>;
