// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { focusManager, QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { applyGovernedOperationsResolution, reconcileGovernedOperationsDelta } from '@/shared/governed-operations/governedOperationsRealtimeReconciler';
import type { EntityId } from '@/shared/entityId';
import type { AgileStructureSummaryBase } from '../domain/agileCommon.types';
import type { AgileRoleConfigurationRecord } from '../../role-configurations/domain/agileRoleConfiguration.types';
import * as tribes from '../../structures/tribes/api/tribesRepository';
import * as squads from '../../structures/squads/api/squadsRepository';
import * as chapters from '../../structures/chapters/api/chaptersRepository';
import * as guilds from '../../structures/guilds/api/guildsRepository';
import * as roles from '../../roles/api/agileRolesRepository';
import * as configurations from '../../role-configurations/api/agileRoleConfigurationsRepository';
import { useTribesQuery } from '../../structures/tribes/hooks/useTribesQuery';
import { useTribeQuery } from '../../structures/tribes/hooks/useTribeQuery';
import { useSquadsQuery } from '../../structures/squads/hooks/useSquadsQuery';
import { useSquadQuery } from '../../structures/squads/hooks/useSquadQuery';
import { useChaptersQuery } from '../../structures/chapters/hooks/useChaptersQuery';
import { useChapterQuery } from '../../structures/chapters/hooks/useChapterQuery';
import { useGuildsQuery } from '../../structures/guilds/hooks/useGuildsQuery';
import { useGuildQuery } from '../../structures/guilds/hooks/useGuildQuery';
import { useAgileRolesQuery } from '../../roles/hooks/useAgileRolesQuery';
import { useAgileRoleQuery } from '../../roles/hooks/useAgileRoleQuery';
import { useRoleConfigurationsQuery } from '../../roles/hooks/useRoleConfigurationsQuery';
import { useAgileRoleConfigurationsQuery } from '../../role-configurations/hooks/useAgileRoleConfigurationsQuery';
import { useStructureRoleConfigurationsQuery } from '../../role-configurations/hooks/useStructureRoleConfigurationsQuery';
import { useAgileRoleConfigurationDetail } from '../../role-configurations/hooks/useAgileRoleConfigurationDetail';
import { usePersonAgileAssignmentsQuery } from '@/features/persons/agile/hooks/usePersonAgileAssignmentsQuery';
import * as personAssignments from '@/features/persons/agile/api/personAgileAssignmentsRepository';
import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';
import { useAgileAssignedPeopleLiveQuery } from '../../assignments/hooks/useAgileAssignedPeopleLiveQuery';
import { useOrganizationAgileAssignmentsQuery } from '../../assignments/hooks/useOrganizationAgileAssignmentsQuery';
import * as organizationAssignments from '../../assignments/api/agilePersonAssignmentsRepository';
import * as configurationAssignments from '../../role-configurations/api/agileConfigurationAssignmentsRepository';
import { useAgileConfigurationAssignmentsInfiniteQuery } from '../../role-configurations/hooks/useAgileConfigurationAssignmentsInfiniteQuery';

const id: EntityId = '11111111-1111-4111-8111-111111111111';
const personId: EntityId = '22222222-2222-4222-8222-222222222222';
let members = 0;
function structure(): AgileStructureSummaryBase {
  return { id, code: 'PRUEBA', name: 'Estructura', parentName: '', ownerName: 'Responsable', status: 'Activo', validFrom: null, validTo: null,
    memberCount: members, structureRoleConfigurationCount: 1, pendingChangeCount: 0, governedOperations: [] };
}
function ownedStructure() {
  return { ...structure(), rowVersion: 'AAAAAAAAAAE=', description: 'Descripción',
    ownerPersonId: personId, ownerPersonDisplayName: 'Responsable' };
}
function configuration(): AgileRoleConfigurationRecord {
  return { id, rowVersion: 'AAAAAAAAAAE=', agileRoleId: id, agileRoleCode: 'ROL', agileRoleName: 'Rol',
    structureType: 'Guild', structureId: id, structureName: 'Estructura', status: 'Activo', validFrom: null,
    validTo: null, technicalRoleIds: [], technicalPermissionIds: [], technicalRoleCount: 0, technicalPermissionCount: 0, assignedPeople: members, governedOperations: [] };
}
function page<T>(row: T) { return { items: [row], total: 1, page: 1, pageSize: 10 }; }
function assignmentPage() {
  const item: PersonAgileRoleAssignmentItem = { id, rowVersion: 'AAAAAAAAAAE=', personId, personName: 'Persona',
    employeeNumber: 'PRUEBA', email: '', positionName: '', organizationUnitName: '', assignmentMode: 'Permanente',
    structureType: 'Guild', structureId: id, structureName: 'Estructura', agileRoleId: id,
    agileRoleCode: 'ROL', agileRoleName: 'Rol', removalReason: '', removalFailure: '', status: 'Activa',
    derivedTechnicalPermissionCount: members, unexpectedTechnicalPermissionCount: 0, soDConflictCount: 0,
    executionQueueItemStatus: '', requiredApprovalCount: 0, governedOperations: [] };
  return { ...page(item), counts: { current: 1, scheduled: 0, history: 0, total: 1 }, nextValidityBoundary: null };
}

