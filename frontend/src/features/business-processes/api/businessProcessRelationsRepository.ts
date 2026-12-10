import { z } from 'zod';
import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';
import { listTribes } from '@/features/agile-governance/structures/tribes/api/tribesRepository';

const entityIdSchema = z.string().uuid();
const relatedApplicationSchema = z.object({
  id: entityIdSchema,
  code: z.string().default(''),
  name: z.string().default(''),
  criticality: z.string().default(''),
  status: z.string().default(''),
});
export type BusinessProcessRelationKind = 'applications' | 'tribes';

export interface BusinessProcessRelatedItem {
  id: EntityId;
  kind: 'application' | 'tribe';
  name: string;
  secondaryText: string;
  status: string;
}

export async function listBusinessProcessRelations(
  businessProcessId: EntityId,
  kind: BusinessProcessRelationKind,
  page: number,
  pageSize: number,
  search: string,
  validityBucket?: TemporalRelationBucket, signal?: AbortSignal
): Promise<PagedResult<BusinessProcessRelatedItem>> {
  const cleanSearch = search.trim();
  if (kind === 'applications') {
    const response = await api.list<unknown>(
      'applications',
      page,
      pageSize,
      cleanSearch || undefined,
      {
        sortBy: 'name',
        sortDir: 'asc',
        filters: { businessProcessId: String(businessProcessId) },
      }, signal
    );
    return {
      items: response.items.map((raw) => {
        const application = relatedApplicationSchema.parse(raw);
        return {
          id: application.id,
          kind: 'application' as const,
          name: application.name || 'Aplicación sin nombre',
          secondaryText: application.code,
          status: application.status,
        };
      }),
      total: response.total,
      page: response.page,
      pageSize: response.pageSize,
    };
  }

  const response = await listTribes({
    page,
    pageSize,
    search: cleanSearch,
    businessProcessId,
    validityBucket,
    sortBy: 'name',
    sortDir: 'asc',
  }, signal);
  return {
    items: response.items.map((tribe) => ({
      id: tribe.id,
      kind: 'tribe' as const,
      name: tribe.name || 'Tribe sin nombre',
      secondaryText: [
        tribe.code,
        tribe.ownerName ? `Responsable: ${tribe.ownerName}` : null,
      ].filter(Boolean).join(' · '),
      status: tribe.status,
    })),
    total: response.total,
    page: response.page,
    pageSize: response.pageSize,
  };
}
