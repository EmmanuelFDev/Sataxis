import type { ApplicationConnectorConfigurationDraft } from './applicationConnectorConfiguration';
import type { AnyRecord } from '../../../utils/display';
import type {
  TechnicalAccessResourceDefinition,
  TechnicalRoleOperationModel,
  TechnicalRoleRelationModel,
} from '../../functional-access/functionalAccessTypes';
import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { ApplicationPermissionDraftChange, ApplicationRoleDraftChange } from './applicationTechnicalDraft';

export type ActiveTab = 'general' | 'procesos' | 'responsables' | 'conectores' | 'technicalroles' | 'permisos' | 'cuentas' | 'identidades';

export interface ApplicationRecord extends AnyRecord {
  creationPending?: boolean;
  modelChangeTaskId?: string | null;
  modelChangeStatus?: string | null;
  id?: EntityId;
  code?: string;
  name?: string;
  technicalPlatformIds?: EntityId[];
  businessProcessIds?: EntityId[];
  description?: string;
  criticality?: string;
  status?: string;
  deletionPending?: boolean;
  deletionTaskId?: EntityId | null;
  stateChangePending?: boolean;
  stateChangeTaskId?: EntityId | null;
  pendingStateOperation?: 'Activate' | 'Deactivate' | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}

export interface SystemRecord extends AnyRecord {
  id?: EntityId;
  code?: string;
  name?: string;
  status?: string;
}

export type AppDraft = {
  connectorConfigurations?: ApplicationConnectorConfigurationDraft[];
  technicalPermissions?: ApplicationPermissionDraftChange[];
  technicalRoles?: ApplicationRoleDraftChange[];
  id?: EntityId;
  code: string;
  name: string;
  businessProcessIds: EntityId[];
  // En edición, undefined significa que la selección todavía no se modificó.
  connectorIds?: EntityId[];
  originalConnectorIds?: EntityId[];
  description: string;
  criticality: string;
  status: string;
  functionalOwnerPersonId: EntityId | '';
  technicalOwnerPersonId: EntityId | '';
  reason: string;
  functionalOwnerLabel?: string;
  technicalOwnerLabel?: string;
};

export type TechnicalRoleDraft = {
  id?: EntityId;
  rowVersion?: string;
  code: string;
  name: string;
  connectorId: EntityId | '';
  accessMechanismId?: EntityId | null;
  technicalPlatformId: EntityId | null;
  businessApplicationId: EntityId | null;
  materializationMode: 'LogicalContainer' | 'PlatformEntitlement';
  defaultTargetScope: 'RoleOnly' | 'ContentsOnly' | 'RoleAndContents';
  technicalAccessResourceId: EntityId | null;
  resource: TechnicalAccessResourceDefinition;
  description: string;
  criticality: string;
  status: string;
  permissionIds: EntityId[];
  roleRelations: TechnicalRoleRelationModel[];
  operations: TechnicalRoleOperationModel[];
  reason: string;
};

export type TechnicalPermissionDraft = {
  reason: string;
  accessMechanismId?: EntityId | null;
  id?: EntityId;
  technicalAccessResourceId: EntityId | null;
  resourceCode: string;
  resourceName: string;
  resourceType: string;
  rowVersion?: string;
  code: string;
  name: string;
  connectorId: EntityId | '';
  description: string;
  criticality: string;
  status: string;
  effectiveGrantPolicyName: string;
  grantPolicyRequiresJustification: boolean;
  grantPolicyRequiredApprovalCount: number;
  grantPolicyRequiresEvidence: boolean;
  effectiveRevokePolicyName: string;
  revokePolicyRequiresJustification: boolean;
  revokePolicyRequiredApprovalCount: number;
  revokePolicyRequiresEvidence: boolean;
  supportsAutomaticProvisioning: boolean;
  supportsAutomaticRemoval: boolean;
  platformKind: string;
  actionType: string;
  adGroups: string;
  sqlProvisioningMode: string;
  sqlDatabase: string;
  sqlSchema: string;
  sqlTable: string;
  sqlUserColumn: string;
  sqlRoleColumn: string;
  sqlApplicationColumn: string;
  sqlStatusColumn: string;
  sqlRoleValue: string;
  sqlPermissionVerb: string;
  sqlRevokePolicy: string;
  grantCommandTemplate: string;
  revokeCommandTemplate: string;
  verificationCommandTemplate: string;
  queryCommandTemplate: string;
  rollbackCommandTemplate: string;
  sapElementType: string;
  sapElementName: string;
  sapFunction: string;
  as400Library: string;
  as400Object: string;
  as400ObjectType: string;
  as400Authority: string;
  as400Action: string;
  roleIds: EntityId[];
};

export type ConfirmState = {
  title: string;
  message: string;
  details?: string[];
  confirmLabel?: string;
  tone?: 'danger' | 'primary';
  onConfirm: () => void | Promise<void>;
};

export type BusinessApplicationStateImpactPreview = {
  applicationId: EntityId;
  applicationCode: string;
  applicationName: string;
  operation: 'Activate' | 'Deactivate';
  configuredStatus: string;
  requestedStatus: string;
  personCount: number;
  accountCount: number;
  technicalRoleCount: number;
  technicalPermissionCount: number;
  grantCandidateCount: number;
  revokeCandidateCount: number;
  warnings: string[];
};

export const criticalityOptions = ['Low', 'Medium', 'High', 'Critical'];
export const statusOptions = ['Active', 'Inactive'];
export const sqlProvisioningModes = ['Tabla de permisos (INSERT / DELETE / SELECT)', 'Membresía de rol de base', 'GRANT / REVOKE sobre objeto', 'SQL personalizado'];
export const sqlPermissionVerbs = ['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'REFERENCES'];
export const sqlRevokePolicies = ['Baja lógica por estado', 'Eliminar fila'];
export const sapElementTypes = ['Rol simple', 'Rol compuesto'];
export const as400Authorities = ['*USE', '*CHANGE', '*ALL', '*EXCLUDE', '*OBJOPR', '*OBJMGT', '*READ', '*UPD', '*EXECUTE'];
