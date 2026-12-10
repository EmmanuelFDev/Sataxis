import { useEffect, useRef, useState } from 'react';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import Button from '@/components/ui/AxisButton/Button';
import { LocalDateTimePicker } from '@/components/ui/LocalDateTimePicker';
import { FormLayout } from '@/shared/ui/FormLayout';
import { LoadingState } from '@/shared/ui/LoadingState/LoadingState';
import { useSystemTimeZone, utcToSystemDateTimeInput, systemTimeZoneLabel } from '@/services/systemTimeZone';
import type { CampaignRow } from '../../certificationProcessModel';
import { useCertificationDraftQuery } from '../../hooks/useCertificationDraftQuery';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';

export interface ScheduleCampaignDialogProps {
  open: boolean;
  campaign: CampaignRow | null;
  onClose: () => void;
  onConfirm: (campaign: CampaignRow, startAt: string, reason: string) => Promise<void>;
  isProcessing?: boolean;
}

function validLocalDateTime(value: string) {
  const match = /^(\d{4}-\d{2}-\d{2})T(\d{2}):(\d{2})/.exec(value);
  return Boolean(match);
}

export function ScheduleCampaignDialog({
  open,
  campaign,
  onClose,
  onConfirm,
  isProcessing = false,
}: ScheduleCampaignDialogProps) {
  const systemTimeZoneQuery = useSystemTimeZone();
  const systemTimeZone = systemTimeZoneQuery.data;
  const draftQuery = useCertificationDraftQuery(open ? campaign?.id ?? null : null, 'edit');
  const schedulePolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'Schedule' });
  const createPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'Create' });
  const draft = draftQuery.draftData;
  const [startAt, setStartAt] = useState('');
  const [error, setError] = useState('');
  const initial = useRef<{ campaign: CampaignRow; startAt: string } | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const submittingRef = useRef(false);
  const busy = isProcessing || submitting;
  const dirty = Boolean(open && initial.current && startAt !== initial.current.startAt);
  const guard = useUnsavedChangesGuard(dirty, open && busy, {
    blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false, preventExitWhileSaving: true,
  });
  const requestClose = () => {
    if (!submittingRef.current && !isProcessing) void guard.discardThen(onClose);
  };

  useEffect(() => {
    if (!open) {
      initial.current = null;
      setStartAt('');
      setError('');
      return;
    }
    if (open && campaign && systemTimeZone && draft?.canEdit && !initial.current) {
      const currentStart = utcToSystemDateTimeInput(new Date(), systemTimeZone.ianaId);
      const savedStart = draft.campaign.startAt
        ? utcToSystemDateTimeInput(draft.campaign.startAt, systemTimeZone.ianaId)
        : currentStart;
      initial.current = {
        campaign: { ...campaign, rowVersion: draft.campaign.rowVersion },
        startAt: savedStart,
      };
      setStartAt(savedStart);
      setError(savedStart < currentStart
        ? 'El horario guardado ya venció. Elegí una nueva fecha y hora para programar la campaña.' : '');
    }
  }, [open, campaign, systemTimeZone, draft]);

  const selectedCampaign = initial.current?.campaign ?? campaign;
  if (!selectedCampaign) return null;

  const handleConfirm = async () => {
    if (!systemTimeZone || !initial.current || isProcessing || submittingRef.current) return;
    const currentStart = utcToSystemDateTimeInput(new Date(), systemTimeZone.ianaId);

    if (!startAt || !validLocalDateTime(startAt)) {
      setError('Ingresá una fecha y hora programada válida.');
      return;
    }
    if (startAt < currentStart) {
      setError('Ingresá una fecha y hora del minuto actual o futura.');
      return;
    }

    const policies = [schedulePolicy, createPolicy];
    if (policies.some(policy => !policy.isReady || !policy.operationReasonMode)) return;
    const reason = await confirmOperationReason('edit', {
      mode: policies.some(policy => policy.operationReasonMode === 'Required') ? 'Required'
        : policies.some(policy => policy.operationReasonMode === 'Optional') ? 'Optional' : 'Hidden',
      requiredByApproval: policies.some(policy => policy.operationReasonRequiredByApproval === true),
    }, '', () => {}, {
      title: 'Programar campaña', message: `¿Programar la campaña ${selectedCampaign.name}?`, confirmLabel: 'Programar',
    });
    if (reason === null) return;

    submittingRef.current = true;
    setSubmitting(true);
    try {
      await onConfirm(selectedCampaign, startAt, reason);
      guard.markSaved();
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Error al programar la campaña.');
    } finally {
      submittingRef.current = false;
      setSubmitting(false);
    }
  };

  const tzNotice = systemTimeZone ? systemTimeZoneLabel(systemTimeZone) : 'la zona horaria del sistema';
  const loadError = !initial.current && (draftQuery.isError
    ? draftQuery.error?.message || 'No se pudo cargar la programación guardada.'
    : draft && !draft.canEdit ? draft.editBlockReason || 'La campaña ya no está disponible para programar.' : '');

  return (
    <ActionModalLayout
      open={open}
      onClose={requestClose}
      isSubmitting={busy}
      title="Programar campaña"
      subtitle={`Campaña: ${selectedCampaign.name}`}
      modalWidth="md"
      footer={
        <div className="flex items-center justify-end gap-2 w-full">
          <Button variant="ghost" onClick={requestClose} disabled={busy}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={() => void handleConfirm()} disabled={busy || !initial.current}>
            Programar
          </Button>
        </div>
      }
    >
      <div className="flex flex-col gap-4 py-2">
        <p className="text-sm text-secondary-color">
          Configurá la fecha y hora de inicio en {tzNotice}.
        </p>
        {draftQuery.isLoading && !initial.current && <LoadingState title="Cargando programación guardada…" />}
        {draftQuery.isError && !initial.current && (
          <Button variant="ghost" onClick={() => void draftQuery.refetch()}>Reintentar</Button>
        )}

        <FormLayout>
          <FormLayout.Item label="Fecha y hora programada" required error={loadError || error}>
            <LocalDateTimePicker
              value={startAt}
              disabled={busy || !initial.current}
              onChange={(next) => {
                setStartAt(next);
                setError('');
              }}
              error={Boolean(loadError || error)}
            />
          </FormLayout.Item>
        </FormLayout>
      </div>
    </ActionModalLayout>
  );
}
