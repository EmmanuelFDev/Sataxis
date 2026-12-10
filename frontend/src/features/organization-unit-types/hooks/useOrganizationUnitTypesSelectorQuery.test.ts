import { expect, it, vi } from 'vitest';
import { fetchAllOrgUnitTypesSelectorItems } from './useOrganizationUnitTypesSelectorQuery';
import { listOrgUnitTypes } from '../api/organizationUnitTypesRepository';

vi.mock('../api/organizationUnitTypesRepository', () => ({ listOrgUnitTypes: vi.fn() }));

it('selecciona todos los Tipos por páginas, conservando búsqueda y nombres', async () => {
  vi.mocked(listOrgUnitTypes).mockImplementation(async (page = 1) => ({
    items: Array.from({ length: page === 1 ? 200 : 37 }, (_, i) => ({
      id: String((page - 1) * 200 + i + 1), name: `Tipo ${i}`, code: 'T', description: '', companyId: null, rowVersion: 'AQ==', status: 'Active' as const,
    })), page, pageSize: 200, total: 237,
  }));
  expect(await fetchAllOrgUnitTypesSelectorItems('Tipo')).toHaveLength(237);
  expect(listOrgUnitTypes).toHaveBeenLastCalledWith(2, 200, 'Tipo', undefined);
});