beforeEach(() => {
  members = 0;
  focusManager.setFocused(true);
  vi.spyOn(tribes, 'listTribes').mockImplementation(async () => page(structure()));
  vi.spyOn(squads, 'listSquads').mockImplementation(async () => page(structure()));
  vi.spyOn(chapters, 'listChapters').mockImplementation(async () => page(structure()));
  vi.spyOn(guilds, 'listGuilds').mockImplementation(async () => page(structure()));
  vi.spyOn(tribes, 'getTribe').mockImplementation(async () => ({ ...ownedStructure(),
    sponsorOrganizationUnitId: null, sponsorOrganizationUnitName: '', businessProcessIds: [], validFrom: null, validTo: null }));
  vi.spyOn(squads, 'getSquad').mockImplementation(async () => ({ ...structure(), rowVersion: 'AAAAAAAAAAE=',
    objective: 'Objetivo', tribeId: id, tribeName: 'Tribe', productOwnerPersonId: personId, productOwnerDisplayName: 'Responsable',
    technicalLeadPersonId: personId, technicalLeadDisplayName: 'Responsable', functionalOwnerPersonId: null,
    functionalOwnerDisplayName: '', validFrom: null, validTo: null }));
  vi.spyOn(chapters, 'getChapter').mockImplementation(async () => ownedStructure());
  vi.spyOn(guilds, 'getGuild').mockImplementation(async () => ownedStructure());
  vi.spyOn(roles, 'listAgileRoles').mockImplementation(async () => page({ id, code: 'ROL', name: 'Rol', description: '',
    status: 'Activo', validFrom: null, validTo: null, technicalRoleCount: 0, technicalPermissionCount: 0,
    structureConfigurationCount: 1, assignedPeople: members, pendingChangeCount: 0, governedOperations: [] }));
  vi.spyOn(roles, 'getAgileRole').mockImplementation(async () => ({ id, rowVersion: 'AAAAAAAAAAE=', code: 'ROL', name: 'Rol',
    description: '', status: 'Activo', validFrom: null, validTo: null, assignmentCount: members,
    technicalRoles: [], technicalPermissions: [], governedOperations: [] }));
  vi.spyOn(configurations, 'listAgileRoleConfigurations').mockImplementation(async () => page(configuration()));
  vi.spyOn(configurations, 'getAgileRoleConfiguration').mockImplementation(async () => configuration());
  vi.spyOn(personAssignments, 'getPersonAgileAssignments').mockImplementation(async () => assignmentPage());
  vi.spyOn(organizationAssignments, 'getOrganizationAgileAssignments').mockImplementation(async () => assignmentPage());
  vi.spyOn(configurationAssignments, 'listAgileConfigurationAssignments').mockImplementation(async () => assignmentPage());
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); focusManager.setFocused(undefined); });

const consumers = [
  ['tabla Tribe', () => useTribesQuery().items[0]?.memberCount],
  ['ficha Tribe', () => useTribeQuery(id).data?.memberCount],
  ['tabla Squad', () => useSquadsQuery().items[0]?.memberCount],
  ['ficha Squad', () => useSquadQuery(id).data?.memberCount],
  ['tabla Chapter', () => useChaptersQuery().items[0]?.memberCount],
  ['ficha Chapter', () => useChapterQuery(id).data?.memberCount],
  ['tabla Guild', () => useGuildsQuery().items[0]?.memberCount],
  ['ficha Guild', () => useGuildQuery(id).data?.memberCount],
  ['tabla Rol Agile', () => useAgileRolesQuery().items[0]?.assignedPeople],
  ['ficha Rol Agile', () => useAgileRoleQuery(id).data?.assignmentCount],
  ['tabla Configuración', () => useAgileRoleConfigurationsQuery().items[0]?.assignedPeople],
  ['configuraciones de Rol', () => useRoleConfigurationsQuery(id).items[0]?.assignedPeople],
  ['configuraciones de estructura', () => useStructureRoleConfigurationsQuery({ id, code: 'PRUEBA', name: 'Estructura', structureType: 'Guild' }).items[0]?.assignedPeople],
  ['ficha Configuración', () => useAgileRoleConfigurationDetail(configuration()).data?.assignedPeople],
] as const;

const assignmentConsumers = [
  ['asignaciones de Persona', () => usePersonAgileAssignmentsQuery(personId).assignments[0]?.derivedTechnicalPermissionCount],
  ['asignaciones de estructura', () => useAgileAssignedPeopleLiveQuery(['prueba-asignaciones'], async () => assignmentPage(), true).items[0]?.derivedTechnicalPermissionCount],
  ['asignaciones de scope', () => useOrganizationAgileAssignmentsQuery({ type: 'organizationUnit', id, includeDescendants: true }).items[0]?.derivedTechnicalPermissionCount],
  ['asignaciones de configuración', () => useAgileConfigurationAssignmentsInfiniteQuery(id, 'Guild', id, '').data[0]?.derivedTechnicalPermissionCount],
] as const;

for (const [entityType, readers] of [
  ['Person', consumers], ['PersonAgileRoleAssignment', consumers],
  ['AgileRole', assignmentConsumers], ['AgileStructureRoleConfiguration', assignmentConsumers],
] as const) {
  for (const origin of ['delta', 'resolución compartida'] as const) {
    for (const [name, readCount] of readers) {
    it(`${name} recupera población por ${entityType} mediante ${origin} sin cambiar foco`, async () => {
      const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
      const { result, unmount } = renderHook(readCount, { wrapper: ({ children }: { children: ReactNode }) =>
        <QueryClientProvider client={client}>{children}</QueryClientProvider> });
      try {
        await waitFor(() => expect(result.current).toBe(0));
        members = 1;
        const changes = [{ entityType, entityId: personId, changeKind: 'OperationalState' as const }];
        await act(async () => {
          if (origin === 'delta') await reconcileGovernedOperationsDelta(client, { cursor: 1, changes }, { activeOnly: true });
          else applyGovernedOperationsResolution(client, { cursor: 1, changes,
            states: [{ resourceType: 'Person', values: [{ entityId: personId, isDeleted: false, governedOperations: [] }] }], records: [] });
        });
        await waitFor(() => expect(result.current).toBe(1));
      } finally { unmount(); client.clear(); }
    });
    }
  }
}
