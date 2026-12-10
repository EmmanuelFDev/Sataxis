import { useState } from 'react';
import { Textarea } from '@/components/ui/textarea';
import { cn } from '@/lib/utils';
import { ApprovalDecisionButtons } from './ApprovalDecisionButtons';
import { FormLayout } from '@/shared/ui/FormLayout';

export function ApprovalDecisionControls({
  idPrefix,
  comment,
  canApprove,
  canReject,
  busy,
  decisionBlockReason,
  showApprove = true,
  showReject = true,
  onCommentChange,
  onApprove,
  onReject,
  className,
  showButtons = true,
  commentLabel = 'Comentario de la decisión',
  commentAriaLabel = 'Comentario de la decisión',
  commentRequired = false,
  canEditComment,
  commentRows = 3,
  buttonsClassName,
}: {
  idPrefix: string;
  comment: string;
  canApprove: boolean;
  canReject: boolean;
  busy: boolean;
  decisionBlockReason?: string;
  showApprove?: boolean;
  showReject?: boolean;
  onCommentChange: (comment: string) => void;
  onApprove: () => void;
  onReject: () => void;
  className?: string;
  showButtons?: boolean;
  commentLabel?: string;
  commentAriaLabel?: string;
  commentRequired?: boolean;
  canEditComment?: boolean;
  commentRows?: number;
  buttonsClassName?: string;
}) {
  const [showCommentError, setShowCommentError] = useState(false);
  const commentMissing = comment.trim().length === 0;
  const hasAvailableDecision = canApprove || canReject;
  const commentId = `${idPrefix}-decision-comment`;
  const errorId = `${commentId}-error`;

  function submit(handler: () => void, requiresComment: boolean) {
    if (requiresComment && commentMissing) {
      setShowCommentError(true);
      return;
    }
    setShowCommentError(false);
    handler();
  }

  return <div className={cn('flex w-full flex-col gap-3', className)}>
    {!hasAvailableDecision && decisionBlockReason && <p role="status" className="m-0 text-sm leading-relaxed text-secondary-color">
      {decisionBlockReason}
    </p>}
    <FormLayout.Item htmlFor={commentId} label={commentLabel} required={commentRequired}>
      <Textarea
        id={commentId}
        aria-label={commentAriaLabel}
        aria-describedby={showCommentError && commentMissing ? errorId : undefined}
        error={showCommentError && commentMissing}
        placeholder="Ingrese un comentario..."
        maxLength={2000}
        rows={commentRows}
        value={comment}
        disabled={busy || !(canEditComment ?? hasAvailableDecision)}
        onChange={event => {
          onCommentChange(event.target.value);
          if (event.target.value.trim()) setShowCommentError(false);
        }}
      />
    </FormLayout.Item>
    {showCommentError && commentMissing
      ? <p id={errorId} role="alert" className="m-0 text-sm text-red-600">Ingrese el motivo del rechazo.</p>
      : null}
    {showButtons && <ApprovalDecisionButtons canApprove={canApprove} canReject={canReject} busy={busy}
      blockReason={decisionBlockReason} showApprove={showApprove} showReject={showReject}
      className={buttonsClassName}
      onApprove={() => submit(onApprove, false)} onReject={() => submit(onReject, true)} />}
  </div>;
}
