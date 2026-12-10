import { ShieldMinus } from 'lucide-react';
import { ExclusionEditor } from '../../access-exclusions/ExclusionEditor';
import { usePersonPermissions } from '../../domain/usePersonPermissions';
import { useAssignmentExclusions } from '../../access-exclusions/exclusions';
import type { EditorContext } from '../../access-exclusions/exclusions';
import { Button } from '@/components/ui/button';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import type { ActionExecutionMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { PersonAssignmentList } from '@/features/persons/shared/PersonAssignmentList';
import { PersonAssignmentRow, type PersonAssignmentRowProps } from '@/features/persons/shared/PersonAssignmentRow';
import { PersonMovementHistoryRow } from './PersonMovementHistoryRow';
import type { PersonFormValues, PersonOrganizationalAssignmentDraft } from '@/features/persons/form/domain/personFormTypes';
import { formatOrganizationalAssignmentSubtitle } from '@/features/persons/domain/personOrganizationalAssignmentPresentation';
import { formatUtcInSystemTimeZone, useSystemTimeZone } from '@/services/systemTimeZone';
import type { EntityId } from '@/shared/entityId';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { Pill } from '@/shared/ui/Pill/Pill';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import { entityListNavigation, entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { useResourcePermission } from '@/features/auth/AuthContext';
import {
  ArrowRightLeft,
  CalendarX,
  CircleStop,
  ExternalLink,
  MoreHorizontal,
  Plus,
  Star,
  Trash2,
  Undo2,
  XCircle,
} from 'lucide-react';
import React, { useCallback, useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useFormalLogicalAccountReview } from '../hooks/useFormalLogicalAccountReview';
import { LogicalAccountReviewButton, useFormalLogicalAccountStepView } from './FormalLogicalAccountReview';
import { usePersonOrganizationalAssignments } from '../hooks/usePersonOrganizationalAssignments';
import {
  PersonAssignmentActionModal,
  type OrgAssignmentModalAction,
  type PersonAssignmentActionParams,
} from './PersonAssignmentActionModal';
import {
  PersonAssignPositionModal,
  type PersonAssignPositionData,
} from './PersonAssignPositionModal';
import { PersonOrganizationalAssignmentTabs } from './PersonOrganizationalAssignmentTabs';
import { PersonOrganizationalAssignment, type PersonOrganizationalMovement } from '../domain/personOrganization.types';
import { filterPersonPositionAssignments, filterPersonPositionMovements } from '../domain/personOrganization.filters';
import { getPersonOrganizationalMovementTab } from '../domain/personOrganizationalMovementPresentation';
import { hasActiveGovernedOperationWork, type GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export interface PersonOrganizationalAssignmentsSectionProps {
  personId?: EntityId | null;
  formData: PersonFormValues;
  setFormData: React.Dispatch<React.SetStateAction<PersonFormValues>>;
  isCreate?: boolean;
  disabled?: boolean;
  enabled?: boolean;
  canCancelPlans?: boolean;
}

function formatDateTime(raw: unknown, ianaTimeZone?: string) {
  if (!raw) return 'Sin vencimiento';
  return formatUtcInSystemTimeZone(String(raw), ianaTimeZone ?? 'UTC');
}

function movementWorkPriority(operation: GovernedOperationSummary) {
  if (operation.administrativeClosure) return 0;
  if (operation.childSummary.failed > 0 || operation.status === 'Failed') return 2;
  return hasActiveGovernedOperationWork(operation) ? 1 : 0;
}

export function PersonOrganizationalAssignmentsSection({
  personId,
  formData,
  setFormData,
  isCreate = false,
  disabled = false,
  enabled = true,
  canCancelPlans = false,
}: PersonOrganizationalAssignmentsSectionProps) {
  const navigate = useNavigate();
  const permissions = usePersonPermissions();
  const canReadPosition = useResourcePermission('Position.Read');
  const canReadUnit = useResourcePermission('OrganizationUnit.Read');
  // En modo edición/detalle, consumimos el hook autónomo del subdominio organizativo
  const accountReview = useFormalLogicalAccountReview();
  const accountStepView = useFormalLogicalAccountStepView({
    rows: accountReview.rows,
    previous: accountReview.previous,
    complete: accountReview.complete,
    step1Label: 'Puesto',
  });
  const org = usePersonOrganizationalAssignments(personId, {
    enabled: !isCreate && enabled,
    reviewLogicalAccounts: accountReview.review,
  });

  // Zona horaria y política de aprobación gobernada
  const systemTimeZoneQuery = useSystemTimeZone();
  const systemTimeZone = systemTimeZoneQuery.data;
  const displayTimeZone = systemTimeZone?.ianaId;
  const cancellationPolicy = useActionExecutionPolicy({
    entityType: 'PersonOrganizationalAssignment',
    operationType: 'Delete',
    enabled: !isCreate,
  });
  const deleteMode: ActionExecutionMode = cancellationPolicy.mode ?? 'Governed';

  // Estado de carga en modo edición
  const isLoading = !isCreate && org.isLoading;

  const createNavigationActions = useCallback((
    rowId: string,
    positionId: EntityId,
    organizationUnitId: EntityId,
  ): SelectionActionOption[] => [
    ...(canReadPosition ? [{
      id: `navigate-position-${rowId}`,
      label: 'Ver Posición',
      icon: <ExternalLink className="size-4" />,
      minSelections: 0,
      onClick: () => {
        const destination = entityListNavigation(entityNavigationTarget('position', positionId));
        navigate(destination.to, { state: destination.state });
      },
    }] : []),
    ...(canReadUnit ? [{
      id: `navigate-organization-unit-${rowId}`,
      label: 'Ver Unidad organizativa',
      icon: <ExternalLink className="size-4" />,
      minSelections: 0,
      onClick: () => {
        const destination = entityListNavigation(entityNavigationTarget('organizationUnit', organizationUnitId));
        navigate(destination.to, { state: destination.state });
      },
    }] : []),
  ], [canReadPosition, canReadUnit, navigate]);

  // Si no hay asignaciones vigentes, la primera asignación debe ser automáticamente la principal
  const activeAssignmentsCount = isCreate
    ? formData.organizationalAssignments.length
    : org.assignments.filter((a) => a.normalizedStatus === 'Current').length;
  const isFirstAssignment = !isLoading && activeAssignmentsCount === 0;
  const [searchQuery, setSearchQuery] = useState('');
  const isSearching = Boolean(searchQuery.trim());
  const filteredDraftAssignments = useMemo(
    () => filterPersonPositionAssignments(formData.organizationalAssignments, searchQuery),
    [formData.organizationalAssignments, searchQuery],
  );
  const filteredMovements = useMemo(
    () => filterPersonPositionMovements(org.movements ?? [], searchQuery, org.assignments),
    [org.movements, org.assignments, searchQuery],
  );
  const filteredAssignments = useMemo(() => {
    const matches = filterPersonPositionAssignments(org.assignments, searchQuery);
    const activeTargets = new Set(filteredMovements
      .filter(x => getPersonOrganizationalMovementTab(x) === 'assigned' || x.canCancelReturn).map(x => x.targetAssignmentId));
    return org.assignments.filter(x => matches.includes(x) || activeTargets.has(String(x.id)));
  }, [org.assignments, searchQuery, filteredMovements]);

  // Estados para el modal unificado de fecha y acciones organizativas (solo modo modificación)
  const [modalAction, setModalAction] = useState<{
    kind: OrgAssignmentModalAction;
    assignment: PersonOrganizationalAssignment;
    movement?: PersonOrganizationalMovement;
  } | null>(null);
  const [isSubmittingModal, setIsSubmittingModal] = useState(false);

  // Cancelación directa de asignación futura (sin modal intermedio)
  const [isCancelingFutureLocal, setIsCancelingFutureLocal] = useState(false);
  const handleCancelFuture = useCallback(async (assignmentId: EntityId) => {
    setIsCancelingFutureLocal(true);
    try {
      await org.cancelFuture(assignmentId);
    } finally {
      setIsCancelingFutureLocal(false);
    }
  }, [org]);

  // Estado para el modal autónomo de Asignar puesto
  const [editor, setEditor] = useState<EditorContext>();
  const { summary: exclusionSummary, operations: exclusionOperations } = useAssignmentExclusions(personId, !isCreate && enabled);
  const [isAssignModalOpen, setIsAssignModalOpen] = useState(false);

  const handleAssignSubmit = useCallback(async (data: PersonAssignPositionData) => {
    if (isCreate) {
      const newDraft: PersonOrganizationalAssignmentDraft = {
        clientId: (typeof crypto !== 'undefined' && crypto.randomUUID) ? crypto.randomUUID() : `draft-org-${Date.now()}`,
        organizationUnitId: data.organizationUnitId,
        organizationUnitName: data.organizationUnitName,
        organizationUnitCode: data.organizationUnitCode,
        positionId: data.positionId,
        positionName: data.positionName,
        positionCode: data.positionCode,
        organizationUnitPositionId: data.organizationUnitPositionId,
        exclusions: data.exclusions,
        isPrimary: data.isPrimary,
        validFrom: data.validFrom,
        validTo: data.validTo,
      };
      setFormData((prev) => ({
        ...prev,
        organizationalAssignments: [...prev.organizationalAssignments, newDraft],
      }));
      return true;
    } else {
      return await org.assignPosition({
        organizationUnitPositionId: data.organizationUnitPositionId,
        exclusions: data.exclusions,
        isPrimary: data.isPrimary,
        validFrom: data.validFrom,
        validTo: data.validTo,
      });
    }
  }, [isCreate, setFormData, org]);

  const openActionModal = useCallback((kind: OrgAssignmentModalAction, assignment: PersonOrganizationalAssignment) => {
    setModalAction({ kind, assignment });
  }, []);

  const handleExecuteAssignmentAction = useCallback(async ({
    kind,
    assignmentId,
    effectiveAtIso, useCurrentTime,
    targetPairId, rowVersion, isTemporary, returnAt, reason, logicalAccountDecisions, exclusions,
  }: PersonAssignmentActionParams): Promise<boolean> => {
    setIsSubmittingModal(true);
    try {
      let result: unknown | false = false;
      if (kind === 'cancel') {
        result = await org.cancelFuture(assignmentId, reason);
      } else if (kind === 'return' && modalAction?.movement) {
        result = await org.returnMovement(modalAction.movement, rowVersion, reason, effectiveAtIso, logicalAccountDecisions);
      } else if (kind === 'move' && targetPairId && (effectiveAtIso || useCurrentTime)) {
        result = await org.movePosition({
          assignmentId,
          organizationUnitPositionId: targetPairId,
          rowVersion, isTemporary, returnAt, reason, logicalAccountDecisions, exclusions,
          effectiveAt: effectiveAtIso, useCurrentTime,
        });
      } else if (kind === 'close' && effectiveAtIso) {
        result = await org.closePosition({
          assignmentId,
          effectiveAt: effectiveAtIso,
          reason,
        });
      } else if (kind === 'make-primary' && effectiveAtIso) {
        result = await org.makePrimary({
          assignmentId,
          effectiveAt: effectiveAtIso,
          reason,
        });
      }
      const succeeded = result !== false;
      if (succeeded) setModalAction(null);
      return succeeded;
    } finally {
      setIsSubmittingModal(false);
    }
  }, [org, modalAction]);

  const handleRemoveAssignmentDraft = useCallback((clientId: string) => {
    setFormData((prev) => ({
      ...prev,
      organizationalAssignments: prev.organizationalAssignments.filter(
        (item) => item.clientId !== clientId,
      ),
    }));
  }, [setFormData]);

  return (
    <AssignmentSectionLayout
      title="Administración de Puestos"
      subtitle={`Asignación formal de puestos que conforman la estructura de la Identidad.`}
      className="h-full min-h-0 flex-1 overflow-hidden"
      headerRight={permissions.assign && !disabled && (
        <Button
          type="button"
          variant="ghost"
          size="sm"
          onClick={() => setIsAssignModalOpen(true)}
          disabled={disabled || (!isCreate && org.isAssigning)}
          title="Asignar puesto"
          aria-label="Asignar puesto"
          data-testid="open-assign-position-modal-btn"
        >
          <Plus size={15} />
          <span>Asignar Puesto</span>
        </Button>
      )}
      controls={
        <SelectorSearchInput
          value={searchQuery}
          onChange={setSearchQuery}
          onClear={() => setSearchQuery('')}
          placeholder="Filtrar puestos por unidad, puesto o código..."
        />
      }
    >

      {/* Lista virtualizada unificada de asignaciones */}
      {isCreate ? (
        <PersonAssignmentList
          label="Vigentes"
          items={filteredDraftAssignments}
          getItemKey={(item) => item.clientId}
          estimateSize={54}
          minHeight="auto"
          maxHeight="auto"
          emptyMessage={
            isSearching
              ? 'Sin puestos coincidentes con la búsqueda.'
              : 'Sin asignaciones organizativas iniciales.'
          }
          renderItem={(assignment) => {
            const rowActions: SelectionActionOption[] = [
              ...createNavigationActions(
                assignment.clientId,
                assignment.positionId,
                assignment.organizationUnitId,
              ),
              ...(!disabled ? [
                {
                  id: `remove-${assignment.clientId}`,
                  label: 'Remover',
                  icon: <Trash2 className="size-4 text-rose-500" />,
                  variant: 'danger' as const,
                  minSelections: 0,
                  onClick: () => {
                    handleRemoveAssignmentDraft(assignment.clientId);
                  },
                },
              ] : []),
            ];

            const action = rowActions.length > 0 ? (
              <ActionContextMenu
                actions={rowActions}
                selectedCount={1}
                align="end"
                side="bottom"
                icon={<MoreHorizontal className="size-4 shrink-0" />}
              />
            ) : null;

            const title = [
              assignment.organizationUnitName,
              assignment.positionName,
            ].filter(Boolean).join(' · ') || assignment.positionName || `Puesto ${assignment.positionId}`;

            const subtitle = assignment.organizationUnitCode
              ? `Código de unidad: ${assignment.organizationUnitCode}`
              : undefined;

            return (
              <PersonAssignmentRow
                key={assignment.clientId}
                id={assignment.clientId}
                title={title}
                subtitle={subtitle}
                isPrimary={assignment.isPrimary}
                disabled={disabled}
                allowActionWhenDisabled
                action={action}
              />
            );
          }}
        />
      ) : (
        <PersonOrganizationalAssignmentTabs
          assignments={filteredAssignments}
          movements={filteredMovements}
          trackingAssignments={org.assignments}
          trackingKey={personId ? String(personId) : undefined}
          isLoading={org.isLoading}
          isRefreshing={org.isFetching}
          isSearching={isSearching}
          renderMovement={movement => {
            const showHistory = getPersonOrganizationalMovementTab(movement) === 'history';
            const cancellationBlocked = org.assignments.some(x =>
              [movement.targetAssignmentId, movement.returnAssignmentId].includes(String(x.id))
              && x.governedOperations?.some(work => work.status === 'Running'
                || ['OrganizationalAccessRunning', 'OrganizationalAccessFailedRunning'].includes(work.presentationState)
                || work.isPending && work.jobType === 'FormalOrganizationLifecycle'));
            const automaticReturnEffective = movement.hasReturned && !movement.compensatedAt;
            const status = movement.canCancelReturn ? 'Vuelta programada' : movement.cancelledAt ? 'Movimiento futuro cancelado'
              : movement.returnIssue ? 'Requiere atención' : movement.compensatedAt ? 'Retorno manual efectivo'
                : automaticReturnEffective ? 'Retorno automático efectivo' : movement.canCancel ? 'Programado' : 'Finalizado';
            const period = movement.returnAt
              ? `Movimiento temporal · ${formatDateTime(movement.startAt, displayTimeZone)} → ${formatDateTime(movement.returnAt, displayTimeZone)}`
              : `Movimiento permanente · Desde ${formatDateTime(movement.startAt, displayTimeZone)}`;
            const result = movement.returnCancelledByClosure ? 'Retorno cancelado por finalización'
              : movement.canCancelReturn ? `Vuelta a ${movement.sourceName} el ${formatDateTime(movement.effectiveReturnAt, displayTimeZone)}`
                : movement.cancelledAt ? `Cancelado el ${formatDateTime(movement.cancelledAt, displayTimeZone)}`
                  : movement.compensatedAt ? `Retorno manual efectivo el ${formatDateTime(movement.compensatedAt, displayTimeZone)}`
                    : automaticReturnEffective ? `Retorno automático efectivo el ${formatDateTime(movement.effectiveReturnAt, displayTimeZone)}` : '';
            const movementWork = org.assignments
              .filter(x => [movement.sourceAssignmentId, movement.targetAssignmentId, movement.returnAssignmentId].includes(String(x.id)))
              .flatMap(x => x.governedOperations)
              .filter(work => work.taskId === movement.taskId || work.entityId === movement.targetAssignmentId
                || work.entityId === movement.returnAssignmentId)
              .sort((left, right) => movementWorkPriority(right) - movementWorkPriority(left));
            const prepared = [
              movement.canCancel && exclusionSummary(movement.targetAssignmentId) && 'Destino · ' + exclusionSummary(movement.targetAssignmentId),
              exclusionSummary(movement.returnAssignmentId) && 'Vuelta · ' + exclusionSummary(movement.returnAssignmentId),
            ].filter(Boolean).join(' · ');
            const canCancelMovement = movement.canCancelReturn ? permissions.move : permissions.cancelSchedule;
            const cancellationAction = getPersonOrganizationalMovementTab(movement) === 'scheduled' && !disabled && canCancelMovement
              ? <Button type="button" size="sm" variant="ghost" disabled={org.isBusy || cancellationBlocked}
                onClick={() => { void org.cancelMovement(movement, prepared); }}>{movement.canCancelReturn ? 'Cancelar vuelta' : 'Cancelar movimiento'}</Button>
              : null;
            const movementActions = showHistory && personId && (movement.targetAssignmentId || movement.returnAssignmentId)
              ? <ActionContextMenu selectedCount={1} align="end" side="bottom" actions={[
                ...[movement.targetAssignmentId, movement.returnAssignmentId].flatMap((id, i) => id ? [{
                  id: 'history-' + id, label: i ? 'Historial de exclusiones de la vuelta' : 'Historial de exclusiones del destino',
                  icon: <ShieldMinus className="size-4" />, minSelections: 0,
                  onClick: () => setEditor({ history: true, title: i ? movement.sourceName : movement.targetName,
                    context: { personId, assignmentId: String(id), origin: 'Position' } }),
                }] : []),
              ]} /> : !showHistory && !disabled && personId && (permissions.manageExclusions || canCancelMovement) ? <ActionContextMenu
              selectedCount={1} align="end" side="bottom" actions={[
                ...(permissions.manageExclusions && movement.canCancel && movement.targetAssignmentId ? [{
                  id: 'exclude-destination', label: 'Exclusiones del destino', icon: <ShieldMinus className="size-4" />,
                  minSelections: 0, onClick: () => setEditor({ title: movement.targetName,
                    context: { personId, origin: 'Position', assignmentId: String(movement.targetAssignmentId) } }),
                }] : []),
                ...(permissions.manageExclusions && movement.returnAssignmentId && movement.returnAt && !movement.hasReturned && !movement.returnCancelledByClosure ? [{
                  id: 'exclude-return', label: 'Exclusiones de la vuelta', icon: <ShieldMinus className="size-4" />,
                  minSelections: 0, onClick: () => setEditor({ title: movement.sourceName,
                    context: { personId, origin: 'Position', assignmentId: String(movement.returnAssignmentId) } }),
                }] : []),
                ...(canCancelMovement ? [{ id: 'cancel-movement', label: movement.canCancelReturn ? 'Cancelar vuelta' : 'Cancelar movimiento',
                  icon: <CalendarX className="size-4" />, minSelections: 0, disabled: org.isBusy || cancellationBlocked,
                  onClick: () => { void org.cancelMovement(movement, prepared); } }] : []),
              ]} /> : cancellationAction;
            const rowProps: PersonAssignmentRowProps = {
              id: movement.id,
              title: `${movement.sourceName} → ${movement.targetName}`,
              subtitle: [period, result, movement.returnIssue,
                !showHistory && prepared].filter(Boolean).join(' · '),
              status, showConfiguredStatus: false,
              governedOperations: [...new Map(movementWork.map(work => [work.taskId, work])).values()],
              relatedOperations: !showHistory ? exclusionOperations(movement.targetAssignmentId, movement.returnAssignmentId) : undefined,
              operationDisplay: showHistory ? 'history' : 'pending',
              statusSupplement: <Pill variant={movement.returnIssue ? 'amber' : 'slate'} size="xs">{status}</Pill>,
              action: movementActions, pendingAction: movementActions,
            };
            return showHistory && personId
              ? <PersonMovementHistoryRow personId={personId} {...rowProps} />
              : <PersonAssignmentRow {...rowProps} />;
          }}
          renderItem={(assignment) => {
            const isCurrent = assignment.normalizedStatus === 'Current';
            const isScheduled = assignment.normalizedStatus === 'Scheduled';
            const deletionPending = Boolean(assignment.deletionPending || assignment.deletionTaskId);
            const governedWorkActive = (assignment.governedOperations ?? []).some(hasActiveGovernedOperationWork);
            const runningWork = (assignment.governedOperations ?? []).some(x => x.status === 'Running'
              || ['OrganizationalAccessRunning', 'OrganizationalAccessFailedRunning'].includes(x.presentationState));
            const pendingCommand = (assignment.governedOperations ?? []).some(x => x.isPending && x.jobType === 'FormalOrganizationLifecycle');
            const dateSubtitle = formatOrganizationalAssignmentSubtitle({
              assignment,
              assignments: org.assignments,
              formatDateTime: (value) => formatDateTime(value, displayTimeZone),
            });

            const positionTitle = [
              assignment.organizationUnitName,
              assignment.positionName,
            ].filter(Boolean).join(' · ') || assignment.positionName || `Puesto ${assignment.positionId}`;

            const cancellableProposal = assignment.governedOperations?.find(x => x.jobType === 'FormalOrganizationLifecycle'
              && !x.applied && x.isPending && x.status !== 'Running');
            const activeMovement = (org.movements ?? []).find(x => !x.cancelledAt
              && (x.canCancel || x.canCompensate || x.canCancelReturn || x.isCurrent)
              && [x.sourceAssignmentId, x.targetAssignmentId, x.returnAssignmentId].includes(String(assignment.id)));
            // Un permanente aplicado permite continuar el ciclo aunque todavía pueda compensarse.
            const movementPlanPending = Boolean(activeMovement?.canCancel || activeMovement?.canCancelReturn
              || (activeMovement?.canCompensate && activeMovement.returnAt));
            const currentMovement = isCurrent && activeMovement?.targetAssignmentId === String(assignment.id)
              && (activeMovement.canCompensate || activeMovement.canCancelReturn || activeMovement.isCurrent) ? activeMovement : undefined;
            const movementSubtitle = currentMovement?.returnCancelledByClosure
              ? `${dateSubtitle} · Retorno cancelado por finalización`
              : currentMovement?.canCancelReturn
                ? `Vuelta programada a ${currentMovement.sourceName} · ${formatDateTime(currentMovement.effectiveReturnAt, displayTimeZone)}`
                : currentMovement
                  ? `Movimiento ${currentMovement.returnAt ? 'temporal' : 'permanente'} desde ${currentMovement.sourceName} · Inicio: ${formatDateTime(currentMovement.startAt, displayTimeZone)}${currentMovement.returnAt ? ` · Retorno previsto: ${formatDateTime(currentMovement.returnAt, displayTimeZone)}` : ''}`
                  : dateSubtitle;
            const navigationActions = createNavigationActions(
              String(assignment.id),
              assignment.positionId,
              assignment.organizationUnitId,
            );
            const rowActions: SelectionActionOption[] = [
              ...navigationActions,
              ...(!isCurrent && !isScheduled && personId ? [{
                id: 'exclusion-history', label: 'Historial de exclusiones', icon: <ShieldMinus className="size-4" />, minSelections: 0,
                onClick: () => setEditor({ history: true, title: positionTitle,
                  context: { personId, origin: 'Position', assignmentId: String(assignment.id) } }),
              }] : permissions.manageExclusions && (isCurrent || isScheduled) && personId ? [{
                  id: 'exclusions', label: 'Exclusiones', icon: <ShieldMinus className="size-4" />, minSelections: 0,
                  disabled: org.isBusy || deletionPending || runningWork,
                  onClick: () => setEditor({ readOnly: disabled, title: [assignment.organizationUnitName, assignment.positionName, dateSubtitle].filter(Boolean).join(' / '),
                    context: { personId, origin: 'Position', assignmentId: String(assignment.id) } }),
                }] : []),
              ...(!disabled ? [
                ...(permissions.move && currentMovement?.canCancelReturn ? [{
                  id: 'cancel-return', label: 'Cancelar vuelta', icon: <CalendarX className="size-4" />, minSelections: 0,
                  disabled: org.isBusy || runningWork || pendingCommand,
                  onClick: () => { void org.cancelMovement(currentMovement); }
                }] : []),
                ...(permissions.move && currentMovement?.canCompensate ? [{
                  id: 'return-origin', label: `Volver a ${currentMovement.sourceName}`, icon: <Undo2 className="size-4" />, minSelections: 0,
                  disabled: org.isBusy || runningWork || pendingCommand,
                  onClick: () => { setModalAction({ kind: 'return', assignment, movement: currentMovement }); }
                }] : []),
                ...(permissions.cancelSchedule && cancellableProposal ? [{
                  id: 'cancel-proposal', label: 'Cancelar cambio planificado', icon: <XCircle className="size-4" />, minSelections: 0,
                  disabled: org.isBusy || runningWork, onClick: () => { void org.cancelPendingTask(cancellableProposal.taskId); }
                }] : []),
                ...(permissions.cancelSchedule && !movementPlanPending && (!assignment.closureReason || assignment.closureReason === 'ManualClosure') && assignment.validTo
                  && Date.parse(assignment.validTo) > Date.now()
                  && !pendingCommand
                  ? [{
                    id: 'cancel-closure', label: 'Cancelar finalización', icon: <CalendarX className="size-4" />, minSelections: 0,
                    disabled: org.isBusy || runningWork, onClick: () => { void org.cancelClosure(assignment); }
                  }] : []),
                ...(isCurrent && !movementPlanPending
                  ? [
                    ...(permissions.move && assignment.isPrimary ? [{
                      id: 'move-position',
                      label: 'Mover',
                      icon: <ArrowRightLeft className="size-4" />,
                      disabled: org.isBusy || deletionPending || governedWorkActive,
                      minSelections: 0,
                      onClick: () => {
                        openActionModal('move', assignment);
                      },
                    }] : []),
                    ...(permissions.makePrimary && !assignment.isPrimary
                      ? [
                        {
                          id: 'make-primary',
                          label: 'Hacer principal',
                          icon: <Star className="size-4" />,
                          disabled: org.isMakingPrimary || deletionPending || governedWorkActive,
                          minSelections: 0,
                          onClick: () => {
                            openActionModal('make-primary', assignment);
                          },
                        },
                      ]
                      : []),

                  ]
                  : []),
                ...(permissions.removeAssignment && isCurrent && (!movementPlanPending || currentMovement) && !deletionPending
                  ? [{
                    id: 'close-position', label: 'Finalizar', icon: <CircleStop className="size-4" />, variant: 'danger' as const,
                    disabled: org.isBusy || org.isClosing || runningWork || pendingCommand,
                    minSelections: 0,
                    onClick: () => { setModalAction({ kind: 'close', assignment, movement: currentMovement }); }
                  }]
                  : []),
              ] : []),
                ...(permissions.cancelSchedule && (!disabled || canCancelPlans) && isScheduled && !activeMovement
                  ? [
                    {
                      id: 'cancel-future',
                      label: 'Cancelar asignación',
                      icon: <XCircle className="size-4" />,
                      variant: 'danger' as const,
                      disabled: org.isCancelingFuture || isCancelingFutureLocal || deletionPending || pendingCommand || runningWork,
                      minSelections: 0,
                      onClick: () =>
                        deleteMode === 'Governed'
                          ? openActionModal('cancel', assignment)
                          : handleCancelFuture(assignment.id),
                    },
                  ]
                  : []),
            ];

            const action = rowActions.length > 0 ? (
              <ActionContextMenu
                actions={rowActions}
                selectedCount={1}
                align="end"
                side="bottom"
                icon={<MoreHorizontal className="size-4 shrink-0" />}
              />
            ) : null;
            const pendingCancellationActions = rowActions.filter(x => (x.id.startsWith('cancel-')
              || x.id === 'exclusions' || x.id === 'return-origin' || x.id === 'close-position') && !x.disabled);
            const pendingActionOptions: SelectionActionOption[] = [rowActions[0]!, ...pendingCancellationActions];
            const pendingAction = pendingActionOptions.length > 0 ? (
              <ActionContextMenu actions={pendingActionOptions} selectedCount={1} align="end" side="bottom"
                icon={<MoreHorizontal className="size-4 shrink-0" />} />
            ) : null;

            return (
              <PersonAssignmentRow
                key={String(assignment.id)}
                id={String(assignment.id)}
                title={positionTitle}
                subtitle={[movementSubtitle, exclusionSummary(String(assignment.id))].filter(Boolean).join(' · ')}
                isPrimary={assignment.isPrimary}
                status={assignment.statusLabel}
                source={String(assignment.assignmentSource ?? 'Manual SATAxis')}
                deletionPending={deletionPending}
                governedOperations={assignment.governedOperations}
                relatedOperations={exclusionOperations(String(assignment.id))}
                pendingAction={pendingAction}
                disabled={disabled && !(canCancelPlans && isScheduled)}
                allowActionWhenDisabled
                validFrom={assignment.validFrom}
                validTo={assignment.validTo}
                action={action}
              />
            );
          }}
        />
      )}

      {/* Modal unificado para acciones sobre asignaciones existentes */}
      {!isCreate && (
        <PersonAssignmentActionModal
          personId={personId}
          isOpen={Boolean(modalAction)}
          onClose={() => setModalAction(null)}
          actionKind={modalAction?.kind ?? null}
          assignment={modalAction?.assignment ?? null}
          movement={modalAction?.movement}
          deleteMode={deleteMode}
          systemTimeZone={systemTimeZone}
          onExecute={handleExecuteAssignmentAction}
          isSubmitting={isSubmittingModal}
        />
      )}

      {/* Modal autónomo para asignar puesto y unidad organizativa */}
      {editor && <ExclusionEditor editor={editor} canManage={permissions.manageExclusions} onClose={() => setEditor(undefined)} />}
      <PersonAssignPositionModal
        personId={personId}
        accountReviewControl={<LogicalAccountReviewButton visible={accountReview.hasReviewedAccounts} disabled={org.isAssigning} onReview={accountReview.reconsider} />}
        accountResolutionDirty={accountReview.hasChanges}
        accountStepView={accountStepView}
        open={isAssignModalOpen}
        onClose={() => { accountReview.clear(); setIsAssignModalOpen(false); }}
        isCreate={isCreate}
        isFirstAssignment={isFirstAssignment}
        existingAssignments={isCreate ? formData.organizationalAssignments : org.assignments}
        isSubmitting={!isCreate && org.isAssigning}
        onSubmit={handleAssignSubmit}
      />
    </AssignmentSectionLayout>
  );
}

export default PersonOrganizationalAssignmentsSection;
