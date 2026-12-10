import { useRef, useState } from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useGeneralOperationReasonMode } from '@/features/access-approval-policy/hooks/useGeneralOperationReasonMode';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import type {
  ExecutionQueueRetryPlan,
  ExecutionQueueRetryResult,
} from '@/features/worker-operations/api/workerOperations.dto';
import { workerOperationsApi } from '@/features/worker-operations/api/workerOperationsApi';
import type { EntityId } from '@/shared/entityId';

export function AccessChangeTaskRetryFailuresDialog({
  taskId,
  plan,
  onCompleted,
  onClose,
}: {
  taskId: EntityId;
  plan: ExecutionQueueRetryPlan;
  onCompleted: (result: ExecutionQueueRetryResult) => Promise<void> | void;
  onClose: () => void;
}) {
  const [reason, setReason] = useState('');
  const reasonMode = useGeneralOperationReasonMode();
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const submitting = useRef(false);
  const singleTarget = plan.failedCount === 1 && plan.targets.length === 1;
  const guard = useUnsavedChangesGuard(reason !== '', saving, {
    blockSearchChanges: true,
    blockStateChanges: true,
    registerBeforeClose: false,
    preventExitWhileSaving: true,
  });

  const close = () => {
    if (!submitting.current) void guard.discardThen(onClose);
  };
  const submit = async () => {
    if (submitting.current || !reasonMode.isReady) return;
    if (reasonMode.mode === 'Required' && !reason.trim()) {
      setError('Indique un motivo.');
      return;
    }
    submitting.current = true;
    setSaving(true);
    setError('');
    try {
      const result = await workerOperationsApi.retryDescendants(taskId, {
        rootRowVersion: plan.rootRowVersion,
        targets: plan.targets,
        reason: reason.trim(),
      });
      guard.markSaved();
      await onCompleted(result);
      onClose();
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'No se pudieron reintentar los trabajos fallidos.');
    } finally {
      submitting.current = false;
      setSaving(false);
    }
  };

  return (
    <ActionModalLayout
      open
      title={singleTarget ? 'Reintentar trabajo fallido' : 'Reintentar trabajos fallidos'}
      subtitle={singleTarget
        ? 'El trabajo seleccionado admite reintento'
        : `${plan.targets.length} de ${plan.failedCount} trabajos admiten reintento`}
      onClose={close}
      isSubmitting={saving}
      modalWidth="compact"
      footer={(
        <>
          <Button variant="ghost" onClick={close} disabled={saving}>Volver</Button>
          <Button variant="primary" onClick={() => void submit()} disabled={saving || !reasonMode.isReady}>
            Reintentar
          </Button>
        </>
      )}
    >
      <p className="text-sm text-secondary-color">
        {singleTarget
          ? 'Se reintentará únicamente el trabajo seleccionado. Se conservan sus intentos anteriores y sus errores.'
          : 'Se reintentan únicamente los trabajos autorizados por el plan vigente. Se conservan los intentos anteriores y sus errores.'}
      </p>
      {plan.blockedCount > 0 && (
        <div className="rounded-lg border border-soft bg-surface px-3 py-2">
          <p className="text-xs font-semibold text-primary-color">
            {plan.blockedCount} {plan.blockedCount === 1 ? 'trabajo no puede' : 'trabajos no pueden'} reintentarse
          </p>
          {plan.blockReasons.map((blockReason) => (
            <p key={blockReason} className="mt-1 text-xs text-secondary-color">{blockReason}</p>
          ))}
        </div>
      )}
      <OperationReasonField
        id="access-change-retry-failures-reason"
        mode={reasonMode.mode ?? 'Hidden'}
        requiredByApproval={false}
        value={reason}
        onChange={(value) => { setReason(value); setError(''); }}
        error={error}
        disabled={saving}
      />
    </ActionModalLayout>
  );
}
