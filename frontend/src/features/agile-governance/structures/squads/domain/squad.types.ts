import type { EntityId } from '@/shared/entityId';
import type {
  AgileEntityReference,
  AgileStatus,
  AgileStructureDetailBase,
  AgileStructureSummaryBase,
  AgileValidityFormValues,
} from '../../../shared/domain/agileCommon.types';

export interface SquadSummary extends AgileStructureSummaryBase {
  productOwnerName?: string | null;
  technicalLeadName?: string | null;
  functionalOwnerName?: string | null;
}

export interface SquadDetail extends AgileStructureDetailBase {
  objective: string;
  tribeId: EntityId;
  tribeName: string;
  productOwnerPersonId: EntityId;
  productOwnerDisplayName: string;
  technicalLeadPersonId: EntityId;
  technicalLeadDisplayName: string;
  functionalOwnerPersonId: EntityId | null;
  functionalOwnerDisplayName: string;
  validFrom: string | null;
  validTo: string | null;
}

export interface SquadFormValues {
  code: string;
  name: string;
  objective: string;
  status: AgileStatus;
  tribe: AgileEntityReference | null;
  productOwner: AgileEntityReference | null;
  technicalLead: AgileEntityReference | null;
  functionalOwner: AgileEntityReference | null;
  validity: AgileValidityFormValues;
  reason: string;
}

export interface CreateSquadRequest {
  code: string;
  name: string;
  objective: string;
  status: AgileStatus;
  tribeId: EntityId;
  productOwnerPersonId: EntityId;
  technicalLeadPersonId: EntityId;
  functionalOwnerPersonId: EntityId | null;
  validFrom: string | null;
  validTo: string | null;
  reason: string;
}

export type UpdateSquadValues = CreateSquadRequest;
