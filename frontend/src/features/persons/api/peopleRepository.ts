import type { EntityId } from "@/shared/entityId";
import { api } from "../../../services/api";
import type { ColumnSort } from '../../../shared/ui/DataTable/SortableHeader';
import type { AnyRecord } from "../../../utils/display";
import {
  personFormalAssignmentsSchema,
  type PersonFormalAssignments,
} from './personFormalAssignmentsSchemas';
import { personPartialUpdate, type PersonEditableValues } from './personUpdateContract';
import type { Person } from "../domain/types/personTypes";
import { resolvePersonVisibleName } from '../domain/personName';
import type { PersonStatusFilter } from "./personContracts";
import type { OrganizationScope } from '@/shared/api/organizationScope';
import type { GovernedUpdateReceipt } from '@/shared/api/governedUpdate';
import { personSearchGroups } from './personSearchFilter';

export type PersonDynamicFilterOperator =
  | "EQUAL"
  | "NOTEQUAL"
  | "CONTAINS"
  | "STARTSWITH"
  | "ENDSWITH";

export interface PersonDynamicFilter {
  field: string;
  operator: PersonDynamicFilterOperator;
  value: string | number | boolean | null;
}

export interface PersonSelectorRecord {
  id: EntityId;
  firstName: string;
  lastName: string;
  visibleName: string;
  fullName?: string;
  email: string;
  employmentStatus: string;
}

type PersonApiRecord = Omit<Person, 'visibleName'> & { visibleName?: string };
type PersonSelectorApiRecord = Omit<PersonSelectorRecord, 'visibleName'> & { visibleName?: string };

interface DynamicPeopleSearchResponse {
  records?: PersonSelectorApiRecord[];
  items?: PersonSelectorApiRecord[];
  paginationInfo?: {
    recordCount?: number;
    totalCount?: number;
  };
  totalCount?: number;
  total?: number;
}

function resolvePersonApiSortField(field?: string) {
  return field || "visibleName";
}

function withVisibleName<T extends PersonSelectorApiRecord>(person: T): T & { visibleName: string } {
  return {
    ...person,
    visibleName: resolvePersonVisibleName(person),
  };
}

function normalizePerson(person: PersonApiRecord): Person {
  return withVisibleName(person);
}

function normalizePersonSelector(person: PersonSelectorApiRecord): PersonSelectorRecord {
  return withVisibleName(person);
}

export async function listPeople(
  page: number,
  pageSize: number,
  search: string,
  status: PersonStatusFilter = "all",
  costCenterId = "",
  sort: ColumnSort | null = null,
  primaryPositionId = "",
  organizationScope?: OrganizationScope, signal?: AbortSignal
) {
  const normalizedStatus = status.toLowerCase() === 'all' ? undefined : status;
  const response = await api.list<PersonApiRecord>("persons", page, pageSize, search, {
    sortBy: resolvePersonApiSortField(sort?.field),
    sortDir: sort?.direction ?? "asc",
    filters: {
      isDeleted: 'false',
      employmentStatus: normalizedStatus,
      costCenterId: costCenterId || undefined,
      primaryPositionId: primaryPositionId || undefined,
      ...(organizationScope ? {
        organizationScopeType: organizationScope.type,
        organizationScopeId: String(organizationScope.id),
        organizationScopeIncludeDescendants: String(organizationScope.includeDescendants ?? true),
      } : {}),
    },
  }, signal);
  return {
    ...response,
    items: response.items.map(normalizePerson),
  };
}

export async function getPerson(id: EntityId, signal?: AbortSignal): Promise<Person> {
  return normalizePerson(await api.get<PersonApiRecord>("persons", id, signal));
}


export async function searchPeopleWithDynamicFilters(
  page: number,
  pageSize: number,
  search: string,
  filters: readonly PersonDynamicFilter[], signal?: AbortSignal
) {

  const response = await api.post<DynamicPeopleSearchResponse>("/api/persons/search", {
    filter: {
      operator: "AND",
      filters,
      groups: personSearchGroups(search),
    },
    pagination: {
      page,
      size: pageSize,
    },
    order: [
      { field: "FirstName", direction: "ASC" },
      { field: "LastName", direction: "ASC" },
      { field: "EmployeeNumber", direction: "ASC" },
    ],
    fields: ["*"],
    getPaginationInfo: true,
  }, { signal: signal, query: true });

  const items = (response.records ?? response.items ?? []).map(normalizePersonSelector);
  const total = response.paginationInfo?.recordCount
    ?? response.paginationInfo?.totalCount
    ?? response.totalCount
    ?? response.total
    ?? items.length;

  return { items, total, page, pageSize };
}

export async function updatePersonIdentity(personId: EntityId, original: Person, payload: Partial<PersonEditableValues>, operationReason?: string | null,
  linkedUserAction?: PersonLinkedUserAction): Promise<Person | GovernedUpdateReceipt> {
  const patch = personPartialUpdate(original, payload, operationReason);
  if (!patch) return original;
  const body = linkedUserAction ? { ...patch, changes: { ...patch.changes, linkedUserAction } } : patch;
  return api.raw<Person | GovernedUpdateReceipt>(`/api/persons/${personId}`, { method: 'PATCH', body: JSON.stringify(body) });
}

export type PersonLinkedUserAction = 'Deactivate' | 'Delete';

export interface PersonLifecycleImpact {
  user: { username: string; isActive: boolean; restoresOnReturn?: boolean } | null;
  assignments: string | null;
  blocked: { requestId: EntityId; title: string; source: 'Model' | 'Access' }[];
  deletion: { accounts: number; deactivatesAccounts: boolean };
}

export const loadPersonLifecycleImpact = (id: EntityId) => api.raw<PersonLifecycleImpact>(`/api/persons/${id}/lifecycle-impact`);

export const deletePerson = ({ id, operationReason, linkedUserAction }: {
  id: EntityId; operationReason: string | null; linkedUserAction?: PersonLinkedUserAction;
}) => {
  const path = `/api/persons/${id}`;
  const query = linkedUserAction ? `?linkedUserAction=${linkedUserAction}` : '';
  return api.raw<AnyRecord>(`${path}${query}`, { method: 'DELETE', body: JSON.stringify({ operationReason }) });
};

export async function loadPersonFormalAssignments(
  personId: EntityId, signal?: AbortSignal
): Promise<PersonFormalAssignments> {
  const response = await api.raw<unknown>(`/api/persons/${personId}/formalassignments`, { signal: signal });
  return personFormalAssignmentsSchema.parse(response);
}
