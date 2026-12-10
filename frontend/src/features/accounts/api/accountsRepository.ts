import { api } from "../../../services/api";
import type { AccountStatusFilter } from "../domain/accountModel";
import { z } from "zod";
import { governedOperationSummarySchema } from "@/shared/governed-operations/governedOperationSchema";
import type { Account, AccountGovernedDetailState, AccountGovernedState, AccountViewDetail } from "./accountContracts";
import type { EntityId } from '@/shared/entityId';
import type { OrganizationScope } from '@/shared/api/organizationScope';
import { recipientAssociationPresentationSchema } from '../domain/recipientAssociationPresentation';

interface ListRequest {
  page: number;
  pageSize: number;
  search?: string;
  sortBy: string;
  sortDir: "asc" | "desc";
  status: AccountStatusFilter;
  technicalPlatformId?: string;
  personId?: string;
  organizationScope?: OrganizationScope;
}

export interface AccountTechnicalPlatformFilterOption {
  id: string;
  name: string;
  code: string;
}

export interface AccountPersonFilterOption {
  id: string;
  visibleName?: string;
  firstName: string;
  lastName: string;
  employeeNumber: string;
}

export function listAccounts(request: ListRequest, signal?: AbortSignal) {
  return api.list<Account>("accounts", request.page, request.pageSize, request.search, {
    sortBy: request.sortBy,
    sortDir: request.sortDir,
    filters: {
      ...(request.status === "All" ? {} : { status: request.status }),
      ...(request.technicalPlatformId ? { technicalPlatformId: request.technicalPlatformId } : {}),
      ...(request.personId ? { personId: request.personId } : {}),
      ...(request.organizationScope ? {
        organizationScopeType: request.organizationScope.type,
        organizationScopeId: String(request.organizationScope.id),
        organizationScopeIncludeDescendants: String(request.organizationScope.includeDescendants ?? true),
      } : {}),
    },
  }, signal);
}

export async function listAccountPersonFilterOptions() {
  const response = await api.list<AccountPersonFilterOption>(
    'persons',
    1,
    1000,
    undefined,
    {
      sortBy: 'firstName',
      sortDir: 'asc',
      filters: { isDeleted: 'false' },
    },
  );
  return response.items;
}

export async function listAccountTechnicalPlatformFilterOptions() {
  const response = await api.list<AccountTechnicalPlatformFilterOption>(
    'technicalplatforms',
    1,
    1000,
    undefined,
    { sortBy: 'name', sortDir: 'asc' },
  );
  return response.items;
}

export const getAccount = (id: EntityId) => api.get<Account>("accounts", id);

const accountTechnicalConnectionGovernedStateSchema = z.object({
  technicalConnectionId: z.string().uuid(),
  technicalConnectionCode: z.string(),
  technicalConnectionName: z.string(),
  connectorId: z.string().uuid(),
  connectorName: z.string(),
  externalAccountId: z.string().nullish().transform(value => value ?? null),
  externalAccountIdType: z.string().nullish().transform(value => value ?? null),
  externalScope: z.string().nullish().transform(value => value ?? null),
  observedAccountName: z.string().nullish().transform(value => value ?? null),
  observedStatus: z.string().nullish().transform(value => value ?? null),
  resolutionStatus: z.string(),
  source: z.string(),
  lastReconciledAt: z.string().nullish().transform(value => value ?? null),
  lastOperationStatus: z.string().nullish().transform(value => value ?? null),
  isDeleted: z.boolean(),
  governedOperations: z.array(governedOperationSummarySchema).default([]),
});

const accountGovernedDetailStateSchema = z.object({
  account: z.object({
    id: z.string().uuid(),
    username: z.string(),
    governedOperations: z.array(governedOperationSummarySchema).default([]),
  }).passthrough(),
  technicalConnections: z.array(accountTechnicalConnectionGovernedStateSchema).default([]),
});

function parseAccountGovernedDetail(value: unknown): AccountGovernedDetailState {
  return accountGovernedDetailStateSchema.parse(value) as unknown as AccountGovernedDetailState;
}

const accountViewDetailSchema = z.object({
  expectedCalculationAvailable: z.boolean().nullish(),
  associations: z.array(recipientAssociationPresentationSchema).optional(),
  detail: accountGovernedDetailStateSchema,
  hasPerson: z.boolean(),
  groups: z.array(z.object({
    connectorId: z.string().uuid(),
    connectorName: z.string(),
    connectorCode: z.string(),
    targets: z.array(z.object({
      isCandidate: z.boolean().optional(),
      id: z.string().uuid(),
      applicationName: z.string(),
      accessNames: z.array(z.string()),
    })),
  })),
  items: z.array(z.object({
    presentation: recipientAssociationPresentationSchema.nullish().transform(value => value ?? undefined),
    accountId: z.string().uuid(),
    businessApplicationId: z.string().uuid(),
    connectorId: z.string().uuid(),
    applicationName: z.string(),
    connectorName: z.string(),
    status: z.string(),
    accountDeletionPending: z.boolean(),
  }).passthrough()),
});

export async function loadAccountViewDetail(accountId: EntityId, signal?: AbortSignal): Promise<AccountViewDetail> {
  const response = await api.raw<unknown>(`/api/accounts/${accountId}/viewdetail`, { signal: signal });
  return accountViewDetailSchema.parse(response) as unknown as AccountViewDetail;
}

const accountGovernedStateSchema = z.object({
  entityId: z.string().uuid(),
  status: z.string(),
  updatedAt: z.string().nullish().transform(value => value ?? null),
  rowVersion: z.string(),
  isDeleted: z.boolean(),
  governedOperations: z.array(governedOperationSummarySchema).default([]),
  pendingOperations: z.array(governedOperationSummarySchema).optional(),
});

const governedStateIdsPerRequest = 40;

export async function loadAccountGovernedStates(accountIds: readonly string[], signal?: AbortSignal): Promise<AccountGovernedState[]> {
  const ids = [...new Set(accountIds)].filter(Boolean).sort();
  if (ids.length === 0) return [];

  const batches: string[][] = [];
  for (let index = 0; index < ids.length; index += governedStateIdsPerRequest) {
    batches.push(ids.slice(index, index + governedStateIdsPerRequest));
  }

  const responses = await Promise.all(batches.map(async batch => {
    const query = new URLSearchParams();
    batch.forEach(id => query.append("ids", id));
    return api.raw<unknown>(`/api/accounts/governedstates?${query.toString()}`, { signal: signal });
  }));
  return z.array(accountGovernedStateSchema).parse(responses.flat()) as AccountGovernedState[];
}

export async function loadAccountGovernedDetail(accountId: EntityId, signal?: AbortSignal): Promise<AccountGovernedDetailState> {
  return parseAccountGovernedDetail(await api.raw<unknown>(`/api/accounts/${accountId}/governeddetail`, { signal: signal }));
}

export async function loadPersonAccountGovernedDetails(personId: EntityId, signal?: AbortSignal): Promise<AccountGovernedDetailState[]> {
  const response = await api.raw<unknown>(`/api/persons/${personId}/accountgoverneddetails`, { signal: signal });
  return z.array(accountGovernedDetailStateSchema).parse(response) as unknown as AccountGovernedDetailState[];
}
