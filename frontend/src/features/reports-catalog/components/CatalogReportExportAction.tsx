import { useCanExportReport } from '../hooks/useReportAccess';
import { useMemo, useState } from 'react';
import { ReportExportAction } from './ReportExportAction';
import { useReportExportRequest } from '../hooks/useReportExportRequest';
import { evaluateReportExportCapabilities } from '../reportExportCapacity';
import type { ReportColumn } from '../reportsCatalogTypes';

export interface CatalogReportExportActionProps {
  reportCode: string;
  title: string;
  columns: readonly ReportColumn[];
  total: number;
  loading: boolean;
  filters: Readonly<Record<string, string>>;
}

export function CatalogReportExportAction({
  reportCode,
  title,
  columns,
  total,
  loading,
  filters,
}: CatalogReportExportActionProps) {
  const [exportFormat, setExportFormat] = useState('EXCEL');
  const reportExport = useReportExportRequest();
  const canExport = useCanExportReport(reportCode);
  const exportColumns = useMemo(() => columns.map(column => column.key), [columns]);
  const exportCapabilities = useMemo(
    () => evaluateReportExportCapabilities(total, exportColumns.length),
    [exportColumns.length, total],
  );

  if (!canExport) return null;
  return (
    <ReportExportAction
      format={exportFormat}
      capabilities={exportCapabilities}
      disabled={loading || total === 0}
      pending={reportExport.exporting}
      onFormatChange={setExportFormat}
      onExport={() => reportExport.exportReport({
        reportCode,
        title,
        format: exportFormat,
        selectedColumns: exportColumns,
        filters,
      })}
    />
  );
}
