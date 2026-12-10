import { useQuery } from '@tanstack/react-query';
import { useGrantedResourcePermissions, useResourcePermission } from '@/features/auth/AuthContext';
import { api } from '@/services/api';

type ReportAccess = { code: string; canExport: boolean };
const empty: ReportAccess[] = [];

export function useReportAccess() {
  const grants = useGrantedResourcePermissions();
  const enabled = grants?.includes('ReportCenter.Read') === true;
  const query = useQuery({
    queryKey: ['report-access', grants],
    queryFn: ({ signal }) => api.raw<{ reports: ReportAccess[] }>('/api/reports/capabilities', { signal }),
    enabled,
    staleTime: 60_000,
  });
  const reports = enabled ? query.data?.reports ?? empty : empty;
  return { query, reports };
}

export function useCanReadReport(code: string) {
  const { reports } = useReportAccess();
  return reports.some(item => item.code === code.toUpperCase());
}

export function useCanExportReport(code: string) {
  const { reports } = useReportAccess();
  return reports.some(item => item.code === code.toUpperCase() && item.canExport);
}

export function useCanDownloadReport() {
  const canReadHistory = useResourcePermission('ReportRun.Read');
  const canOpenFile = useResourcePermission('ReportRun.Download');
  return canReadHistory && canOpenFile;
}
