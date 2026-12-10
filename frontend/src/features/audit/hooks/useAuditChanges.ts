import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { ChangeReviewContext } from '@/shared/governed-operations/changeReview';

type AuditChangePresentation = Pick<ChangeReviewContext, 'changes' | 'changePresentation'>;

export function useAuditChanges(reference: string | null | undefined) {
  return useQuery({
    ...DOMAIN_QUERIES.auditLogs.item,
    queryKey: DOMAIN_QUERIES.auditLogs.keys.item(reference ?? ''),
    queryFn: ({ signal }) => api.raw<AuditChangePresentation>(`/api/auditlogs/changes?${new URLSearchParams({ reference: reference ?? '' })}`, { signal: signal }),
    enabled: Boolean(reference),
  });
}
