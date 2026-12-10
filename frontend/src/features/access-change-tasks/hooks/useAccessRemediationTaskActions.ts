import type { ApprovalDecisionTarget } from '@/shared/governed-operations/approvalFlow';
import { useCallback, useEffect, useRef, useState } from 'react';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { mapAccessRemediationTask } from '../domain/accessRemediationTask.mapper';
import { remediationQueuePresentation } from '../domain/accessRemediationTask.presentation';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useGeneralOperationReasonMode } from '@/shared/governed-operations/useGeneralOperationReasonMode';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { isGovernedOperationQuery } from '@/shared/governed-operations/governedOperationQuery';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { api } from '@/services/api';
import { systemLocalDateTimeToUtc, useSystemTimeZone } from '@/services/systemTimeZone';
import type { EntityId } from '@/shared/entityId';
import { accessRemediationTasksApi, type SapRoleRecoveryRequest } from '../api/accessRemediationTasksApi';
import type {
  AccessRemediationActionDialogState,
  AccessRemediationActionForm,
  AccessRemediationActionKind,
  AccessRemediationTask,
} from '../domain/accessRemediationTask.types';

export interface ResponsibleUserOption {
  id: EntityId;
  username: string;
  displayName?: string;
  isActive?: boolean;
}

const emptyActionForm: AccessRemediationActionForm = {
  comment: '',
  responsibleSysUserId: '',
  resultSummary: '',
  evidenceReference: '',
  expiresAt: '',
  remoteExecutionFinished: false,
};

function hasActionFormChanges(
  current: AccessRemediationActionForm,
  initial: AccessRemediationActionForm
) {
  return current.comment !== initial.comment
    || current.responsibleSysUserId !== initial.responsibleSysUserId
    || current.resultSummary !== initial.resultSummary
    || current.evidenceReference !== initial.evidenceReference
    || current.expiresAt !== initial.expiresAt
    || current.remoteExecutionFinished !== initial.remoteExecutionFinished;
}

function getActionFormValidationSignature(form: AccessRemediationActionForm) {
  return [
    form.comment.trim().length > 0,
    form.comment.trim().length >= 10,
    form.responsibleSysUserId !== '',
    form.resultSummary.trim().length > 0,
    form.evidenceReference.trim().length > 0,
    form.expiresAt !== '',
    form.remoteExecutionFinished,
    form.evidenceReference.length <= 1000,
    form.comment.length <= 4000,
  ].join(':');
}

