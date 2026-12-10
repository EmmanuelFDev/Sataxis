import { forwardRef, useEffect, useImperativeHandle, useRef, useState } from 'react';
import { motion } from 'framer-motion';
import Button from '@/components/ui/AxisButton/Button';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useGeneralOperationReasonMode } from '@/shared/governed-operations/useGeneralOperationReasonMode';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import type {
  ExecutionQueueRetryPlan,
  ExecutionQueueRetryResult,
  RetryExecutionQueueDescendantsRequest,
} from '@/features/worker-operations/api/workerOperations.dto';

export interface RetryEntityOperationInlineHandle {
  requestCancel: () => void;
  requestClose: () => void;
}

export const RetryEntityOperationInline = forwardRef<RetryEntityOperationInlineHandle, {
  plan: ExecutionQueueRetryPlan;
  onConfirm: (request: RetryExecutionQueueDescendantsRequest) => Promise<ExecutionQueueRetryResult>;
  onCancel: () => void;
  onClose: () => void;
  onCompleted: (result: ExecutionQueueRetryResult) => void;
  onPendingChange?: (pending: boolean) => void;
  presentation?: 'drawer' | 'menu';
  dismissOnSubmit?: boolean;
}>(function RetryEntityOperationInline({ plan, onConfirm, onCancel, onClose, onCompleted, onPendingChange,
  presentation = 'drawer', dismissOnSubmit = false }, ref) {
  const initial = useRef(plan);
  const submitting = useRef(false);
  const [reason, setReason] = useState('');
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const { notifyPromise } = useToastNotification();
  const reasonMode = useGeneralOperationReasonMode();
  const guard = useUnsavedChangesGuard(reason !== '', saving, {
    blockSearchChanges: true,
    blockStateChanges: true,
    registerBeforeClose: false,
    preventExitWhileSaving: true,
  });
  const cancel = () => { if (!submitting.current) void guard.discardThen(onCancel); };
  const close = () => { if (!submitting.current) void guard.discardThen(onClose); };
  useImperativeHandle(ref, () => ({ requestCancel: cancel, requestClose: close }));
  useEffect(() => {
    const frame = requestAnimationFrame(() => document.getElementById('retry-entity-operation-reason')?.focus());
    return () => cancelAnimationFrame(frame);
  }, []);

  const submit = async () => {
    if (submitting.current) return;
    if (!reasonMode || (reasonMode === 'Required' && !reason.trim()) || reason.length > 4000) return;
    submitting.current = true;
    if (!dismissOnSubmit) onPendingChange?.(true);
    setSaving(true);
    setError('');
    const request = {
      rootRowVersion: initial.current.rootRowVersion,
      targets: initial.current.targets,
      reason: reasonMode === 'Hidden' ? '' : reason.trim(),
    };
    try {
      const confirmation = onConfirm(request);
      if (dismissOnSubmit) {
        guard.markSaved();
        onClose();
      }
      const result = await notifyPromise(confirmation, {
        loading: 'Solicitando el reintento…',
        success: value => value.skipped > 0 || value.messages.length > 0 || value.accepted === 0
          ? 'El reintento terminó con observaciones. Revise el estado de la operación.'
          : `Se ${value.accepted === 1 ? 'aceptó' : 'aceptaron'} ${value.accepted} ${value.accepted === 1 ? 'reintento' : 'reintentos'}.`,
        errorMessage: 'No se pudo solicitar el reintento',
      }, {
        presentation: 'toast',
        isInformational: value => value.skipped > 0 || value.messages.length > 0 || value.accepted === 0,
      });
      if (!result) return;
      if (!dismissOnSubmit) {
        guard.markSaved();
        onCompleted(result);
      }
    } catch (err) {
      if (!dismissOnSubmit) setError(err instanceof Error ? err.message : 'No se pudo solicitar el reintento.');
    } finally {
      submitting.current = false;
      if (!dismissOnSubmit) onPendingChange?.(false);
      setSaving(false);
    }
  };

  const canSubmit = Boolean(reasonMode)
    && (reasonMode !== 'Required' || Boolean(reason.trim()))
    && reason.length <= 4000;
  return <motion.div
    initial={{ opacity: 0, x: 18 }}
    animate={{ opacity: 1, x: 0 }}
    exit={{ opacity: 0, x: 12 }}
    transition={{ duration: 0.24, ease: [0.16, 1, 0.3, 1] }}
    className={presentation === 'menu' ? 'flex flex-col' : 'flex min-h-full flex-col'}
  >
    <div className={presentation === 'menu' ? 'flex-1 space-y-3 p-4' : 'flex-1 space-y-4 p-5'}>
      <div>
        <h3 className="m-0 text-base font-semibold text-primary-color">Reintentar trabajos fallidos</h3>
        <p className="mb-0 mt-1 text-sm text-secondary-color">
          Se {initial.current.targets.length === 1 ? 'reintentará' : 'reintentarán'} {initial.current.targets.length} {initial.current.targets.length === 1 ? 'trabajo derivado' : 'trabajos derivados'}.
          Las ejecuciones completadas se conservan.
        </p>
      </div>
      {initial.current.blockedCount > 0 && <p className="m-0 text-sm text-secondary-color">
        Otros {initial.current.blockedCount} trabajos quedan fuera de esta selección. Consulte sus motivos en el estado de la operación.
      </p>}
      {reasonMode ? <OperationReasonField id="retry-entity-operation-reason" mode={reasonMode}
        requiredByApproval={false} value={reason} onChange={setReason} error={error} disabled={saving} />
        : <p className="text-sm text-secondary-color">Consultando la regla de Motivo…</p>}
      {reasonMode === 'Hidden' && error && <p role="alert" className="m-0 text-sm text-destructive">{error}</p>}
    </div>
    <div className="flex shrink-0 flex-wrap justify-end gap-2 border-t border-soft bg-background p-3">
      <Button variant="ghost" onClick={cancel} disabled={saving}>Cancelar</Button>
      <Button variant="primary" onClick={() => void submit()} loading={saving} disabled={saving || !canSubmit}>
        {saving ? 'Reintentando…' : 'Reintentar'}
      </Button>
    </div>
  </motion.div>;
});
