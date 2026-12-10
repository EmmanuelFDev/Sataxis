import { listKey, type Selection as ExclusionSelection } from '@/features/persons/access-exclusions/exclusions';
import { api } from '@/services/api';
import { useGeneralOperationReasonMode } from '@/shared/governed-operations/useGeneralOperationReasonMode';
import type { PersonOrganizationalMovement } from '../domain/personOrganization.types';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { combineGovernedOperationQueryMeta, governedOperationArrayRefreshQueryMeta, governedRelatedCollectionQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useGovernedTerminalTransition } from '@/shared/governed-operations/useGovernedTerminalTransition';
import { useAssignmentValidityBoundary } from '../../shared/useAssignmentValidityBoundary';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import type { ReviewFormalLogicalAccounts } from './useFormalLogicalAccountReview';
import { formalAssignmentConfirmation } from '../domain/formalAssignmentConfirmation';
import {
  governedUpdateFeedback,
  isGovernedUpdateReceipt,
  type GovernedUpdateReceipt,
} from '@/shared/api/governedUpdate';
import { waitForQueryProjection } from '@/shared/query/waitForQueryProjection';
import { getPersonOrganizationalAssignments } from '../api/personOrganizationRepository';
import type { PersonOrganizationalAssignment } from '../domain/personOrganization.types';
import {
  createGovernedPositionAssignment,
  previewAssignmentApproval,
  moveGovernedPositionAssignment,
  closeGovernedPositionAssignment,
  makePrimaryGovernedPositionAssignment,
  cancelFutureGovernedPositionAssignment,
} from '../../api/identityGovernanceRepository';

export interface UsePersonOrganizationalAssignmentsOptions {
  enabled?: boolean;
  reviewLogicalAccounts: ReviewFormalLogicalAccounts;
}

export interface AssignPositionParams {
  organizationUnitPositionId: string;
  exclusions?: ExclusionSelection;
  isPrimary?: boolean;
  validFrom?: string;
  validTo?: string | null;
}

export interface MovePositionParams {
  assignmentId: EntityId;
  organizationUnitPositionId: string;
  exclusions?: ExclusionSelection;
  effectiveAt?: string;
  useCurrentTime?: boolean;
  rowVersion?: string;
  isTemporary?: boolean;
  returnAt?: string;
  logicalAccountDecisions?: LogicalAccountRequirementDecision[];
  reason: string;
}

export interface ClosePositionParams {
  assignmentId: EntityId;
  effectiveAt: string;
  reason: string;
}

export interface MakePrimaryParams {
  assignmentId: EntityId;
  effectiveAt: string;
  reason: string;
}

