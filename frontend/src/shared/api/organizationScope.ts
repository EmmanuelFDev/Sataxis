import type { EntityId } from '@/shared/entityId';

export interface OrganizationScope {
  type: 'company' | 'organizationUnit';
  id: EntityId;
  includeDescendants?: boolean;
}
