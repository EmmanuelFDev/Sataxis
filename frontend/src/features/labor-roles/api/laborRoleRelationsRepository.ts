import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';
import {
  laborRoleIdentitySearchResponseSchema,
  laborRolePositionSearchResponseSchema,
  laborRoleUnitPositionSearchResponseSchema,
  type LaborRoleIdentityRelation,
} from './laborRoleRelationsSchemas';

export type LaborRoleRelationKind = 'positions' | 'unit-positions' | 'identities';

export interface LaborRoleRelatedItem {
  id: EntityId;
  kind: 'position' | 'unit-position' | 'identity';
  name: string;
  secondaryText: string;
  status?: string;
  originCount?: number;
  positionId?: EntityId;
  organizationUnitId?: EntityId;
  personId?: EntityId;
}

function page<T>(
  items: T[],
  paginationInfo: { page?: number; size?: number; recordCount?: number | null } | undefined,
  requestedPage: number,
  requestedSize: number,
): PagedResult<T> {
  return {
    items,
    total: paginationInfo?.recordCount ?? items.length,
    page: paginationInfo?.page ?? requestedPage,
    pageSize: paginationInfo?.size ?? requestedSize,
  };
}

function searchGroup(search: string, fields: string[]) {
  const cleanSearch = search.trim();
  return cleanSearch ? [{
    operator: 'OR',
    filters: fields.map((field) => ({ field, operator: 'CONTAINS', value: cleanSearch })),
    groups: [],
  }] : [];
}

const CLOSED_STATUSES = new Set(['inactive', 'revoked', 'expired', 'closed', 'cancelled']);

function parseTime(value: string | null | undefined): number | null {
  if (!value) return null;
  const parsed = Date.parse(value);
  return Number.isFinite(parsed) ? parsed : null;
}

function classifyWindowBucket(
  validFrom: string | null | undefined,
  validTo: string | null | undefined,
  status: string | null | undefined,
  nowMs: number,
): TemporalRelationBucket {
  if (status && CLOSED_STATUSES.has(status.trim().toLowerCase())) {
    return 'history';
  }
  const toMs = parseTime(validTo);
  if (toMs !== null && toMs <= nowMs) {
    return 'history';
  }
  const fromMs = parseTime(validFrom);
  if (fromMs !== null && fromMs > nowMs) {
    return 'scheduled';
  }
  return 'current';
}

function combineBuckets(
  left: TemporalRelationBucket,
  right: TemporalRelationBucket,
): TemporalRelationBucket {
  if (left === 'history' || right === 'history') return 'history';
  if (left === 'scheduled' || right === 'scheduled') return 'scheduled';
  return 'current';
}

function formatCompactDate(value: string | null | undefined): string | null {
  if (!value) return null;
  const parsed = Date.parse(value);
  if (!Number.isFinite(parsed)) return value;
  return new Intl.DateTimeFormat('es-AR', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  }).format(new Date(parsed));
}

function formatValiditySummary(validFrom: string | null | undefined, validTo: string | null | undefined): string {
  const from = formatCompactDate(validFrom);
  const to = formatCompactDate(validTo);
  if (from && to) return `${from} – ${to}`;
  if (from) return `Desde ${from}`;
  if (to) return `Hasta ${to}`;
  return 'Permanente';
}

function originsForIdentity(
  identity: LaborRoleIdentityRelation,
  laborRoleId: EntityId,
  temporalBucket: TemporalRelationBucket | undefined,
  nowMs: number,
): string[] {
  const origins = new Set<string>();

  for (const assignment of identity.organizationalAssignments) {
    const relation = assignment.organizationUnitPosition;
    if (!relation) continue;
    const assignmentBucket = classifyWindowBucket(assignment.validFrom, assignment.validTo, undefined, nowMs);
    const positionName = relation.position?.name || 'Posición sin nombre';
    const unitName = relation.organizationUnit?.name || 'Unidad sin nombre';
    if (relation.position?.positionLaborRoles.some((role) => role.laborRoleId === laborRoleId)) {
      if (!temporalBucket || assignmentBucket === temporalBucket) {
        origins.add(`General: ${positionName} (${unitName})`);
      }
    }
    const contextualMatches = relation.laborRoleAssignments.filter((role) => role.laborRoleId === laborRoleId);
    for (const contextual of contextualMatches) {
      const contextualBucket = combineBuckets(
        assignmentBucket,
        classifyWindowBucket(contextual.validFrom, contextual.validTo, contextual.status, nowMs),
      );
      if (!temporalBucket || contextualBucket === temporalBucket) {
        origins.add(`Contextual: ${positionName} (${unitName})`);
      }
    }
  }

  for (const assignment of identity.additionalLaborRoleAssignments) {
    if (assignment.laborRoleId !== laborRoleId) continue;
    const additionalBucket = classifyWindowBucket(assignment.validFrom, assignment.validTo, assignment.status, nowMs);
    if (temporalBucket && additionalBucket !== temporalBucket) continue;
    const context = identity.organizationalAssignments.find(
      (candidate) => candidate.id === assignment.personOrganizationalAssignmentId,
    )?.organizationUnitPosition;
    const suffix = context?.position?.name
      ? ` (${context.position.name})`
      : '';
    origins.add(`Adicional directo${suffix}`);
  }

  return [...origins];
}

