import type { EntityId } from '@/shared/entityId';
import type { PillVariant } from '@/shared/ui/Pill/Pill';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

/**
 * Tipo de remediación gobernada o automática según el contrato de SATAxis backend.
 * Corresponde a los valores de AccessRemediationTask.RemediationType en backend.
 */
export type RemediationType =
  | 'GovernedAccountResolveOrLink'
  | 'GovernedApplicationConnectorAccountRecipientSynchronization'
  | 'GovernedApplicationConnectorAccountRecipientClosureVerification'
  | 'GovernedRoleRevoke'
  | 'GovernedRoleGrant'
  | 'GovernedPermissionRevoke'
  | 'GovernedPermissionGrant'
  | 'AutomaticRoleRevoke'
  | 'AutomaticRoleGrant'
  | 'AutomaticPermissionRevoke'
  | 'AutomaticPermissionGrant'
  | 'ExternalIdentityConflict'
  | 'ManualRevoke'
  | 'ManualGrant'
  | 'ManualReview';

/**
 * Estado operativo de una tarea de remediación.
 * Corresponde a AccessRemediationStatuses en backend.
 */
export type RemediationTaskStatus =
  | 'Created'
  | 'PendingApproval'
  | 'Approved'
  | 'PendingExecution'
  | 'Running'
  | 'VerificationPending'
  | 'Verified'
  | 'Failed'
  | 'Cancelled';

/**
 * Origen de selección del destinatario de la cuenta en la aplicación.
 * Corresponde a ApplicationConnectorAccountRecipientSelectionSources en backend.
 */
export type RecipientSelectionSource =
  | 'Manual'
  | 'AutomaticUniqueCandidate'
  | 'IncidentResolution';

/**
 * Estado de resolución de identidad externa en el Conector técnico.
 * Corresponde a AccountTechnicalConnectionResolutionStatuses en backend.
 */
export type AccountTechnicalConnectionResolutionStatus =
  | 'PendingResolution'
  | 'NameMatched'
  | 'Verified'
  | 'NaturalKeyVerified'
  | 'Conflict'
  | 'NotFound'
  | 'Recreated'
  | 'TechnicalError';

/**
 * Estado del proceso de retiro / desvinculación.
 * Corresponde a RecipientRetirementSnapshot en backend.
 */
export type RecipientRetirementState = 'Retiring' | 'Completed';

/**
 * Cobertura física del retiro.
 */
export type RecipientRetirementCoverage =
  | 'NoManagedTargets'
  | 'VerifiedManagedTargets'
  | 'PendingVerification';

/**
 * Diccionario canónico de etiquetas para tipos de operaciones de remediación.
 */
export const REMEDIATION_OPERATION_LABELS: Record<RemediationType, string> = {
  GovernedAccountResolveOrLink: 'Resolución de Cuenta externa',
  GovernedApplicationConnectorAccountRecipientSynchronization: 'Sincronización de acceso',
  GovernedApplicationConnectorAccountRecipientClosureVerification: 'Verificación para retirar el vínculo',
  GovernedRoleRevoke: 'Revocación de Rol Técnico',
  GovernedRoleGrant: 'Otorgamiento de Rol Técnico',
  GovernedPermissionRevoke: 'Revocación de Permiso Técnico',
  GovernedPermissionGrant: 'Otorgamiento de Permiso Técnico',
  AutomaticRoleRevoke: 'Revocación automática de Rol',
  AutomaticRoleGrant: 'Otorgamiento automático de Rol',
  AutomaticPermissionRevoke: 'Revocación automática de Permiso',
  AutomaticPermissionGrant: 'Otorgamiento automático de Permiso',
  ExternalIdentityConflict: 'Conflicto de identidad externa',
  ManualRevoke: 'Revocación manual',
  ManualGrant: 'Otorgamiento manual',
  ManualReview: 'Revisión manual',
};

/**
 * Diccionario canónico de etiquetas para estados de tareas de remediación.
 */
export const REMEDIATION_STATUS_LABELS: Record<RemediationTaskStatus, string> = {
  Created: 'Solicitada',
  PendingApproval: 'Pendiente de aprobación',
  Approved: 'Aprobada',
  PendingExecution: 'Pendiente de ejecución',
  Running: 'En ejecución',
  VerificationPending: 'Pendiente de verificación',
  Verified: 'Ejecutada y verificada',
  Failed: 'Fallida',
  Cancelled: 'Cancelada',
};

