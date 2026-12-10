import { Button } from '@/components/ui/button';
import { useQuery } from '@tanstack/react-query';
import { useEffect, useId, useState } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import type { UseAccessDeviationActionFormOptions } from '../hooks/useAccessDeviationActionForm';
import { useAccessDeviationActionForm } from '../hooks/useAccessDeviationActionForm';
import { canResolveRecipientAccount } from '../hooks/useAccessDeviationResolutionForm';
import { getDeviationRecipientCauses } from '../api/accessDeviationsRepository';
import { LogicalAccountRecipientUserSelect } from './LogicalAccountRecipientUserSelect';
import { FormLayout } from '@/shared/ui/FormLayout';

export function AccessDeviationActionForm({ title, onClose, onSuccess, ...props }: UseAccessDeviationActionFormOptions & {
  title: string; onClose: () => void;
}) {
  const readCauses = props.action === 'assign' && canResolveRecipientAccount(props.deviation);
  const assigneeField = useId();
  const causes = useQuery({
    ...DOMAIN_QUERIES.accessDeviations.select,
    queryKey: [...DOMAIN_QUERIES.accessDeviations.keys.select, 'recipient-causes', props.deviation.id],
    queryFn: ({ signal }) => getDeviationRecipientCauses(props.deviation.id, signal), enabled: readCauses, refetchOnMount: 'always',
  });
  const [hasRecordedCause, setHasRecordedCause] = useState<boolean | null>(null);
  useEffect(() => {
    if (readCauses && hasRecordedCause === null && causes.isSuccess && !causes.isFetching)
      setHasRecordedCause(causes.data.length > 0);
  }, [readCauses, hasRecordedCause, causes.isSuccess, causes.isFetching, causes.data]);
  const readingAssignment = readCauses && hasRecordedCause === null;
  const assignRecipient = hasRecordedCause === true;
  const form = useAccessDeviationActionForm({
    ...props, assignRecipient, disabled: props.disabled || readingAssignment,
    onSuccess: () => { guard.markSaved(); onSuccess?.(); }
  });
  const guard = useUnsavedChangesGuard(form.isDirty, form.isSubmitting, {
    registerBeforeClose: false, blockStateChanges: true, blockSearchChanges: true, preventExitWhileSaving: true,
  });
  const close = () => { void guard.discardThen(onClose); };
  return <ActionModalLayout open title={title} onClose={close} isSubmitting={form.isSubmitting}
    footer={<>
      <Button variant="ghost" onClick={close} disabled={form.isSubmitting}>Cancelar</Button>
      <Button onClick={() => void form.handleSubmit()} disabled={props.disabled || readingAssignment || form.isSubmitting}>Guardar</Button>
    </>}>
    {props.deviation.accountLabel || props.deviation.roleLabel || props.deviation.permissionLabel && <p className="text-sm text-primary-color">{props.deviation.accountLabel} · {props.deviation.roleLabel || props.deviation.permissionLabel}</p>}

    {readingAssignment && causes.isError && <div role="alert">
      <p>No se pudo consultar la causa de la incidencia.</p>
      <Button variant="outline" onClick={() => void causes.refetch()}>Reintentar</Button>
    </div>}
    {assignRecipient ? <FormLayout.Item label="Usuario responsable" htmlFor={assigneeField}>
      <LogicalAccountRecipientUserSelect value={form.assigneeId} onChange={form.setAssigneeId}
        id={assigneeField} label="Usuario responsable" currentLabel={form.assigneeId === props.deviation.assignedSysUserId
          ? props.deviation.assignedSysUserLabel : null}
        allowUnassigned disabled={form.isSubmitting || props.disabled} />
    </FormLayout.Item>
      : <></>}

  </ActionModalLayout>;
}
