import { useEffect, useRef, useState } from 'react';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import Button from '@/components/ui/AxisButton/Button';
import { LocalDateTimePicker } from '@/components/ui/LocalDateTimePicker';
import { FormLayout } from '@/shared/ui/FormLayout';
import { useSystemTimeZone, utcToSystemDateTimeInput, systemTimeZoneLabel } from '@/services/systemTimeZone';
import type { CampaignRow } from '../../certificationProcessModel';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';

export interface ReprogramCampaignDialogProps {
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

export function ReprogramCampaignDialog({
  open,
  campaign,
  onClose,
  onConfirm,
  isProcessing = false,
}: ReprogramCampaignDialogProps) {
  const systemTimeZoneQuery = useSystemTimeZone();
  const schedulePolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'Schedule' });
  const systemTimeZone = systemTimeZoneQuery.data;
  const [startAt, setStartAt] = useState('');
  const [reason, setReason] = useState('');
  const [error, setError] = useState('');
  const initial = useRef<{ campaign: CampaignRow; startAt: string } | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const submittingRef = useRef(false);
  const busy = isProcessing || submitting;
  const dirty = Boolean(open && initial.current && (startAt !== initial.current.startAt || reason !== ''));
  const guard = useUnsavedChangesGuard(dirty, open && busy, {
    blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false, preventExitWhileSaving: true,
  });
  const requestClose = () => {
    if (!submittingRef.current && !isProcessing) void guard.discardThen(onClose);
  };

  useEffect(() => {
    if (!open) initial.current = null;
    if (open && campaign && systemTimeZone && !initial.current) {
      const currentStart = campaign.startDate
        ? utcToSystemDateTimeInput(campaign.startDate, systemTimeZone.ianaId)
        : utcToSystemDateTimeInput(new Date(), systemTimeZone.ianaId);
      initial.current = { campaign, startAt: currentStart };
      setStartAt(currentStart);
      setReason('');
      setError('');
    }
  }, [open, campaign, systemTimeZone]);

  const selectedCampaign = initial.current?.campaign ?? campaign;
  if (!selectedCampaign) return null;

  const handleConfirm = async () => {
    if (!initial.current || isProcessing || submittingRef.current) return;
    if (!startAt || !validLocalDateTime(startAt)) {
      setError('Ingresá una nueva fecha y hora programada válida.');
      return;
    }
    if (!schedulePolicy.isReady || !schedulePolicy.operationReasonMode) return;
    const confirmedReason = await confirmOperationReason('edit', {
      mode: schedulePolicy.operationReasonMode,
      requiredByApproval: schedulePolicy.operationReasonRequiredByApproval === true,
    }, reason, setReason, {
      title: 'Confirmar reprogramación',
      message: `¿Reprogramar la campaña ${selectedCampaign.name}?`,
      confirmLabel: 'Reprogramar',
    });
    if (confirmedReason === null) return;

    submittingRef.current = true;
    setSubmitting(true);
    try {
      await onConfirm(selectedCampaign, startAt, confirmedReason);
      guard.markSaved();
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Error al reprogramar la campaña.');
    } finally {
      submittingRef.current = false;
      setSubmitting(false);
    }
  };

  const tzNotice = systemTimeZone ? systemTimeZoneLabel(systemTimeZone) : 'la zona horaria del sistema';

  return (
    <ActionModalLayout
      open={open}
      onClose={requestClose}
      isSubmitting={busy}
      title="Reprogramar campaña"
      subtitle={`Campaña: ${selectedCampaign.name}`}
      modalWidth="md"
      footer={
        <div className="flex items-center justify-end gap-2 w-full">
          <Button variant="ghost" onClick={requestClose} disabled={busy}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={() => void handleConfirm()} disabled={busy || !initial.current}>
            Reprogramar
          </Button>
        </div>
      }
    >
      <div className="flex flex-col gap-4 py-2">
        <p className="text-sm text-secondary-color">
          Configurá la nueva fecha y hora de inicio en {tzNotice}.
        </p>

        <FormLayout>
          <FormLayout.Item label="Nueva fecha y hora" required error={error}>
            <LocalDateTimePicker
              value={startAt}
              disabled={busy || !initial.current}
              onChange={(next) => {
                setStartAt(next);
                setError('');
              }}
            />
          </FormLayout.Item>

        </FormLayout>
      </div>
    </ActionModalLayout>
  );
}
