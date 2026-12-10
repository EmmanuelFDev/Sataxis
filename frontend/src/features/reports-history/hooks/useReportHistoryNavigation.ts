import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useCatalogModalNavigation } from '@/shared/hooks/useCatalogModalNavigation';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { loadReportRun } from '../api/reportsHistoryRepository';
import type { ReportRun } from '../domain/reportRunTypes';

export function useReportHistoryNavigation() {
  const modal = useModalManager<ReportRun>();
  const navigation = useCatalogModalNavigation('reportRunId', modal);
  const id = modal.selectedId ? String(modal.selectedId) : '';
  const query = useQuery({
    ...DOMAIN_QUERIES.reportRuns.item,
    queryKey: DOMAIN_QUERIES.reportRuns.keys.item(id),
    queryFn: ({ signal }) => loadReportRun(id, signal),
    enabled: Boolean(id),
  });
  return {
    manager: { ...navigation.manager, selectedItem: query.data ?? modal.selectedItem },
    error: query.isError ? 'La exportación no está disponible o ya no tenés permiso para consultarla.' : '',
  };
}
