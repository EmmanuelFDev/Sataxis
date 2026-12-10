import { forwardRef, useImperativeHandle, useRef, useState } from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useGeneralOperationReasonMode } from '@/shared/governed-operations/useGeneralOperationReasonMode';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import type { RetryEntityOperationInlineHandle } from './RetryEntityOperationInline';

export const RetryRootOperationInline = forwardRef<RetryEntityOperationInlineHandle, {
  onConfirm: (reason: string) => Promise<unknown>;
  onCancel: () => void;
  onClose: () => void;
  onCompleted: () => void;
  allowed: boolean;
  title?: string;
  description?: string;
  submitLabel?: string;
  pendingLabel?: string;
  feedback?: false | { loading: string; success: string; errorMessage: string };
  dismissOnSubmit?: boolean;
}>(function RetryRootOperationInline({
  onConfirm,
  onCancel,
  onClose,
  onCompleted,
  allowed,
  title = 'Reintentar operación principal',
  description = 'Se iniciará una nueva ejecución de la operación principal.',
  submitLabel = 'Reintentar',
  pendingLabel = 'Reintentando…',
  feedback = {
    loading: 'Solicitando el reintento…',
    success: 'El reintento quedó programado. El Worker lo procesará en cuanto esté disponible.',
    errorMessage: 'No se pudo solicitar el reintento',
  },
  dismissOnSubmit = false,
}, ref) {
  const [reason, setReason] = useState('');
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const submitting = useRef(false);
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

  const submit = async () => {
    if (submitting.current || !allowed || !reasonMode
      || (reasonMode === 'Required' && !reason.trim()) || reason.length > 4000) return;
    submitting.current = true;
    setSaving(true);
    setError('');
    try {
      const request = onConfirm(reasonMode === 'Hidden' ? '' : reason.trim());
      if (dismissOnSubmit) {
        guard.markSaved();
        onClose();
      }
      const result = feedback ? await notifyPromise(request, feedback, { presentation: 'toast' }) : await request;
      if (result === false || (feedback && result === undefined)) return;
      if (!dismissOnSubmit) {
        guard.markSaved();
        onCompleted();
      }
    } catch (err) {
      if (!dismissOnSubmit) setError(err instanceof Error ? err.message : 'No se pudo solicitar el reintento.');
    } finally {
      submitting.current = false;
      setSaving(false);
    }
  };
  const canSubmit = allowed && Boolean(reasonMode)
    && (reasonMode !== 'Required' || Boolean(reason.trim()))
    && reason.length <= 4000;

  return (
    <div className="flex flex-col">
      <div className="space-y-3 p-4">
        {!allowed && <p role="status" className="m-0 text-sm text-secondary-color">
          La acción ya no está disponible. Actualice el estado de la operación.
        </p>}
        <div>
          <h3 className="m-0 text-base font-semibold text-primary-color">{title}</h3>
          <p className="mb-0 mt-1 text-sm text-secondary-color">
            {description}
          </p>
        </div>

        {reasonMode ? (
          <OperationReasonField
            id="retry-root-operation-reason-inline"
            mode={reasonMode}
            requiredByApproval={false}
            value={reason}
            onChange={setReason}
            error={error}
            disabled={saving || !allowed}
          />
        ) : (
          <p className="m-0 text-sm text-secondary-color">Consultando la regla de Motivo…</p>
        )}
        {reasonMode === 'Hidden' && error && <p role="alert" className="m-0 text-sm text-destructive">{error}</p>}
      </div>
      <div className="flex shrink-0 justify-end gap-2 pt-1 p-3">
        <Button variant="ghost" onClick={cancel} disabled={saving}>
          Cancelar
        </Button>
        <Button
          variant="primary"
          onClick={() => void submit()}
          loading={saving}
          disabled={saving || !canSubmit}
        >
          {saving ? pendingLabel : submitLabel}
        </Button>
      </div>
    </div>
  );
});
