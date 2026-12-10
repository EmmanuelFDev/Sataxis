import type { PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';

export interface EnterpriseLookupItem {
  id: EntityId;
  code: string;
  name: string;
  secondary?: string;
  description?: string;
  status?: string;
  kind?: string;
  parentId?: EntityId | null;
  technicalPlatformId?: EntityId | null;
  businessApplicationId?: EntityId | null;
  personId?: EntityId | null;
}

export interface EnterpriseLookupItemWire {
  id: string;
  code: string;
  name: string;
  secondary?: string;
  description?: string;
  status?: string;
  kind?: string;
  parentId?: string | null;
  technicalPlatformId?: string | null;
  businessApplicationId?: string | null;
  personId?: string | null;
}

export function mapEnterpriseLookupItem(item: EnterpriseLookupItemWire): EnterpriseLookupItem {
  return {
    id: item.id,
    code: item.code,
    name: item.name,
    secondary: item.secondary,
    description: item.description,
    status: item.status,
    kind: item.kind,
    parentId: item.parentId ?? null,
    technicalPlatformId: item.technicalPlatformId ?? null,
    businessApplicationId: item.businessApplicationId ?? null,
    personId: item.personId ?? null,
  };
}

export function mapEnterpriseLookupPage(
  page: PagedResult<EnterpriseLookupItemWire>
): PagedResult<EnterpriseLookupItem> {
  return {
    ...page,
    items: page.items.map(mapEnterpriseLookupItem),
  };
}
