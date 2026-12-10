import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { AnyRecord } from '@/utils/display';
import type {
  PersonOrganizationalAssignment,
} from '../domain/personOrganization.types';
import { mapToPersonOrganizationalAssignment } from '../domain/personOrganization.mappers';

export async function getPersonOrganizationalAssignments(
  personId: EntityId, signal?: AbortSignal
): Promise<PersonOrganizationalAssignment[]> {
  const data = await api.raw<AnyRecord[]>(`/api/persons/${personId}/organizationalassignments/details`, { signal: signal });
  return (data ?? []).map(mapToPersonOrganizationalAssignment);
}
