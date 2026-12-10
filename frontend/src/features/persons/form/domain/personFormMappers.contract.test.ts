import { expect, it } from 'vitest';
import { EMPTY_PERSON_FORM, mapFormValuesToCreateRequest, mapFormValuesToUpdateRequest, mapPersonToFormValues } from './personFormMappers';

it.each([['', null], ['   ', null], ['  Observación humana  ', 'Observación humana']])('las notas opcionales se conservan en alta y edición: %s', (notes, expected) => {
  const draft = { ...EMPTY_PERSON_FORM, notes: notes ?? '' };
  expect(mapFormValuesToCreateRequest(draft).person.notes).toBe(expected);
  expect(mapFormValuesToUpdateRequest(draft).notes).toBe(expected);
  expect(mapPersonToFormValues({ notes: expected ?? undefined }).notes).toBe(expected ?? '');
});

it('el alta integral conserva sus relaciones y deriva Empresa desde el puesto, sin crear Cuentas implícitas', () => {
  const assignment = { clientId: 'draft-1', organizationUnitId: '22222222-2222-4222-8222-222222222222',
    positionId: '33333333-3333-4333-8333-333333333333', organizationUnitPositionId: '11111111-1111-4111-8111-111111111111', isPrimary: true,
    validFrom: '2026-11-10T00:00:00Z', validTo: null };
  const request = mapFormValuesToCreateRequest({ ...EMPTY_PERSON_FORM, organizationalAssignments: [assignment],
    operationReason: '  Alta humana  ' });
  expect(request.person.companyId).toBeNull();
  expect(request.organizationalAssignments).toEqual([{ organizationUnitPositionId: assignment.organizationUnitPositionId,
    isPrimary: true, validFrom: assignment.validFrom, validTo: null }]);
  expect(request.operationReason).toBe('Alta humana');
  expect(request.person).not.toHaveProperty('operationReason');
  expect(request).not.toHaveProperty('accountRequests');
  expect(request).not.toHaveProperty('accessDrafts');
});
