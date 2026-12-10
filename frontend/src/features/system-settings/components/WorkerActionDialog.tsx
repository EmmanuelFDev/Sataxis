import { useState } from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import type { WorkerGlobalAction } from '../../worker-operations/workerOperationsTypes';

const actionPresentation: Record<WorkerGlobalAction, { title: string; description: string }> = {
  pause: {
    title: 'Pausar procesamiento',
    description: 'El Worker dejará de tomar nuevos trabajos y finalizará de forma controlada los que estén en curso.',
  },
  resume: {
    title: 'Reanudar procesamiento',
    description: 'El Worker volverá a tomar trabajos disponibles de las colas habilitadas.',
  },
  reload: {
    title: 'Recargar configuración',
    description: 'El Worker volverá a leer la configuración guardada sin reiniciar el servicio.',
  },
  'restart-service': {
    title: 'Reiniciar servicio',
    description: 'El Worker finalizará de forma segura los trabajos que pueda y procesará la solicitud de reinicio.',
  },
};

export const workerActionLabels: Record<WorkerGlobalAction, string> = {
  pause: actionPresentation.pause.title,
  resume: actionPresentation.resume.title,
  reload: actionPresentation.reload.title,
  'restart-service': actionPresentation['restart-service'].title,
};

export function WorkerActionDialog({
  action,
  busy,
  reason,
  reasonMode,
  onReasonChange,
  onConfirm,
  onClose,
}: {
  action: WorkerGlobalAction;
  busy: boolean;
  reason: string;
  reasonMode: OperationReasonMode;
  onReasonChange: (reason: string) => void;
  onConfirm: (action: WorkerGlobalAction, reason: string) => Promise<boolean>;
  onClose: () => void;
}) {
  const presentation = actionPresentation[action];
  const [error, setError] = useState<string>();

  const close = () => {
    if (busy) return;
    onClose();
  };

  const save = async () => {
    const normalizedReason = reason.trim();
    if (reasonMode === 'Required' && !normalizedReason) {
      setError('Ingresá el motivo de la acción.');
      return;
    }

    if (await onConfirm(action, normalizedReason)) {
      onClose();
    }
  };

  return (
    <ActionModalLayout
      open
      onClose={close}
      title={presentation.title}
      subtitle={presentation.description}
      modalWidth="md"
      modalHeight="auto"
      isSubmitting={busy}
      footer={(
        <>
          <Button type="button" variant="noStyle" size="md" onClick={close} disabled={busy}>Volver</Button>
          <Button type="button" variant="primary" size="md" onClick={() => void save()} disabled={busy} loading={busy}>{presentation.title}</Button>
        </>
      )}
    >
      <OperationReasonField
        id="worker-action-reason"
        mode={reasonMode}
        requiredByApproval={false}
        value={reason}
        onChange={value => {
          onReasonChange(value);
          setError(undefined);
        }}
        error={error}
        disabled={busy}
      />
    </ActionModalLayout>
  );
}
