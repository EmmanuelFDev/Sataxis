import type { ApprovalDecisionTarget, ApprovalFlow } from '@/shared/governed-operations/approvalFlow';
import { ApprovalObligationSelect, approvalDecisionTarget } from '@/shared/governed-operations/ApprovalObligationSelect';
import { NotificationApprovalActions } from './NotificationApprovalActions';
import type { UserNotification } from './notificationTypes';

export function NotificationApprovalPanel({ notice, approvalFlow, ready, loading, error, expanded, comment, obligationId = '', busy, onExpandedChange, onCommentChange, onObligationChange, onDecide }: {
  notice: UserNotification; expanded: boolean; comment: string; busy: boolean;
  approvalFlow?: ApprovalFlow | null; ready: boolean; loading: boolean; error: boolean;
  onExpandedChange: (expanded: boolean) => void; onCommentChange: (comment: string) => void;
  obligationId?: string; onObligationChange?: (id: string) => void;
  onDecide: (notice: UserNotification, approve: boolean, target?: ApprovalDecisionTarget) => void;
}) {
  const target = approvalDecisionTarget(approvalFlow, obligationId);
  const canChoose = !approvalFlow?.eligibleObligationIds?.length || Boolean(target);
  const showDecisionActions = ready
    && notice.kind === 'ApprovalPending'
    && approvalFlow?.status === 'Pending'
    && notice.state?.code === 'Pending'
    && !notice.resourceDeleted;
  const decisionBlockReason = approvalFlow?.decisionBlockReason
    || (showDecisionActions && !notice.canApprove && !notice.canReject
      ? 'En espera de un aprobador elegible.'
      : undefined);
  const showDecisionToggle = ready
    ? showDecisionActions
    : notice.kind === 'ApprovalPending' && notice.requiresAction && !notice.resourceDeleted;
  return <NotificationApprovalActions message={notice.event ? '' : 'Información del evento no disponible.'} expanded={expanded} comment={comment} busy={busy}
    canApprove={ready && notice.canApprove && canChoose} canReject={ready && notice.canReject && canChoose}
    showDecisionActions={showDecisionActions}
    showExpandToggle={showDecisionToggle}
    decisionBlockReason={decisionBlockReason}
    onExpandedChange={onExpandedChange} onCommentChange={onCommentChange}
    onApprove={() => onDecide(notice, true, target)} onReject={() => onDecide(notice, false, target)}
    review={<>
      {loading && <p role="status" className="m-0 text-sm text-secondary-color">Consultando las acciones disponibles…</p>}
      {error && <p role="alert" className="m-0 text-sm text-secondary-color">No se pudieron actualizar las acciones. Vuelva a abrir el aviso para reintentar.</p>}
      {ready && onObligationChange && <ApprovalObligationSelect flow={approvalFlow} value={obligationId} disabled={busy} onChange={onObligationChange} />}
    </>} />;
}
