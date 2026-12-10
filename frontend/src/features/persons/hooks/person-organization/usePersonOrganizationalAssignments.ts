import { isGovernedUpdateReceipt, governedUpdateFeedback } from '@/shared/api/governedUpdate';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { sataxisPrompt } from '@/features/dialogs/SataxisDialogs';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { governedRelatedCollectionQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import {
  getPersonOrganizationalAssignments,
  type PersonOrganizationalAssignment,
} from '../../api/personOrganizationRepository';
import {
  createGovernedPositionAssignment,
  moveGovernedPositionAssignment,
  closeGovernedPositionAssignment,
  makePrimaryGovernedPositionAssignment,
  cancelFutureGovernedPositionAssignment,
} from '../../api/identityGovernanceRepository';

export interface UsePersonOrganizationalAssignmentsOptions {
  enabled?: boolean;
}

export interface AssignPositionParams {
  organizationUnitPositionId: string;
  isPrimary?: boolean;
  validFrom?: string;
}

export interface MovePositionParams {
  assignmentId: EntityId;
  organizationUnitPositionId: string;
  effectiveAt?: string;
  useCurrentTime?: boolean;
  reason?: string;
}

export interface ClosePositionParams {
  assignmentId: EntityId;
  effectiveAt: string;
  reason?: string;
}

export interface MakePrimaryParams {
  assignmentId: EntityId;
  effectiveAt: string;
  reason?: string;
}

function assignmentPositionLabel(assignment?: PersonOrganizationalAssignment) {
  return assignment?.positionName || assignment?.positionCode || 'La asignación seleccionada';
}

function formatEffectiveAt(value: string, timeZone: string) {
  return formatUtcInSystemTimeZone(value, timeZone);
}

export function usePersonOrganizationalAssignments(
  personId: EntityId | null | undefined,
  { enabled = true }: UsePersonOrganizationalAssignmentsOptions = {},
) {
  const queryClient = useQueryClient();
  const assignPolicy = useActionExecutionPolicy({ entityType: 'Person', operationType: 'AssignOrganizationalPosition' });
  const { notifyPromise } = useToastNotification();
  const displayTimeZone = useDisplayTimeZone();

  const queryKey = DOMAIN_QUERIES.persons.keys.organizationalAssignments(personId ?? '');

  const query = useQuery<PersonOrganizationalAssignment[]>({
    queryKey,
    queryFn: ({ signal }) => getPersonOrganizationalAssignments(personId!, signal),
    enabled: Boolean(personId && enabled),
    ...DOMAIN_QUERIES.persons.organizationalAssignments,
    meta: governedRelatedCollectionQueryMeta('Person', personId),
  });

  const assignPositionMutation = useMutation({
    mutationFn: ({ organizationUnitPositionId, isPrimary = false, validFrom, operationReason }: AssignPositionParams & { operationReason: string | null }) =>
      createGovernedPositionAssignment({
        personId,
        organizationUnitPositionId,
        isPrimary,
        validFrom: validFrom ?? new Date().toISOString(),
        source: 'Manual SATAxis',
        status: 'Active',
        operationReason,
      }),
  });

  const movePositionMutation = useMutation({
    mutationFn: ({ assignmentId, organizationUnitPositionId, effectiveAt, useCurrentTime, reason }: MovePositionParams & { reason: string }) =>
      moveGovernedPositionAssignment(assignmentId, { organizationUnitPositionId, effectiveAt, useCurrentTime, reason }),
  });

  const closePositionMutation = useMutation({
    mutationFn: ({ assignmentId, effectiveAt, reason }: ClosePositionParams & { reason: string }) =>
      closeGovernedPositionAssignment(assignmentId, { effectiveAt, reason }),
  });

  const makePrimaryMutation = useMutation({
    mutationFn: ({ assignmentId, effectiveAt, reason }: MakePrimaryParams & { reason: string }) =>
      makePrimaryGovernedPositionAssignment(assignmentId, { effectiveAt, reason }),
  });

  const cancelFutureMutation = useMutation({
    mutationFn: ({ assignmentId, reason }: { assignmentId: EntityId; reason: string }) =>
      cancelFutureGovernedPositionAssignment(assignmentId, { reason }),
  });

  const invalidateQueries = () => {
    void queryClient.invalidateQueries({ queryKey });
    if (personId) {
      void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.laborRoles(personId) });
    }
  };

  const assignPosition = async (params: AssignPositionParams | string) => {
    if (!personId) return false;
    const normalizedParams: AssignPositionParams =
      typeof params === 'string'
        ? { organizationUnitPositionId: params, isPrimary: (query.data ?? []).length === 0 }
        : params;

    if (!normalizedParams.organizationUnitPositionId) return false;
    if (!assignPolicy.isReady || !assignPolicy.operationReasonMode) return false;
    const operationReason = await confirmOperationReason('create', {
      mode: assignPolicy.operationReasonMode,
      requiredByApproval: assignPolicy.operationReasonRequiredByApproval === true,
    }, '', () => {}, { title: 'Confirmar asignación', message: '¿Asignar esta Posición a la Identidad?', confirmLabel: 'Asignar' });
    if (operationReason === null) return false;

    const result = await notifyPromise(assignPositionMutation.mutateAsync({ ...normalizedParams, operationReason }), {
      loading: 'Asignando posición laboral...',
      success: (result) => isGovernedUpdateReceipt(result) ? governedUpdateFeedback(result) : 'Asignación organizativa agregada.',
      errorMessage: 'Error al asignar la posición laboral',
    });

    if (result !== false) {
      invalidateQueries();
      return true;
    }
    return false;
  };

  const movePosition = async ({ assignmentId, organizationUnitPositionId, effectiveAt, useCurrentTime, reason: providedReason }: MovePositionParams) => {
    if (!assignmentId || !organizationUnitPositionId) return false;
    const reason = providedReason ?? await sataxisPrompt('Indique el motivo del movimiento.', '', { required: true });
    if (!reason?.trim()) return false;
    const result = await notifyPromise(
      movePositionMutation.mutateAsync({ assignmentId, organizationUnitPositionId, effectiveAt, useCurrentTime, reason: reason.trim() }),
      {
        loading: 'Moviendo asignación...',
        success: 'La asignación organizativa fue movida sin reescribir el período anterior.',
        errorMessage: 'Error al mover la asignación organizativa',
      },
    );
    if (result !== false) {
      invalidateQueries();
      return true;
    }
    return false;
  };

  const closePosition = async ({ assignmentId, effectiveAt, reason: providedReason }: ClosePositionParams) => {
    if (!assignmentId) return false;
    const reason = providedReason ?? await sataxisPrompt('Indique el motivo de la finalización.', '', { required: true });
    if (!reason?.trim()) return false;
    const result = await notifyPromise(
      closePositionMutation.mutateAsync({ assignmentId, effectiveAt, reason: reason.trim() }),
      {
        loading: 'Finalizando asignación...',
        success: (res: any) => {
          if (res?.message) return String(res.message);
          if (res && typeof res === 'object' && ('jobType' in res || 'executionTaskId' in res || 'deletionTaskId' in res)) {
            return 'Solicitud de baja creada. La asignación continúa vigente hasta que el Worker aplique la tarea.';
          }
          return 'La asignación organizativa fue finalizada.';
        },
        errorMessage: 'Error al finalizar la asignación organizativa',
      },
    );
    if (result !== false) {
      invalidateQueries();
      return result;
    }
    return false;
  };

  const makePrimary = async ({ assignmentId, effectiveAt, reason: providedReason }: MakePrimaryParams) => {
    if (!assignmentId) return false;
    const reason = providedReason ?? await sataxisPrompt('Indique el motivo del cambio de Posición principal.', '', { required: true });
    if (!reason?.trim()) return false;
    const currentAssignments = query.data ?? [];
    const targetAssignment = currentAssignments.find(
      (assignment) => String(assignment.id) === String(assignmentId),
    );
    const previousPrimary = currentAssignments.find(
      (assignment) =>
        assignment.normalizedStatus === 'Current' &&
        assignment.isPrimary &&
        String(assignment.id) !== String(assignmentId),
    );
    const result = await notifyPromise(
      makePrimaryMutation.mutateAsync({ assignmentId, effectiveAt, reason: reason.trim() }),
      {
        loading: 'Cambiando asignación principal...',
        success: (res) => {
          if (isGovernedUpdateReceipt(res)) return governedUpdateFeedback(res);
          if (res?.queued === true) {
            const effectiveAtLabel = formatEffectiveAt(effectiveAt, displayTimeZone);
            const targetLabel = assignmentPositionLabel(targetAssignment);
            const previousLabel = assignmentPositionLabel(previousPrimary);
            return previousPrimary
              ? `Cambio de principal programado para el ${effectiveAtLabel}. ${targetLabel} pasará a ser principal y ${previousLabel} dejará de serlo.`
              : `Cambio de principal programado para el ${effectiveAtLabel}. ${targetLabel} pasará a ser principal.`;
          }
          return 'La asignación organizativa pasó a ser principal.';
        },
        errorMessage: 'Error al cambiar la asignación principal',
      },
    );
    if (result !== false) {
      invalidateQueries();
      return result;
    }
    return false;
  };

  const cancelFuture = async (assignmentId: EntityId) => {
    if (!assignmentId) return false;
    const reason = await sataxisPrompt('Indique el motivo de la cancelación de la asignación futura.', '', { required: true });
    if (!reason?.trim()) return false;
    const result = await notifyPromise(cancelFutureMutation.mutateAsync({ assignmentId, reason: reason.trim() }), {
      loading: 'Cancelando asignación futura...',
      success: (res: any) => {
        if (res?.message) return String(res.message);
        if (res && typeof res === 'object' && ('jobType' in res || 'executionTaskId' in res || 'deletionTaskId' in res)) {
          return 'Solicitud de baja creada. La asignación continúa vigente hasta que el Worker aplique la tarea.';
        }
        return 'La asignación futura fue cancelada.';
      },
      errorMessage: 'Error al cancelar la asignación futura',
    });
    if (result !== false) {
      invalidateQueries();
      return result;
    }
    return false;
  };

  const isBusy =
    assignPositionMutation.isPending ||
    movePositionMutation.isPending ||
    closePositionMutation.isPending ||
    makePrimaryMutation.isPending ||
    cancelFutureMutation.isPending;

  return {
    assignments: query.data ?? [],
    query,
    isLoading: query.isLoading,
    isFetching: query.isFetching,
    error: query.error,
    assignPosition,
    movePosition,
    closePosition,
    makePrimary,
    cancelFuture,
    isAssigning: assignPositionMutation.isPending,
    isMoving: movePositionMutation.isPending,
    isClosing: closePositionMutation.isPending,
    isMakingPrimary: makePrimaryMutation.isPending,
    isCancelingFuture: cancelFutureMutation.isPending,
    isBusy,
  };
}

export default usePersonOrganizationalAssignments;
