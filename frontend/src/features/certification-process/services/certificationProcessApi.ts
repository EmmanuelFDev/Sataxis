import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';
import { buildCertificationDraftUpdate } from './certificationDraftUpdate';
import { projectCertificationSchedule, type CertificationScheduleSettings } from '../domain/certificationScheduleRequest';
import {
  mapEnterpriseLookupItem,
  mapEnterpriseLookupPage,
  type EnterpriseLookupItem,
  type EnterpriseLookupItemWire,
} from '@/features/catalog/enterpriseLookupModel';
import type { ScopeDimensionValue } from '@/features/catalog/EnterpriseLookupPicker';
import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { ExecutionQueueItemReferenceDto } from '../domain/certificationExecution.types';
import type {
  CampaignRow,
  CertificationCampaignPayload,
  DraftCampaign,
  DraftEditResponse,
  DraftOrganizationalDimension,
  DraftScopeDefinition,
  DraftTechnicalDimension,
  ExecutionMode,
  PreviewAccount,
  PreviewApplication,
  PreviewConnector,
  PreviewExpectedAccess,
  PreviewPerson,
  PreviewResponse,
} from '../certificationProcessModel';
import type {
  CertificationScopeOrientation,
  OrganizationalDimensionType,
  TechnicalDimensionType,
} from '../certificationScopeDefinition';

export interface ScopeOptionsRequest {
  type: OrganizationalDimensionType | TechnicalDimensionType;
  search?: string;
  page: number;
  pageSize: number;
  previousDimensions?: ScopeDimensionValue[];
}

export interface CertificationCampaignTableRequest {
  page: number;
  pageSize: number;
  search: string;
  status: string;
  sortBy: string;
  sortDir: 'asc' | 'desc';
  contextIds: readonly string[];
  launchingIds: readonly string[];
}

export interface CertificationCampaignTablePage {
  items: CampaignRow[];
  contextItems: CampaignRow[];
  total: number;
  page: number;
  pageSize: number;
}

export interface CertificationOwnerOption {
  id: EntityId;
  name: string;
  secondaryText: string | null;
}

export interface OperationResponse {
  message: string;
  job?: ExecutionQueueItemReferenceDto | null;
  governedTask?: GovernedModelTaskResult | null;
}

export interface CampaignSubmissionResponse extends OperationResponse {
  campaign: {
    id: EntityId;
    name: string;
  };
}

export interface DraftOperationResponse extends OperationResponse {
  campaign: {
    id: EntityId;
    rowVersion?: string;
  };
}

interface DraftOperationResponseWire extends OperationResponse {
  campaign: {
    id: string;
    rowVersion?: string;
  };
}

interface CampaignRowWire extends Omit<CampaignRow, 'id' | 'activeRunId' | 'companyId' | 'ownerPersonId' | 'executionMode'> {
  id: string;
  activeRunId?: string | null;
  companyId: string | null;
  ownerPersonId: string | null;
  executionMode?: ExecutionMode;
}

interface DraftCampaignWire extends Omit<
  DraftCampaign,
  'id' | 'companyId' | 'ownerPersonId' | 'owner'
> {
  id: string;
  companyId: string | null;
  ownerPersonId: string | null;
  owner: EnterpriseLookupItemWire | null;
}

interface DraftOrganizationalDimensionWire extends Omit<
  DraftOrganizationalDimension,
  'includedItems' | 'excludedItems'
> {
  includedItems: EnterpriseLookupItemWire[];
  excludedItems: EnterpriseLookupItemWire[];
}

interface DraftTechnicalDimensionWire extends Omit<
  DraftTechnicalDimension,
  'includedItems' | 'excludedItems'
> {
  includedItems: EnterpriseLookupItemWire[];
  excludedItems: EnterpriseLookupItemWire[];
}

interface DraftScopeDefinitionWire {
  orientation: CertificationScopeOrientation;
  organizationalSelection: {
    all: boolean;
    dimensions: DraftOrganizationalDimensionWire[];
  };
  technicalSelection: {
    all: boolean;
    dimensions: DraftTechnicalDimensionWire[];
  };
}

interface DraftEditResponseWire {
  campaign: DraftCampaignWire;
  scopeDefinition: DraftScopeDefinitionWire | null;
  canEdit: boolean;
  cloneOnly: boolean;
  editBlockReason?: string | null;
  governedOperations?: DraftEditResponse['governedOperations'];
  pendingOperations?: DraftEditResponse['pendingOperations'];
}

interface PreviewPersonWire extends Omit<PreviewPerson, 'id' | 'name'> { id: string; name?: string; displayName?: string }
interface PreviewAccountWire extends Omit<PreviewAccount, 'id'> { id: string }
interface PreviewConnectorWire extends Omit<PreviewConnector, 'id'> { id: string }
interface PreviewApplicationWire extends Omit<PreviewApplication, 'id'> { id: string }

interface PreviewResponseWire extends Omit<
  PreviewResponse,
  'persons' | 'accounts' | 'connectors' | 'applications'