export function useAccessRemediationTaskActions() {
  const queryClient = useQueryClient();
  const { notifySuccess, notifyError, notifyPromise } = useToastNotification();
  const { data: systemTimeZone } = useSystemTimeZone();
  const dispatchReasonMode = useGeneralOperationReasonMode();
  const ianaId = systemTimeZone?.ianaId ?? 'UTC';

  const submittingDecision = useRef(false);
  const [actionDialog, setActionDialog] = useState<AccessRemediationActionDialogState | null>(null);
  const [renderedActionForm, setRenderedActionForm] = useState<AccessRemediationActionForm>(emptyActionForm);
  const latestActionFormRef = useRef<AccessRemediationActionForm>(emptyActionForm);
  const initialActionFormRef = useRef<AccessRemediationActionForm>(emptyActionForm);
  const actionFormDirtyRef = useRef(false);
  const actionFormValidationRef = useRef(getActionFormValidationSignature(emptyActionForm));
  const [hasPendingActionFormChanges, setHasPendingActionFormChanges] = useState(false);
  const pendingActionFormUpdateRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const [responsibleUsers, setResponsibleUsers] = useState<ResponsibleUserOption[]>([]);

  const replaceActionForm = useCallback((next: AccessRemediationActionForm) => {
    if (pendingActionFormUpdateRef.current !== null) {
      clearTimeout(pendingActionFormUpdateRef.current);
      pendingActionFormUpdateRef.current = null;
    }
    initialActionFormRef.current = next;
    latestActionFormRef.current = next;
    actionFormDirtyRef.current = false;
    actionFormValidationRef.current = getActionFormValidationSignature(next);
    setHasPendingActionFormChanges(false);
    setRenderedActionForm(next);
  }, []);

  useEffect(() => () => {
    if (pendingActionFormUpdateRef.current !== null) {
      clearTimeout(pendingActionFormUpdateRef.current);
    }
  }, []);

  const invalidateTasks = async (deviationMayHaveChanged = false) => {
    await Promise.all([
      queryClient.invalidateQueries({ predicate: isGovernedOperationQuery }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain }),
      ...(deviationMayHaveChanged ? [queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessDeviations.keys.domain })] : []),
    ]);
  };

  const loadResponsibleUsers = async () => {
    if (responsibleUsers.length > 0) return;
    const result = await api.list<{ id: EntityId; username: string; displayName?: string; isActive?: boolean }>(
      'sysusers',
      1,
      250
    );
    const active = result.items.filter((item) => item.isActive !== false);
    setResponsibleUsers(active);
  };

  const openAction = async (action: AccessRemediationActionKind, task: AccessRemediationTask) => {
    if (actionDialog && !await guard.confirmDiscard()) return;
    guard.markSaved();
    replaceActionForm({ ...emptyActionForm });
    setActionDialog({ action, task });

    if (action === 'assign') {
      try {
        await loadResponsibleUsers();
      } catch (err) {
        notifyError(err instanceof Error ? err.message : 'No se pudieron cargar los responsables disponibles.');
      }
    }
  };

  const resetAction = () => {
    guard.markSaved();
    setActionDialog(null);
    replaceActionForm(emptyActionForm);
  };

  const updateActionForm = useCallback((patch: Partial<AccessRemediationActionForm>) => {
    latestActionFormRef.current = { ...latestActionFormRef.current, ...patch };
    const nextDirty = hasActionFormChanges(latestActionFormRef.current, initialActionFormRef.current);
    if (nextDirty !== actionFormDirtyRef.current) {
      actionFormDirtyRef.current = nextDirty;
      setHasPendingActionFormChanges(nextDirty);
    }
    const nextValidation = getActionFormValidationSignature(latestActionFormRef.current);
    if (nextValidation !== actionFormValidationRef.current) {
      actionFormValidationRef.current = nextValidation;
      setRenderedActionForm(latestActionFormRef.current);
    }
    if (pendingActionFormUpdateRef.current !== null) return;

    pendingActionFormUpdateRef.current = setTimeout(() => {
      pendingActionFormUpdateRef.current = null;
      setRenderedActionForm(latestActionFormRef.current);
    }, 0);
  }, []);

  const assignMutation = useMutation({
    mutationFn: ({ id, responsibleSysUserId, reason }: { id: EntityId; responsibleSysUserId: EntityId; reason: string }) =>
      accessRemediationTasksApi.assign(id, responsibleSysUserId, reason),
    onSuccess: async () => {
      notifySuccess('Responsable asignado correctamente.');
      resetAction();
      await invalidateTasks();
    },
    onError: (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo asignar el responsable.');
    },
  });

  const approveMutation = useMutation({
    mutationFn: ({ id, comment, workflowId, expectedLevel, target }: { id: EntityId; comment?: string; workflowId?: string; expectedLevel?: number; target?: ApprovalDecisionTarget }) =>
      accessRemediationTasksApi.approve(id, comment, workflowId, expectedLevel, target),
    onSuccess: async () => {
      notifySuccess('Aprobación registrada correctamente.');
      resetAction();
      await invalidateTasks();
    },
    onError: async (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo aprobar la operación.');
      await invalidateTasks();
    },
  });

  const rejectMutation = useMutation({
    mutationFn: ({ id, comment, workflowId, expectedLevel, target }: { id: EntityId; comment: string; workflowId?: string; expectedLevel?: number; target?: ApprovalDecisionTarget }) =>
      accessRemediationTasksApi.reject(id, comment, workflowId, expectedLevel, target),
    onSuccess: async () => {
      notifySuccess('La operación fue rechazada.');
      resetAction();
      await invalidateTasks(true);
    },
    onError: async (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo rechazar la operación.');
      await invalidateTasks();
    },
  });

  const reopenMutation = useMutation({
    mutationFn: ({ id, comment }: { id: EntityId; comment: string }) =>
      accessRemediationTasksApi.reopen(id, comment),
    onSuccess: async () => {
      notifySuccess('La operación fue reabierta.');
      resetAction();
      await invalidateTasks(true);
    },
    onError: (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo reabrir la operación.');
    },
  });

  const recalculateMutation = useMutation({
    mutationFn: ({ id, comment }: { id: EntityId; comment: string }) =>
      accessRemediationTasksApi.recalculate(id, comment),
    onSuccess: async (result) => {
      const task = mapAccessRemediationTask(result);
      notifySuccess(task.canSupplyOperationReason
        ? 'Operación recalculada. Registre el Motivo de la operación para iniciar su aprobación.'
        : task.status === 'PendingApproval'
        ? 'Operación recalculada. Espera las aprobaciones vigentes.'
        : task.workerDispatch?.status === 'Queued'
        ? 'Operación recalculada y enviada al Worker.'
        : task.status === 'PendingExecution'
        ? 'Operación recalculada. Puede enviarse al Worker.'
        : 'Operación recalculada. La configuración todavía no permite ejecutarla.');
      resetAction();
      await invalidateTasks();
    },
    onError: (err: unknown) => notifyError(err instanceof Error ? err.message : 'No se pudo recalcular la operación.'),
  });

  const completeManualMutation = useMutation({
    mutationFn: ({
      id,
      data,
    }: {
      id: EntityId;
      data: { comment: string; resultSummary?: string; evidenceReference?: string };
    }) => accessRemediationTasksApi.completeManual(id, data),
    onSuccess: async () => {
      notifySuccess('Operación completada manualmente. Pendiente de verificación.');
      resetAction();
      await invalidateTasks();
    },
    onError: (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo completar la operación manualmente.');
    },
  });

  const registerExceptionMutation = useMutation({
    mutationFn: ({ id, data }: { id: EntityId; data: { comment: string; expiresAt?: string } }) =>
      accessRemediationTasksApi.registerException(id, data),
    onSuccess: async () => {
      notifySuccess('Excepción temporal registrada. Se creó la solicitud de excepción gobernada.');
      resetAction();
      await invalidateTasks();
    },
    onError: (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo registrar la excepción.');
    },
  });

  const verifyMutation = useMutation({
    mutationFn: ({ id, data }: { id: EntityId; data: { verified: boolean; comment: string } }) =>
      accessRemediationTasksApi.verify(id, data),
    onSuccess: async (_data, vars) => {
      notifySuccess(
        vars.data.verified ? 'Verificación exitosa registrada.' : 'Verificación fallida registrada.'
      );
      resetAction();
      await invalidateTasks();
    },
    onError: (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo registrar la verificación.');
    },
  });

  const observeMutation = useMutation({
    mutationFn: ({ id, comment, resolution }: { id: EntityId; comment?: string;
      resolution?: { manualExecutionFinished: boolean; comment: string; evidenceReference: string } }) =>
      resolution ? accessRemediationTasksApi.resolveManualFailure(id, resolution)
        : accessRemediationTasksApi.observe(id, comment),
    onSuccess: async () => {
      notifySuccess('Observación solicitada. Se programó la consulta sobre la plataforma.');
      resetAction();
      await invalidateTasks();
    },
    onError: (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo solicitar la observación.');
    },
  });

  const queueMutation = useMutation({
    mutationFn: ({ id, data }: { id: EntityId; data: { operationReason?: string | null }; successMessage: string }) =>
      accessRemediationTasksApi.queue(id, data),
    onSuccess: async () => {
      resetAction();
      await invalidateTasks();
    },
  });

  const supplyReasonMutation = useMutation({
    mutationFn: ({ id, rowVersion, reason }: { id: EntityId; rowVersion: string; reason: string }) =>
      accessRemediationTasksApi.supplyOperationReason(id, rowVersion, reason),
    onSuccess: async () => { notifySuccess('Motivo registrado. La operación espera aprobación.'); resetAction(); await invalidateTasks(); },
    onError: (err: unknown) => notifyError(err instanceof Error ? err.message : 'No se pudo registrar el Motivo.'),
  });

  const recoverSapMutation = useMutation({
    mutationFn: ({ id, data }: { id: EntityId; data: SapRoleRecoveryRequest }) =>
      accessRemediationTasksApi.recoverSap(id, data),
    onSuccess: async () => {
      notifySuccess('Recuperación SAP solicitada. El Worker consultará los roles antes de resolver el bloqueo.');
      resetAction();
      await invalidateTasks();
    },
    onError: (error: unknown) => {
      notifyError(error instanceof Error ? error.message : 'No se pudo solicitar la recuperación SAP.');
    },
  });

  const applyBulkMutation = useMutation({
    mutationFn: ({ ids, reason }: { ids: EntityId[]; reason: string | null }) => accessRemediationTasksApi.apply(ids, reason),
    onSuccess: async (result) => {
      const queued = result.queuedCount ?? 0;
      const skipped = result.skippedCount ?? 0;
      const failed = result.failedCount ?? 0;
      notifySuccess(
        `Despacho masivo: ${queued} encolada(s), ${skipped} omitida(s)${failed > 0 ? `, ${failed} fallida(s)` : ''}.`
      );
      await invalidateTasks();
    },
    onError: (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudieron despachar las operaciones seleccionadas.');
    },
  });

  const isBusy =
    assignMutation.isPending ||
    approveMutation.isPending ||
    rejectMutation.isPending ||
    reopenMutation.isPending ||
    recalculateMutation.isPending ||
    completeManualMutation.isPending ||
    registerExceptionMutation.isPending ||
    verifyMutation.isPending ||
    observeMutation.isPending ||
    recoverSapMutation.isPending ||
    queueMutation.isPending ||
    supplyReasonMutation.isPending ||
    applyBulkMutation.isPending;

  const dirty = Boolean(actionDialog) && hasPendingActionFormChanges;
  const guard = useUnsavedChangesGuard(dirty, isBusy, {
    blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false, preventExitWhileSaving: true,
  });
  const closeAction = (afterClose?: () => void) => guard.discardThen(() => {
    resetAction();
    afterClose?.();
  });
  const dismissSubmittedAction = (afterClose?: () => void) => {
    guard.markSaved();
    resetAction();
    afterClose?.();
  };

  const submitAction = async (workflowId?: string, expectedLevel?: number, target?: ApprovalDecisionTarget) => {
    if (!actionDialog || isBusy || submittingDecision.current) return;
    const { action, task } = actionDialog;
    const id = task.id;
    const actionForm = latestActionFormRef.current;

    submittingDecision.current = true;
    try {
    if (action === 'assign') {
      if (!actionForm.responsibleSysUserId || !dispatchReasonMode
        || (dispatchReasonMode === 'Required' && !actionForm.comment.trim()) || actionForm.comment.length > 4000) {
        notifyError('Seleccione un responsable y revise el Motivo de la asignación.');
        return;
      }
      await assignMutation.mutateAsync({
        id,
        responsibleSysUserId: actionForm.responsibleSysUserId,
        reason: actionForm.comment.trim(),
      });
    } else if (action === 'provide-reason') {
      if (!task.rowVersion || !task.canSupplyOperationReason || !actionForm.comment.trim() || actionForm.comment.length > 4000) {
        notifyError('Indique el Motivo y vuelva a consultar la tarea si cambió.');
        return;
      }
      await supplyReasonMutation.mutateAsync({ id, rowVersion: task.rowVersion, reason: actionForm.comment.trim() });
    } else if (action === 'approve') {
      if (task.requiresJustification && !task.justification.trim()) {
        notifyError('Primero debe registrarse el Motivo de la operación.');
        return;
      }
      await approveMutation.mutateAsync({ id, comment: actionForm.comment, workflowId, expectedLevel, target });
    } else if (action === 'reject') {
      if (!actionForm.comment.trim()) {
        notifyError('El comentario es obligatorio para rechazar.');
        return;
      }
      await rejectMutation.mutateAsync({ id, comment: actionForm.comment.trim(), workflowId, expectedLevel, target });
    } else if (action === 'reopen') {
      if (!actionForm.comment.trim()) {
        notifyError('El comentario es obligatorio para reabrir.');
        return;
      }
      await reopenMutation.mutateAsync({ id, comment: actionForm.comment.trim() });
    } else if (action === 'recalculate') {
      if (!dispatchReasonMode || (dispatchReasonMode === 'Required' && !actionForm.comment.trim()) || actionForm.comment.length > 4000) {
        notifyError('Revise el Motivo del recálculo y su configuración.'); return;
      }
      await recalculateMutation.mutateAsync({ id, comment: actionForm.comment.trim() });
    } else if (action === 'manual') {
      if (!actionForm.comment.trim()) {
        notifyError('El comentario es obligatorio para la ejecución manual.');
        return;
      }
      if (!actionForm.resultSummary.trim()) {
        notifyError('Debe indicar el resultado de la ejecución manual.');
        return;
      }
      if (task.requiresEvidence && !actionForm.evidenceReference.trim()) {
        notifyError('La política efectiva requiere una referencia de evidencia.');
        return;
      }
      await completeManualMutation.mutateAsync({
        id,
        data: {
          comment: actionForm.comment.trim(),
          resultSummary: actionForm.resultSummary.trim() || undefined,
          evidenceReference: actionForm.evidenceReference.trim() || undefined,
        },
      });
    } else if (action === 'exception') {
      if (actionForm.comment.trim().length < 10) {
        notifyError('La excepción requiere una justificación de al menos 10 caracteres.');
        return;
      }
      const rawExpiresAt = actionForm.expiresAt ? actionForm.expiresAt.trim() : '';
      const cleanExpiresAt = rawExpiresAt.length > 16 ? rawExpiresAt.slice(0, 16) : rawExpiresAt;
      const utcExpiresAt = cleanExpiresAt ? systemLocalDateTimeToUtc(cleanExpiresAt, ianaId) : undefined;
      await registerExceptionMutation.mutateAsync({
        id,
        data: {
          comment: actionForm.comment.trim(),
          expiresAt: utcExpiresAt,
        },
      });
    } else if (action === 'verify-success') {
      if (!actionForm.comment.trim()) {
        notifyError('Debe indicar el resultado de la verificación.');
        return;
      }
      await verifyMutation.mutateAsync({
        id,
        data: {
          verified: true,
          comment: actionForm.comment.trim(),
        },
      });
    } else if (action === 'verify-failure') {
      if (!actionForm.comment.trim()) {
        notifyError('El motivo del rechazo es obligatorio para indicar falla de verificación.');
        return;
      }
      await verifyMutation.mutateAsync({
        id,
        data: {
          verified: false,
          comment: actionForm.comment.trim(),
        },
      });
    } else if (action === 'observe') {
      await observeMutation.mutateAsync({ id, comment: actionForm.comment.trim() });
    } else if (action === 'resolve-manual') {
      if (!task.canResolveManualFailure || !actionForm.remoteExecutionFinished
        || !actionForm.evidenceReference.trim() || actionForm.evidenceReference.length > 1000
        || !actionForm.comment.trim() || actionForm.comment.length > 4000) {
        notifyError('Confirme la finalización de la ejecución manual e indique el motivo y la evidencia.');
        return;
      }
      await observeMutation.mutateAsync({ id, resolution: {
        manualExecutionFinished: true, comment: actionForm.comment.trim(),
        evidenceReference: actionForm.evidenceReference.trim(),
      } });
    } else if (action === 'recover-sap') {
      if (!task.sapRecovery || task.sapRecovery.resolvedAt || !actionForm.remoteExecutionFinished
        || !actionForm.evidenceReference.trim() || actionForm.evidenceReference.length > 1000
        || !actionForm.comment.trim() || actionForm.comment.length > 4000) {
        notifyError('Confirme la finalización de la llamada SAP e indique el motivo y la referencia de evidencia.');
        return;
      }
      await recoverSapMutation.mutateAsync({ id, data: {
        attemptId: task.sapRecovery.attemptId, remoteExecutionFinished: true,
        comment: actionForm.comment.trim(), evidenceReference: actionForm.evidenceReference.trim(),
      } });
    } else if (action === 'queue') {
      if (!dispatchReasonMode || (dispatchReasonMode === 'Required' && !actionForm.comment.trim()) || actionForm.comment.length > 4000) {
        notifyError('Revise el Motivo del despacho y su configuración.');
        return;
      }
      const successMessage = remediationQueuePresentation(task).successMessage;
      const result = await notifyPromise(queueMutation.mutateAsync({
        id,
        successMessage,
        data: {
          operationReason: actionForm.comment.trim() || null,
        },
      }), {
        loading: 'Solicitando el reintento…',
        success: successMessage,
        errorMessage: 'No se pudo solicitar el reintento',
      }, { presentation: 'toast' });
      if (result === false) return false;
    }
    return true;
    } catch {
      // Cada mutación informa el error mediante onError y conserva el borrador.
      return false;
    } finally { submittingDecision.current = false; }
  };

  return {
    isBusy,
    isProcessing: isBusy,
    actionDialog,
    dispatchReasonMode,
    actionForm: renderedActionForm,
    responsibleUsers,
    openAction,
    closeAction,
    dismissSubmittedAction,
    updateActionForm,
    submitAction,
    applyBulkMutation,
    applySelectedBatch: async (ids: EntityId[], reason: string | null) => {
      return applyBulkMutation.mutateAsync({ ids, reason });
    },
  };
}
