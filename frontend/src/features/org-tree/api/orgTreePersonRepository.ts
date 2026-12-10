import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import {
  orgTreePersonAccessSchema,
  orgTreePersonAccountsSchema,
  orgTreePersonAgileAssignmentSchema,
  orgTreePersonAgileRawListSchema,
  orgTreePersonLaborRolesSchema,
  orgTreePersonPositionsSchema,
  orgTreePersonProfileSchema,
  type OrgTreePersonAgileAssignmentDto,
  type OrgTreePersonAgileRawDto,
} from './orgTreePersonSchemas';

function mapAgileAssignment(
  raw: OrgTreePersonAgileRawDto,
): OrgTreePersonAgileAssignmentDto {
  return orgTreePersonAgileAssignmentSchema.parse({
    id: raw.id,
    personId: raw.PersonId,
    employeeNumber: raw.EmployeeNumber,
    personDisplayName: raw.PersonDisplayName,
    organizationUnitName: raw.OrganizationUnitName,
    positionName: raw.PositionName,
    tribeId: raw.TribeId,
    tribeCode: raw.TribeCode,
    tribeName: raw.TribeName,
    squadId: raw.SquadId,
    squadCode: raw.SquadCode,
    squadName: raw.SquadName,
    chapterId: raw.ChapterId,
    chapterCode: raw.ChapterCode,
    chapterName: raw.ChapterName,
    guildId: raw.GuildId,
    guildCode: raw.GuildCode,
    guildName: raw.GuildName,
    agileRoleId: raw.AgileRoleId,
    agileRoleCode: raw.AgileRoleCode,
    agileRoleName: raw.AgileRoleName,
    structureType: raw.StructureType,
    startDate: raw.StartDate,
    endDate: raw.EndDate,
    status: raw.Status,
  });
}

export const orgTreePersonRepository = {
  async fetchProfile(personId: EntityId, signal?: AbortSignal) {
    const raw = await api.raw<unknown>(`/api/organizationtree/personprofile/${personId}`, { signal: signal });
    return orgTreePersonProfileSchema.parse(raw);
  },

  async fetchAccounts(personId: EntityId, signal?: AbortSignal) {
    const raw = await api.raw<unknown>(`/api/persons/${personId}/accounts`, { signal: signal });
    return orgTreePersonAccountsSchema.parse(raw);
  },

  async fetchPositions(personId: EntityId, signal?: AbortSignal) {
    const raw = await api.raw<unknown>(`/api/persons/${personId}/organizationalassignments/details`, { signal: signal });
    return orgTreePersonPositionsSchema.parse(raw);
  },

  async fetchLaborRoles(personId: EntityId, signal?: AbortSignal) {
    const raw = await api.raw<unknown>(`/api/persons/${personId}/laborroles/details`, { signal: signal });
    return orgTreePersonLaborRolesSchema.parse(raw);
  },

  async fetchAccess(personId: EntityId, signal?: AbortSignal) {
    const raw = await api.raw<unknown>(`/api/persons/${personId}/accesssummary`, { signal: signal });
    return orgTreePersonAccessSchema.parse(raw);
  },

  async fetchAgileAssignments(personId: EntityId, signal?: AbortSignal) {
    const raw = await api.raw<unknown>(`/api/persons/${personId}/personroleassignments/details`, { signal: signal });
    return orgTreePersonAgileRawListSchema.parse(raw).map(mapAgileAssignment);
  },
};
