import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import { personSearchGroups } from './personSearchFilter';
import {
  relatedIdentityAssignmentSearchResponseSchema,
  type RelatedIdentityAssignment,
} from './relatedIdentityAssignmentSchemas';

export type RelatedIdentityScope =
  | { kind: 'organizationUnit'; id: EntityId }
  | { kind: 'position'; id: EntityId };

export type RelatedIdentityAssignmentView = 'assigned' | 'scheduled' | 'history';

export async function listRelatedIdentityAssignments(
  scope: RelatedIdentityScope,
  view: RelatedIdentityAssignmentView,
  page: number = 1,
  pageSize: number = 20,
  search: string = '', signal?: AbortSignal
): Promise<PagedResult<RelatedIdentityAssignment>> {
  const scopeField = scope.kind === 'organizationUnit'
    ? 'OrganizationUnitPosition.OrganizationUnitId'
    : 'OrganizationUnitPosition.PositionId';
  const instant = new Date().toISOString();
  const validityFilters = view === 'assigned'
    ? [{ field: 'ValidFrom', operator: 'LESSEQ', value: instant }]
    : view === 'scheduled'
      ? [{ field: 'ValidFrom', operator: 'GREATER', value: instant }]
      : [{ field: 'ValidTo', operator: 'LESSEQ', value: instant }];
  const validityGroups = view === 'history'
    ? []
    : [{
      operator: 'OR',
      filters: [
        { field: 'ValidTo', operator: 'EQUAL', value: null },
        { field: 'ValidTo', operator: 'GREATER', value: instant },
      ],
      groups: [],
    }];
  const order = view === 'assigned'
    ? [
      { field: 'Person.LastName', direction: 'ASC' },
      { field: 'Person.FirstName', direction: 'ASC' },
    ]
    : view === 'scheduled'
      ? [
        { field: 'ValidFrom', direction: 'ASC' },
        { field: 'Person.LastName', direction: 'ASC' },
        { field: 'Person.FirstName', direction: 'ASC' },
      ]
      : [
        { field: 'ValidTo', direction: 'DESC' },
        { field: 'Person.LastName', direction: 'ASC' },
        { field: 'Person.FirstName', direction: 'ASC' },
      ];
  const response = await api.post<unknown>('/api/personorganizationalassignments/search', {
    filter: {
      operator: 'AND',
      filters: [
        { field: scopeField, operator: 'EQUAL', value: String(scope.id) },
        ...validityFilters,
      ],
      groups: [...validityGroups, ...personSearchGroups(search, 'Person.')],
    },
    pagination: { page, size: pageSize },
    order,
    fields: [
      'Id', 'PersonId', 'OrganizationUnitPositionId', 'IsPrimary',
      'ValidFrom', 'ValidTo', 'AssignmentSource',
      'Person.Id', 'Person.EmployeeNumber', 'Person.FirstName', 'Person.LastName', 'Person.Email',
      'OrganizationUnitPosition.Id', 'OrganizationUnitPosition.OrganizationUnitId',
      'OrganizationUnitPosition.PositionId',
      'OrganizationUnitPosition.Position.Id', 'OrganizationUnitPosition.Position.Code',
      'OrganizationUnitPosition.Position.Name',
      'OrganizationUnitPosition.OrganizationUnit.Id', 'OrganizationUnitPosition.OrganizationUnit.Code',
      'OrganizationUnitPosition.OrganizationUnit.Name',
    ],
    getPaginationInfo: true,
  }, { signal: signal, query: true });
  const parsed = relatedIdentityAssignmentSearchResponseSchema.parse(response);

  return {
    items: parsed.records,
    total: parsed.paginationInfo?.recordCount ?? parsed.records.length,
    page: parsed.paginationInfo?.page ?? page,
    pageSize: parsed.paginationInfo?.size ?? pageSize,
  };
}
