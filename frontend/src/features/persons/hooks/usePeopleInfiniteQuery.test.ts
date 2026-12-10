import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fetchAllPeopleSelectorItems } from './usePeopleInfiniteQuery';
import { listPeople, searchPeopleWithDynamicFilters } from '../api/peopleRepository';
import type { Person } from '../domain/types/personTypes';

vi.mock('../api/peopleRepository', () => ({ listPeople: vi.fn(), searchPeopleWithDynamicFilters: vi.fn() }));

const person = (id: number): Person => ({
  id: String(id), employeeNumber: String(id), firstName: 'Ana', lastName: String(id), visibleName: `Ana ${id}`,
  fullName: `Ana ${id}`, email: `${id}@example.test`, documentNumber: null, employmentType: '', employmentStatus: 'Activo',
  hireDate: null, terminationDate: null, companyId: null, costCenterId: null, notes: '', primaryPosition: null,
  createdAt: '2026-11-28T00:00:00Z', createdBy: null, updatedAt: null, updatedBy: null, deletedAt: null, deletedBy: null,
  isDeleted: false, deletionPending: false, deletionTaskId: null, governedOperations: [], pendingOperations: [], rowVersion: 'AQ==',
});

beforeEach(() => vi.resetAllMocks());

describe('seleccionar todas las Personas', () => {
  it('recorre más de mil resultados y conserva búsqueda, claves y Nombre visible', async () => {
    vi.mocked(listPeople).mockImplementation(async page => ({
      items: Array.from({ length: Math.min(200, 1207 - (page - 1) * 200) }, (_, i) => person((page - 1) * 200 + i + 1)),
      page, pageSize: 200, total: 1207,
    }));
    const options = await fetchAllPeopleSelectorItems('Ana');
    expect(options).toHaveLength(1207);
    expect(options.at(-1)?.name).toBe('Ana 1207');
    expect(listPeople).toHaveBeenLastCalledWith(7, 200, 'Ana', undefined, undefined, undefined, undefined, undefined, undefined);
  });

  it('mantiene los filtros dinámicos en cada página sin usar el catálogo general', async () => {
    const filters = [{ field: 'EmploymentStatus', operator: 'EQUAL', value: 'Activo' }] as const;
    vi.mocked(searchPeopleWithDynamicFilters).mockImplementation(async page => ({
      items: Array.from({ length: page === 1 ? 200 : 37 }, (_, i) => person((page - 1) * 200 + i + 1)),
      page, pageSize: 200, total: 237,
    }));
    expect(await fetchAllPeopleSelectorItems('Ana', filters)).toHaveLength(237);
    expect(searchPeopleWithDynamicFilters).toHaveBeenLastCalledWith(2, 200, 'Ana', filters, undefined);
    expect(listPeople).not.toHaveBeenCalled();
  });
});
