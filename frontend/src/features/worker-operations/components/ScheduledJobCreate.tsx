import { useResourcePermission } from '@/features/auth/AuthContext';
import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import { useScheduledJobForm } from '../hooks/useScheduledJobForm';
import { useCreateScheduledJob } from '../hooks/useCreateScheduledJob';
import { ScheduledJobForm } from './ScheduledJobForm';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useState } from 'react';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useScheduledJobReasonPolicies } from '../hooks/useScheduledJobReasonPolicies';

export interface ScheduledJobCreateProps {
  onClose?: () => void;
}

export function ScheduledJobCreate({ onClose }: ScheduledJobCreateProps) {
  const canActivate = useResourcePermission('ScheduledJob.Activate');
  const { data: systemTimeZone } = useSystemTimeZone();
  const form = useScheduledJobForm({
    initialJob: null,
    initiallyEnabled: canActivate,
    jobType: 'ConnectorRead',
    systemTimeZone,
  });

  const { createAsync, isPending } = useCreateScheduledJob();
  const [reason, setReason] = useState('');
  const resolveReasonPolicy = useScheduledJobReasonPolicies();
  const guard = useUnsavedChangesGuard(form.isDirty || Boolean(reason), isPending, { blockStateChanges: true });

  const handleSave = async (): Promise<boolean> => {
    if (!form.validate()) return false;
    try {
      const payload = form.buildCreatePayload('CONNECTOR_READ');
      if (!canActivate) payload.isEnabled = false;
      const policy = resolveReasonPolicy(['Create']);
      if (!policy) return false;
      const operationReason = await confirmOperationReason('create', policy, reason, setReason, {
        message: `¿Querés crear el proceso programado «${payload.name}»?`, confirmLabel: 'Crear', cancelLabel: 'Volver',
      });
      if (operationReason === null) return false;
      await createAsync({ ...payload, operationReason });
      guard.markSaved();
      onClose?.();
      return true;
    } catch {
      return false;
    }
  };

  return (
    <CreateDetailPanel
      saveLabel="Crear"
      cancelLabel="Cancelar"
      isSaving={isPending}
      onSave={handleSave}
      onCancel={onClose ? () => { void guard.discardThen(onClose); } : undefined}
    >
      <ScheduledJobForm
        values={form.values}
        errors={form.errors}
        disabled={isPending}
        jobType="ConnectorRead"
        timeZoneLabel={systemTimeZone?.ianaId}
        onNameChange={form.setName}
          onNotificationRecipientChange={form.setNotificationRecipientUserIds}
        onConnectorChange={form.setConnectorId}
        onScheduleTypeChange={form.setScheduleType}
        onEnabledChange={form.setIsEnabled}
        enabledChangeDisabled={!canActivate}
        onStartDateChange={form.setStartDate}
        onStartTimeChange={form.setStartTime}
        onMonthDayChange={form.setMonthDay}
        onToggleWeekDay={form.toggleWeekDay}
      />
    </CreateDetailPanel>
  );
}