> {
  persons: PreviewPersonWire[];
  accounts: PreviewAccountWire[];
  expectedRows: Array<Omit<PreviewExpectedAccess, 'id'> & { id?: string }>;
  connectors: PreviewConnectorWire[];
  applications: PreviewApplicationWire[];
}

function mapNullableEntityId(value: string | null): EntityId | null {
  return value === null ? null : (value as EntityId);
}

export function mapCampaignRow(row: CampaignRowWire): CampaignRow {
  return {
    ...row,
    executionMode:
      row.executionMode === 'ScheduleOnce' || row.executionMode === 'Recurring'
        ? row.executionMode
        : row.recurrenceFrequency
          ? 'Recurring'
          : row.status === 'Scheduled'
            ? 'ScheduleOnce'
            : 'RunNow',
    id: row.id as EntityId,
    activeRunId: row.activeRunId ? row.activeRunId as EntityId : null,
    companyId: mapNullableEntityId(row.companyId),
    ownerPersonId: mapNullableEntityId(row.ownerPersonId),
  };
}

function mapDraftScopeDefinition(scope: DraftScopeDefinitionWire | null): DraftScopeDefinition {
  if (scope === null) {
    throw new Error('La campaña no contiene una definición de alcance editable.');
  }

  return {
    orientation: scope.orientation,
    organizationalSelection: {
      all: scope.organizationalSelection.all,
      dimensions: scope.organizationalSelection.dimensions.map((dimension) => ({
        type: dimension.type,
        includeDescendants: dimension.includeDescendants,
        includedItems: dimension.includedItems.map(mapEnterpriseLookupItem),
        excludedItems: dimension.excludedItems.map(mapEnterpriseLookupItem),
      })),
    },
    technicalSelection: {
      all: scope.technicalSelection.all,
      dimensions: scope.technicalSelection.dimensions.map((dimension) => ({
        type: dimension.type,
        includedItems: dimension.includedItems.map(mapEnterpriseLookupItem),
        excludedItems: dimension.excludedItems.map(mapEnterpriseLookupItem),
      })),
    },
  };
}

export function mapDraftEditResponse(response: DraftEditResponseWire): DraftEditResponse {
  return {
    campaign: {
      ...response.campaign,
      id: response.campaign.id as EntityId,
      companyId: mapNullableEntityId(response.campaign.companyId),
      ownerPersonId: mapNullableEntityId(response.campaign.ownerPersonId),
      owner: response.campaign.owner === null
        ? null
        : mapEnterpriseLookupItem(response.campaign.owner),
    },
    scopeDefinition: mapDraftScopeDefinition(response.scopeDefinition),
    canEdit: response.canEdit,
    cloneOnly: response.cloneOnly,
    editBlockReason: response.editBlockReason ?? undefined,
    governedOperations: response.governedOperations ?? [],
    pendingOperations: response.pendingOperations,
  };
}

export function mapPreviewResponse(response: PreviewResponseWire): PreviewResponse {
  return {
    ...response,
    persons: response.persons.map((person) => ({ ...person, id: person.id as EntityId, name: person.name || person.displayName || '' })),
    expectedRows: response.expectedRows.map(row => ({ ...row, id: row.id as EntityId | undefined })),
    accounts: response.accounts.map((account) => ({ ...account, id: account.id as EntityId })),
    connectors: response.connectors.map((connector) => ({ ...connector, id: connector.id as EntityId })),
    applications: response.applications.map((application) => ({ ...application, id: application.id as EntityId })),
  };
}

function mapDraftOperationResponse(response: DraftOperationResponseWire): DraftOperationResponse {
  return {
    message: response.message,
    governedTask: response.governedTask,
    campaign: {
      id: response.campaign.id as EntityId,
      rowVersion: response.campaign.rowVersion,
    },
  };
}

