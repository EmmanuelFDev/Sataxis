import { buildPartialUpdate } from '@/shared/api/partialUpdate';


type Values = Record<string, unknown>;
const text = (value: unknown) => typeof value === 'string' ? value.trim() : '';
const optional = (value: unknown) => text(value) || null;
const rows = (value: unknown): Values[] => Array.isArray(value) ? value as Values[] : [];
const ids = (value: unknown): string[] => Array.isArray(value) ? value.map(String).sort() : [];

/** Sólo campos editables del Rol Técnico; ninguna propiedad calculada viaja de vuelta. */
export function projectTechnicalRoleUpdate(value: Values) {
  const resource = value.resource as Values | null | undefined;
  const suppliedOperations = rows(value.operations);
  const operations: Values[] = value.materializationMode === 'PlatformEntitlement'
    ? [...suppliedOperations, ...['Query', 'Grant', 'Revoke', 'Verify', 'Rollback']
      .filter(operationType => !suppliedOperations.some(item => item.operationType === operationType))
      .map(operationType => ({ operationType, configurationSource: 'Inherited', status: 'Active' }))]
    : [];
  return {
    code: text(value.code), name: text(value.name), businessApplicationId: value.materializationMode === 'PlatformEntitlement' ? value.businessApplicationId : null,
    connectorId: value.materializationMode === 'PlatformEntitlement' ? value.connectorId : null, description: text(value.description), criticality: text(value.criticality), status: text(value.status),
    action: value.materializationMode === 'PlatformEntitlement' ? text(value.action) : '',
    accessRight: value.materializationMode === 'PlatformEntitlement' && value.action === 'SqlObjectGrant' ? text(value.accessRight) : '',
    accessMechanismId: value.materializationMode === 'PlatformEntitlement' ? optional(value.accessMechanismId) : null,
    technicalAccessResourceId: value.materializationMode === 'PlatformEntitlement' ? value.technicalAccessResourceId ?? null : null,
    resource: value.materializationMode === 'PlatformEntitlement' && resource ? {
      code: text(resource.code), resourceType: text(resource.resourceType),
      externalReference: optional(resource.externalReference), externalReferenceType: optional(resource.externalReferenceType),
      externalScope: optional(resource.externalScope), resourcePath: optional(resource.resourcePath),
    } : null,
    materializationMode: text(value.materializationMode) || 'LogicalContainer',
    defaultTargetScope: value.materializationMode === 'PlatformEntitlement' ? text(value.defaultTargetScope) : 'ContentsOnly',
    technicalPermissionIds: value.technicalPermissionIds === undefined ? ids(rows(value.technicalPermissions).map(item => item.id)) : ids(value.technicalPermissionIds),
    roleRelations: rows(value.roleRelations).map(item => ({ contributingTechnicalRoleId: String(item.contributingTechnicalRoleId) }))
      .sort((a, b) => a.contributingTechnicalRoleId.localeCompare(b.contributingTechnicalRoleId)),
    operations: operations.map(item => ({
      operationType: text(item.operationType), configurationSource: text(item.configurationSource), executionMode: item.executionMode ?? null,
      targetScope: item.targetScope ?? null, commandTemplate: optional(item.commandTemplate), timeoutSeconds: item.timeoutSeconds ?? null,
      maxRetries: item.maxRetries ?? null, idempotencyMode: item.idempotencyMode ?? null, status: text(item.status),
    })).sort((a, b) => a.operationType.localeCompare(b.operationType)),
  };
}

export function buildTechnicalRolePatch(before: Values, after: Values, rowVersion: string | undefined, reason: string | null) {
  const patch = buildPartialUpdate(projectTechnicalRoleUpdate(before), projectTechnicalRoleUpdate(after), rowVersion);
  return patch ? { ...patch, operationReason: reason?.trim() || null } : null;
}
