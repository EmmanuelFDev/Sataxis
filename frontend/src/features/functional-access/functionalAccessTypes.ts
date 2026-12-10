import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { TechnicalAccessDestination, TechnicalAccessItem } from '../catalog/technicalAccessTypes';
import type { EntityId } from '@/shared/entityId';

export type FunctionalAccessView = 'technicalroles' | 'technicalpermissions' | 'technicalrolepermissions';
export type TechnicalAccessEntityKind = 'technicalRole' | 'technicalPermission';
export type Mode = 'blank' | 'create' | 'view';

export type Props = { initialView?: FunctionalAccessView; pageSize?: number };

export type TechnicalRoleModel = {
  action: string; accessRight: string; allowedActions: string[];
  modelChangeTaskId?: EntityId | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  id: EntityId; code: string; name: string;
  technicalPlatformId: EntityId | null; businessApplicationId: EntityId | null; connectorId: EntityId | null;
  destinations: TechnicalAccessDestination[];
  description: string; criticality: string; status: string; rowVersion: string;
  materializationMode: 'LogicalContainer' | 'PlatformEntitlement';
  defaultTargetScope: 'RoleOnly' | 'ContentsOnly' | 'RoleAndContents';
  accessMechanismId?: EntityId | null;
  technicalAccessResourceId?: EntityId | null;
  resource?: TechnicalAccessResourceDefinition | null;
  operations: TechnicalRoleOperationModel[];
  roleRelations: TechnicalRoleRelationModel[];
  technicalPermissions: TechnicalAccessItem[];
  includedRoles?: TechnicalAccessItem[];
  includedTechnicalRoles?: TechnicalAccessItem[];
  impactedPeople: number; pendingChanges: number;
};

export type TechnicalRoleRelationModel = {
  contributingTechnicalRoleId: EntityId;
  role?: TechnicalAccessItem | null;
};

export type TechnicalRoleOperationModel = {
  operationType: 'Query' | 'Grant' | 'Revoke' | 'Verify' | 'Rollback';
  configurationSource: 'Inherited' | 'Override' | 'Disabled';
  executionMode?: 'Automatic' | null;
  targetScope?: 'RoleOnly' | 'ContentsOnly' | 'RoleAndContents' | null;
  commandTemplate?: string | null;
  timeoutSeconds?: number | null;
  maxRetries?: number | null;
  idempotencyMode?: string | null;
  status: string;
  effectiveExecutionMode?: 'Automatic' | 'Unavailable' | null;
  effectiveTargetScope?: 'RoleOnly' | 'ContentsOnly' | 'RoleAndContents' | null;
  effectiveCommandTemplate?: string | null;
  effectiveTimeoutSeconds?: number | null;
  effectiveMaxRetries?: number | null;
  effectiveIdempotencyMode?: string | null;
  effectiveSource?: string | null;
  supportsCommandTemplate?: boolean;
  executorKind?: string | null;
};

export type TechnicalRoleResolutionPreviewPathStep = {
  technicalRoleId?: EntityId | null;
  code: string;
  name: string;
  relationKindToNext?: 'Contains' | null;
};

export type TechnicalRoleResolutionPreviewPath = {
  steps: TechnicalRoleResolutionPreviewPathStep[];
};

export type TechnicalRoleResolutionPreviewTarget = {
  destination: TechnicalAccessDestination;
  targetKind: 'TechnicalRole' | 'TechnicalPermission';
  targetId?: EntityId | null;
  code: string;
  name: string;
  executionMode: 'Automatic' | 'Unavailable';
  effectiveSource: string;
  sources: TechnicalRoleResolutionPreviewPath[];
};

export type TechnicalRoleResolutionPreview = {
  operationType: TechnicalRoleOperationModel['operationType'];
  resolutionFingerprint: string;
  physicalTargets: TechnicalRoleResolutionPreviewTarget[];
  effectiveCapabilities: Array<{
    technicalPermissionId: EntityId;
    code: string;
    name: string;
    sources: TechnicalRoleResolutionPreviewPath[];
  }>;
  impactedPeople: number;
  impactedAccounts: number;
  warnings: string[];
};

export type TechnicalPermissionOperationModel = {
  operationType: 'Query' | 'Grant' | 'Revoke' | 'Verify' | 'Rollback';
  executionMode: 'InheritConnector' | 'Automatic' | 'Unavailable';
  commandTemplate?: string | null;
  timeoutSeconds?: number | null;
  maxRetries?: number | null;
  idempotencyMode?: string | null;
  status: string;
  effectiveExecutionMode?: 'Automatic' | 'Unavailable' | null;
  effectiveCommandTemplate?: string | null;
  effectiveTimeoutSeconds?: number | null;
  effectiveMaxRetries?: number | null;
  effectiveIdempotencyMode?: string | null;
  effectiveSource?: string | null;
  supportsCommandTemplate?: boolean;
  executorKind?: string | null;
};

export type TechnicalAccessResourceDefinition = {
  shared?: boolean;
  id?: EntityId | null;
  code: string;
  resourceType: string;
  externalReference: string;
  externalReferenceType: string;
  externalScope: string;
  resourcePath: string;
  resolvedExternalReference: string;
  resolvedExternalReferenceType: string;
  resolvedResourcePath: string;
  reused?: boolean;
};

export type TechnicalAccessResourceOption = TechnicalAccessResourceDefinition & { id: EntityId };

export type TechnicalPermissionModel = {
  technicalRoleIds: EntityId[];
  modelChangeTaskId?: EntityId | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  id: EntityId; code: string; name: string;
  technicalPlatformId: EntityId;
  businessApplicationId: EntityId; connectorId: EntityId; technicalAccessResourceId: EntityId;
  resource: TechnicalAccessResourceDefinition;
  action: string;
  accessRight?: string;
  accessMechanismId?: EntityId | null;
  description: string; criticality: string;
  status: string; rowVersion: string; operations: TechnicalPermissionOperationModel[]; impactedPeople: number; pendingChanges: number;
  allowedActions: string[];
};

export type TechnicalRoleDraft = {
  action: string; accessRight: string; allowedActions: string[];
  code: string; name: string;
  accessMechanismId?: EntityId | null;
  materializationMode: 'LogicalContainer' | 'PlatformEntitlement';
  defaultTargetScope: 'RoleOnly' | 'ContentsOnly' | 'RoleAndContents';
  technicalPlatformId: EntityId | null; businessApplicationId: EntityId | null; connectorId: EntityId | null;
  technicalAccessResourceId: EntityId | null; resource: TechnicalAccessResourceDefinition;
  description: string; criticality: string; status: string;
  operations: TechnicalRoleOperationModel[]; roleRelations: TechnicalRoleRelationModel[];
  reason: string;
};
export type TechnicalPermissionDraft = Omit<TechnicalPermissionModel, 'id' | 'rowVersion' | 'impactedPeople' | 'pendingChanges' | 'technicalPlatformId' | 'businessApplicationId' | 'connectorId' | 'technicalAccessResourceId' | 'technicalRoleIds'> & { businessApplicationId: EntityId | null; connectorId: EntityId | null; technicalAccessResourceId: EntityId | null; reason: string };
