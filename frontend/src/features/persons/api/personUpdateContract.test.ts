// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { mapFormValuesToUpdateRequest, mapPersonToFormValues } from '../form/domain/personFormMappers';
import { updatePersonIdentity } from './peopleRepository';
import { personPartialUpdate } from './personUpdateContract';
import type { Person } from '../domain/types/personTypes';

const original = {
  id: '44444444-4444-4444-8444-444444444444', visibleName: 'Ana Prueba', fullName: 'Ana Prueba',
  employeeNumber: '100', firstName: 'Ana', lastName: 'Prueba', email: 'ana@example.test',
  documentNumber: null, employmentType: 'Employee', employmentStatus: 'Active', notes: 'Original',
  hireDate: '2019-07-21T15:59:36.3479317+00:00', terminationDate: null,
  companyId: '11111111-1111-4111-8111-111111111111', costCenterId: null,
  rowVersion: 'AQIDBAUGBwg=',
  primaryPosition: null, createdAt: '2026-11-03T20:00:00Z', createdBy: null,
  updatedAt: null, updatedBy: null, deletedAt: null, deletedBy: null, isDeleted: false,
  deletionPending: false, deletionTaskId: null, governedOperations: [], pendingOperations: [],
} satisfies Person;

afterEach(() => vi.restoreAllMocks());

describe('PATCH de Identidades', () => {
  it('envía sólo descripción y estado usando el formulario real, sin borrar campos que éste no edita', () => {
    const form = mapPersonToFormValues(original);
    form.notes = 'Descripción modificada'; form.employmentStatus = 'Inactive';
    const patch = personPartialUpdate(original, mapFormValuesToUpdateRequest(form));
    expect(patch).toEqual({ rowVersion: original.rowVersion,
      changes: { notes: 'Descripción modificada', employmentStatus: 'Inactive' } });
    expect(original.hireDate).toBe('2019-07-21T15:59:36.3479317+00:00');
    expect(original.companyId).toBe('11111111-1111-4111-8111-111111111111');
  });

  it('no genera un cambio al abrir y guardar el formulario sin editarlo', () => {
    expect(personPartialUpdate(original, mapFormValuesToUpdateRequest(mapPersonToFormValues(original)))).toBeNull();
  });

  it('conserva las omisiones incluso cuando todos los campos editables son omitidos', () => {
    expect(personPartialUpdate(original, {})).toBeNull();
  });

  it('envía la baja cuando la lectura omite las relaciones sin identificador', () => {
    const { companyId, costCenterId, ...baseline } = original;
    const form = mapPersonToFormValues(baseline);
    form.employmentStatus = 'Terminated';
    form.terminationDate = '2026-11-10T03:00:00.000Z';

    expect(personPartialUpdate(baseline, mapFormValuesToUpdateRequest(form))).toEqual({
      rowVersion: original.rowVersion,
      changes: { employmentStatus: 'Terminated', terminationDate: form.terminationDate },
    });
  });

  it('permite borrar los valores cuando se envía null explícitamente', () => {
    expect(personPartialUpdate(original, { hireDate: null, companyId: null, notes: null }))
      .toEqual({ rowVersion: original.rowVersion, changes: { hireDate: null, companyId: null, notes: null } });
  });

  it('rechaza undefined explícito y conserva la versión original de concurrencia', () => {
    expect(() => personPartialUpdate(original, { hireDate: undefined })).toThrow('valor indefinido');
    expect(() => personPartialUpdate({ ...original, rowVersion: '' }, { notes: 'Otra' })).toThrow('versión original');
  });

  it('no reenvía nombres calculados o datos de presentación del formulario', () => {
    const edited = { notes: 'Otra', displayName: 'Nombre visible', source: 'Manual SATAxis' };
    expect(personPartialUpdate(original, edited)?.changes).toEqual({ notes: 'Otra' });
  });

  it('el repositorio envía el mismo PATCH seguro al endpoint de Identidades', async () => {
    const receipt = { applied: false, entityType: 'person', entityId: original.id,
      taskId: '33333333-3333-4333-8333-333333333333' };
    const raw = vi.spyOn(api, 'raw').mockResolvedValue(receipt);
    const form = mapPersonToFormValues(original);
    form.notes = 'Descripción modificada'; form.employmentStatus = 'Inactive';
    await updatePersonIdentity('44444444-4444-4444-8444-444444444444', original, mapFormValuesToUpdateRequest(form));
    expect(raw).toHaveBeenCalledExactlyOnceWith('/api/persons/44444444-4444-4444-8444-444444444444', {
      method: 'PATCH', body: JSON.stringify({ rowVersion: original.rowVersion,
        changes: { employmentStatus: 'Inactive', notes: 'Descripción modificada' } }),
    });
  });

  it('no llama a la API para un formulario que conserva sus valores originales', async () => {
    const raw = vi.spyOn(api, 'raw');
    await updatePersonIdentity(original.id, original, mapFormValuesToUpdateRequest(mapPersonToFormValues(original)));
    expect(raw).not.toHaveBeenCalled();
  });
});
