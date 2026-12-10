import { api } from '@/services/api';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { AnyRecord } from '@/utils/display';
import { businessProcessIdsOf, valueOf } from '../domain/businessApplicationModel';

export function applicationEditable(application: AnyRecord) {
  return {
    code: valueOf(application, 'code'), name: valueOf(application, 'name'),
    description: valueOf(application, 'description'), criticality: valueOf(application, 'criticality'),
    status: valueOf(application, 'status'), certificationFrequency: valueOf(application, 'certificationFrequency'),
    functionalOwnerPersonId: valueOf(application, 'functionalOwnerPersonId') || null,
    technicalOwnerPersonId: valueOf(application, 'technicalOwnerPersonId') || null,
    businessProcessIds: businessProcessIdsOf(application),
  };
}

export async function updateApplication(original: AnyRecord, fields: Partial<ReturnType<typeof applicationEditable>>, operationReason: string | null = null) {
  const patch = buildApplicationPatch(original, fields);
  if (!patch) return original;
  return api.raw<AnyRecord>(`/api/applications/${original.id}`, { method: 'PATCH',
    body: JSON.stringify({ ...patch, operationReason }) });
}

export function buildApplicationPatch(original: AnyRecord, fields: Partial<ReturnType<typeof applicationEditable>>) {
  const before = applicationEditable(original);
  return buildPartialUpdate(normalizeApplicationCollections(before),
    normalizeApplicationCollections({ ...before, ...fields }), valueOf(original, 'rowVersion'));
}

export function sameApplicationEditable(left: AnyRecord, right: AnyRecord) {
  return JSON.stringify(normalizeApplicationCollections(applicationEditable(left)))
    === JSON.stringify(normalizeApplicationCollections(applicationEditable(right)));
}

function normalizeApplicationCollections(fields: ReturnType<typeof applicationEditable>) {
  // No quitar duplicados: un valor inválido debe llegar a la validación, no convertirse en un no-op.
  return {
    ...fields,
    businessProcessIds: Array.isArray(fields.businessProcessIds) ? [...fields.businessProcessIds].sort() : fields.businessProcessIds,
  };
}
