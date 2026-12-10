import { useCanDownloadReport } from '@/features/reports-catalog/hooks/useReportAccess';
import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  downloadReportRun,
  loadReportRun,
  loadReportWorkbookPreview,
} from '../api/reportsHistoryRepository';
import type { ReportRun } from '../domain/reportRunTypes';

export function useReportRunDetail(id: string) {
  const canDownload = useCanDownloadReport();
  const [sheet, setSheet] = useState(0);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(25);

  const runQuery = useQuery<ReportRun>({
    ...DOMAIN_QUERIES.reportRuns.item,
    meta: governedOperationItemQueryMeta<ReportRun>('ReportRun'),
    refetchInterval: query => governedOperationFallbackInterval(visibleEntityOperations(query.state.data)),
    refetchIntervalInBackground: false,
    queryKey: DOMAIN_QUERIES.reportRuns.keys.item(id),
    queryFn: ({ signal }) => loadReportRun(id, signal),
    enabled: Boolean(id),
  });
  const run = runQuery.data ?? null;
  const completed = run?.status.toLowerCase() === 'completed';
  const isWorkbook = Boolean(run && ['EXCEL', 'XLS', 'XLSX'].includes(run.format.toUpperCase())
    && !run.content?.trimStart().startsWith('<'));

  const artifactQuery = useQuery({
    queryKey: [...DOMAIN_QUERIES.reportRuns.keys.item(id), 'archivo-historico'],
    queryFn: ({ signal }) => downloadReportRun(id, signal),
    enabled: Boolean(id && canDownload && completed && !isWorkbook),
    gcTime: 0,
    retry: false,
  });
  const workbookQuery = useQuery({
    queryKey: [...DOMAIN_QUERIES.reportRuns.keys.item(id), 'libro-historico', sheet, page, pageSize],
    queryFn: ({ signal }) => loadReportWorkbookPreview(id, sheet, page, pageSize, signal),
    enabled: Boolean(id && canDownload && completed && isWorkbook),
    retry: false,
  });

  return {
    run,
    runQuery,
    artifactQuery,
    workbookQuery,
    isWorkbook,
    sheet,
    changeSheet: (value: number) => { setSheet(value); setPage(1); },
    changePage: (nextPage: number, nextPageSize: number) => {
      setPage(nextPageSize === pageSize ? nextPage : 1);
      setPageSize(nextPageSize);
    },
  };
}