/**
 * Diccionario canónico de etiquetas para estados de resolución de identidades externas.
 */
export const RESOLUTION_STATUS_LABELS: Record<AccountTechnicalConnectionResolutionStatus, string> = {
  PendingResolution: 'Pendiente de resolución',
  NameMatched: 'Coincidencia por nombre',
  Verified: 'Verificada',
  NaturalKeyVerified: 'Clave natural verificada',
  Conflict: 'Conflicto',
  NotFound: 'No encontrada',
  Recreated: 'Recreada',
  TechnicalError: 'Error técnico',
};

/**
 * Clasificación de acceso técnico según EffectiveAccessClassifications en el backend.
 */
export type TechnicalAccessClassification = 'OK' | 'Missing' | 'Excess' | 'Unknown' | 'NotSelected';

export const ACCESS_CLASSIFICATION_LABELS: Record<TechnicalAccessClassification, string> = {
  OK: 'Conforme',
  Missing: 'Pendiente de asignación',
  Excess: 'Acceso observado excedente',
  Unknown: 'Sin observación suficiente',
  NotSelected: 'Sin seleccionar',
};

/** Formateador canónico para el estado operativo de remediación */
export function formatRemediationStatus(status?: string | null): string {
  if (!status) return 'Sin estado';
  return REMEDIATION_STATUS_LABELS[status as RemediationTaskStatus] ?? status;
}

/** Formateador canónico para el tipo de operación de remediación */
export function formatRemediationOperation(remediationType?: string | null): string {
  if (!remediationType) return 'Operación gobernada';
  return REMEDIATION_OPERATION_LABELS[remediationType as RemediationType] ?? remediationType;
}

/** Formateador canónico para el estado de resolución de identidad externa */
export function formatResolutionStatus(status?: string | null): string {
  if (!status) return 'Pendiente de resolución';
  return RESOLUTION_STATUS_LABELS[status as AccountTechnicalConnectionResolutionStatus] ?? status;
}

/** El estado físico se muestra igual para Roles y Permisos; su origen se presenta aparte. */
export function formatTechnicalAccessState(item: Pick<PersonAccountRecipientTechnicalAccess, 'classification'>): string {
  return ACCESS_CLASSIFICATION_LABELS[item.classification as TechnicalAccessClassification]
    ?? 'Estado no disponible';
}

export function technicalAccessStateVariant(item: Pick<PersonAccountRecipientTechnicalAccess, 'classification'>): PillVariant {
  switch (item.classification) {
    case 'OK': return 'emerald';
    case 'Missing': return 'amber';
    case 'Excess': return 'rose';
    default: return 'slate';
  }
}

/**
 * Identidad externa de la Cuenta observada o asociada en el Conector técnico.
 * Corresponde a ApplicationConnectorAccountRecipientConnectorIdentityItem en el backend.
 */
export interface PersonAccountRecipientConnectorIdentity {
  connectorId: EntityId;
  connectorCode: string;
  connectorName: string;
  connectorType: string;
  externalAccountId?: string | null;
  externalAccountIdType?: string | null;
  externalAccountScope?: string | null;
  observedAccountName?: string | null;
  observedStatus?: string | null;
  resolutionStatus: AccountTechnicalConnectionResolutionStatus | string;
  source: string;
  lastReconciledAt?: string | null;
  lastOperationStatus?: string | null;
  governedOperations?: GovernedOperationSummary[];
}

/**
 * Rol Técnico o Permiso Técnico físico asignado o derivado en el Conector.
 * Corresponde a ApplicationConnectorAccountRecipientTechnicalAccessItem en el backend.
 */
export interface PersonAccountRecipientTechnicalAccess {
  id?: EntityId;
  accessType: 'TechnicalRole' | 'TechnicalPermission';
  accessId: EntityId;
  code: string;
  name: string;
  expected: boolean;
  desired: boolean;
  observed: boolean;
  classification: string;
  origins: string[];
}

/**
 * Tarea de cambio de acceso gobernada asociada al destinatario o conector.
 * Corresponde a ApplicationConnectorAccountRecipientRemediationTaskItem en el backend.
 */
export interface PersonAccountRecipientRemediationTask {
  id: EntityId;
  taskNumber: string;
  remediationType: RemediationType | string;
  technicalRoleId?: EntityId | null;
  technicalPermissionId?: EntityId | null;
  status: RemediationTaskStatus | string;
  approvalCount: number;
  requiredApprovalCount: number;
  resultSummary: string;
  errorMessage: string;
  createdAt: string;
  executedAt?: string | null;
  verifiedAt?: string | null;
}

