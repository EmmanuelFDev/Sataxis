import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { CertificationCampaignPayload } from '../certificationProcessModel';

/** Contrato editable del borrador; no incluye alta, ejecución ni metadatos de lectura. */
export function projectCertificationDraftUpdate(value: CertificationCampaignPayload) {
  const scope = value.scopeDefinition;
  // Los IDs son selecciones sin orden; el orden entre dimensiones sí tiene efecto funcional.
  return {
    scopeDefinition: {
      ...scope,
      organizationalSelection: { ...scope.organizationalSelection, dimensions: scope.organizationalSelection.dimensions.map(dimension => ({
        ...dimension, includedIds: [...dimension.includedIds].sort(),
        ...(dimension.excludedIds === undefined ? {} : { excludedIds: [...dimension.excludedIds].sort() }),
      })) },
      technicalSelection: { ...scope.technicalSelection, dimensions: scope.technicalSelection.dimensions.map(dimension => ({
        ...dimension, includedIds: [...dimension.includedIds].sort(),
        ...(dimension.excludedIds === undefined ? {} : { excludedIds: [...dimension.excludedIds].sort() }),
      })) },
    },
    campaignName: value.campaignName.trim(),
    description: value.description?.trim() || null,
    ownerPersonId: value.ownerPersonId ?? null,
    executionMode: value.executionMode,
    startAt: value.startAt ?? null,
    recurrenceFrequency: value.recurrenceFrequency ?? null,
    recurrenceWeekDay: value.recurrenceWeekDay ?? null,
    recurrenceDayMode: value.recurrenceDayMode ?? null,
    recurrenceDayOfMonth: value.recurrenceDayOfMonth ?? null,
    recurrenceWeekOrdinal: value.recurrenceWeekOrdinal ?? null,
    recurrenceMonthInterval: value.recurrenceMonthInterval ?? null,
    recurrenceMonth: value.recurrenceMonth ?? null,
    recurrenceStartLocal: value.recurrenceStartLocal ?? null,
    recurrenceEndLocalDate: value.recurrenceEndLocalDate ?? null,
    recurrenceMaxOccurrences: value.recurrenceMaxOccurrences ?? null,
  };
}

// Al activar, la fecha y la recurrencia pertenecen a la agenda. Sólo editar la definición exige guardar antes.
export function hasCampaignDefinitionChanges(original: CertificationCampaignPayload, edited: CertificationCampaignPayload) {
  const changes = buildCertificationDraftUpdate(original, edited)?.changes;
  return !!changes && ['campaignName', 'description', 'ownerPersonId', 'scopeDefinition']
    .some(field => Object.hasOwn(changes, field));
}

export function buildCertificationDraftUpdate(original: CertificationCampaignPayload, edited: CertificationCampaignPayload, operationReason?: string) {
  return buildPartialUpdate(projectCertificationDraftUpdate(original), projectCertificationDraftUpdate(edited), original.rowVersion, operationReason);
}
