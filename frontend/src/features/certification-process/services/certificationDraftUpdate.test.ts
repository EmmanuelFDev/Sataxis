import { expect, it } from 'vitest';
import type { CertificationCampaignPayload } from '../certificationProcessModel';
import { buildCertificationDraftUpdate, hasCampaignDefinitionChanges } from './certificationDraftUpdate';

const original: CertificationCampaignPayload = {
  requestId: '11111111-1111-4111-8111-111111111111',
  scopeDefinition: {
    orientation: 'OrganizationalToTechnical',
    organizationalSelection: { all: true, dimensions: [] },
    technicalSelection: { all: true, dimensions: [] },
  },
  campaignName: 'Campaña de prueba',
  description: 'Original',
  executionMode: 'RunNow',
  remediationMode: 'None',
  rowVersion: 'versión-original',
};

it('al activar separa los cambios de agenda de la edición de la definición', () => {
  expect(hasCampaignDefinitionChanges(original, structuredClone(original))).toBe(false);
  const scheduled = { ...original, executionMode: 'ScheduleOnce' as const, startAt: '2031-11-26T12:30:00Z' };
  expect(hasCampaignDefinitionChanges(original, scheduled)).toBe(false);
  expect(hasCampaignDefinitionChanges(original, { ...scheduled, description: undefined })).toBe(true);
  expect(hasCampaignDefinitionChanges(original, { ...scheduled, campaignName: 'Otro nombre' })).toBe(true);
});

it('envía el Motivo fuera de changes y sólo los campos modificados', () => {
  const patch = buildCertificationDraftUpdate(original, { ...original, description: undefined }, 'Corrección del alcance');
  expect(patch).toEqual({
    rowVersion: 'versión-original',
    operationReason: 'Corrección del alcance',
    changes: { description: null },
  });
});

it('no genera PATCH si sólo se indicó Motivo sin editar el borrador', () => {
  expect(buildCertificationDraftUpdate(original, original, 'Sin cambios')).toBeNull();
});

it('no reenvía el alcance al reordenar selecciones equivalentes', () => {
  const before: CertificationCampaignPayload = {
    ...original,
    scopeDefinition: {
      ...original.scopeDefinition,
      organizationalSelection: { all: false, dimensions: [
        { type: 'Person', includedIds: ['persona-b', 'persona-a'], excludedIds: ['persona-d', 'persona-c'] },
      ] },
      technicalSelection: { all: false, dimensions: [
        { type: 'Connector', includedIds: ['conector-b', 'conector-a'], excludedIds: ['conector-d', 'conector-c'] },
      ] },
    },
  };
  const after = structuredClone(before);
  for (const selection of [after.scopeDefinition.organizationalSelection, after.scopeDefinition.technicalSelection]) {
    for (const dimension of selection.dimensions) {
      dimension.includedIds.reverse();
      dimension.excludedIds!.reverse();
    }
  }
  expect(buildCertificationDraftUpdate(before, after)).toBeNull();
  after.campaignName = 'Nombre nuevo';
  expect(buildCertificationDraftUpdate(before, after)?.changes).toEqual({ campaignName: 'Nombre nuevo' });
  expect(before.scopeDefinition.organizationalSelection.dimensions[0].includedIds).toEqual(['persona-b', 'persona-a']);
});

it('conserva el orden funcional de las dimensiones y los duplicados para su validación', () => {
  const before: CertificationCampaignPayload = {
    ...original,
    scopeDefinition: { ...original.scopeDefinition, organizationalSelection: { all: false, dimensions: [
      { type: 'Company', includedIds: ['empresa'], excludedIds: [] },
      { type: 'Person', includedIds: [], excludedIds: ['persona'] },
    ] } },
  };
  const reordered = structuredClone(before);
  reordered.scopeDefinition.organizationalSelection.dimensions.reverse();
  expect(buildCertificationDraftUpdate(before, reordered)?.changes.scopeDefinition?.organizationalSelection?.dimensions)
    .toEqual(reordered.scopeDefinition.organizationalSelection.dimensions);
  const duplicate = structuredClone(before);
  duplicate.scopeDefinition.organizationalSelection.dimensions[0].includedIds.push('empresa');
  expect(buildCertificationDraftUpdate(before, duplicate)?.changes.scopeDefinition?.organizationalSelection?.dimensions?.[0].includedIds)
    .toEqual(['empresa', 'empresa']);
});