function unitPositionTemporalFilters(temporalBucket: TemporalRelationBucket | undefined, instant: string) {
  if (!temporalBucket) {
    return { filters: [], groups: [] };
  }
  if (temporalBucket === 'history') {
    return {
      filters: [],
      groups: [{
        operator: 'OR',
        filters: [
          { field: 'Status', operator: 'EQUAL', value: 'Inactive' },
          { field: 'ValidTo', operator: 'LESSEQ', value: instant },
        ],
        groups: [],
      }],
    };
  }
  if (temporalBucket === 'scheduled') {
    return {
      filters: [
        { field: 'Status', operator: 'NOTEQUAL', value: 'Inactive' },
        { field: 'ValidFrom', operator: 'GREATER', value: instant },
      ],
      groups: [{
        operator: 'OR',
        filters: [
          { field: 'ValidTo', operator: 'EQUAL', value: null },
          { field: 'ValidTo', operator: 'GREATER', value: instant },
        ],
        groups: [],
      }],
    };
  }
  return {
    filters: [{ field: 'Status', operator: 'NOTEQUAL', value: 'Inactive' }],
    groups: [
      {
        operator: 'OR',
        filters: [
          { field: 'ValidFrom', operator: 'EQUAL', value: null },
          { field: 'ValidFrom', operator: 'LESSEQ', value: instant },
        ],
        groups: [],
      },
      {
        operator: 'OR',
        filters: [
          { field: 'ValidTo', operator: 'EQUAL', value: null },
          { field: 'ValidTo', operator: 'GREATER', value: instant },
        ],
        groups: [],
      },
    ],
  };
}

