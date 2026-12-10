import { InlineExclusions, useExclusionDraft } from '../../access-exclusions/ExclusionEditor';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { useEffect, useRef, useState } from 'react';
import { Calendar } from 'lucide-react';
import { ActionModalLayout } from '@/shared/ui/Modal';
import { InstantPicker } from '@/components/ui/InstantPicker';
import { EffectiveInstantInput } from '@/components/ui/EffectiveInstantInput';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { FormItem } from '@/shared/ui/FormLayout';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import { useFormalLogicalAccountReview } from '../hooks/useFormalLogicalAccountReview';
import { LogicalAccountReviewButton, useFormalLogicalAccountStepView } from './FormalLogicalAccountReview';
import { SwitchLabel } from './PersonAssignPositionModal';
import { OrganizationUnitSelect } from '@/features/organization-units';
import { PositionSelect } from '@/features/positions';
import type { EntityId } from '@/shared/entityId';
import { formatUtcInSystemTimeZone, type SystemTimeZoneDescriptor } from '@/services/systemTimeZone';
import type { ActionExecutionMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import type { PersonOrganizationalAssignment, PersonOrganizationalMovement } from '../domain/personOrganization.types';
import { readPrimaryChangePeriodProblem } from '../domain/personPrimaryChangePeriodValidation';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { usePersonAssignmentActionValidation } from '../hooks/usePersonAssignmentActionValidation';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import type { ApprovalPreview } from '@/shared/governed-operations/approvalPreview';
import { previewManualReturnApproval, previewMovementApproval, previewOrganizationalActionApproval } from '@/features/persons/api/identityGovernanceRepository';
import { formalAssignmentConfirmation } from '../domain/formalAssignmentConfirmation';

export type OrgAssignmentModalAction = 'move' | 'return' | 'close' | 'make-primary' | 'cancel';
export interface PersonAssignmentActionParams {
  kind: OrgAssignmentModalAction;
  assignmentId: EntityId;
  effectiveAtIso?: string;
  useCurrentTime?: boolean;
  targetPairId?: string;
  logicalAccountDecisions?: LogicalAccountRequirementDecision[];
  exclusions?: import('../../access-exclusions/exclusions').Selection;
  rowVersion?: string;
  isTemporary?: boolean;
  returnAt?: string;
  reason: string;
}
export interface PersonAssignmentActionModalProps {
  isOpen: boolean;
  personId?: string | null;
  onClose: () => void;
  actionKind: OrgAssignmentModalAction | null;
  assignment: PersonOrganizationalAssignment | null;
  movement?: PersonOrganizationalMovement;
  deleteMode: ActionExecutionMode;
  systemTimeZone?: SystemTimeZoneDescriptor;
  onExecute: (params: PersonAssignmentActionParams) => Promise<boolean>;
  isSubmitting?: boolean;
}
export function PersonAssignmentActionModal({ personId, isOpen, onClose, actionKind, assignment, movement, deleteMode,
  systemTimeZone, onExecute, isSubmitting = false }: PersonAssignmentActionModalProps) {
  const canManageExclusions = useResourcePermission('Person.ManageAccessExclusions');
  const draft = useExclusionDraft();
  const [effectiveAt, setEffectiveAt] = useState('');
  const [initialEffectiveAt, setInitialEffectiveAt] = useState('');
  const [returnAt, setReturnAt] = useState('');
  const [isTemporary, setIsTemporary] = useState(false);
  const [moveUnitId, setMoveUnitId] = useState('');
  const [movePositionId, setMovePositionId] = useState('');
  const [targetPairId, setTargetPairId] = useState('');
  const [error, setError] = useState('');
  const [reason, setReason] = useState('');
  const [useCurrentTime, setUseCurrentTime] = useState(true);
  const [initialUseCurrentTime, setInitialUseCurrentTime] = useState(true);
  const [draftRowVersion, setDraftRowVersion] = useState<string>();
  const [confirming, setConfirming] = useState(false);
  const accountReview = useFormalLogicalAccountReview();
  const accountStepView = useFormalLogicalAccountStepView({
    rows: accountReview.rows,
    previous: accountReview.previous,
    complete: accountReview.complete,
    step1Label: actionKind === 'move' ? 'Traslado' : actionKind === 'return' ? 'Retorno' : 'Asignación',
  });
  const confirmingRef = useRef(false);
  const movePolicy = useActionExecutionPolicy({ entityType: 'Person', operationType: 'MoveOrganizationalPosition' });
  const removePolicy = useActionExecutionPolicy({ entityType: 'Person', operationType: 'RemoveOrganizationalAssignment' });
  const primaryPolicy = useActionExecutionPolicy({ entityType: 'Person', operationType: 'UpdatePrimaryOrganizationalPosition' });
  const validation = usePersonAssignmentActionValidation({
    assignmentIsPrimary: Boolean(assignment?.isPrimary),
    assignmentRowVersion: actionKind === 'return' ? assignment?.rowVersion : draftRowVersion,
    assignmentPairId: assignment?.organizationUnitPositionId,
    assignmentValidFrom: assignment?.validFrom,
    assignmentValidTo: assignment?.validTo,
    movementCanCompensate: movement?.canCompensate,
    movementRowVersion: actionKind === 'return' ? draftRowVersion : movement?.rowVersion,
  });
  const supportsCurrentTime = actionKind === 'move' || actionKind === 'return';
  const returnNow = actionKind === 'return' && useCurrentTime;
  const moveNow = actionKind === 'move' && useCurrentTime;
  const dirty = Boolean(reason || isTemporary || moveUnitId || movePositionId || targetPairId
    || useCurrentTime !== initialUseCurrentTime
    || ((!supportsCurrentTime || !useCurrentTime) && effectiveAt !== initialEffectiveAt));
  const busy = isSubmitting || confirming;
  const guard = useUnsavedChangesGuard(isOpen && (dirty || accountReview.hasChanges), isOpen && busy,
    { registerBeforeClose: false, blockStateChanges: true });
  const close = () => { void guard.discardThen(onClose); };
  useEffect(() => {
    if (!isOpen) return;
    draft.reset();
    const lower = assignment?.validFrom ? Date.parse(assignment.validFrom) + 1000 : 0;
    const currentTime = supportsCurrentTime && lower <= Date.now();
    const initial = currentTime ? '' : new Date(Math.ceil(Math.max(Date.now() + 60_000, lower) / 1000) * 1000).toISOString();
    setEffectiveAt(initial); setInitialEffectiveAt(initial);
    setReturnAt(''); setIsTemporary(false); setMoveUnitId(''); setMovePositionId(''); setTargetPairId(''); setError('');
    setReason(''); setUseCurrentTime(currentTime); setInitialUseCurrentTime(currentTime); validation.clearErrors();
    setDraftRowVersion(actionKind === 'return' ? movement?.rowVersion : assignment?.rowVersion);
  }, [isOpen, actionKind, assignment?.id, movement?.id, supportsCurrentTime, validation.clearErrors]);
  if (!isOpen || !actionKind || !assignment) return null;
  const cancellation = actionKind === 'cancel';
  const returning = actionKind === 'return';
  const title = returning ? `Volver a ${movement?.sourceName ?? 'la Posición de origen'}`
    : actionKind === 'move' ? 'Mover Posición primaria' : actionKind === 'close' ? 'Finalizar asignación'
      : actionKind === 'make-primary' ? 'Hacer principal' : 'Cancelar asignación futura';
  const display = (value?: string | null) => value
    ? systemTimeZone ? formatUtcInSystemTimeZone(value, systemTimeZone.ianaId) : value : 'Sin fin';
  async function confirm() {
    if (isSubmitting || confirmingRef.current || !assignment || !actionKind) return;
    const valid = validation.validate({
      actionKind, moveUnitId, movePositionId, targetPairId,
      effectiveAt, returnAt, isTemporary, useCurrentTime, reason
    });
    if (!valid) return;
    const policy = actionKind === 'move' || actionKind === 'return' ? movePolicy
      : actionKind === 'make-primary' ? primaryPolicy : removePolicy;
    if (!policy.isReady || !policy.operationReasonMode) {
      setError('No se pudo consultar la regla de Motivo.');
      return;
    }
    if (draft.invalid) { setError('Revisá las exclusiones y su motivo antes de continuar.'); return; }
    confirmingRef.current = true;
    setConfirming(true);
    setError('');
    try {
      const assignmentName = [assignment.organizationUnitName, assignment.positionName].filter(Boolean).join(' / ')
        || 'la Unidad / Posición seleccionada';
      const confirmationMessage = returning
        ? `Se solicitará volver a ${movement?.sourceName ?? 'la Posición de origen'} ${returnNow ? 'cuando se aplique la operación' : `el ${display(effectiveAt)}`}. Se conservará el período trabajado en el destino.`
        : actionKind === 'move'
          ? `Se solicitará trasladar la Posición primaria al destino elegido ${moveNow ? 'cuando se aplique la solicitud' : `desde ${display(effectiveAt)}`}.${isTemporary ? ` El retorno está previsto para ${display(returnAt)}.` : ''}`
          : actionKind === 'close'
            ? `Se solicitará finalizar la asignación de ${assignmentName} el ${display(effectiveAt)}. Se conservará su historial.`
            : actionKind === 'make-primary'
              ? `Se solicitará establecer ${assignmentName} como Posición principal desde ${display(effectiveAt)}.`
              : `Se solicitará cancelar la asignación futura de ${assignmentName}. Se conservarán su historial y las exclusiones anteriores. Se descartarán sólo los cambios de exclusiones preparados para esta asignación.`;
      let preview: ApprovalPreview | undefined;
      if (actionKind === 'move' && targetPairId) {
        preview = await previewMovementApproval(assignment.id, {
          exclusions: draft.selection,
          organizationUnitPositionId: targetPairId, effectiveAt: moveNow ? undefined : effectiveAt,
          useCurrentTime: moveNow, reason, rowVersion: draftRowVersion,
          isTemporary, returnAt: isTemporary ? returnAt : undefined,
        });
      } else if (actionKind === 'return' && movement && draftRowVersion) {
        preview = await previewManualReturnApproval(movement.id, {
          rowVersion: draftRowVersion, reason, effectiveAt: returnNow ? undefined : effectiveAt,
        });
      } else if (actionKind !== 'move' && actionKind !== 'return' && (policy.requiredApprovalCount ?? 0) > 0) {
        preview = await previewOrganizationalActionApproval(assignment.id, actionKind === 'make-primary' ? 'makeprimary' : actionKind, effectiveAt);
      }
      const decisions = actionKind === 'move' || returning
        ? await accountReview.review(preview?.logicalAccountRequirements ?? []) : undefined;
      if (decisions === null) return;
      const message = preview ? formalAssignmentConfirmation(preview, confirmationMessage, decisions) : confirmationMessage;
      const confirmedReason = await confirmOperationReason('edit', {
        mode: policy.operationReasonMode,
        requiredByApproval: policy.operationReasonRequiredByApproval === true,
      }, reason, setReason, { title, message,
        confirmLabel: cancellation ? 'Cancelar asignación' : 'Guardar' });
      if (confirmedReason === null) return;
      const saved = await onExecute({ kind: actionKind, assignmentId: assignment.id, rowVersion: draftRowVersion,
        effectiveAtIso: cancellation || returnNow || moveNow ? undefined : effectiveAt,
        useCurrentTime: actionKind === 'move' ? moveNow : undefined,
        reason: confirmedReason, targetPairId: actionKind === 'move' ? targetPairId : undefined,
        logicalAccountDecisions: decisions,
        exclusions: draft.selection,
        isTemporary: actionKind === 'move' ? isTemporary : undefined,
        returnAt: actionKind === 'move' && isTemporary ? returnAt : undefined });
      if (saved) { guard.markSaved(); accountReview.clear(); }
    } catch (failure) {
      const problem = readPrimaryChangePeriodProblem(failure);
      if (problem) {
        validation.setFieldError('effectiveAt',
          `La asignación está vigente desde el ${display(problem.validFrom)} hasta ${display(problem.validTo)}. La fecha seleccionada (${display(problem.effectiveAt)}) no es válida. Ingrese una fecha posterior al inicio y anterior a la finalización.`);
      } else {
        setError(failure instanceof Error ? failure.message : 'No se pudo completar la operación.');
      }
    } finally {
      setConfirming(false);
      confirmingRef.current = false;
    }
  }
  return <ActionModalLayout open={isOpen} onClose={close} title={title}
    subtitle={assignment.positionName && assignment.organizationUnitName
      ? `${assignment.positionName} en ${assignment.organizationUnitName}`
      : (assignment.positionName || assignment.organizationUnitName || undefined)}
    maxWidth="w-full max-w-2xl" modalHeight="auto" activeStepView={accountStepView} isSubmitting={busy} footer={<>
      <LogicalAccountReviewButton visible={accountReview.hasReviewedAccounts} disabled={busy} onReview={accountReview.reconsider} />
      <Button type="button" variant="ghost" size="sm" onClick={close} disabled={busy}>Cancelar</Button>
      <Button type="button" size="sm" disabled={busy} onClick={() => { void confirm(); }}>
        {cancellation ? 'Cancelar asignación' : 'Guardar'}
      </Button>
    </>}>
    <fieldset className="flex flex-col gap-3" disabled={busy}>
      <div className="flex items-center gap-2 rounded-md border border-soft background-muted/50 px-2.5 py-1.5 text-xs text-secondary-color">
        <Calendar className="size-3.5 shrink-0" aria-hidden="true" />
        <span>
          Vigente desde <strong className="font-semibold text-primary-color">{display(assignment.validFrom)}</strong>
          {assignment.validTo ? <> hasta <strong className="font-semibold text-primary-color">{display(assignment.validTo)}</strong></> : null}
        </span>
      </div>
      {actionKind === 'close' && movement && !movement.returnCancelledByClosure
        && (movement.returnAt || movement.canCancelReturn) && (
          <p className="text-xs text-secondary-color">
            Cancela el retorno previsto a <strong className="font-semibold text-primary-color">{movement.sourceName}</strong>.
          </p>
        )}
      {returning && <FormItem label="Unidad / Posición de destino">
        <Input value={movement?.sourceName ?? ''} readOnly aria-label="Unidad / Posición de destino" />
      </FormItem>}
      {actionKind === 'move' && <>
        <FormItem label="Unidad Organizativa" required>
          <OrganizationUnitSelect
            value={moveUnitId}
            error={Boolean(validation.fieldErrors.moveUnitId)}
            onChange={unitId => {
              void draft.replace(() => { setMoveUnitId(unitId); setMovePositionId(''); setTargetPairId(''); });
              validation.clearFieldError('moveUnitId'); validation.clearFieldError('movePositionId');
            }}
          />
        </FormItem>
        <FormItem label="Nueva Posición" required>
          <PositionSelect
            value={movePositionId}
            organizationUnitId={moveUnitId}
            error={Boolean(validation.fieldErrors.movePositionId)}
            onChange={(id, option) => {
              void draft.replace(() => { setMovePositionId(id); setTargetPairId(option?.organizationUnitPositionId ?? ''); });
              validation.clearFieldError('movePositionId');
            }}
            disabled={!moveUnitId}
          />
        </FormItem>
        <SwitchLabel label="Movimiento temporal" checked={isTemporary} onCheckedChange={checked => {
          setIsTemporary(checked); validation.clearFieldError('returnAt');
        }} disabled={busy} />
      </>}
      {supportsCurrentTime && <EffectiveInstantInput value={effectiveAt} useCurrentTime={useCurrentTime}
        label={returning ? 'Cuándo volver' : 'Cuándo iniciar el movimiento'} disabled={busy}
        currentTimeDisabled={Boolean(assignment.validFrom && Date.parse(assignment.validFrom) >= Date.now())}
        currentTimeUnavailableReason="Esta asignación todavía no comenzó. Elegí una fecha posterior a su inicio."
        onChange={value => {
          setEffectiveAt(value); validation.clearFieldError('effectiveAt'); validation.clearFieldError('returnAt');
        }} onUseCurrentTimeChange={value => {
          setUseCurrentTime(value); validation.clearFieldError('effectiveAt'); validation.clearFieldError('returnAt');
        }} error={validation.fieldErrors.effectiveAt} />}
      {!cancellation && !supportsCurrentTime && <FormItem label={actionKind === 'close' ? 'Fecha y hora de finalización' : 'Fecha y hora de inicio'} required
        error={validation.fieldErrors.effectiveAt}>
        <InstantPicker value={effectiveAt} onChange={value => {
          setEffectiveAt(value);
          validation.clearFieldError('effectiveAt'); validation.clearFieldError('returnAt');
        }} required disabled={busy} />
      </FormItem>}
      {actionKind === 'move' && isTemporary && <FormItem required
        error={validation.fieldErrors.returnAt}>
        <InstantPicker label="Fecha de retorno" value={returnAt} onChange={value => { setReturnAt(value); validation.clearFieldError('returnAt'); }} required disabled={busy} />
        <p className="text-xs text-secondary-color">En ese instante vuelve a la Unidad/Posición original.</p>
      </FormItem>}
      {canManageExclusions && actionKind === 'move' && targetPairId && <InlineExclusions draft={draft} disabled={busy}
        context={{ personId, origin: 'Position', organizationUnitPositionId: targetPairId,
          validFrom: moveNow || !effectiveAt ? undefined : effectiveAt, validTo: isTemporary && returnAt ? returnAt : undefined }} />}
      {returning && movement?.returnAt && (
        <p className="text-xs text-secondary-color">Retorno previsto originalmente para el {display(movement.returnAt)}.</p>
      )}
      {(error || validation.fieldErrors.form) && <p className="text-xs text-destructive" role="alert">{error || validation.fieldErrors.form}</p>}
      {(deleteMode === 'Governed' || actionKind === 'move' || returning) && (
        <p className="text-xs text-secondary-color">Se aplicará mediante tarea gobernada.</p>
      )}
    </fieldset>
  </ActionModalLayout>;
}
export default PersonAssignmentActionModal;
