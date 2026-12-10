import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { AgileStatus } from '../../../shared/domain/agileCommon.types';

export interface AgileStructureSummaryDto {
  id: EntityId;
  code: string;
  name: string;
  parentName: string;
  ownerName: string;
  status: AgileStatus;
  validFrom: string | null;
  validTo: string | null;
  memberCount: number;
  structureRoleConfigurationCount: number;
  pendingChangeCount: number;
  productOwnerName?: string | null;
  technicalLeadName?: string | null;
  functionalOwnerName?: string | null;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}

/** Contrato unificado que publica el backend; cada mapper de entidad toma sólo sus campos. */
export interface AgileStructureDetailDto extends AgileStructureSummaryDto {
  description: string;
  objective: string;
  businessProcessIds: EntityId[];
  tribeId: EntityId | null;
  tribeName: string;
  ownerPersonId: EntityId | null;
  ownerPersonDisplayName: string;
  productOwnerPersonId: EntityId | null;
  productOwnerDisplayName: string;
  technicalLeadPersonId: EntityId | null;
  technicalLeadDisplayName: string;
  functionalOwnerPersonId: EntityId | null;
  functionalOwnerDisplayName: string;
  sponsorOrganizationUnitId: EntityId | null;
  sponsorOrganizationUnitName: string;
  rowVersion: string;
}

export interface SaveAgileStructureDto {
  code: string;
  name: string;
  description: string | null;
  objective: string | null;
  status: AgileStatus;
  validFrom: string | null;
  validTo: string | null;
  tribeId: EntityId | null;
  ownerPersonId: EntityId | null;
  productOwnerPersonId: EntityId | null;
  technicalLeadPersonId: EntityId | null;
  functionalOwnerPersonId: EntityId | null;
  sponsorOrganizationUnitId: EntityId | null;
  businessProcessIds: EntityId[];
  rowVersion: string | null;
  reason: string;
}

/** Los IDs nulos se omiten en la serialización HTTP del servidor. */
type OptionalDetailId = 'tribeId' | 'ownerPersonId' | 'productOwnerPersonId'
  | 'technicalLeadPersonId' | 'functionalOwnerPersonId' | 'sponsorOrganizationUnitId';
export type AgileStructureDetailResponse = Omit<AgileStructureDetailDto, OptionalDetailId>
  & Partial<Pick<AgileStructureDetailDto, OptionalDetailId>>;