export function usePersonOrganizationalAssignments(
  personId: EntityId | null | undefined,
  { enabled = true, reviewLogicalAccounts }: UsePersonOrganizationalAssignmentsOptions,
) {
  const queryClient = useQueryClient();
  const assignPolicy = useActionExecutionPolicy({ entityType: 'Person', operationType: 'AssignOrganizationalPosition' });
  const removePolicy = useActionExecutionPolicy({ entityType: 'Person', operationType: 'RemoveOrganizationalAssignment' });
  const schedulePolicy = useActionExecutionPolicy({ entityType: 'Person', operationType: 'CancelOrganizationalSchedule' });
  const invalidateDomain = useInvalidateDomain();
  const { notifyPromise, notifyError } = useToastNotification();

  const queryKey = DOMAIN_QUERIES.persons.keys.organizationalAssignments(personId ?? '');

  const query = useQuery<PersonOrganizationalAssignment[]>({
    queryKey,
    queryFn: ({ signal }) => getPersonOrganizationalAssignments(personId!, signal),
    enabled: Boolean(personId && enabled),
    ...DOMAIN_QUERIES.persons.organizationalAssignments,
    meta: combineGovernedOperationQueryMeta(
      governedOperationArrayRefreshQueryMeta<PersonOrganizationalAssignment>('PersonOrganizationalAssignment'),
      governedRelatedCollectionQueryMeta('Person', personId),
    ),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      (currentQuery.state.data ?? []).flatMap(assignment => assignment.governedOperations),
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      (currentQuery.state.data ?? []).flatMap(assignment => assignment.governedOperations),
    ),
    refetchIntervalInBackground: false,
  });

  const movementKey = DOMAIN_QUERIES.persons.keys.organizationalMovements(personId ?? '');
  const movementQuery = useQuery({
    queryKey: movementKey,
    queryFn: ({ signal }) => api.raw<PersonOrganizationalMovement[]>(`/api/personorganizationalassignments/movements/${personId}`, { signal: signal }),
    enabled: Boolean(personId && enabled), ...DOMAIN_QUERIES.persons.organizationalAssignments
  });
  useEffect(() => {
    // La preparación puede terminar mientras sus transiciones siguen programadas.
    // Releer el plan con cada cambio autoritativo de las asignaciones, sin esperar a esos hijos.
    if (personId && query.data) {
      void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.organizationalMovements(personId) });
    }
  }, [personId, query.data, queryClient]);
  const governedOperations = (query.data ?? []).flatMap(assignment => assignment.governedOperations);
  useAssignmentValidityBoundary((query.data ?? []).flatMap(x => [x.validFrom, x.validTo]), () => {
    void queryClient.invalidateQueries({ queryKey });
    void queryClient.invalidateQueries({ queryKey: movementKey });
    if (personId) void queryClient.invalidateQueries({ queryKey: listKey(personId) });
    if (personId) void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.laborRoles(personId) });
    void invalidateDomain('persons');
  }, enabled && Boolean(personId));
  useGovernedTerminalTransition(governedOperations, async () => {
    await queryClient.invalidateQueries({ queryKey });
    await queryClient.invalidateQueries({ queryKey: movementKey });
    if (personId) await queryClient.invalidateQueries({ queryKey: listKey(personId) });
    await invalidateDomain('persons');
  });

  const assignPositionMutation = useMutation({
    mutationFn: ({ organizationUnitPositionId, isPrimary = false, validFrom, validTo, operationReason, logicalAccountDecisions, exclusions }: AssignPositionParams & { operationReason: string | null; logicalAccountDecisions: LogicalAccountRequirementDecision[] }) =>
      createGovernedPositionAssignment({
        personId,
        organizationUnitPositionId,
        isPrimary,
        validFrom: validFrom ?? new Date().toISOString(),
        validTo: validTo ?? null,
        exclusions,
        source: 'Manual SATAxis',
        status: 'Active',
        operationReason,
        logicalAccountDecisions,
      }),
  });

  const movePositionMutation = useMutation({
    mutationFn: ({ assignmentId, ...payload }: MovePositionParams) =>
      moveGovernedPositionAssignment(assignmentId, payload),
  });

  const closePositionMutation = useMutation({
    mutationFn: ({ assignmentId, effectiveAt, reason }: ClosePositionParams) =>
      closeGovernedPositionAssignment(assignmentId, { effectiveAt, reason }),
  });

  const makePrimaryMutation = useMutation({
    mutationFn: ({ assignmentId, effectiveAt, reason }: MakePrimaryParams) =>
      makePrimaryGovernedPositionAssignment(assignmentId, { effectiveAt, reason }),
  });

  const cancelFutureMutation = useMutation({
    mutationFn: ({ assignmentId, reason }: { assignmentId: EntityId; reason: string }) =>
      cancelFutureGovernedPositionAssignment(assignmentId, { reason }),
  });

  const invalidateQueries = () => {
    void queryClient.invalidateQueries({ queryKey });
    void queryClient.invalidateQueries({ queryKey: movementKey });
    if (personId) {
      void queryClient.invalidateQueries({ queryKey: listKey(String(personId)) });
      void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.laborRoles(personId) });
    }
    void invalidateDomain('persons');
  };

  const assignPosition = async (params: AssignPositionParams | string) => {
    if (!personId) return false;
    const normalizedParams: AssignPositionParams =
      typeof params === 'string'
        ? { organizationUnitPositionId: params, isPrimary: (query.data ?? []).length === 0 }
        : params;

    if (!normalizedParams.organizationUnitPositionId) return false;
    if (!assignPolicy.isReady || !assignPolicy.operationReasonMode) return false;
    const assignment = { personId, exclusions: normalizedParams.exclusions, organizationUnitPositionId: normalizedParams.organizationUnitPositionId,
      isPrimary: normalizedParams.isPrimary ?? false, validFrom: normalizedParams.validFrom ?? new Date().toISOString(),
      validTo: normalizedParams.validTo ?? null };
    const message = '¿Asignar esta Posición a la Identidad?';
    let confirmationMessage = message;
    let logicalAccountDecisions: LogicalAccountRequirementDecision[] | null;
    try {
      const preview = await previewAssignmentApproval(assignment);
      logicalAccountDecisions = await reviewLogicalAccounts(preview.logicalAccountRequirements ?? []);
      if (logicalAccountDecisions === null) return false;
      confirmationMessage = formalAssignmentConfirmation(preview, message, logicalAccountDecisions);
    } catch (error) {
      notifyError(error, 'No se pudo consultar el efecto de la asignación');
      return false;
    }
    const operationReason = await confirmOperationReason('create', {
      mode: assignPolicy.operationReasonMode,
      requiredByApproval: assignPolicy.operationReasonRequiredByApproval === true,
    }, '', () => {}, { title: 'Confirmar asignación', message: confirmationMessage, confirmLabel: 'Asignar' });
    if (operationReason === null) return false;

    const existingAssignmentIds = new Set((query.data ?? []).map(assignment => String(assignment.id)));
    const operation = async () => {
      const response = await assignPositionMutation.mutateAsync({ ...assignment, operationReason, logicalAccountDecisions });
      invalidateQueries();
      const projected = await waitForQueryProjection<PersonOrganizationalAssignment[]>({
        queryClient,
        queryKey,
        predicate: assignments => Boolean(assignments?.some(assignment =>
          !existingAssignmentIds.has(String(assignment.id))
          && String(assignment.organizationUnitPositionId) === String(normalizedParams.organizationUnitPositionId))),
      });
      return { response, projected };
    };
    const result = await notifyPromise(operation(), {
      loading: 'Registrando la asignación de puesto…',
      success: ({ response, projected }) => projected
        ? 'El puesto se asignó correctamente.'
        : isGovernedUpdateReceipt(response)
          ? assignmentRequestFeedback(response)
          : 'La asignación sigue en curso y aparecerá en la lista cuando termine el procesamiento.',
      errorMessage: 'Error al asignar la posición laboral',
    }, { duration: 7000 });

    if (result !== false) {
      return true;
    }
    return false;
  };

  const movePosition = async (params: MovePositionParams) => {
    if (!params.assignmentId || !params.organizationUnitPositionId) return false;
    const result = await notifyPromise(
      movePositionMutation.mutateAsync({ ...params, reason: params.reason.trim() }),
      {
        loading: 'Moviendo asignación...',
        success: (result) => result?.message ? String(result.message) : 'Se registró la solicitud de movimiento. Consulte su estado en la ficha.',
        errorMessage: 'Error al mover la asignación organizativa',
      },
    );
    if (result !== false) {
      invalidateQueries();
      return true;
    }
    return false;
  };

  const closePosition = async ({ assignmentId, effectiveAt, reason }: ClosePositionParams) => {
    if (!assignmentId) return false;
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

  const makePrimary = async ({ assignmentId, effectiveAt, reason }: MakePrimaryParams) => {
    if (!assignmentId) return false;
    const result = await notifyPromise(
      makePrimaryMutation.mutateAsync({ assignmentId, effectiveAt, reason: reason.trim() }),
      {
        loading: 'Cambiando asignación principal...',
        success: (res: any) => (res?.message ? String(res.message) : 'Se envió correctamente la solicitud.'),
        errorMessage: 'Error al cambiar la asignación principal',
      },
    );
    if (result !== false) {
      invalidateQueries();
      return result;
    }
    return false;
  };

  const cancelFuture = async (assignmentId: EntityId, providedReason?: string) => {
    if (!assignmentId) return false;
    if (providedReason === undefined && (!removePolicy.isReady || !removePolicy.operationReasonMode)) return false;
    const reason = providedReason ?? await confirmOperationReason('edit', {
      mode: removePolicy.operationReasonMode!,
      requiredByApproval: removePolicy.operationReasonRequiredByApproval === true,
    }, '', () => {}, { title: 'Cancelar asignación futura', message: '¿Cancelar esta asignación futura? Se descartarán las altas y los retiros de exclusiones preparados para ella. Las reglas anteriores se conservan.', confirmLabel: 'Cancelar asignación' });
    if (reason === null) return false;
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

  const cancelPlanMutation = useMutation({
    mutationFn: ({ path, ...payload }: { path: string; rowVersion: string; reason: string; effectiveAt?: string; logicalAccountDecisions?: LogicalAccountRequirementDecision[] }) =>
      api.post<{ message?: string }>(path, payload),
  });
  async function cancelPlan(path: string, rowVersion?: string, summary?: string) {
    if (!rowVersion) return false;
    if (!schedulePolicy.isReady || !schedulePolicy.operationReasonMode) return false;
    const reason = await confirmOperationReason('edit', {
      mode: schedulePolicy.operationReasonMode,
      requiredByApproval: schedulePolicy.operationReasonRequiredByApproval === true,
    }, '', () => {}, { title: 'Cancelar programación', message: summary ? '¿Cancelar esta programación? ' + summary + '. Se descartarán sólo los cambios de exclusiones preparados para los tramos cancelados.' : '¿Cancelar esta programación?', confirmLabel: 'Cancelar' });
    if (reason === null) return false;
    const result = await notifyPromise(cancelPlanMutation.mutateAsync({ path, rowVersion, reason: reason.trim() }), {
      loading: 'Registrando cancelación…', success: response => response.message ?? 'Se registró la solicitud de cancelación.',
      errorMessage: 'No se pudo cancelar la programación',
    });
    invalidateQueries();
    return result !== false;
  }
  const cancelPendingMutation = useMutation({
    mutationFn: ({ taskId, operationReason }: { taskId: string; operationReason: string }) =>
      api.post(`/api/accesschangetasks/${taskId}/revert`, { operationReason }),
  });
  const generalReasonMode = useGeneralOperationReasonMode();
  const [pendingCancellation, setPendingCancellation] = useState<{ taskId: string; reason: string } | null>(null);
  async function cancelPendingTask(taskId: string) {
    if (!generalReasonMode) return;
    const operationReason = await confirmOperationReason('edit', {
      mode: generalReasonMode, requiredByApproval: false,
    }, pendingCancellation?.taskId === taskId ? pendingCancellation.reason : '',
    value => setPendingCancellation({ taskId, reason: value }), { title: 'Cancelar cambio planificado',
      message: 'Se cancelará la propuesta todavía no aplicada.', confirmLabel: 'Cancelar' });
    if (operationReason === null) return;
    const result = await notifyPromise(cancelPendingMutation.mutateAsync({ taskId, operationReason }), {
      loading: 'Cancelando propuesta…', success: 'Se canceló la propuesta pendiente.', errorMessage: 'No se pudo cancelar la propuesta',
    });
    if (result !== false) setPendingCancellation(null);
    invalidateQueries();
  }
  async function returnMovement(movement: PersonOrganizationalMovement, rowVersion: string | undefined, reason: string, effectiveAt?: string,
    logicalAccountDecisions?: LogicalAccountRequirementDecision[]) {
    if (!movement.canCompensate || !rowVersion) return false;
    const result = await notifyPromise(cancelPlanMutation.mutateAsync({
      path: `/api/personorganizationalassignments/movements/${movement.id}/cancel`,
      rowVersion, reason: reason.trim(), effectiveAt, logicalAccountDecisions,
    }), {
      loading: 'Registrando vuelta…', success: response => response.message ?? 'Se registró la solicitud de vuelta.',
      errorMessage: 'No se pudo registrar la vuelta',
    });
    invalidateQueries();
    return result !== false;
  }
  const isBusy = cancelPlanMutation.isPending || cancelPendingMutation.isPending ||
    assignPositionMutation.isPending ||
    movePositionMutation.isPending ||
    closePositionMutation.isPending ||
    makePrimaryMutation.isPending ||
    cancelFutureMutation.isPending;

  return {
    assignments: query.data ?? [],
    movements: movementQuery.data ?? [],
    returnMovement,
    cancelMovement: (movement: PersonOrganizationalMovement, summary?: string) => cancelPlan(
      `/api/personorganizationalassignments/movements/${movement.id}/cancel`, movement.rowVersion, summary),
    cancelClosure: (assignment: PersonOrganizationalAssignment) => cancelPlan(
      `/api/personorganizationalassignments/${assignment.id}/cancelclosure`, assignment.rowVersion),
    cancelPendingTask,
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

function assignmentRequestFeedback(response: GovernedUpdateReceipt): string {
  const status = response.task?.workerDispatch?.status ?? response.task?.snapshot?.status;
  if (status === 'Queued' || status === 'Dispatched' || status === 'Scheduled' || status === 'Running') {
    return 'La asignación sigue en curso y aparecerá en la lista cuando termine el procesamiento.';
  }
  return governedUpdateFeedback(response);
}

export default usePersonOrganizationalAssignments;
