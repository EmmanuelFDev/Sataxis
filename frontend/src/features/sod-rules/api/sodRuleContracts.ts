import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export interface SoDRule {
  creationPending?: boolean;
  governedTask?: GovernedModelTaskResult | null;
  technicalPlatformName?: string | null;
  technicalPlatformCode?: string | null;
  id: string;
  code: string;
  name: string;
  description: string;
  technicalPlatformId: string | null;
  businessApplicationId: string | null;
  firstTechnicalRoleId: string | null;
  secondTechnicalRoleId: string | null;
  firstTechnicalPermissionId: string | null;
  secondTechnicalPermissionId: string | null;
  incompatibilityType: string;
  definitionSource: string;
  suggestedBySecurityMatrixVersionId: string | null;
  severity: string;
  requiresAccessException: boolean;
  validFrom: string | null;
  validTo: string | null;
  status: string;
  createdAt: string;
  createdBy: string | null;
  updatedAt: string | null;
  updatedBy: string | null;
  deletedAt: string | null;
  deletedBy: string | null;
  isDeleted: boolean;
  deletionPending: boolean;
  deletionTaskId: string | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  rowVersion: string;
}

export interface SoDRuleEntityReference {
  id: string;
  code: string;
  name: string;
}

export interface SoDRuleTableRow extends SoDRule {
  businessApplication: SoDRuleEntityReference | null;
  technicalPlatform: SoDRuleEntityReference | null;
  firstTechnicalRole: SoDRuleEntityReference | null;
  firstTechnicalPermission: SoDRuleEntityReference | null;
  secondTechnicalRole: SoDRuleEntityReference | null;
  secondTechnicalPermission: SoDRuleEntityReference | null;
}

export type SaveSoDRuleRequest = Pick<SoDRule,
  'code' | 'name' | 'description' | 'technicalPlatformId' | 'businessApplicationId'
  | 'firstTechnicalRoleId' | 'secondTechnicalRoleId' | 'firstTechnicalPermissionId'
  | 'secondTechnicalPermissionId' | 'incompatibilityType' | 'definitionSource'
  | 'suggestedBySecurityMatrixVersionId' | 'severity' | 'requiresAccessException'
  | 'validFrom' | 'validTo' | 'status'> & { operationReason?: string | null };
