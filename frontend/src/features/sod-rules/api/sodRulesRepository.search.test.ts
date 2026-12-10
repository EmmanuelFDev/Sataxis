import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { listSoDRules } from './sodRulesRepository';

afterEach(() => vi.restoreAllMocks());

it('recupera por IDs públicos las filas completas usadas por la reconciliación', async () => {
  const ids = ['11111111-1111-4111-8111-111111111111'];
  const post = vi.spyOn(api, 'post').mockResolvedValue({ records: [], paginationInfo: { recordCount: 0 } });
  await listSoDRules({ ids, page: 1, pageSize: 1000, status: 'All', sortBy: 'name', sortDir: 'asc' });
  expect(post).toHaveBeenCalledExactlyOnceWith('/api/sodrules/search', expect.objectContaining({
    filter: { operator: 'AND', filters: [{ field: 'Id', operator: 'IN', value: ids }], groups: [] },
    fields: expect.arrayContaining(['*', 'BusinessApplication.Id', 'BusinessApplication.Name',
      'TechnicalPlatform.Name', 'FirstTechnicalRole.Name', 'FirstTechnicalPermission.Name',
      'SecondTechnicalRole.Name', 'SecondTechnicalPermission.Name']),
  }), { query: true, signal: undefined });
  expect(post.mock.calls[0][1]).not.toHaveProperty('expand');
});
