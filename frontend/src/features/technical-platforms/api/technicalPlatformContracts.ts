import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';

export type TechnicalPlatformStatus = 'Active' | 'Inactive';
export type TechnicalPlatformCriticality = 'Low' | 'Medium' | 'High' | 'Critical';
export type TechnicalPlatformEnvironment = 'Production' | 'PreProduction' | 'Validacion' | 'Development';

export interface TechnicalPlatform {
  id: string;
  code: string; name: string; type: string; description: string;
  criticality: TechnicalPlatformCriticality;
  technicalOwnerPersonId: string | null; functionalOwnerPersonId: string | null; securityOwnerPersonId: string | null;
  functionalOwnerName?: string | null; functionalOwnerEmployeeNumber?: string | null;
  technicalOwnerName?: string | null; technicalOwnerEmployeeNumber?: string | null;
  securityOwnerName?: string | null; securityOwnerEmployeeNumber?: string | null;
  environment: TechnicalPlatformEnvironment; status: TechnicalPlatformStatus;
  createdAt: string; createdBy: string | null; updatedAt: string | null; updatedBy: string | null;
  deletedAt: string | null; deletedBy: string | null; isDeleted: boolean;
  deletionPending: boolean; deletionTaskId: string | null; rowVersion: string;
  creationPending?: boolean;
  governedTask?: GovernedModelTaskResult | null;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}

export type SaveTechnicalPlatformRequest = Pick<TechnicalPlatform,
  'code' | 'name' | 'type' | 'description' | 'criticality' | 'technicalOwnerPersonId' |
  'functionalOwnerPersonId' | 'securityOwnerPersonId' | 'environment' | 'status'> & { operationReason?: string | null };

export interface PersonOption { id: string; employeeNumber: string; firstName: string; lastName: string; email: string; }
