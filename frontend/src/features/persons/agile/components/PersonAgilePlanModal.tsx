import { confirmFormSubmission } from '@/shared/forms/confirmFormSubmission';
import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ActionModalLayout } from '@/shared/ui/Modal';
import { FormItem } from '@/shared/ui/FormLayout';
import { InstantPicker } from '@/components/ui/InstantPicker';
import { Button } from '@/components/ui/button';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { isExactInstant } from '@/services/exactSystemTime';
import { api } from '@/services/api';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import type { PersonAgileRoleAssignmentItem } from '../domain/personAgileAssignment.types';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies } from '@/shared/governed-operations/confirmOperationReason';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import { useGeneralOperationReasonMode } from '@/shared/governed-operations/useGeneralOperationReasonMode';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { AgileAssignmentValidityWarning } from './AgileAssignmentValidityWarning';
import { governedModelTaskFeedback, type GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import type { LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';
import { useFormalLogicalAccountReview } from '../../organization/hooks/useFormalLogicalAccountReview';
import { LogicalAccountReviewButton, useFormalLogicalAccountStepView } from '../../organization/components/FormalLogicalAccountReview';

export type AgilePlanAction = 'close' | 'cancelclosure' | 'cancel' | 'cancelproposal' | 'editvalidity';

const assignmentModes = ['Permanente', 'Temporal', 'Suplencia', 'Excepción'];

function compareBounds(left: string, right: string, openIsLater: boolean): number {
  if (left === right) return 0;
  if (!left || !right) return (left ? -1 : 1) * (openIsLater ? 1 : -1);
  const milliseconds = Date.parse(left) - Date.parse(right);
  if (!Number.isFinite(milliseconds)) return left.localeCompare(right);
  const fraction = (value: string) => (value.match(/\.(\d+)/)?.[1] ?? '').padEnd(7, '0');
  return milliseconds || fraction(left).localeCompare(fraction(right));
}

export function PersonAgilePlanModal({ assignment: initialAssignment, action, taskId, exclusions, onClose }: {
  assignment: PersonAgileRoleAssignmentItem; action: AgilePlanAction; taskId?: string; exclusions?: string; onClose: () => void;
}) {
  const [assignment] = useState(initialAssignment);
  const [effectiveAt, setEffectiveAt] = useState('');
  const [reason, setReason] = useState('');
  const editing = action === 'editvalidity';
  const [assignmentMode, setAssignmentMode] = useState(assignment.assignmentMode);
  const [validFrom, setValidFrom] = useState(assignment.validFrom ?? '');
  const [end, setEnd] = useState(assignment.validTo ?? '');
  const validTo = assignmentMode === 'Permanente' ? '' : end;
  const startChange = compareBounds(validFrom, assignment.validFrom ?? '', false);
  const endChange = compareBounds(validTo, assignment.validTo ?? '', true);
  const validityChanged = startChange !== 0 || endChange !== 0 || assignmentMode !== assignment.assignmentMode;
  const removesTime = startChange > 0 || endChange < 0;
  const addsTime = startChange < 0 || endChange > 0;
  const removePolicy = useActionExecutionPolicy({ entityType: 'Person', operationType: `RemoveAgileAssignmentIn${assignment.structureType}` });
  const extendPolicy = useActionExecutionPolicy({ entityType: 'Person', operationType: `ExtendAgileAssignmentIn${assignment.structureType}` });
  const policies = editing
    ? [...(removesTime ? [removePolicy] : []), ...(addsTime || !removesTime ? [extendPolicy] : [])]
    : [action === 'close' || action === 'cancel' ? removePolicy : extendPolicy];
  const generalReasonMode = useGeneralOperationReasonMode();
  const reasonPolicy = action === 'cancelproposal'
    ? generalReasonMode ? { mode: generalReasonMode, requiredByApproval: false } : null
    : combineOperationReasonPolicies(policies);
  const queryClient = useQueryClient();
  const { notifySuccess } = useToastNotification();
  const accountReview = useFormalLogicalAccountReview();
  const accountStepView = useFormalLogicalAccountStepView({
    rows: accountReview.rows,
    previous: accountReview.previous,
    complete: accountReview.complete,
    step1Label: 'Vigencia',
  });
  const [previewing, setPreviewing] = useState(false);
  const [previewError, setPreviewError] = useState<string | null>(null);
  const url = `/api/agile/personroleassignments/${assignment.id}/${action}`;
  const payload = { rowVersion: assignment.rowVersion, reason: reasonPolicy?.mode === 'Hidden' ? '' : reason,
    effectiveAt: action === 'close' ? effectiveAt : undefined,
    validity: editing ? { assignmentMode, validFrom, validTo: validTo || null } : undefined };
  const mutation = useMutation({
    mutationFn: (decisions?: LogicalAccountRequirementDecision[]) => {
      if (action === 'cancelproposal') {
        return api.post<GovernedModelTaskResult & { message?: string }>(`/api/accesschangetasks/${taskId}/revert`, { operationReason: reason });
      }
      return api.post<GovernedModelTaskResult & { message?: string }>(url,
        editing ? { ...payload, logicalAccountDecisions: decisions } : payload);
    },
    onSuccess: async response => {
      await invalidateOrganizationCatalogs(queryClient, ['persons', 'agile', 'technicalRoles', 'technicalPermissions']);
      await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.personAgileRoleAssignments.keys.byPerson(String(assignment.personId)) });
      notifySuccess(response.message ?? (action === 'cancelproposal' ? 'Se canceló la propuesta pendiente.'
        : governedModelTaskFeedback(response)));
      guard.markSaved();
      onClose();
    },
  });
  const saving = previewing || mutation.isPending;
  const busy = saving || accountReview.rows !== null;
  const guard = useUnsavedChangesGuard(Boolean(reason || effectiveAt || editing && validityChanged || accountReview.hasChanges), saving,
    { registerBeforeClose: false, blockStateChanges: true, blockSearchChanges: editing });
  const close = () => { if (!busy) void guard.discardThen(onClose); };
  const invalid = !reasonPolicy || (reasonPolicy.mode === 'Required' && !reason.trim()) || reason.length > 4000 || busy
    || (action === 'cancelproposal' ? !taskId : !assignment.rowVersion)
    || (editing && (!validityChanged || !assignmentModes.includes(assignmentMode) || !isExactInstant(validFrom)
      || (assignmentMode !== 'Permanente' && (!isExactInstant(validTo) || compareBounds(validTo, validFrom, true) <= 0))))
    || (action === 'close' && (!isExactInstant(effectiveAt) || Date.parse(effectiveAt) <= Date.now()
      || Boolean(assignment.validFrom && Date.parse(effectiveAt) <= Date.parse(assignment.validFrom))
      || Boolean(assignment.validTo && Date.parse(effectiveAt) >= Date.parse(assignment.validTo))));
  const save = async () => {
    if (invalid) return;
    if (!editing) {
      mutation.mutate(undefined);
      return;
    }
    setPreviewError(null);
    mutation.reset();
    setPreviewing(true);
    try {
      const rows = await api.post<LogicalAccountRequirementPreview[]>(`${url}/accountpreview`, payload, { query: true });
      const review = accountReview.review(rows);
      setPreviewing(false);
      const decisions = await review;
      if (decisions === null) return;
      setPreviewing(true);
      const accountSummary = accountReview.describe(decisions);
      const confirmed = !accountSummary || await confirmFormSubmission('edit', {
        message: accountSummary,
      });
      setPreviewing(false);
      if (confirmed) mutation.mutate(decisions);
    } catch (error) {
      setPreviewError(error instanceof Error ? error.message : 'No se pudo consultar las Cuentas requeridas.');
      setPreviewing(false);
    }
  };
  return <ActionModalLayout open onClose={close} isSubmitting={busy} modalHeight="auto" activeStepView={accountStepView}
    title={editing ? 'Editar vigencia de la asignación Agile' : action === 'close' ? 'Finalizar asignación Agile'
      : action === 'cancelclosure' ? 'Cancelar finalización Agile' : 'Cancelar asignación o cambio Agile'}
    subtitle={`${assignment.structureName} · ${assignment.agileRoleName}`}
    footer={<><LogicalAccountReviewButton visible={accountReview.hasReviewedAccounts} disabled={busy} onReview={accountReview.reconsider} />
      <Button variant="ghost" onClick={close} disabled={busy}>Cancelar</Button>
      <Button disabled={invalid} onClick={() => { void save(); }}>Guardar</Button></>}>
    <div className="flex flex-col gap-3">
      {action === 'cancel' && exclusions && <p className="rounded-md bg-muted/50 p-3 text-sm">
        {exclusions}. Se descartarán las altas y los retiros preparados para esta asignación. Las exclusiones anteriores se conservan.
      </p>}
      {editing && <>
        <FormItem label="Modalidad" required>
          <Select value={assignmentMode} onValueChange={setAssignmentMode} disabled={busy}>
            <SelectTrigger><SelectValue placeholder="Seleccionar modalidad" /></SelectTrigger>
            <SelectContent>{assignmentModes.map(mode => <SelectItem key={mode} value={mode}>{mode}</SelectItem>)}</SelectContent>
          </Select>
        </FormItem>
        <FormItem label="Fecha y hora desde" required>
          <InstantPicker value={validFrom} onChange={setValidFrom} required disabled={busy} />
        </FormItem>
        {assignmentMode !== 'Permanente' && <FormItem label="Fecha y hora hasta (fin exclusivo)" required>
          <InstantPicker value={validTo} onChange={setEnd} required disabled={busy} />
        </FormItem>}
        {(assignmentMode === 'Permanente' || validTo) && <AgileAssignmentValidityWarning
          structureType={assignment.structureType} structureId={assignment.structureId} agileRoleId={assignment.agileRoleId}
          validFrom={validFrom} validTo={validTo} />}
      </>}
      {action === 'close' && <FormItem label="Fecha y hora de finalización" required>
        <InstantPicker value={effectiveAt} onChange={setEffectiveAt} required disabled={busy} />
      </FormItem>}
      {reasonPolicy && <OperationReasonField id="person-agile-plan-reason" mode={reasonPolicy.mode}
        requiredByApproval={reasonPolicy.requiredByApproval} value={reason} onChange={setReason}
        disabled={busy} />}
      <p className="text-xs text-secondary-color">{action === 'cancelclosure'
        ? 'Se recuperará el fin anterior al cierre programado. Si el rango se definió al asignar, quedará sin fin. Se validan nuevamente la estructura, el Rol y los solapamientos.'
        : action === 'cancelproposal' ? 'Se cancelará la propuesta todavía no aplicada.'
          : 'La vigencia cambia cuando el Worker aplica la solicitud aprobada. El historial se conserva.'}</p>
      {(previewError || mutation.error) && <p role="alert" className="text-xs text-destructive">{previewError ?? mutation.error?.message}</p>}
    </div>
  </ActionModalLayout>;
}
