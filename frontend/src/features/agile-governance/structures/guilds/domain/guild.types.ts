import type { EntityId } from '@/shared/entityId';
import type {
  AgileStatus,
  AgileStructureDetailBase,
  AgileStructureSummaryBase,
} from '../../../shared/domain/agileCommon.types';
import type { OwnedAgileStructureFormValues } from '../../shared/domain/ownedAgileStructureForm.types';

export type GuildSummary = AgileStructureSummaryBase;

export interface GuildDetail extends AgileStructureDetailBase {
  description: string;
  ownerPersonId: EntityId;
  ownerPersonDisplayName: string;
}

export interface GuildFormValues extends OwnedAgileStructureFormValues {}

export interface CreateGuildRequest {
  code: string;
  name: string;
  description: string;
  status: AgileStatus;
  ownerPersonId: EntityId;
  reason: string;
}

export type UpdateGuildValues = CreateGuildRequest;
