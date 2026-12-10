import type { Selection as ExclusionSelection } from '@/features/persons/access-exclusions/exclusions';
import type { EntityId } from '@/shared/entityId';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import type { PersonLinkedUserAction } from '../../api/peopleRepository';
import type { PersonAgileRoleAssignmentDraft } from '../../agile/domain/personAgileAssignment.types';

export type PersonTabId =
  | 'data'
  | 'organization'
  | 'agile'
  | 'accounts'
  | 'access';

export interface PersonOrganizationalAssignmentDraft {
  clientId: string;
  organizationUnitId: string;
  positionId: string;
  organizationUnitPositionId: string;
  exclusions?: ExclusionSelection;
  organizationUnitName?: string;
  organizationUnitCode?: string;
  positionName?: string;
  positionCode?: string;
  isPrimary: boolean;
  validFrom?: string;
  validTo?: string | null;
}

export interface PersonLaborRoleDraft {
  id: string;
  name: string;
  code?: string;
}

export interface PersonFormValues {
  employeeNumber: string;
  firstName: string;
  lastName: string;
  displayName: string;
  email: string;
  documentNumber: string;
  employmentType: string;
  employmentStatus: string;
  terminationDate: string;
  notes: string;
  source: string;
  costCenterId: string;
  operationReason: string;
  linkedUserAction?: PersonLinkedUserAction;
  linkedUserPolicyOperation?: PersonLinkedUserAction | 'Activate';
  // Borradores iniciales para el modo creación:
  organizationalAssignments: PersonOrganizationalAssignmentDraft[];
  laborRoleIds: string[];
  laborRoleDrafts?: PersonLaborRoleDraft[];
  agileRoleAssignments: PersonAgileRoleAssignmentDraft[];
}

export interface CreateIntegralPersonRequest {
  operationReason?: string | null;
  logicalAccountDecisions?: LogicalAccountRequirementDecision[];
  person: {
    employeeNumber: string;
    firstName: string;
    lastName: string;
    displayName: string;
    name: string;
    email: string;
    documentNumber: string | null;
    employmentType: string;
    employmentStatus: string;
    status: string;
    notes: string | null;
    source: string;
    companyId: EntityId | null;
    costCenterId: EntityId | null;
  };
  organizationalAssignments: Array<{
    organizationUnitPositionId: string;
    exclusions?: ExclusionSelection;
    isPrimary: boolean;
    validFrom: string;
    validTo: string | null;
  }>;
  laborRoleIds: string[];
  agileRoleAssignments: Array<{
    structureType: 'Chapter' | 'Guild' | 'Squad' | 'Tribe';
    structureId: string;
    squadId?: string | null;
    tribeId?: string | null;
    agileRoleId: string;
    exclusions?: ExclusionSelection;
    validFrom: string | null;
    validTo: string | null;
    isPrimary?: boolean;
    reason?: string | null;
  }>;
}

export interface UpdatePersonRequest {
  operationReason?: string | null;
  employeeNumber: string;
  firstName: string;
  lastName: string;
  displayName: string;
  email: string;
  documentNumber: string | null;
  employmentType: string;
  employmentStatus: string;
  terminationDate?: string | null;
  notes: string | null;
  source?: string;
  costCenterId?: EntityId | null;
}
