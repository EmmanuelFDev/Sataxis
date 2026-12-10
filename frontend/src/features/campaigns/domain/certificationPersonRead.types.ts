import type { EntityId } from '@/shared/entityId';
import type { CertificationEvaluationDto } from '@/features/certification-process/domain/certificationExecution.types';
import type { CertificationPersonIncident, CertificationPersonResult } from './campaignTypes';

export interface CertificationPersonReadScope { runId: EntityId; personId: EntityId; nodeKey?: string }
export interface CertificationPersonReadSummary {
  runId: EntityId; nodeKey: string; personResult: CertificationPersonResult;
  technicalPlatformName: string; applicationName: string;
  accessCount: number; deviationCount: number; incidentCount: number; maxEvidenceAttachmentBytes: number;
}
export type CertificationPersonAccessFilter = 'all' | 'compliant' | 'deviation' | 'not-evaluable';
export interface CertificationPersonAccessQuery {
  page: number; pageSize: number; search: string; resultFilter: CertificationPersonAccessFilter; sortBy: string; sortDir: 'asc' | 'desc';
}
export interface CertificationPersonAccessPage {
  runId: EntityId; nodeKey: string; personPublicId: EntityId; page: number; pageSize: number;
  total: number; unfilteredTotal: number; items: { key: string; evaluation: Omit<CertificationEvaluationDto, 'businessApplicationPublicId'> }[];
}
export interface CertificationPersonIncidentQuery {
  page: number; pageSize: number; search: string; severity: 'all' | 'error' | 'warning';
  sortBy: string; sortDir: 'asc' | 'desc'; selectedIncidentId: string;
}
export interface CertificationPersonIncidentPage {
  runId: EntityId; nodeKey: string; personPublicId: EntityId;
  page: number; pageSize: number; total: number; unfilteredTotal: number; items: CertificationPersonIncident[];
}
