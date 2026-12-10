import { useResourcePermission } from '@/features/auth/AuthContext';
import { useEffect, useState } from 'react';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import type { EntityId } from '@/shared/entityId';
import { useScheduledJobQuery } from '../hooks/useScheduledJobQuery';
import { useScheduledJobForm } from '../hooks/useScheduledJobForm';
import { useUpdateScheduledJob } from '../hooks/useUpdateScheduledJob';
import { definitionFor, resultLocationFor } from '../domain/scheduledJobPresentation';
import { ScheduledJobForm } from './ScheduledJobForm';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { hasActiveGovernedEntityWork } from '@/shared/governed-operations/governedEntityState';
import { deletionPendingOf } from '@/utils/display';
import type { ScheduledJob } from '../domain/scheduledJob.types';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { scheduledJobPatch } from '../api/scheduledJobUpdate';
import { useScheduledJobReasonPolicies, type ScheduledJobReasonOperation } from '../hooks/useScheduledJobReasonPolicies';

export interface ScheduledJobEditProps {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  onClose?: () => void;
}

export function ScheduledJobEdit({
  id,
  isEditing: initialIsEditing = false,
  onIsEditingChange,
  onClose,
}: ScheduledJobEditProps) {
  const [internalEditing, setInternalEditing] = useState(initialIsEditing);
  const { data: systemTimeZone } = useSystemTimeZone();
  const detail = useScheduledJobQuery(id);
  const fresh = useFreshDetailForEdit(String(id), detail.query);
  const job = fresh.item ?? null;
  const blocked = (current: ScheduledJob) => hasActiveGovernedEntityWork(current) || deletionPendingOf(current);
  const isLocked = Boolean(job && blocked(job));
  const canUpdate = useResourcePermission('ScheduledJob.UpdateAttributes');
  const canEdit = canUpdate && job?.canConfigureReport !== false;
  const canActivate = useResourcePermission('ScheduledJob.Activate');
  const canDeactivate = useResourcePermission('ScheduledJob.Deactivate');
  const { baseline, prepareEditing } = useEditBaseline(job, { isEditing: internalEditing });
  useFreshExternalEdit(fresh.beginEdit, prepareEditing, blocked);

  const form = useScheduledJobForm({
    initialJob: baseline,
    jobType: job?.jobType ?? 'ConnectorRead',
    systemTimeZone,
  });

  const { updateAsync, isPending } = useUpdateScheduledJob();
  const [reason, setReason] = useState('');
  const resolveReasonPolicy = useScheduledJobReasonPolicies();
  const guard = useUnsavedChangesGuard(internalEditing && (form.isDirty || Boolean(reason)), isPending);

  useEffect(() => {
    setInternalEditing(initialIsEditing);
  }, [id, initialIsEditing]);

  const handleEditingChange = (value: boolean) => {
    setInternalEditing(value);
    onIsEditingChange?.(value);
  };

  const handleSave = async (): Promise<boolean> => {
    if (!baseline || !canEdit) return false;
    if (isLocked) return false;
    if (!form.validate()) return false;

    try {
      const changes = form.buildUpdateChanges(baseline);
      const patch = scheduledJobPatch(baseline, changes);
      if (patch) {
        const operations: ScheduledJobReasonOperation[] = [];
        if (Object.keys(patch.changes).some(key => key !== 'isEnabled')) operations.push('UpdateAttributes');
        if (patch.changes.isEnabled !== undefined) operations.push(patch.changes.isEnabled ? 'Activate' : 'Deactivate');
        const policy = resolveReasonPolicy(operations);
        if (!policy) return false;
        const operationReason = await confirmOperationReason('edit', policy, reason, setReason, {
          message: `¿Querés guardar los cambios del proceso programado «${baseline.name}»?`,
          confirmLabel: 'Guardar', cancelLabel: 'Volver',
        });
        if (operationReason === null) return false;
        await updateAsync({ original: baseline, changes, operationReason });
      }
      guard.markSaved();
      setInternalEditing(false);
      return true;
    } catch {
      return false;
    }
  };

  const definition = job ? definitionFor(job) : null;
  const resultLoc = job ? resultLocationFor(job) : '';

  const isFormDisabled = !canEdit || !internalEditing || isLocked || isPending;

  return (
    <EditableDetailPanel
      item={job}
      isLoading={fresh.isLoading || (!job && !fresh.isError)}
      isError={fresh.isError}
      errorMessage={detail.error}
      isEditing={canEdit && internalEditing && !isLocked}
      onIsEditingChange={val => {
        if (val && !canEdit) return;
        if (val && !internalEditing) void fresh.beginEdit(prepareEditing, handleEditingChange, blocked);
        else if (!isLocked) handleEditingChange(val);
      }}
      canEdit={canEdit}
      editDisabled={isLocked}
      editTooltip={
        job?.canConfigureReport === false
          ? 'Falta permiso para exportar la fuente de este proceso.'
          : isLocked
          ? 'El proceso tiene una operación gobernada pendiente y no puede editarse.'
          : 'Editar programación'
      }
      canDelete={false}
      isSaving={isPending}
      onSave={handleSave}
      onCancel={async () => {
        if (!(await guard.confirmDiscard())) return false;
        guard.markSaved();
        form.reset();
        if (!onClose) return true;
        onClose();
        return false;
      }}
      aside={
        definition ? (
          <div className="flex flex-col gap-1 text-xs text-secondary-color">
            <div>
              <span className="font-semibold text-primary-color">Módulo: </span>
              {definition.modulo}
            </div>
            <div>
              <span className="font-semibold text-primary-color">Resultado: </span>
              {resultLoc}
            </div>
          </div>
        ) : null
      }
    >
      {() => (
        <ScheduledJobForm
          values={form.values}
          errors={form.errors}
          disabled={isFormDisabled}
          scheduledJobId={String(id)}
          jobType={job?.jobType ?? 'ConnectorRead'}
          connectorSelectedOption={
            job?.connectorId && job.connectorName
              ? {
                  id: job.connectorId,
                  name: job.connectorName,
                }
              : null
          }
          timeZoneLabel={systemTimeZone?.ianaId}
          governedOperations={job?.governedOperations ?? []}
          pendingOperations={job?.pendingOperations}
          onNameChange={form.setName}
          onNotificationRecipientChange={form.setNotificationRecipientUserIds}
          onConnectorChange={form.setConnectorId}
          onScheduleTypeChange={form.setScheduleType}
          onEnabledChange={form.setIsEnabled}
          enabledChangeDisabled={job?.isEnabled ? !canDeactivate : !canActivate}
          onStartDateChange={form.setStartDate}
          onStartTimeChange={form.setStartTime}
          onMonthDayChange={form.setMonthDay}
          onToggleWeekDay={form.toggleWeekDay}
        />
      )}
    </EditableDetailPanel>
  );
}
