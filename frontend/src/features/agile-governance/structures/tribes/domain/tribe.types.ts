import type { EntityId } from '@/shared/entityId';
import type {
  AgileEntityReference,
  AgileStatus,
  AgileStructureDetailBase,
  AgileStructureSummaryBase,
  AgileValidityFormValues,
} from '../../../shared/domain/agileCommon.types';

export type TribeSummary = AgileStructureSummaryBase;

export interface TribeDetail extends AgileStructureDetailBase {
  description: string;
  ownerPersonId: EntityId;
  ownerPersonDisplayName: string;
  sponsorOrganizationUnitId: EntityId | null;
  sponsorOrganizationUnitName: string;
  businessProcessIds: EntityId[];
  validFrom: string | null;
  validTo: string | null;
}

export interface TribeFormValues {
  code: string;
  name: string;
  description: string;
  status: AgileStatus;
  owner: AgileEntityReference | null;
  sponsorOrganizationUnit: AgileEntityReference | null;
  businessProcessIds: EntityId[];
  validity: AgileValidityFormValues;
  reason: string;
}

export interface CreateTribeRequest {
  code: string;
  name: string;
  description: string;
  status: AgileStatus;
  ownerPersonId: EntityId;
  sponsorOrganizationUnitId: EntityId | null;
  businessProcessIds: EntityId[];
  validFrom: string | null;
  validTo: string | null;
  reason: string;
}

export type UpdateTribeValues = CreateTribeRequest;