/**
 * Detalle del proceso de retiro / desvinculación cuando está en curso.
 * Corresponde a RecipientRetirementResult en el backend.
 */
export interface PersonAccountRecipientRetirement {
  state: RecipientRetirementState | string;
  physicalCoverage: RecipientRetirementCoverage | string;
  targetCount: number;
  verifiedTargetCount: number;
  message: string;
  remediationTaskIds: EntityId[];
}

/**
 * Destinatario de conector de aplicación (vínculo de cuenta con aplicación y conector físico).
 * Corresponde a ApplicationConnectorAccountRecipientAccessItem en el backend.
 */
export interface PersonAccountRecipientItem {
  presentation?: import('@/features/accounts/domain/recipientAssociationPresentation').RecipientAssociationPresentation;
  id?: EntityId;
  rowVersion?: string;
  accountId: EntityId;
  accountName?: string;
  businessApplicationId: EntityId;
  applicationName: string;
  connectorId: EntityId;
  connectorCode?: string;
  connectorName: string;
  technicalPlatformId?: EntityId;
  technicalPlatformName?: string;
  accountStatus?: string;
  accountDeletionPending: boolean;
  accountDeletionTaskId?: EntityId | null;
  status: string;
  selectionSource?: RecipientSelectionSource | string;
  pendingTaskCount?: number;
  connectorIdentities?: PersonAccountRecipientConnectorIdentity[];
  access?: PersonAccountRecipientTechnicalAccess[];
  remediationTasks?: PersonAccountRecipientRemediationTask[];
  retirement?: PersonAccountRecipientRetirement | null;
  governedOperations?: GovernedOperationSummary[];
}

/**
 * Cuenta técnica o de sistema de la persona.
 * Corresponde al modelo de Account expuesto por /api/persons/{id}/accounts.
 */
export interface PersonAccountItem {
  pendingOperations?: GovernedOperationSummary[];
  id: EntityId;
  personId?: EntityId | null;
  personName?: string | null;
  personEmployeeNumber?: string | null;
  username: string;
  domain?: string | null;
  accountType: string;
  status: string;
  isPrivileged: boolean;
  isMainAccount?: boolean;
  identityRevision?: string;
  canCorrectIdentity?: boolean;
  notes?: string | null;
  isTechnical: boolean;
  isOrphan: boolean;
  lastLoginAt?: string | null;
  technicalPlatformId?: EntityId | null;
  technicalPlatform?: string | null;
  application?: string | null;
  isDeleted?: boolean;
  accountDeletionPending?: boolean;
  accountDeletionTaskId?: EntityId | null;
  ownershipChangePending?: boolean;
  ownershipChangeTaskId?: EntityId | null;
  rowVersion?: string;
  governedOperations?: GovernedOperationSummary[];
}

/**
 * Objetivo físico de acceso esperado para un conector y aplicación de negocio.
 * Corresponde a ApplicationConnectorAccountRecipientExpectedAccessItem en el backend.
 */
export interface ExpectedApplicationConnectorTarget {
  technicalPlatformId: EntityId;
  technicalPlatformName: string;
  businessApplicationId: EntityId;
  applicationName: string;
  connectorId: EntityId;
  connectorCode: string;
  connectorName: string;
  access?: PersonAccountRecipientTechnicalAccess[];
}

/**
 * Fila de conector para visualización y réplica en la creación de cuentas.
 */
export interface AccountConnectorRow {
  connectorId: string;
  connectorName: string;
  connectorCode: string;
  platformId: string;
  platformName: string;
  targets: ExpectedApplicationConnectorTarget[];
}

/**
 * Grupo de cuenta con sus destinatarios/conectores asociados en la UI.
 */
export interface AccountGroupData {
  expectedCalculationAvailable?: boolean;
  associations?: import('@/features/accounts/domain/recipientAssociationPresentation').RecipientAssociationPresentation[];
  accountId: string;
  accountName: string;
  platformName: string;
  status: string;
  accountDeletionPending: boolean;
  source: PersonAccountItem;
  items: PersonAccountRecipientItem[];
  hasPerson?: boolean;
  additionalConnectorIdentities?: PersonAccountRecipientConnectorIdentity[];
}
