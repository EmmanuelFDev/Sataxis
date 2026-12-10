import type { EnterpriseLookupItem } from "../catalog/EnterpriseLookupPicker";
import { api } from "../../services/api";
import type { TechnicalAccessResourceDefinition, TechnicalPermissionDraft, TechnicalPermissionOperationModel, TechnicalRoleDraft, TechnicalRoleOperationModel } from "./functionalAccessTypes";
import { defaultTechnicalAccessResourceType } from "../../shared/constants/technicalAccessResourceTypes";
import { EntityId } from "@/shared/entityId";

export const FUNCTIONAL_ACCESS_PAGE_SIZE = 30;

const operation = (
  operationType: TechnicalPermissionOperationModel['operationType'],
  commandTemplate = '',
): TechnicalPermissionOperationModel => ({
  operationType,
  executionMode: 'InheritConnector',
  commandTemplate: commandTemplate || null,
  timeoutSeconds: null,
  maxRetries: null,
  idempotencyMode: null,
  status: 'Active',
});

export const emptyOperations = (): TechnicalPermissionOperationModel[] => [
  operation('Query'),
  operation('Grant'),
  operation('Revoke'),
  operation('Verify'),
  operation('Rollback'),
];

const roleOperation = (
  operationType: TechnicalRoleOperationModel['operationType'],
): TechnicalRoleOperationModel => ({
  operationType,
  configurationSource: 'Inherited',
  executionMode: null,
  targetScope: null,
  commandTemplate: null,
  timeoutSeconds: null,
  maxRetries: null,
  idempotencyMode: null,
  status: 'Active',
});

export const technicalRoleOperationTypes: TechnicalRoleOperationModel['operationType'][] = [
  'Query',
  'Grant',
  'Revoke',
  'Verify',
  'Rollback',
];

export const emptyRoleOperations = (): TechnicalRoleOperationModel[] => technicalRoleOperationTypes.map(operationType => roleOperation(operationType));

export const emptyTechnicalAccessResource = (): TechnicalAccessResourceDefinition => ({
  shared: true,
  code: '',
  resourceType: 'PlatformRole',
  externalReference: '',
  externalReferenceType: '',
  externalScope: '',
  resourcePath: '',
  resolvedExternalReference: '',
  resolvedExternalReferenceType: '',
  resolvedResourcePath: '',
});

export const emptyRole = (): TechnicalRoleDraft => ({
  action: '', accessRight: '', allowedActions: [],
  code: '', name: '', technicalPlatformId: null,
  businessApplicationId: null, connectorId: null, description: '',
  materializationMode: 'LogicalContainer', defaultTargetScope: 'ContentsOnly',
  technicalAccessResourceId: null, resource: emptyTechnicalAccessResource(),
  criticality: 'Medium', status: 'Active', operations: [], roleRelations: [],
  reason: '',
});

export const emptyPermission = (): TechnicalPermissionDraft => ({
  code: '', name: '', businessApplicationId: null, connectorId: null,
  technicalAccessResourceId: null,
  resource: { ...emptyTechnicalAccessResource(), resourceType: defaultTechnicalAccessResourceType() },
  action: '', description: '', criticality: 'Medium',
  status: 'Active',
  reason: '', operations: emptyOperations(), allowedActions: [],
});

export function translateFunctionalAccess(value: string) {
  return ({ Active: 'Activo', Inactive: 'Inactivo', Pending: 'Alta sin aplicar', Draft: 'Borrador', Archived: 'Archivado', Low: 'Baja', Medium: 'Media', High: 'Alta', Critical: 'Crítica' } as Record<string, string>)[value] ?? value;
}

export async function lookupFunctionalAccessByIds(kind: string, ids: EntityId[], signal?: AbortSignal): Promise<EnterpriseLookupItem[]> {
  const requestedIds = [...new Set(ids.filter(Boolean))];
  if (requestedIds.length === 0) return [];
  const items = await api.raw<EnterpriseLookupItem[]>(`/api/enterpriselookups/${kind}/byids`, { method: 'POST', body: JSON.stringify(requestedIds), query: true, signal });
  const byId = new Map(items.map(item => [item.id, item]));
  return requestedIds.flatMap(id => {
    const item = byId.get(id);
    return item ? [item] : [];
  });
}

export async function lookupFunctionalAccess(kind: string, id?: EntityId | null, signal?: AbortSignal): Promise<EnterpriseLookupItem[]> {
  return id ? lookupFunctionalAccessByIds(kind, [id], signal) : [];
}
