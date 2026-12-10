import { useId, useRef, useState } from 'react';

import Button from '@/components/ui/AxisButton/Button';

import { LabeledCheckbox } from '@/components/ui/checkbox';

import { Textarea } from '@/components/ui/textarea';

import { FormLayout } from '@/shared/ui/FormLayout';

import { OperationalDrawerLayout } from '@/shared/ui/Drawer';

import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';

import type { WorkerQueueItem } from '../../domain/workerOperation.types';

import { useCloseAdministrative } from '../../hooks/useCloseAdministrative';



export function CloseAdministrativeDialog({ item, onClose, title = 'Cerrar seguimiento', confirmLabel = 'Cerrar seguimiento' }: {

  item: Pick<WorkerQueueItem, 'id' | 'rowVersion' | 'administrativeClosureScopeVersion'>; onClose: () => void; title?: string; confirmLabel?: string;

}) {

  // Conservar la versión elegida aunque la cola se refresque mientras se escribe.

  const initial = useRef(item);

  const reasonId = useId();

  const [reason, setReason] = useState('');

  const [acknowledged, setAcknowledged] = useState(false);

  const [error, setError] = useState('');

  const submitting = useRef(false);

  const closure = useCloseAdministrative();

  const guard = useUnsavedChangesGuard(reason !== '' || acknowledged, closure.isPending, {

    blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false, preventExitWhileSaving: true,

  });

  const close = () => { if (!submitting.current) void guard.discardThen(onClose); };

  const confirm = async () => {

    if (submitting.current) return;

    if (!reason.trim() || reason.trim().length > 4000 || !acknowledged) {

      setError('Indique un motivo (máximo 4000 caracteres) y confirme el cierre del seguimiento.');

      return;

    }

    submitting.current = true;

    try {

      await closure.mutateAsync({ id: initial.current.id, request: {

        rowVersion: initial.current.rowVersion ?? '', scopeVersion: initial.current.administrativeClosureScopeVersion ?? '', reason: reason.trim(), acknowledgeUnchangedOutcome: acknowledged,

      } });

      guard.markSaved();

      onClose();

    } catch (err) { setError(err instanceof Error ? err.message : 'No se pudo cerrar el seguimiento.'); }

    finally { submitting.current = false; }

  };

  return <OperationalDrawerLayout open onClose={close} title={title} isSubmitting={closure.isPending}

    subtitle="Cierre administrativo de resultados fallidos" contentTabLabel="Cierre"

    width="standard" footer={<div className="flex w-full justify-end gap-2">

      <Button variant="ghost" onClick={close} disabled={closure.isPending}>Cancelar</Button>

      <Button variant="primary" onClick={() => void confirm()} disabled={closure.isPending || !initial.current.rowVersion || !initial.current.administrativeClosureScopeVersion}>{confirmLabel}</Button>

    </div>}>

    <FormLayout>

      <p className="text-sm text-secondary-color">Retira la operación de Tareas pendientes. Conserva los errores, intentos, resultados y logs. No ejecuta ni reintenta accesos.</p>

      <FormLayout.Item label="Motivo" htmlFor={reasonId} required error={error}>

        <Textarea id={reasonId} aria-label="Motivo" value={reason} onChange={event => setReason(event.target.value)} rows={3} maxLength={4000}

          disabled={closure.isPending} />

      </FormLayout.Item>

      <LabeledCheckbox label="Entiendo que sólo cierro el seguimiento: los fallos permanecen en el historial y esto no confirma éxito en las plataformas"

        checked={acknowledged} onCheckedChange={checked => setAcknowledged(checked)} disabled={closure.isPending} />

    </FormLayout>

  </OperationalDrawerLayout>;

}