/** Cliente HTTP del Proceso de Certificación. Los IDs se validan al cruzar el límite de red. */
export const certificationProcessApi = {
  async fetchEligibleOwners(signal?: AbortSignal): Promise<CertificationOwnerOption[]> {
    const response = await api.raw<Array<Omit<CertificationOwnerOption, 'id'> & { id: string }>>(
      '/api/certificationcampaigns/eligibleowners',
      { signal }
    );
    return response.map((owner) => ({ ...owner, id: owner.id as EntityId }));
  },

  async fetchCampaigns(signal?: AbortSignal): Promise<CampaignRow[]> {
    const response = await api.raw<CampaignRowWire[]>(
      '/api/certificationworkbench/campaigns',
      { signal }
    );
    return response.map(mapCampaignRow);
  },

  async fetchCampaignTable(request: CertificationCampaignTableRequest, signal?: AbortSignal): Promise<CertificationCampaignTablePage> {
    const params = new URLSearchParams({
      page: String(request.page), pageSize: String(request.pageSize), search: request.search,
      status: request.status, sortBy: request.sortBy, sortDir: request.sortDir,
    });
    request.contextIds.forEach(id => params.append('contextIds', id));
    request.launchingIds.forEach(id => params.append('launchingIds', id));
    const response = await api.raw<{
      items: CampaignRowWire[]; contextItems: CampaignRowWire[]; total: number; page: number; pageSize: number;
    }>(`/api/certificationworkbench/campaigns/table?${params}`, { signal });
    return { ...response, items: response.items.map(mapCampaignRow), contextItems: response.contextItems.map(mapCampaignRow) };
  },

  async fetchCampaignDraft(
    id: EntityId,
    mode: 'edit' | 'clone' = 'edit',
    signal?: AbortSignal
  ): Promise<DraftEditResponse> {
    const response = await api.raw<DraftEditResponseWire>(
      `/api/certificationworkbench/campaigns/${encodeURIComponent(id)}/${mode}`,
      { signal }
    );
    return mapDraftEditResponse(response);
  },

  async fetchScopeOptions(
    request: ScopeOptionsRequest,
    signal?: AbortSignal
  ): Promise<PagedResult<EnterpriseLookupItem>> {
    const response = await api.raw<PagedResult<EnterpriseLookupItemWire>>(
      '/api/certificationworkbench/scopeoptions',
      {
        method: 'POST',
        signal,
        body: JSON.stringify(request),
        query: true,
      }
    );
    return mapEnterpriseLookupPage(response);
  },

  async previewScope(
    payload: CertificationCampaignPayload,
    signal?: AbortSignal
  ): Promise<PreviewResponse> {
    const response = await api.raw<PreviewResponseWire>('/api/certificationworkbench/preview', {
      method: 'POST',
      signal,
      body: JSON.stringify(payload),
      query: true,
    });
    return mapPreviewResponse(response);
  },

  async saveDraft(
    payload: CertificationCampaignPayload,
    campaignId?: EntityId,
    signal?: AbortSignal,
    original?: CertificationCampaignPayload,
    operationReason?: string,
  ): Promise<DraftOperationResponse> {
    const path = campaignId
      ? `/api/certificationworkbench/campaigns/${encodeURIComponent(campaignId)}/draft`
      : '/api/certificationworkbench/draft';

    if (campaignId && !original) throw new Error('Falta el borrador original. Vuelva a abrir la campaña antes de guardar.');
    const patch = campaignId ? buildCertificationDraftUpdate(original!, payload, operationReason) : null;
    if (campaignId && !patch) return { message: 'El borrador no contiene cambios.', campaign: { id: campaignId, rowVersion: original!.rowVersion } };

    const response = await api.raw<DraftOperationResponseWire>(path, {
      method: campaignId ? 'PATCH' : 'POST',
      signal,
      body: JSON.stringify(campaignId ? patch : { ...payload, operationReason }),
    });
    return mapDraftOperationResponse(response);
  },

  async cloneCampaign(
    campaignId: EntityId,
    payload: CertificationCampaignPayload,
    signal?: AbortSignal,
    operationReason?: string,
  ): Promise<DraftOperationResponse> {
    const response = await api.raw<DraftOperationResponseWire>(
      `/api/certificationworkbench/campaigns/${encodeURIComponent(campaignId)}/clone`,
      {
        method: 'POST',
        signal,
        body: JSON.stringify({ ...payload, operationReason }),
      }
    );
    return mapDraftOperationResponse(response);
  },

  async activateDraftCampaign(
    campaignId: EntityId,
    payload: CertificationScheduleSettings,
    mode: ExecutionMode,
    signal?: AbortSignal
  ): Promise<OperationResponse> {
    const action = mode === 'RunNow' ? 'run' : 'schedule';
    const activationPayload = mode === 'RunNow'
      ? { rowVersion: payload.rowVersion, reason: payload.reason }
      : projectCertificationSchedule(payload);

    return api.raw<OperationResponse>(
      `/api/certificationworkbench/campaigns/${encodeURIComponent(campaignId)}/${action}`,
      {
        method: 'POST',
        signal,
        body: JSON.stringify(activationPayload),
      }
    );
  },

  async executeCampaign(
    payload: CertificationCampaignPayload,
    mode: ExecutionMode,
    signal?: AbortSignal
  ): Promise<CampaignSubmissionResponse> {
    const path = mode === 'RunNow'
      ? '/api/certificationworkbench/run'
      : '/api/certificationworkbench/schedule';
    return api.raw<CampaignSubmissionResponse>(path, {
      method: 'POST',
      signal,
      body: JSON.stringify(payload),
    });
  },

  async deleteCampaign(
    campaignId: EntityId,
    operationReason: string,
    signal?: AbortSignal
  ): Promise<Record<string, unknown>> {
    return api.raw<Record<string, unknown>>(
      `/api/certificationcampaigns/${encodeURIComponent(campaignId)}`,
      { method: 'DELETE', signal, body: JSON.stringify({ operationReason }) }
    );
  },
};
