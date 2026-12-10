import type { ReactNode } from 'react';
import { ApprovalDecisionControls } from '@/shared/governed-operations/ApprovalDecisionControls';
import { NotificationActionDisclosure } from './NotificationActionDisclosure';

export function NotificationApprovalActions({
  review,
  message,
  expanded,
  comment,
  canApprove,
  canReject,
  showDecisionActions,
  showExpandToggle,
  decisionBlockReason,
  busy,
  onExpandedChange,
  onCommentChange,
  onApprove,
  onReject,
}: {
  review?: ReactNode;
  message: string;
  expanded: boolean;
  comment: string;
  canApprove: boolean;
  canReject: boolean;
  showDecisionActions: boolean;
  showExpandToggle: boolean;
  decisionBlockReason?: string;
  busy: boolean;
  onExpandedChange: (expanded: boolean) => void;
  onCommentChange: (comment: string) => void;
  onApprove: () => void;
  onReject: () => void;
}) {
  return (
    <NotificationActionDisclosure label="Decisión de aprobación" message={message} expanded={expanded}
      available={showExpandToggle || comment.length > 0} busy={busy} onExpandedChange={onExpandedChange}>
      {review}
      {(showDecisionActions || comment.length > 0) && <ApprovalDecisionControls
        idPrefix="notification-inline"
        className="mb-1.5"
        comment={comment}
        canApprove={canApprove}
        canReject={canReject}
        busy={busy}
        decisionBlockReason={decisionBlockReason}
        showApprove={showDecisionActions}
        showReject={showDecisionActions}
        onCommentChange={onCommentChange}
        onApprove={onApprove}
        onReject={onReject}
      />}
    </NotificationActionDisclosure>
  );
}
