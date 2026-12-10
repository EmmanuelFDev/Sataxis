import type { EntityId } from '@/shared/entityId';
import type {
  AgileStatus,
  AgileStructureDetailBase,
  AgileStructureSummaryBase,
} from '../../../shared/domain/agileCommon.types';
import type { OwnedAgileStructureFormValues } from '../../shared/domain/ownedAgileStructureForm.types';

export type ChapterSummary = AgileStructureSummaryBase;

export interface ChapterDetail extends AgileStructureDetailBase {
  description: string;
  ownerPersonId: EntityId;
  ownerPersonDisplayName: string;
}

export interface ChapterFormValues extends OwnedAgileStructureFormValues {}

export interface CreateChapterRequest {
  code: string;
  name: string;
  description: string;
  status: AgileStatus;
  ownerPersonId: EntityId;
  reason: string;
}

export type UpdateChapterValues = CreateChapterRequest;
