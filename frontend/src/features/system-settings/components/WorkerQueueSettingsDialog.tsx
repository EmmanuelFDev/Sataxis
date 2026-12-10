import { useMemo, useState } from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { FormGrid } from '@/shared/ui/FormLayout/FormLayout';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import type { WorkerQueueSetting } from '../../worker-operations/workerOperationsTypes';
import { SettingsField, SettingsNumberInput } from './SystemSettingsControls';

type QueueDraft = Pick<WorkerQueueSetting,
  'maxConcurrency' | 'priorityWeight' | 'maxAttempts' | 'retryDelaySeconds' | 'timeoutMinutes'>;

type QueueDraftStrings = Record<keyof QueueDraft, string>;

const limits: Record<keyof QueueDraft, { minimum: number; maximum: number }> = {
  maxConcurrency: { minimum: 1, maximum: 32 },
  priorityWeight: { minimum: 1, maximum: 1000 },
  maxAttempts: { minimum: 1, maximum: 20 },
  retryDelaySeconds: { minimum: 1, maximum: 86400 },
  timeoutMinutes: { minimum: 1, maximum: 1440 },
};

function toDraft(queue: WorkerQueueSetting): QueueDraftStrings {
  return {
    maxConcurrency: String(queue.maxConcurrency),
    priorityWeight: String(queue.priorityWeight),
    maxAttempts: String(queue.maxAttempts),
    retryDelaySeconds: String(queue.retryDelaySeconds),
    timeoutMinutes: String(queue.timeoutMinutes),
  };
}

export function WorkerQueueSettingsDialog({
  queue,
  title,
  description,
  onAccept,
  onClose,
}: {
  queue: WorkerQueueSetting;
  title: string;
  description: string;
  onAccept: (patch: QueueDraft) => void;
  onClose: () => void;
}) {
  const initial = useMemo(() => toDraft(queue), [queue]);
  const [draft, setDraft] = useState<QueueDraftStrings>(initial);
  const [errors, setErrors] = useState<Partial<Record<keyof QueueDraft, string>>>({});
  const dirty = (Object.keys(initial) as Array<keyof QueueDraft>).some(key => initial[key] !== draft[key]);
  const guard = useUnsavedChangesGuard(dirty, false, {
    blockSearchChanges: true,
    blockStateChanges: true,
    registerBeforeClose: false,
  });

  const close = () => { void guard.discardThen(onClose); };
  const setValue = (key: keyof QueueDraft, value: string) => {
    setDraft(current => ({ ...current, [key]: value }));
    setErrors(current => ({ ...current, [key]: undefined }));
  };
  const accept = () => {
    const nextErrors: Partial<Record<keyof QueueDraft, string>> = {};
    const parsed = {} as QueueDraft;
    (Object.keys(limits) as Array<keyof QueueDraft>).forEach(key => {
      const value = Number.parseInt(draft[key], 10);
      const { minimum, maximum } = limits[key];
      if (!Number.isInteger(value) || value < minimum || value > maximum) {
        nextErrors[key] = `Ingresá un valor entre ${minimum} y ${maximum}.`;
      } else {
        parsed[key] = value;
      }
    });
    if (Object.keys(nextErrors).length > 0) {
      setErrors(nextErrors);
      return;
    }
    guard.markSaved();
    onAccept(parsed);
    onClose();
  };

  return (
    <ActionModalLayout
      open
      onClose={close}
      title={`Configurar ${title}`}
      subtitle={`${description} · ${queue.queueName}`}
      modalWidth="compact"
      modalHeight="auto"
      footer={(
        <>
          <Button type="button" variant="ghost" size="md" onClick={close}>Cancelar</Button>
          <Button type="button" variant="primary" size="md" onClick={accept}>Aceptar</Button>
        </>
      )}
    >
      <FormGrid cols={2}>
        <SettingsField layout="stacked" htmlFor="worker-queue-max-concurrency" label="Concurrencia" description="Cantidad máxima de trabajos en paralelo." error={errors.maxConcurrency}>
          <SettingsNumberInput id="worker-queue-max-concurrency" min="1" max="32" value={draft.maxConcurrency} onChange={event => setValue('maxConcurrency', event.target.value)} />
        </SettingsField>
        <SettingsField layout="stacked" htmlFor="worker-queue-priority" label="Turno" description="Orden relativo: los valores más bajos se atienden primero." error={errors.priorityWeight}>
          <SettingsNumberInput id="worker-queue-priority" min="1" max="1000" value={draft.priorityWeight} onChange={event => setValue('priorityWeight', event.target.value)} />
        </SettingsField>
        <SettingsField layout="stacked" htmlFor="worker-queue-max-attempts" label="Intentos" description="Cantidad máxima de ejecuciones del trabajo." error={errors.maxAttempts}>
          <SettingsNumberInput id="worker-queue-max-attempts" min="1" max="20" value={draft.maxAttempts} onChange={event => setValue('maxAttempts', event.target.value)} />
        </SettingsField>
        <SettingsField layout="stacked" htmlFor="worker-queue-retry-delay" label="Espera entre reintentos" description="Tiempo antes de volver a ejecutar un trabajo." error={errors.retryDelaySeconds}>
          <SettingsNumberInput id="worker-queue-retry-delay" min="1" max="86400" unit="segundos" value={draft.retryDelaySeconds} onChange={event => setValue('retryDelaySeconds', event.target.value)} />
        </SettingsField>
        <SettingsField layout="stacked" htmlFor="worker-queue-timeout" label="Inactividad máxima" description="Tiempo sin progreso antes de considerar detenida la ejecución." error={errors.timeoutMinutes} wide>
          <SettingsNumberInput id="worker-queue-timeout" min="1" max="1440" unit="minutos" value={draft.timeoutMinutes} onChange={event => setValue('timeoutMinutes', event.target.value)} />
        </SettingsField>
      </FormGrid>
    </ActionModalLayout>
  );
}
