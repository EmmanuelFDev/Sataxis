import type { CertificationCampaignRunResultDto, CertificationEvaluationDto } from '@/features/certification-process/domain/certificationExecution.types';
import type { CertificationPersonResult, CertificationPersonIncident, UnclassifiedExternalAccessRow } from '@/features/campaigns/domain/campaignTypes';
import type { CertificationHierarchyRemoteNode } from '@/features/campaigns/domain/certificationHierarchy.types';
import type { AccountDiscoveryExecution, AccountDiscoveryObservation } from '@/features/account-discovery/accountDiscoveryTypes';
import type { CertificationPdfSections } from '@/features/certification-process/domain/certificationPdfExport.types';

export interface CertificationPdfPerson {
  runId: string;
  personResult: CertificationPersonResult;
  accesses: CertificationEvaluationDto[];
  incidents: CertificationPersonIncident[] | null;
}
export interface CertificationPdfDocument {
  sections: CertificationPdfSections;
  templateVersion: string;
  preparedAt: string;
  timeZoneId: string;
  ianaTimeZone: string;
  requestedBy: string;
  data: {
    detail: CertificationCampaignRunResultDto;
    people: CertificationPdfPerson[];
    hierarchy: { depth: number; path: string; node: CertificationHierarchyRemoteNode }[];
    unclassifiedAccesses: UnclassifiedExternalAccessRow[];
    discovery: { execution: AccountDiscoveryExecution; observations: AccountDiscoveryObservation[] }[];
    includesDiscovery: boolean;
  };
}
