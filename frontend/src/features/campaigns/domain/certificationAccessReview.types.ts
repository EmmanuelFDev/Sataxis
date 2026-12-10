import type { EntityId } from '@/shared/entityId';

export type CertificationTechnicalRolePathStep = {
  code: string;
  name: string;
  relationKindToNext?: string | null;
};

export type CertificationEffectiveCapabilitySnapshot = {
  technicalPermissionId: number;
  code: string;
  name: string;
  criticality: string;
  paths: CertificationTechnicalRolePathStep[][];
};

export type CertificationQueryOperationSnapshot = {
  operationType: string;
  connectorCode: string;
  connectorName: string;
  executionMode: string;
  configurationSource: string;
  targetScope: string;
  timeoutSeconds: number;
  maxRetries: number;
  idempotencyMode: string;
  commandTemplateHash: string;
};

export type CertificationFulfillmentTargetSnapshot = {
  targetKind: string;
  targetId?: number | null;
  code: string;
  name: string;
  queryOperation?: CertificationQueryOperationSnapshot | null;
};

export type CertificationTechnicalRoleOperationSnapshot = {
  code: string;
  name: string;
  materializationMode: string;
  effectiveTargetScope: string;
  queryOperation: CertificationQueryOperationSnapshot;
};

export type CertificationTechnicalRoleResolutionSnapshot = {
  rootRoleCode: string;
  rootRoleName: string;
  operationType: string;
  resolutionFingerprint: string;
  targetKind: string;
  targetPaths: CertificationTechnicalRolePathStep[][];
  roleOperations: CertificationTechnicalRoleOperationSnapshot[];
  warnings: string[];
};

export type CertificationRecipientResolutionSnapshot = {
  status: string;
  reasonCode: string;
  businessApplicationId: EntityId;
  businessApplicationCode: string;
  businessApplicationName: string;
  connectorId: EntityId;
  connectorCode: string;
  connectorName: string;
  candidateCount: number;
  accountId?: EntityId | null;
  accountName: string;
  accountTechnicalConnectionResolutionStatus?: string;
  externalAccountId?: string;
  externalAccountIdType?: string;
  externalScope?: string;
  relatedDeviationId?: EntityId | null;
};

/** Modelo común presentado al revisar y comentar un acceso certificado. */
export type CertificationReviewAccess = {
  key: string;
  accountName: string;
  accessKind: string;
  accessCode: string;
  accessDisplayName: string;
  accessComparisonResult: string;
  expected: boolean;
  observed: boolean;
  criticality: string;
  recommendation: string;
  evaluationExplanation: string;
  evidenceAvailable: boolean;
  certificationItemId?: EntityId | null;
  fulfillmentTarget?: CertificationFulfillmentTargetSnapshot | null;
  effectiveCapabilities?: CertificationEffectiveCapabilitySnapshot[] | null;
  technicalRoleResolutions?: CertificationTechnicalRoleResolutionSnapshot[] | null;
  evaluationReasonCode?: string;
  connectorName?: string;
  recipientResolution?: CertificationRecipientResolutionSnapshot | null;
  incidentId?: string | null;
};
