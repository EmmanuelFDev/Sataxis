import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { Loader2, UserX } from 'lucide-react';
import { EmptyState } from '@/shared/ui/EmptyState';
import { workerOperationNavigation } from '@/features/worker-operations/domain/workerOperationsNavigation';
import { formatUtcInSystemTimeZone, useSystemTimeZone } from '@/services/systemTimeZone';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useEscapeKey } from '@/shared/hooks/useEscapeKey';
import { Button } from '@/components/ui/button';
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select';
import { FormLayout } from '@/shared/ui/FormLayout';
import { cn } from '@/lib/utils';
import { FeedbackMessages } from '@/shared/components/FeedbackMessages';
import { FormSection } from '@/shared/ui/FormLayout';
import { LogicalAccountDestination } from '@/shared/governed-operations/LogicalAccountDestination';
import { entityListNavigation } from '@/shared/navigation/entityListNavigation';
import type {
  AccessDeviation,
  ResolveRecipientAccountHandler,
} from '../domain/accessDeviationTypes';
import { translateDeviationValue } from '../domain/accessDeviationPresentation';
import {
  canResolveRecipientAccount,
  useAccessDeviationResolutionForm,
} from '../hooks/useAccessDeviationResolutionForm';

export { canResolveRecipientAccount };

export interface AccessDeviationRecipientResolutionProps {
  deviation: AccessDeviation;
  disabled?: boolean;
  onResolve: ResolveRecipientAccountHandler;
  onSuccess?: () => void;
  onClose: () => void;
}
export function AccessDeviationRecipientResolution({
  deviation: initialDeviation,
  disabled = false,
  onResolve,
  onSuccess,
  onClose,
}: AccessDeviationRecipientResolutionProps) {
  const [deviation] = useState(initialDeviation);
  const [saving, setSaving] = useState(false);
  const [accountsOpen, setAccountsOpen] = useState(false);
  const [slowLoading, setSlowLoading] = useState(false);
  useEffect(() => {
    const timer = window.setTimeout(() => setSlowLoading(true), 400);
    return () => window.clearTimeout(timer);
  }, []);
  useEscapeKey(() => setAccountsOpen(false), accountsOpen);
  const { data: timeZone } = useSystemTimeZone();
  const {
    accountId,
    reason,
    errors,
    candidates,
    handleAccountChange,
    handleSubmit,
    canResolve,
    loadingCandidates,
    candidatesError,
    refreshCandidates,
    causes,
    loadingCauses,
    initialLoadingCandidates,
    initialLoadingCauses,
    causesError,
    retryCauses,
  } = useAccessDeviationResolutionForm({
    deviation,
    disabled: disabled || saving,
    onResolve: async (...args) => { setSaving(true); try { await onResolve(...args); } finally { setSaving(false); } },
    onSuccess: () => { guard.markSaved(); onSuccess?.(); },
  });

  const guard = useUnsavedChangesGuard(accountId !== '' || reason !== '', saving, {
    registerBeforeClose: false, blockStateChanges: true, blockSearchChanges: true, preventExitWhileSaving: true,
  });
  const close = () => { void guard.discardThen(onClose); };
  const hasDiagnostics = Boolean(
    deviation.description || deviation.recommendedAction || deviation.resolutionNotes,
  );
  const selectedAccount = candidates.find(account => account.id === accountId);
  const personNavigation = deviation.personId
    ? entityListNavigation({ kind: 'person', id: String(deviation.personId) })
    : null;
  const requiredDestination = [deviation.applicationLabel, deviation.technicalPlatformLabel]
    .filter((value): value is string => Boolean(value?.trim()))
    .join(' · ');

  const diagnosticBlock = hasDiagnostics && (
    <FormSection title="Diagnóstico" className="border-t border-soft pt-4">
    <div className="flex flex-col gap-2 text-sm text-secondary-color leading-relaxed">
      {deviation.description && (
        <p>{deviation.description}</p>
      )}
      {deviation.recommendedAction && (
        <p>
          <span className="font-medium text-primary-color">Acción recomendada: </span>
          {translateDeviationValue(deviation.recommendedAction)}
        </p>
      )}
      {deviation.resolutionNotes && (
        <p>
          <span className="font-medium text-primary-color">Notas de resolución: </span>
          {deviation.resolutionNotes}
        </p>
      )}
    </div>
    </FormSection>
  );

  if (!canResolve) return null;

  // Una sola carga inicial estable: el modal aparece cuando ya tiene su contenido.
  // Sólo si la carga demora se muestra un spinner, para evitar parpadeos de alto.
  const initialLoading = initialLoadingCauses || initialLoadingCandidates;
  if (initialLoading && !slowLoading) return null;

  return (
    <ActionModalLayout open title="Resolver cuenta receptora" onClose={close} isSubmitting={saving}
      modalWidth="standard" bodyClassName="max-h-[65vh] overflow-y-auto"
      subtitle="Elegí una Cuenta del Conector y Conexión Técnica de destino."
      footer={<><Button variant="ghost" onClick={close} disabled={saving}>Cancelar</Button>
        <Button onClick={() => void handleSubmit()}
          disabled={disabled || saving || initialLoadingCandidates || initialLoadingCauses || causesError || !!candidatesError || !accountId}>Guardar</Button></>}>

      <FeedbackMessages messages={[{ key: 'version', variant: 'error', value: errors.version }]} />
      {initialLoading ? (
        <div role="status" aria-label="Cargando cuentas compatibles" className="flex min-h-40 items-center justify-center text-secondary-color">
          <Loader2 className="size-5 animate-spin" />
        </div>
      ) : <>
      {causesError && <div className="flex items-center gap-2">
        <p role="alert" className="text-xs text-destructive">No se pudieron consultar las operaciones de origen.</p>
        <Button size="sm" variant="ghost" onClick={() => void retryCauses()} disabled={loadingCauses}>Reintentar</Button>
      </div>}
      {causes.length > 0 && <FormSection title="Operaciones con acceso pendiente">
        <ul aria-label="Operaciones con acceso pendiente" className="m-0 list-none divide-y divide-[var(--border-soft)] rounded-lg border border-soft p-0">
        {causes.map(cause => <li key={cause.id} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1 px-3 py-2.5">
          <Link className="text-xs font-medium text-blue-600 hover:underline" {...workerOperationNavigation(cause.originTaskId)}>Ver operación de origen</Link>
          <span className="text-xs text-secondary-color">{timeZone ? `${formatUtcInSystemTimeZone(cause.effectiveAt, timeZone.ianaId)} · ` : ''}
          {cause.grantTargetCount} {cause.grantTargetCount === 1 ? 'destino de alta' : 'destinos de alta'}</span>
        </li>)}
      </ul></FormSection>}
      {candidatesError && <div className="flex items-center gap-2">
        <p role="alert" className="text-xs text-destructive">{candidatesError}</p>
        <Button size="sm" variant="ghost" onClick={refreshCandidates} disabled={loadingCandidates}>Reintentar</Button>
      </div>}
      {candidates.length === 0 ? (
        <div className="flex flex-col gap-4">
          <EmptyState
            size="sm"
            icon={<UserX className="size-8 stroke-1" />}
            title="No hay una Cuenta para elegir"
            description={<>No hay cuentas activas compatibles con el destino requerido{requiredDestination ? ` (${requiredDestination})` : ''}. Creá o activá una desde la{' '}
              {personNavigation ? <Link
                to={personNavigation.to}
                state={{ ...personNavigation.state, personTab: 'accounts' }}
                className="font-medium text-blue-600 underline decoration-blue-600/40 underline-offset-2 hover:decoration-blue-600"
              >Identidad</Link> : 'Identidad'} antes de resolver el desvío.</>}
          />
          {diagnosticBlock}
        </div>
      ) : (
        <form onSubmit={handleSubmit} noValidate className="flex flex-col gap-4">
          <FormLayout.Item
            label="Cuenta receptora"
            required
            htmlFor="recipient-account-choice"
            hint="Las Cuentas se distinguen por nombre, dominio, Conector y Conexión Técnica."
            error={errors.accountId}
          >
            <Select
              open={accountsOpen}
              value={accountId}
              onValueChange={handleAccountChange}
              onOpenChange={open => { setAccountsOpen(open); if (open) refreshCandidates(); }}
              disabled={disabled || saving}
            >
              <SelectTrigger
                id="recipient-account-choice"
                className={cn(
                  'h-10 w-full text-sm',
                  errors.accountId && '!border-destructive',
                )}
              >
                <SelectValue placeholder="Seleccionar cuenta" />
              </SelectTrigger>
              <SelectContent>
                {candidates.map((account) => {
                  const id = String(account.id);
                  const label = [account.domain ? `${account.domain}\\${account.username}` : account.username,
                    account.connectorName, account.technicalConnectionName].join(' · ');
                  return <SelectItem key={id} value={id}>{label}</SelectItem>;
                })}
              </SelectContent>
            </Select>
          </FormLayout.Item>
          {selectedAccount && <LogicalAccountDestination connectorName={selectedAccount.connectorName}
            technicalConnectionName={selectedAccount.technicalConnectionName} accountLabel="Cuenta elegida"
            accountName={selectedAccount.domain ? `${selectedAccount.domain}\\${selectedAccount.username}` : selectedAccount.username} />}
          {diagnosticBlock}
        </form>
      )}
      </>}
    </ActionModalLayout>
  );
}
