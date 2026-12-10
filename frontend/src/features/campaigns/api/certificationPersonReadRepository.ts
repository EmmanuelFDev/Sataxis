import { api } from '@/services/api';
import type { CertificationRunFindingPageDto, CertificationRunFindingQuery } from '@/features/certification-process/domain/certificationExecution.types';
import type { CertificationPersonReadScope, CertificationPersonReadSummary, CertificationPersonAccessQuery,
  CertificationPersonAccessPage, CertificationPersonIncidentQuery, CertificationPersonIncidentPage } from '../domain/certificationPersonRead.types';

function personUrl(scope: CertificationPersonReadScope, resource: string, query = new URLSearchParams()) {
  if (scope.nodeKey) query.set('nodeKey', scope.nodeKey);
  return `/api/certificationcampaigns/runs/${encodeURIComponent(scope.runId)}/persons/${encodeURIComponent(scope.personId)}/${resource}?${query}`;
}
export const certificationPersonReadRepository = {
  summary(scope: CertificationPersonReadScope, signal?: AbortSignal) {
    return api.raw<CertificationPersonReadSummary>(personUrl(scope, 'summary'), { signal });
  },
  accesses(scope: CertificationPersonReadScope, value: CertificationPersonAccessQuery, signal?: AbortSignal) {
    const query = new URLSearchParams({ page: String(value.page), pageSize: String(value.pageSize), search: value.search,
      resultFilter: value.resultFilter, sortBy: value.sortBy, sortDir: value.sortDir });
    return api.raw<CertificationPersonAccessPage>(personUrl(scope, 'access-page', query), { signal });
  },
  findings(scope: CertificationPersonReadScope, value: CertificationRunFindingQuery, signal?: AbortSignal) {
    const query = new URLSearchParams({ page: String(value.page), pageSize: String(value.pageSize), search: value.search,
      category: value.category, criticality: value.criticality, status: value.status, grouping: value.grouping,
      sortBy: value.sortBy, sortDir: value.sortDir });
    if (value.applicationId) query.set('applicationId', value.applicationId);
    if (value.personId) query.set('personId', value.personId);
    return api.raw<CertificationRunFindingPageDto>(personUrl(scope, 'findings', query), { signal });
  },
  incidents(scope: CertificationPersonReadScope, value: CertificationPersonIncidentQuery, signal?: AbortSignal) {
    const query = new URLSearchParams({ page: String(value.page), pageSize: String(value.pageSize), search: value.search,
      severity: value.severity, sortBy: value.sortBy, sortDir: value.sortDir, selectedIncidentId: value.selectedIncidentId });
    return api.raw<CertificationPersonIncidentPage>(personUrl(scope, 'incidents', query), { signal });
  },
};
