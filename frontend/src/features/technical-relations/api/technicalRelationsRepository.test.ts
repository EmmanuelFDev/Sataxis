import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import { listTechnicalRelations, type TechnicalRelationKind } from './technicalRelationsRepository';

const kinds: TechnicalRelationKind[] = [
  'platform-connections', 'platform-connectors', 'platform-applications', 'platform-accounts',
  'application-accounts', 'application-identities', 'connection-connectors', 'connection-applications',
  'connection-accounts', 'connector-applications', 'connector-roles', 'connector-permissions',
  'connector-accounts', 'role-included-in', 'role-labor-roles', 'role-agile-configurations',
  'role-identities-accounts', 'permission-labor-roles', 'permission-agile-configurations',
  'permission-identities-accounts',
];

afterEach(() => vi.restoreAllMocks());

it.each(kinds)('consulta %s con campos acotados y conserva la página y el filtro en servidor', async kind => {
  const post = vi.spyOn(api, 'post').mockResolvedValue({ records: [], paginationInfo: { page: 2, size: 100, recordCount: 1000 } });
  const result = await listTechnicalRelations('11111111-1111-4111-8111-111111111111' as EntityId, kind, 2, 100, 'Buscar');
  expect(result.page).toBe(2);
  expect(result.pageSize).toBe(100);
  expect(result.total).toBe(1000);
  expect(post).toHaveBeenCalledTimes(1);
  const request = post.mock.calls[0][1] as { fields: string[]; filter: unknown; pagination: unknown; expand?: string[] };
  expect(request.fields.length).toBeGreaterThan(0);
  expect(request.fields).not.toContain('*');
  expect(request.expand).toBeUndefined();
  expect(request.filter).toBeDefined();
  expect(request.pagination).toEqual({ page: 2, size: 100 });
});
