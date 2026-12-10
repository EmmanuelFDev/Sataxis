import { AuditDetail } from '@/features/audit/components/AuditDetail';
import { copyAuditSupportDetail } from '@/features/audit/copyAuditSupportDetail';
import type { AuditLog } from '@/features/audit/auditModel';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import type { ChangeReviewContext } from '@/shared/governed-operations/changeReview';
import { SplitDrawerDetailView } from '@/shared/ui/SplitLayout/SplitDrawerDetailView';
import type { ReportTableRow } from './reportTableTypes';

const AUDIT_DETAIL_METADATA = '__audit_detail';

export interface AuditActivityReportDetail {
  row: AuditLog;
  changePresentation: Pick<ChangeReviewContext, 'changes' | 'changePresentation'>;
}

export function readAuditActivityReportDetail(row: ReportTableRow): AuditActivityReportDetail | null {
  const raw = row[AUDIT_DETAIL_METADATA];
  if (!raw) return null;

  try {
    const detail = JSON.parse(raw) as AuditActivityReportDetail;
    if (!detail?.row?.id || !Array.isArray(detail.changePresentation?.changes)) return null;
    return detail;
  } catch {
    return null;
  }
}

export function AuditActivityReportDrawer({
  detail,
  onClose,
}: {
  detail: AuditActivityReportDetail | null;
  onClose: () => void;
}) {
  const displayTimeZone = useDisplayTimeZone();

  return (
    <SplitDrawerDetailView
      open={detail !== null}
      title="Detalle de auditoría"
      detailActions={null}
      showExpandButton={false}
      width={640}
      maxWidth="96vw"
      contentClassName="p-0"
      onExpand={() => undefined}
      onClose={onClose}
      detailSlot={detail && (
        <AuditDetail
          row={detail.row}
          changePresentation={detail.changePresentation}
          onCopy={row => copyAuditSupportDetail(row, displayTimeZone)}
        />
      )}
    />
  );
}