export async function listLaborRoleRelations(
  laborRoleId: EntityId,
  kind: LaborRoleRelationKind,
  pageNumber: number,
  pageSize: number,
  search: string,
  temporalBucket?: TemporalRelationBucket, signal?: AbortSignal
): Promise<PagedResult<LaborRoleRelatedItem>> {
  if (kind === 'positions') {
    const response = await api.post<unknown>('/api/positionlaborroles/search', {
      filter: {
        operator: 'AND',
        filters: [{ field: 'LaborRoleId', operator: 'EQUAL', value: String(laborRoleId) }],
        groups: searchGroup(search, ['Position.Name', 'Position.Code']),
      },
      pagination: { page: pageNumber, size: pageSize },
      order: [{ field: 'Position.Name', direction: 'ASC' }],
      fields: ['Id', 'PositionId', 'LaborRoleId', 'Status', 'Position.Id', 'Position.Code', 'Position.Name'],
      getPaginationInfo: true,
    }, { signal: signal, query: true });
    const parsed = laborRolePositionSearchResponseSchema.parse(response);
    return page(parsed.records.map((relation) => ({
      id: relation.id,
      kind: 'position' as const,
      name: relation.position?.name ?? 'Posición sin nombre',
      secondaryText: relation.position?.code ?? '',
      status: relation.status,
      positionId: relation.positionId,
    })), parsed.paginationInfo, pageNumber, pageSize);
  }

  if (kind === 'unit-positions') {
    const instant = new Date().toISOString();
    const temporal = unitPositionTemporalFilters(temporalBucket, instant);
    const response = await api.post<unknown>('/api/organizationunitpositionlaborroles/search', {
      filter: {
        operator: 'AND',
        filters: [
          { field: 'LaborRoleId', operator: 'EQUAL', value: String(laborRoleId) },
          ...temporal.filters,
        ],
        groups: [
          ...temporal.groups,
          ...searchGroup(search, [
            'OrganizationUnitPosition.OrganizationUnit.Name',
            'OrganizationUnitPosition.OrganizationUnit.Code',
            'OrganizationUnitPosition.Position.Name',
            'OrganizationUnitPosition.Position.Code',
          ]),
        ],
      },
      pagination: { page: pageNumber, size: pageSize },
      order: [
        { field: 'OrganizationUnitPosition.OrganizationUnit.Name', direction: 'ASC' },
        { field: 'OrganizationUnitPosition.Position.Name', direction: 'ASC' },
      ],
      fields: [
        'OrganizationUnitPositionId', 'LaborRoleId', 'ValidFrom', 'ValidTo', 'Status',
        'OrganizationUnitPosition.Id',
        'OrganizationUnitPosition.OrganizationUnit.Id', 'OrganizationUnitPosition.OrganizationUnit.Code',
        'OrganizationUnitPosition.OrganizationUnit.Name',
        'OrganizationUnitPosition.Position.Id', 'OrganizationUnitPosition.Position.Code',
        'OrganizationUnitPosition.Position.Name',
      ],
      getPaginationInfo: true,
    }, { signal: signal, query: true });
    const parsed = laborRoleUnitPositionSearchResponseSchema.parse(response);
    return page(parsed.records.map((relation) => {
      const context = relation.organizationUnitPosition;
      return {
        id: relation.id,
        kind: 'unit-position' as const,
        name: `${context?.organizationUnit?.name ?? 'Unidad sin nombre'} · ${context?.position?.name ?? 'Posición sin nombre'}`,
        secondaryText: formatValiditySummary(relation.validFrom, relation.validTo),
        status: relation.status,
        organizationUnitId: context?.organizationUnit?.id,
        positionId: context?.position?.id,
      };
    }), parsed.paginationInfo, pageNumber, pageSize);
  }

  const nowMs = Date.now();
  const response = await api.post<unknown>('/api/persons/search', {
    filter: {
      operator: 'AND',
      filters: [],
      groups: [
        {
          operator: 'OR',
          filters: [
            { field: 'OrganizationalAssignments.OrganizationUnitPosition.Position.PositionLaborRoles.LaborRoleId', operator: 'EQUAL', value: String(laborRoleId) },
            { field: 'OrganizationalAssignments.OrganizationUnitPosition.LaborRoleAssignments.LaborRoleId', operator: 'EQUAL', value: String(laborRoleId) },
            { field: 'AdditionalLaborRoleAssignments.LaborRoleId', operator: 'EQUAL', value: String(laborRoleId) },
          ],
          groups: [],
        },
        ...searchGroup(search, ['EmployeeNumber', 'FirstName', 'LastName', 'Email']),
      ],
    },
    pagination: { page: pageNumber, size: pageSize },
    order: [
      { field: 'LastName', direction: 'ASC' },
      { field: 'FirstName', direction: 'ASC' },
    ],
    fields: [
      'Id', 'EmployeeNumber', 'FirstName', 'LastName', 'Email',
      'OrganizationalAssignments.Id', 'OrganizationalAssignments.ValidFrom', 'OrganizationalAssignments.ValidTo',
      'OrganizationalAssignments.OrganizationUnitPosition.Id',
      'OrganizationalAssignments.OrganizationUnitPosition.OrganizationUnit.Id',
      'OrganizationalAssignments.OrganizationUnitPosition.OrganizationUnit.Code',
      'OrganizationalAssignments.OrganizationUnitPosition.OrganizationUnit.Name',
      'OrganizationalAssignments.OrganizationUnitPosition.Position.Id',
      'OrganizationalAssignments.OrganizationUnitPosition.Position.Code',
      'OrganizationalAssignments.OrganizationUnitPosition.Position.Name',
      'OrganizationalAssignments.OrganizationUnitPosition.Position.PositionLaborRoles.LaborRoleId',
      'OrganizationalAssignments.OrganizationUnitPosition.Position.PositionLaborRoles.Status',
      'OrganizationalAssignments.OrganizationUnitPosition.LaborRoleAssignments.LaborRoleId',
      'OrganizationalAssignments.OrganizationUnitPosition.LaborRoleAssignments.ValidFrom',
      'OrganizationalAssignments.OrganizationUnitPosition.LaborRoleAssignments.ValidTo',
      'OrganizationalAssignments.OrganizationUnitPosition.LaborRoleAssignments.Status',
      'AdditionalLaborRoleAssignments.Id', 'AdditionalLaborRoleAssignments.LaborRoleId',
      'AdditionalLaborRoleAssignments.PersonOrganizationalAssignmentId',
      'AdditionalLaborRoleAssignments.AssignmentSource', 'AdditionalLaborRoleAssignments.Status',
      'AdditionalLaborRoleAssignments.ValidFrom', 'AdditionalLaborRoleAssignments.ValidTo',
    ],
    getPaginationInfo: true,
  }, { signal: signal, query: true });
  const parsed = laborRoleIdentitySearchResponseSchema.parse(response);
  const mappedItems = parsed.records
    .map((identity) => {
      const origins = originsForIdentity(identity, laborRoleId, temporalBucket, nowMs);
      if (temporalBucket && origins.length === 0) {
        return null;
      }
      const name = `${identity.firstName} ${identity.lastName}`.trim();
      const primaryOrigin = origins[0];
      const extraOrigins = origins.length > 1 ? `+${origins.length - 1} más` : null;
      return {
        id: identity.id,
        kind: 'identity' as const,
        name: name || identity.email || identity.employeeNumber,
        secondaryText: [
          identity.employeeNumber || identity.email,
          primaryOrigin,
          extraOrigins,
        ].filter(Boolean).join(' · '),
        originCount: origins.length,
        personId: identity.id,
      };
    })
    .filter((item): item is NonNullable<typeof item> => item !== null);
  return {
    items: mappedItems,
    total: temporalBucket ? mappedItems.length : (parsed.paginationInfo?.recordCount ?? mappedItems.length),
    page: parsed.paginationInfo?.page ?? pageNumber,
    pageSize: parsed.paginationInfo?.size ?? pageSize,
  };
}
