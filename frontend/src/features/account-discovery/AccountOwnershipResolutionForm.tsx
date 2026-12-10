import { useEffect, useId, useState } from 'react';
import { FormItem } from '@/shared/ui/FormLayout';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { Button } from '@/components/ui/button';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { dateTime } from '../campaigns/domain/campaignPresentation';
import { accountDiscoveryStatus } from './accountDiscoveryPresentation';
import { resolveAccountOwnership } from './accountDiscoveryRepository';
import type { AccountDiscoveryObservation } from './accountDiscoveryTypes';

import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useAccountDiscoveryPermissions } from './useAccountDiscoveryPermissions';

export function AccountOwnershipResolutionForm({ observation, ianaTimeZone, onRefresh, registerBeforeClose }: {
  observation: AccountDiscoveryObservation;
  ianaTimeZone: string;
  onRefresh: () => Promise<unknown>;
  registerBeforeClose?: (handler: (() => Promise<boolean>) | null) => void;
}) {
  const id = useId();
  const [personId, setPersonId] = useState('');
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const { canResolve: canResolveOwnership } = useAccountDiscoveryPermissions();
  const canResolve = canResolveOwnership && observation.status === 'Ambiguous' && !observation.accountId;
  const { notifySuccess } = useToastNotification();
  const guard = useUnsavedChangesGuard(Boolean(personId || reason), busy, { registerBeforeClose: false, blockStateChanges: true });
  useEffect(() => {
    registerBeforeClose?.(guard.confirmDiscard);
    return () => registerBeforeClose?.(null);
  }, [registerBeforeClose, guard.confirmDiscard]);

  async function save() {
    if (!canResolve || !personId || busy) return;
    const confirmedReason = await confirmOperationReason('edit',
      { mode: 'Required', requiredByApproval: false }, reason, setReason,
      { title: 'Confirmar resolución', message: '¿Guardar la resolución de titularidad de esta Cuenta?', confirmLabel: 'Guardar' });
    if (confirmedReason === null) return;
    setBusy(true);
    setError('');
    try {
      await resolveAccountOwnership(observation, personId, confirmedReason.trim());
      setPersonId('');
      setReason('');
      notifySuccess('Se registró la resolución. Inicie una nueva ejecución para aplicarla; el resultado histórico se conserva.');
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'No se pudo registrar la resolución.');
    } finally {
      try {
        await onRefresh();
      } catch {
        setError(previous => previous || 'La resolución se procesó, pero no se pudo actualizar el historial. Recargue antes de guardar otra decisión.');
      }
      setBusy(false);
    }
  }

  return (
    <div className="flex min-h-0 flex-col gap-5 text-sm text-primary-color">
      <section className="rounded-xl border border-soft background-muted p-4">
        <div className="grid gap-3 md:grid-cols-3">
          <div>
            <span className="block text-xs text-secondary-color">Objeto externo</span>
            <strong className="mt-1 block break-all font-medium">{observation.externalAccountId}</strong>
          </div>
          <div>
            <span className="block text-xs text-secondary-color">Resultado al ejecutar</span>
            <strong className="mt-1 block font-medium">{accountDiscoveryStatus(observation.status)}</strong>
          </div>
          <div>
            <span className="block text-xs text-secondary-color">Revisión de dependencia (SHA-256)</span>
            <strong className="mt-1 block break-all font-medium">{observation.dependencyRevision}</strong>
          </div>
        </div>
        <p className="mb-0 mt-3 text-secondary-color">{observation.message}</p>
      </section>

      <section aria-labelledby={`${id}-candidates`}>
        <div className="mb-3 border-b border-soft pb-2">
          <h4 id={`${id}-candidates`} className="m-0 text-sm font-semibold">Titulares posibles</h4>
          <p className="m-0 mt-1 text-xs text-secondary-color">El nombre es el actual; las variables y revisiones son la fotografía inmutable de esta ejecución.</p>
        </div>
        <div className="grid gap-3 xl:grid-cols-2">
          {observation.candidates.map(candidate => (
            <article key={candidate.personId} className="min-w-0 rounded-xl border border-soft bg-background p-4">
              <div className="border-b border-soft pb-2">
                <strong className="block font-medium">{candidate.currentPersonName}</strong>
                <span className="block break-all text-xs text-secondary-color">ID de la identidad: {candidate.personId}</span>
              </div>
              <dl className="mt-3 grid gap-x-4 gap-y-2 sm:grid-cols-2">
                {Object.entries(candidate.frozenInput.pattern?.inputs ?? {}).map(([key, value]) => (
                  <div key={key} className="min-w-0">
                    <dt className="text-xs text-secondary-color">{key}</dt>
                    <dd className="m-0 break-all font-mono text-xs">{value}</dd>
                  </div>
                ))}
              </dl>
              {candidate.frozenInput.mainAccount && (
                <div className="mt-3 rounded-lg background-muted p-3 text-xs">
                  <span className="block text-secondary-color">Cuenta principal utilizada</span>
                  <strong className="mt-1 block break-all font-medium">{candidate.frozenInput.mainAccount.username}</strong>
                  <span className="block break-all text-secondary-color">ID de Cuenta: {candidate.frozenInput.mainAccount.accountId}</span>
                  <span className="block break-all text-secondary-color">Versión de identidad (GUID): {candidate.frozenInput.mainAccount.identityRevision}</span>
                </div>
              )}
              <p className="mb-0 mt-3 break-all text-xs text-secondary-color">Revisión de entradas (SHA-256): {candidate.frozenInput.revision}</p>
            </article>
          ))}
        </div>
      </section>

      {observation.resolutions.length > 0 && (
        <section aria-labelledby={`${id}-history`}>
          <div className="mb-3 border-b border-soft pb-2">
            <h4 id={`${id}-history`} className="m-0 text-sm font-semibold">Historial de decisiones</h4>
            <p className="m-0 mt-1 text-xs text-secondary-color">El nombre del titular es el actual. La vigencia se comprueba en una nueva ejecución; el historial no reemplaza el resultado anterior.</p>
          </div>
          <div className="flex flex-col gap-2">
            {observation.resolutions.map(resolution => (
              <article key={resolution.id} className="rounded-xl border border-soft bg-background p-3">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <strong className="font-medium">{resolution.currentPersonName || 'Persona no disponible'}</strong>
                  <span className="text-xs text-secondary-color">{dateTime(resolution.decidedAt, ianaTimeZone)} · {resolution.decidedByUsername}</span>
                </div>
                <p className="mb-0 mt-2 text-secondary-color">{resolution.reason}</p>
              </article>
            ))}
          </div>
        </section>
      )}

      {canResolve && (
        <section aria-labelledby={`${id}-resolution`} className="rounded-xl border border-soft bg-background p-4">
          <div className="mb-4">
            <h4 id={`${id}-resolution`} className="m-0 text-sm font-semibold">Registrar resolución</h4>
            <p className="m-0 mt-1 text-xs text-secondary-color">La decisión se vuelve a validar contra la política, el objeto externo y las variables vigentes. No transfiere una Cuenta que ya tenga otro titular.</p>
          </div>
          <div className="grid gap-4">
            <FormItem label="Titular de la Cuenta" htmlFor={`${id}-person`} required>
              <Select value={personId} onValueChange={setPersonId} disabled={busy}>
                <SelectTrigger id={`${id}-person`}><SelectValue placeholder="Elegir entre los titulares posibles" /></SelectTrigger>
                <SelectContent>{observation.candidates.map(candidate => <SelectItem key={candidate.personId} value={candidate.personId}>{candidate.currentPersonName}</SelectItem>)}</SelectContent>
              </Select>
            </FormItem>
          </div>
          <div className="mt-4 flex justify-end"><Button type="button" disabled={busy || !personId} onClick={() => void save()}>{busy ? 'Guardando…' : 'Guardar'}</Button></div>
        </section>
      )}

      {error && <InlineCallout tone="danger" size="sm">{error}</InlineCallout>}
    </div>
  );
}
