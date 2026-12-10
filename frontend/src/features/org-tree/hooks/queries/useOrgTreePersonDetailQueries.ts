import { useQuery } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { orgTreePersonRepository } from '../../api/orgTreePersonRepository';

const personQueryPreset = DOMAIN_QUERIES.organizationTree.detail;

export function useOrgTreePersonProfileQuery(personId: EntityId, enabled: boolean) {
  return useQuery({
    queryKey: DOMAIN_QUERIES.organizationTree.keys.personProfile(personId),
    enabled,
    queryFn: ({ signal }) => orgTreePersonRepository.fetchProfile(personId, signal),
    ...personQueryPreset,
    retry: 1,
  });
}

export function useOrgTreePersonAccountsQuery(personId: EntityId, enabled: boolean) {
  return useQuery({
    queryKey: DOMAIN_QUERIES.organizationTree.keys.personAccounts(personId),
    enabled,
    queryFn: ({ signal }) => orgTreePersonRepository.fetchAccounts(personId, signal),
    ...personQueryPreset,
    retry: 1,
  });
}

export function useOrgTreePersonPositionsQuery(personId: EntityId, enabled: boolean) {
  return useQuery({
    queryKey: DOMAIN_QUERIES.organizationTree.keys.personPositions(personId),
    enabled,
    queryFn: ({ signal }) => orgTreePersonRepository.fetchPositions(personId, signal),
    ...personQueryPreset,
    retry: 1,
  });
}

export function useOrgTreePersonLaborRolesQuery(personId: EntityId, enabled: boolean) {
  return useQuery({
    queryKey: DOMAIN_QUERIES.organizationTree.keys.personLaborRoles(personId),
    enabled,
    queryFn: ({ signal }) => orgTreePersonRepository.fetchLaborRoles(personId, signal),
    ...personQueryPreset,
    retry: 1,
  });
}

export function useOrgTreePersonAccessQuery(personId: EntityId, enabled: boolean) {
  return useQuery({
    queryKey: DOMAIN_QUERIES.organizationTree.keys.personAccess(personId),
    enabled,
    queryFn: ({ signal }) => orgTreePersonRepository.fetchAccess(personId, signal),
    ...personQueryPreset,
    retry: 1,
  });
}

export function useOrgTreePersonTribesQuery(personId: EntityId, enabled: boolean) {
  return useQuery({
    queryKey: DOMAIN_QUERIES.organizationTree.keys.personAgile(personId),
    enabled,
    queryFn: ({ signal }) => orgTreePersonRepository.fetchAgileAssignments(personId, signal),
    ...personQueryPreset,
    retry: 1,
  });
}
