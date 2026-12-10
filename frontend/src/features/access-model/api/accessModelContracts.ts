import type { EntityId } from "../../../shared/entityId";

export interface AccessModelTechnicalPlatformDto {
  id: EntityId;
  code: string;
  name: string;
}

export interface AccessModelApplicationDto {
  id: EntityId;
  code: string;
  name: string;
}

export interface TechnicalRoleCatalogItemDto {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  status: string;
  criticality: string;
  technicalPlatformPublicId: EntityId | null;
  technicalPlatformName: string | null;
  businessApplicationPublicId: EntityId | null;
  applicationName: string | null;
  connectorPublicId: EntityId | null;
  connectorName: string | null;
  kind: string;
}

export interface TechnicalPermissionCatalogItemDto {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  status: string;
  criticality: string;
  technicalPlatformPublicId: EntityId | null;
  technicalPlatformName: string | null;
  businessApplicationPublicId: EntityId | null;
  applicationName: string | null;
  connectorPublicId: EntityId | null;
  connectorName: string | null;
  kind: string;
}

export interface TechnicalAccessResourceDto {
  id: EntityId | null;
  code: string;
  name: string;
  resourceType: string;
  externalReference: string | null;
  externalReferenceType: string | null;
  externalScope: string | null;
  resourcePath: string | null;
  description: string | null;
  reused: boolean;
  resolvedExternalReference: string | null;
  resolvedExternalReferenceType: string | null;
  resolvedResourcePath: string | null;
}

export interface TechnicalRoleRelationDto {
  contributingTechnicalRoleId: EntityId;
  role: TechnicalRoleCatalogItemDto | null;
}

export interface TechnicalRoleOperationDto {
  operationType: string;
  configurationSource: string;
  executionMode: string | null;
  targetScope: string | null;
  commandTemplate: string | null;
  timeoutSeconds: number | null;
  maxRetries: number | null;
  idempotencyMode: string | null;
  status: string;
  effectiveExecutionMode: string | null;
  effectiveTargetScope: string | null;
  effectiveCommandTemplate: string | null;
  effectiveTimeoutSeconds: number | null;
  effectiveMaxRetries: number | null;
  effectiveIdempotencyMode: string | null;
  effectiveSource: string | null;
  supportsCommandTemplate: boolean;
  executorKind: string | null;
}

export interface TechnicalPermissionOperationDto {
  operationType: string;
  executionMode: string;
  commandTemplate: string | null;
  timeoutSeconds: number | null;
  maxRetries: number | null;
  idempotencyMode: string | null;
  status: string;
  effectiveExecutionMode: string | null;
  effectiveCommandTemplate: string | null;
  effectiveTimeoutSeconds: number | null;
  effectiveMaxRetries: number | null;
  effectiveIdempotencyMode: string | null;
  effectiveSource: string | null;
  supportsCommandTemplate: boolean;
  executorKind: string | null;
}

export interface AccessModelRoleDto {
  id: EntityId;
  code: string;
  name: string;
  technicalPlatformId: EntityId;
  businessApplicationId: EntityId;
  connectorId: EntityId;
  description: string;
  criticality: string;
  status: string;
  rowVersion: string;
  technicalPermissions: TechnicalPermissionCatalogItemDto[];
  includedRoles: TechnicalRoleCatalogItemDto[];
  impactedPeople: number;
  pendingChanges: number;
  materializationMode: string;
  defaultTargetScope: string;
  technicalAccessResourceId: EntityId | null;
  resource: TechnicalAccessResourceDto | null;
  roleRelations: TechnicalRoleRelationDto[] | null;
  operations: TechnicalRoleOperationDto[] | null;
  deletionPending: boolean;
  deletionTaskId: EntityId | null;
}

export interface AccessModelPermissionDto {
  id: EntityId;
  code: string;
  name: string;
  businessApplicationId: EntityId;
  connectorId: EntityId;
  technicalAccessResourceId: EntityId;
  resource: TechnicalAccessResourceDto;
  action: string;
  description: string;
  criticality: string;
  status: string;
  rowVersion: string;
  impactedPeople: number;
  pendingChanges: number;
  allowedActions: string[];
  technicalRoleIds: EntityId[];
  operations: TechnicalPermissionOperationDto[];
  deletionPending: boolean;
  deletionTaskId: EntityId | null;
}

export interface BusinessApplicationTechnicalAccessModelDto {
  businessApplicationId: EntityId;
  technicalRoles: AccessModelRoleDto[];
  technicalPermissions: AccessModelPermissionDto[];
}
