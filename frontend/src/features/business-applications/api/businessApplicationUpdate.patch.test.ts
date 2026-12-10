import { expect, it } from 'vitest';
import { buildApplicationPatch, sameApplicationEditable } from './businessApplicationUpdate';

const original = {
  id: 'application-1', rowVersion: 'version', code: 'APP', name: 'Aplicación',
  description: 'Original', criticality: 'Medium', status: 'Active',
  certificationFrequency: 'OnDemand', functionalOwnerPersonId: null,
  technicalOwnerPersonId: null, businessProcessIds: ['process-b', 'process-a'],
};

it('no trata el orden de procesos como un cambio ni como una versión distinta', () => {
  const reordered = { ...original, businessProcessIds: ['process-a', 'process-b'] };
  expect(buildApplicationPatch(original, { businessProcessIds: reordered.businessProcessIds })).toBeNull();
  expect(sameApplicationEditable(original, reordered)).toBe(true);
});

it('sólo envía la descripción editada y conserva duplicados inválidos para validación', () => {
  expect(buildApplicationPatch(original, { description: 'Nueva' })?.changes).toEqual({ description: 'Nueva' });
  expect(buildApplicationPatch(original, { businessProcessIds: ['process-a', 'process-a'] })?.changes)
    .toEqual({ businessProcessIds: ['process-a', 'process-a'] });
});
