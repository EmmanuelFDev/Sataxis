import { describe, expect, it, vi } from 'vitest';
import { fetchAllOrgUnitsSelectorItems } from './useOrgUnitsSelectorQuery';
import { listChildOrgUnits, listOrgUnits, listOrgUnitsByType } from '../api/organizationUnitsRepository';
import { organizationUnitDtoSchema } from '../api/organizationUnitSchemas';

vi.mock('../api/organizationUnitsRepository', () => ({
  listOrgUnits: vi.fn(), listOrgUnitsByType: vi.fn(), listChildOrgUnits: vi.fn(),
}));

const unit = (index: number) => organizationUnitDtoSchema.parse({
  id: `00000000-0000-4000-8000-${String(index).padStart(12,'0')}`, code: `U${index}`, name: `Unidad ${index}`,
  organizationUnitTypeId: '00000000-0000-4000-8000-000000000999', typeCode: 'T', typeName: 'Tipo',
  status: 'Active', description: '', createdAt: '2026-11-28T00:00:00Z', isDeleted: false, deletionPending: false, rowVersion: 'AQ==',
});

describe('selección completa de Unidades Organizativas', () => {
  it('recorre todas las páginas sin truncar en doscientas filas', async () => {
    vi.mocked(listOrgUnits).mockImplementation(async page => ({
      items: Array.from({ length:page === 1 ? 200 : 37 },(_,i) => unit((page! - 1) * 200 + i + 1)),
      total:237, page:page!, pageSize:200,
    }));
    const items = await fetchAllOrgUnitsSelectorItems('buscar');
    expect(items).toHaveLength(237); expect(new Set(items.map(item => item.id)).size).toBe(237);
    expect(listOrgUnits).toHaveBeenLastCalledWith(2,200,'buscar',undefined);
  });
  it('conserva el alcance de Tipo y de padre al seleccionar todos', async () => {
    const stop = new Error('Detención de la consulta simulada');
    vi.mocked(listOrgUnitsByType).mockRejectedValueOnce(stop);
    vi.mocked(listChildOrgUnits).mockRejectedValueOnce(stop);
    const type = { id:unit(1).organizationUnitTypeId, name:'Tipo' };
    await expect(fetchAllOrgUnitsSelectorItems('buscar',type)).rejects.toBe(stop);
    expect(listOrgUnitsByType).toHaveBeenLastCalledWith(type.id,type.name,1,200,'buscar',undefined);
    await expect(fetchAllOrgUnitsSelectorItems('buscar',undefined,unit(2).id)).rejects.toBe(stop);
    expect(listChildOrgUnits).toHaveBeenLastCalledWith(unit(2).id,1,200,'buscar',undefined);
  });
  it('rechaza una selección parcial si el conjunto cambia entre páginas', async () => {
    vi.mocked(listOrgUnits).mockImplementation(async page => ({ items:[unit(page!)],total:page === 1 ? 3 : 4,page:page!,pageSize:1 }));
    await expect(fetchAllOrgUnitsSelectorItems()).rejects.toThrow('El catálogo cambió');
  });
});
