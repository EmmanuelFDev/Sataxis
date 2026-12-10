import Button from '@/components/ui/AxisButton/Button';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import { InlineCallout } from '@/shared/ui/InlineCallout';

export interface WorkerActionDialogProps {
  isOpen: boolean;
  title: string;
  subtitle?: string;
  helperText?: string;
  errorMessage?: string;
  reason: string;
  reasonMode?: OperationReasonMode;
  onReasonChange: (value: string) => void;
  onCancel: () => void;
  onConfirm: () => void | Promise<void>;
  isProcessing?: boolean;
  confirmLabel?: string;
}

export function WorkerActionDialog({
  isOpen,
  title,
  subtitle,
  helperText,
  errorMessage,
  reason,
  reasonMode,
  onReasonChange,
  onCancel,
  onConfirm,
  isProcessing = false,
  confirmLabel = 'Confirmar',
}: WorkerActionDialogProps) {
  const guard = useUnsavedChangesGuard(reason !== '', isProcessing,
    { blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false, preventExitWhileSaving: true });
  if (!isOpen) return null;
  const close = () => { if (!isProcessing) void guard.discardThen(onCancel); };

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4 animate-in fade-in duration-150"
      onClick={close}
    >
      <div
        className="w-full max-w-lg rounded-xl border border-soft bg-background p-6 shadow-2xl flex flex-col gap-4 animate-in zoom-in-95 duration-150"
        onClick={(e) => e.stopPropagation()}
        role="dialog"
        aria-modal="true"
      >
        <div className="space-y-1">
          <h3 className="text-base font-bold text-primary-color">{title}</h3>
          {subtitle && (
            <p className="text-xs text-secondary-color break-words">{subtitle}</p>
          )}
        </div>



        {errorMessage && (
          <InlineCallout tone="danger" size="sm">
            {errorMessage}
          </InlineCallout>
        )}

        <OperationReasonField id="worker-operation-action-reason" mode={reasonMode ?? 'Hidden'}
          requiredByApproval={false} value={reason} onChange={onReasonChange}
          placeholder="Indique motivo para auditoría..." autoFocus hint={helperText} disabled={isProcessing} />

        <div className="flex items-center justify-end gap-2 ">
          <Button
            type="button"
            variant="ghost"
            size="sm"
            onClick={close}
            disabled={isProcessing}
          >
            Cancelar
          </Button>
          <Button
            type="button"
            variant="primary"
            size="sm"
            onClick={() => void onConfirm()}
            disabled={isProcessing || !reasonMode || (reasonMode === 'Required' && !reason.trim())}
          >
            {confirmLabel}
          </Button>
        </div>
      </div>
    </div>
  );
}
