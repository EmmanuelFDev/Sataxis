import { buildPartialUpdate } from '@/shared/api/partialUpdate';


type Values = Record<string, unknown>;
const text = (value: unknown) => typeof value === 'string' ? value.trim() : '';
const optional = (value: unknown) => text(value) || null;
const rows = (value: unknown): Values[] => Array.isArray(value) ? value as Values[] : [];

/** Sólo campos editables del Permiso Técnico; ninguna propiedad calculada viaja de vuelta. */
export function projectTechnicalPermissionUpdate(value: Values) {
  const resource = value.resource as Values | null | undefined;
  return {
    code: text(value.code), name: text(value.name), businessApplicationId: value.businessApplicationId,
    connectorId: value.connectorId, description: text(value.description), criticality: text(value.criticality), status: text(value.status),
    technicalAccessResourceId: value.technicalAccessResourceId ?? null,
    resource: resource ? {
      code: text(resource.code), resourceType: text(resource.resourceType),
      externalReference: optional(resource.externalReference), externalReferenceType: optional(resource.externalReferenceType),
      externalScope: optional(resource.externalScope), resourcePath: optional(resource.resourcePath),
    } : null,
    action: text(value.action),
    accessRight: text(value.accessRight),
    accessMechanismId: optional(value.accessMechanismId),
    operations: rows(value.operations).map(item => ({
      operationType: text(item.operationType), executionMode: item.executionMode ?? null,
      commandTemplate: optional(item.commandTemplate), timeoutSeconds: item.timeoutSeconds ?? null,
      maxRetries: item.maxRetries ?? null, idempotencyMode: item.idempotencyMode ?? null, status: text(item.status),
    })).sort((a, b) => a.operationType.localeCompare(b.operationType)),
  };
}

export function buildTechnicalPermissionPatch(before: Values, after: Values, rowVersion: string | undefined, reason: string | null) {
  const patch = buildPartialUpdate(projectTechnicalPermissionUpdate(before), projectTechnicalPermissionUpdate(after), rowVersion);
  return patch ? { ...patch, operationReason: reason?.trim() || null } : null;
}
