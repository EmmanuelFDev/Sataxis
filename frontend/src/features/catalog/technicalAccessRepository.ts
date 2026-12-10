import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import {
  mapTechnicalAccessItemFromWire,
  technicalAccessCatalogItemWireSchema,
  mapTechnicalAccessScopeOptionFromWire,
  technicalAccessPageWireSchema,
  technicalAccessScopeOptionWireSchema,
  type TechnicalAccessKind,
  type TechnicalAccessItem,
  type TechnicalAccessPage,
  type TechnicalAccessScopeOption,
} from './technicalAccessTypes';
import { z } from 'zod';

const enterpriseLookupItemSchema = z.object({
  id: z.string().uuid(),
  code: z.string(),
  name: z.string(),
  secondary: z.string().nullish(),
  description: z.string().nullish(),
  kind: z.string().nullish(),
  technicalPlatformId: z.string().uuid().nullish(),
});

const enterpriseLookupPageSchema = z.object({
  items: z.array(enterpriseLookupItemSchema),
  total: z.number(),
  page: z.number(),
  pageSize: z.number(),
});

export type TechnicalAccessScopeLookupKind = 'applications' | 'connectors';

export type TechnicalAccessScopeLookupItem = {
  id: EntityId;
  code: string;
  name: string;
  secondary: string | null;
  description: string | null;
  kind?: string | null;
  technicalPlatformId?: EntityId | null;
};

export type TechnicalAccessScopeLookupPage = {
  items: TechnicalAccessScopeLookupItem[];
  total: number;
  page: number;
  pageSize: number;
};

export interface ListTechnicalAccessRequest {
  kind: TechnicalAccessKind;
  page: number;
  pageSize: number;
  search?: string;
  businessApplicationId?: EntityId | null;
  connectorId?: EntityId | null;
  technicalAction?: string | null;
  technicalPlatformId?: EntityId | null;
  connectorType?: string | null;
  minimumCriticality?: string | null;
  matchDeclaredRoleScope?: boolean;
  selectedIds?: readonly EntityId[];
  receivingTechnicalRoleId?: EntityId | null;
}

export type ListTechnicalAccessCatalogRequest = Omit<ListTechnicalAccessRequest, 'kind'>;

export interface SearchTechnicalAccessScopesRequest {
  kind: TechnicalAccessScopeLookupKind;
  page: number;
  pageSize: number;
  search?: string;
  businessApplicationId?: EntityId | null;
}

export async function searchTechnicalAccessScopes({
  kind,
  page,
  pageSize,
  search,
  businessApplicationId,
}: SearchTechnicalAccessScopesRequest, signal?: AbortSignal): Promise<TechnicalAccessScopeLookupPage> {
  const params = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  });

  const normalizedSearch = search?.trim();
  if (normalizedSearch) params.set('search', normalizedSearch);
  if (businessApplicationId) {
    params.set('businessApplicationId', businessApplicationId);
  }

  const response = await api.raw<unknown>(
    `/api/enterpriselookups/${kind}?${params.toString()}`, { signal: signal }
  );
  const parsed = enterpriseLookupPageSchema.parse(response);

  return {
    items: parsed.items.map((item) => ({
      id: item.id,
      code: item.code,
      name: item.name,
      secondary: item.secondary ?? null,
      description: item.description ?? null,
      kind: item.kind ?? null,
      technicalPlatformId: item.technicalPlatformId ?? null,
    })),
    total: parsed.total,
    page: parsed.page,
    pageSize: parsed.pageSize,
  };
}

export async function listTechnicalAccessScopes(): Promise<
  TechnicalAccessScopeOption[]
> {
  const response = await api.raw<unknown>('/api/technicalaccesscatalog/scopes');
  const parsed = z.array(technicalAccessScopeOptionWireSchema).parse(response);
  return parsed.map(mapTechnicalAccessScopeOptionFromWire);
}


export async function listTechnicalAccessCatalog({
  kind,
  page,
  pageSize,
  search,
  businessApplicationId,
  connectorId,
  technicalAction,
  technicalPlatformId,
  connectorType,
  minimumCriticality,
  matchDeclaredRoleScope,
  selectedIds,
  receivingTechnicalRoleId,
}: ListTechnicalAccessRequest, signal?: AbortSignal): Promise<TechnicalAccessPage> {
  const params = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  });

  const normalizedSearch = search?.trim();
  if (normalizedSearch) params.set('search', normalizedSearch);
  if (businessApplicationId) {
    params.set('businessApplicationId', businessApplicationId);
  }
  if (connectorId) params.set('connectorId', connectorId);
  if (technicalPlatformId) params.set('technicalPlatformId', technicalPlatformId);
  if (connectorType?.trim()) params.set('connectorType', connectorType.trim());
  if (minimumCriticality?.trim()) params.set('minimumCriticality', minimumCriticality.trim());
  if (kind === 'technicalroles' && matchDeclaredRoleScope) params.set('matchDeclaredRoleScope', 'true');
  if (technicalAction?.trim()) params.set('technicalAction', technicalAction.trim());
  if (kind === 'technicalroles' && receivingTechnicalRoleId) {
    params.set('receivingTechnicalRoleId', receivingTechnicalRoleId);
  }

  const response = await api.raw<unknown>(
    `/api/technicalaccesscatalog/${kind}?${params.toString()}`,
    { ...selectedIds ? { method: 'POST', body: JSON.stringify(selectedIds) } : undefined, signal: signal },
  );
  const parsed = technicalAccessPageWireSchema.parse(response);

  return {
    items: parsed.items.map(mapTechnicalAccessItemFromWire),
    total: parsed.total,
    selectedTotal: parsed.selectedTotal,
    page: parsed.page,
    pageSize: parsed.pageSize,
  };
}

export function listTechnicalRolesCatalog(
  request: ListTechnicalAccessCatalogRequest, signal?: AbortSignal
): Promise<TechnicalAccessPage> {
  return listTechnicalAccessCatalog({ ...request, kind: 'technicalroles' }, signal);
}

export function listTechnicalPermissionsCatalog(
  request: ListTechnicalAccessCatalogRequest, signal?: AbortSignal
): Promise<TechnicalAccessPage> {
  return listTechnicalAccessCatalog({ ...request, kind: 'technicalpermissions' }, signal);
}

export function createTechnicalAccessPlaceholder(
  kind: TechnicalAccessKind,
  id: EntityId,
): TechnicalAccessItem {
  const isRole = kind === 'technicalroles';
  return {
    id,
    code: '',
    name: `${isRole ? 'Rol' : 'Permiso'} técnico`,
    description: '',
    status: 'Activo',
    criticality: '',
    kind: isRole ? 'Role' : 'Permission',
  };
}

export async function getTechnicalAccessCatalogItemsByIds(
  kind: TechnicalAccessKind,
  ids: EntityId[], signal?: AbortSignal
): Promise<TechnicalAccessItem[]> {
  const requestedIds = [...new Set(ids.filter(Boolean))];
  if (requestedIds.length === 0) return [];

  const response = await api.raw<unknown[]>(
    `/api/technicalaccesscatalog/${kind}/byids?ids=${encodeURIComponent(requestedIds.join(','))}`, { signal: signal }
  );
  const items = response.map(item => mapTechnicalAccessItemFromWire(
    technicalAccessCatalogItemWireSchema.parse(item),
  ));
  const itemsById = new Map(items.map(item => [item.id, item]));
  return requestedIds.map(id => itemsById.get(id) ?? createTechnicalAccessPlaceholder(kind, id));
}
