import { useCertificationRunFindingsQuery } from '@/features/certification-process/hooks/useCertificationRunFindingsQuery';
import type { CertificationPersonReadScope } from '../domain/certificationPersonRead.types';
import { CertificationRunFindingsView } from './CertificationRunFindingsTable';

export function CertificationPersonFindingsQuery({ runId, personId, nodeKey, ianaTimeZone, onRefresh, onDetailOpenChange }: CertificationPersonReadScope & {
  ianaTimeZone: string; onRefresh?: () => void; onDetailOpenChange?: (open: boolean) => void;
}) {
  const { query, table } = useCertificationRunFindingsQuery(runId, { personId, nodeKey });
  return <CertificationRunFindingsView runId={runId} ianaTimeZone={ianaTimeZone} table={table} tabPanel
    loading={query.isFetching} error={query.error?.message} onRetry={() => { void query.refetch(); }}
    onRefresh={() => { void query.refetch(); onRefresh?.(); }} onDetailOpenChange={onDetailOpenChange} />;
}
