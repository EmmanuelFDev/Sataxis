import { z } from 'zod';
import { api } from '@/services/api';
import { entityOperationMetadataSchema, governedEntityStateSchema } from '@/shared/governed-operations/governedEntityState';
import type { Connector, TechnicalConnection } from '../connectorTypes';

// La proyección pública omite los IDs nulos; normalizar sólo esas referencias.
const itemSchema = z.object({
  id: z.string().uuid(), rowVersion: z.string(), code: z.string(), name: z.string(),
  type: z.string(), description: z.string(), status: z.string(),
  technicalPlatformId: z.string().uuid().nullable().default(null), technicalPlatformCode: z.string(), technicalPlatformName: z.string(),
  technicalConnectionId: z.string().uuid().nullable().default(null), technicalConnectionCode: z.string(), technicalConnectionName: z.string(),
  connectorCount: z.number().nullable(), environment: z.enum(['QA', 'Production']),
  creationPending: z.boolean(), createdAt: z.string(), updatedAt: z.string().nullable(),
  usedForAuthentication: z.boolean(), authenticationEnabled: z.boolean(),
  deletionPending: z.boolean(), deletionTaskId: z.string().uuid().nullable().default(null),
}).merge(entityOperationMetadataSchema);

const pageSchema = z.object({ items: z.array(itemSchema), total: z.number(), page: z.number(), pageSize: z.number(), totalCount: z.number() });
export type TechnicalCatalogTableItem = z.infer<typeof itemSchema>;
export type TechnicalCatalogTablePage = z.infer<typeof pageSchema>;
export type TechnicalCatalogResource = 'connectors' | 'technicalconnections';

// Adaptación explícita al editor existente. La tabla no contiene configuración ni comandos.
export function toConnectorCatalogItem(item: TechnicalCatalogTableItem): Connector & TechnicalConnection {
  return { ...item, technicalPlatformId: item.technicalPlatformId ?? undefined,
    technicalConnectionId: item.technicalConnectionId ?? undefined,
    connectorCount: item.connectorCount ?? undefined };
}
export interface TechnicalCatalogTableParameters {
  page: number;
  pageSize: number;
  search: string;
  status: 'All' | 'Active' | 'Inactive';
  sortBy: string;
  sortDir: 'asc' | 'desc';
  technicalPlatformId?: string;
  technicalConnectionId?: string;
}

export async function listTechnicalCatalogTable(resource: TechnicalCatalogResource, parameters: TechnicalCatalogTableParameters, signal?: AbortSignal): Promise<TechnicalCatalogTablePage> {
  const query = new URLSearchParams({ page: String(parameters.page), pageSize: String(parameters.pageSize),
    search: parameters.search.trim(), status: parameters.status === 'All' ? 'all' : parameters.status,
    sortBy: parameters.sortBy, sortDir: parameters.sortDir });
  if (parameters.technicalPlatformId) query.set('technicalPlatformId', parameters.technicalPlatformId);
  if (parameters.technicalConnectionId) query.set('technicalConnectionId', parameters.technicalConnectionId);
  return pageSchema.parse(await api.raw<unknown>(`/api/${resource}/table?${query}`, { signal: signal }));
}

export async function readTechnicalCatalogStates(resource: TechnicalCatalogResource, ids: readonly string[], signal?: AbortSignal) {
  if (!ids.length) return [];
  return z.array(governedEntityStateSchema).parse(await api.post<unknown>(`/api/${resource}/states`, ids, { signal: signal, query: true }));
}
