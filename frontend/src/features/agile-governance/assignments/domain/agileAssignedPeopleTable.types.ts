import type { PagedResult } from '@/services/api';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';
import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';

export interface AgileAssignedPeopleTableParameters {
  search: string;
  page: number;
  pageSize: number;
  bucket: TemporalRelationBucket;
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
}

export interface AgileAssignedPeopleTablePage extends PagedResult<PersonAgileRoleAssignmentItem> {
  counts: { current: number; scheduled: number; history: number; total: number };
  nextValidityBoundary: string | null;
}
