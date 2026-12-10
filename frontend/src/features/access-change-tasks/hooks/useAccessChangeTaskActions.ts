import type { ApprovalDecisionTarget } from '@/shared/governed-operations/approvalFlow';
import { useEffect, useRef, useState } from 'react';
import { retryLocalApplications } from '../domain/retryLocalApplications';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { isGovernedOperationQuery } from '@/shared/governed-operations/governedOperationQuery';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import type { EntityId } from '@/shared/entityId';
import { systemLocalDateTimeToUtc, useSystemTimeZone } from '@/services/systemTimeZone';
import { accessChangeTasksApi } from '../api/accessChangeTasksApi';
import { mapAccessChangeTask } from '../domain/accessChangeTask.mapper';
import { governedModelTaskFeedback } from '@/shared/governed-operations/governedModelChangeFeedback';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useGeneralOperationReasonMode } from '@/shared/governed-operations/useGeneralOperationReasonMode';
import { confirmFormSubmission } from '@/shared/forms/confirmFormSubmission';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import type { AccessChangeTask } from '../domain/accessChangeTask.types';

export interface ScheduleDialogState {
  ids: EntityId[];
  title: string;
}

export interface ExpirationExtensionDialogState {
  taskId: EntityId;
  title: string;
  reasonMode: OperationReasonMode | null;
}

export function useAccessChangeTaskActions() {
  const queryClient = useQueryClient();
  const { notifySuccess, notifyError } = useToastNotification();
  const { data: systemTimeZone } = useSystemTimeZone();
  const ianaId = systemTimeZone?.ianaId ?? 'UTC';
  const dispatchReasonMode = useGeneralOperationReasonMode();

  const [scheduleDialog, setScheduleDialog] = useState<ScheduleDialogState | null>(null);
  const [scheduleAt, setScheduleAt] = useState('');
  const [scheduleReason, setScheduleReason] = useState('');
  const [extensionDialog, setExtensionDialog] = useState<ExpirationExtensionDialogState | null>(null);
  const [extensionAt, setExtensionAt] = useState('');
  const [extensionReason, setExtensionReason] = useState('');

  const cacheReturnedTasks = (tasks: AccessChangeTask | AccessChangeTask[]) => {
    for (const task of Array.isArray(tasks) ? tasks : [tasks]) {
      queryClient.setQueryData(
        DOMAIN_QUERIES.accessChangeTasks.keys.item(task.id),
        task,
      );
    }
  };

  const invalidateTasks = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.domain }),
      queryClient.invalidateQueries({ predicate: isGovernedOperationQuery }),
    ]);
  };

  const approveMutation = useMutation({
    mutationFn: ({ id, comment, workflowId, expectedLevel, target }: { id: EntityId; comment?: string; workflowId?: string; expectedLevel?: number; target?: ApprovalDecisionTarget }) =>
      accessChangeTasksApi.approve(id, comment, workflowId, expectedLevel, target),
    onSuccess: result => {
      if (result?.executor === 'Api') {
        const task = mapAccessChangeTask(result);
        cacheReturnedTasks(task);
        if (task.applicationStatus === 'Failed') notifyError(governedModelTaskFeedback(task));
        else if (task.applicationStatus === 'PendingApproval') notifySuccess('Aprobación registrada. Aún quedan aprobaciones pendientes.');
        else notifySuccess(governedModelTaskFeedback(task));
      } else notifySuccess('Aprobación registrada. El cambio continuará según la política de ejecución.');
      void invalidateTasks();
    },
    onError: async (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo aprobar la tarea.');
      await invalidateTasks();
    },
  });

  const rejectMutation = useMutation({
    mutationFn: ({ id, comment, workflowId, expectedLevel, target }: { id: EntityId; comment: string; workflowId?: string; expectedLevel?: number; target?: ApprovalDecisionTarget }) =>
      accessChangeTasksApi.reject(id, comment, workflowId, expectedLevel, target),
    onSuccess: () => {
      notifySuccess('La tarea fue rechazada. Para reintentar debe generarse una solicitud nueva.');
      void invalidateTasks();
    },
    onError: async (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo rechazar la tarea.');
      await invalidateTasks();
    },
  });

  const applyNowMutation = useMutation({
    mutationFn: async ({ ids, reason }: { ids: EntityId[]; reason: string | null }) =>
      (await accessChangeTasksApi.applyNow(ids, reason)).map(mapAccessChangeTask),
    onSuccess: async (data, { ids }) => {
      cacheReturnedTasks(data);
      const count = Array.isArray(data) ? data.length : ids.length;
      notifySuccess(`${count} tarea(s) enviadas al Worker para ejecución inmediata.`);
    },
    onError: (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudieron aplicar las tareas seleccionadas.');
    },
  });

  const scheduleMutation = useMutation({
    mutationFn: ({ ids, scheduledAt, reason }: { ids: EntityId[]; scheduledAt: string; reason: string | null }) =>
      accessChangeTasksApi.schedule(ids, scheduledAt, reason),
    onSuccess: async (data, vars) => {
      const count = Array.isArray(data) ? data.length : vars.ids.length;
      notifySuccess(`${count} tarea(s) programadas para la fecha/hora indicada.`);
      await invalidateTasks();
    },
    onError: (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudieron programar las tareas seleccionadas.');
    },
  });

  const revertMutation = useMutation({
    mutationFn: ({ id, reason }: { id: EntityId; reason: string }) => accessChangeTasksApi.revert(id, reason),
    onSuccess: async result => {
      notifySuccess(result?.executor === 'Api' ? 'Propuesta retirada. El cambio quedó sin aplicar.'
        : 'Tarea revertida. SATAxis recuperó el estado previo de la propuesta y canceló su ejecución pendiente.');
      await invalidateTasks();
    },
    onError: (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo revertir la tarea pendiente.');
    },
  });

  const mounted = useRef(false);
  useEffect(() => {
    mounted.current = true;
    return () => { mounted.current = false; };
  }, []);

  const retryBatchMutation = useMutation({
    retry: false,
    mutationFn: ({ tasks, reason }: { tasks: AccessChangeTask[]; reason: string | null }) =>
      retryLocalApplications(tasks, {
        active: () => mounted.current,
        validate: items => accessChangeTasksApi.validateRetryApplications(items, reason),
        retry: async (id, version) => {
          const task = mapAccessChangeTask(await accessChangeTasksApi.retryApplication(id, version, reason));
          cacheReturnedTasks(task);
          return task;
        },
        read: async id => {
          const task = mapAccessChangeTask(await accessChangeTasksApi.getById(id));
          cacheReturnedTasks(task);
          return task;
        },
      }),
    onError: (error: unknown) => notifyError(error instanceof Error ? error.message : 'No se pudo validar la selección.'),
    onSettled: invalidateTasks,
  });

  const retryDispatchMutation = useMutation({
    mutationFn: async ({ task, reason }: { task: AccessChangeTask; reason: string | null }) => {
      if (task.executor !== 'Api') return mapAccessChangeTask(await accessChangeTasksApi.retryDispatch(task.id, reason));
      if (!task.applicationRowVersion) throw new Error('Actualice la ficha antes de reintentar la aplicación.');
      return mapAccessChangeTask(await accessChangeTasksApi.retryApplication(task.id, task.applicationRowVersion, reason));
    },
    onSuccess: async data => {
      cacheReturnedTasks(data);
      if (data.executor === 'Api') {
        const message = governedModelTaskFeedback(data);
        if (data.applicationStatus === 'Applied') notifySuccess(message);
        else notifyError(message);
        await invalidateTasks();
      } else notifySuccess('El despacho automático al Worker fue reintentado.');
    },
    onError: async (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo reintentar la operación.');
      await invalidateTasks();
    },
  });

  const extendExpirationMutation = useMutation({
    mutationFn: ({ id, newExpirationAt, reason }: { id: EntityId; newExpirationAt: string; reason: string | null }) =>
      accessChangeTasksApi.extendExpiration(id, newExpirationAt, reason),
    onSuccess: async (result) => {
      notifySuccess(result.saved ? 'La prórroga se aplicó correctamente.'
        : governedModelTaskFeedback(mapAccessChangeTask(result.task)));
      extensionGuard.markSaved();
      setExtensionDialog(null);
      setExtensionAt('');
      setExtensionReason('');
      await invalidateTasks();
      await Promise.all([
        DOMAIN_QUERIES.agileRoles, DOMAIN_QUERIES.agileRoleConfigurations,
        DOMAIN_QUERIES.personAgileRoleAssignments, DOMAIN_QUERIES.agileTribes, DOMAIN_QUERIES.agileSquads,
      ].map(domain => queryClient.invalidateQueries({ queryKey: domain.keys.domain })));
    },
    onError: (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo prorrogar la vigencia.');
    },
  });

  const acknowledgeExpirationMutation = useMutation({
    mutationFn: (id: EntityId) => accessChangeTasksApi.acknowledgeExpiration(id),
    onSuccess: async () => {
      notifySuccess('Vencimiento confirmado.');
      await invalidateTasks();
    },
    onError: (err: unknown) => {
      notifyError(err instanceof Error ? err.message : 'No se pudo confirmar el vencimiento.');
    },
  });

  const isBusy =
    approveMutation.isPending ||
    rejectMutation.isPending ||
    applyNowMutation.isPending ||
    scheduleMutation.isPending ||
    revertMutation.isPending ||
    retryBatchMutation.isPending ||
    retryDispatchMutation.isPending ||
    extendExpirationMutation.isPending ||
    acknowledgeExpirationMutation.isPending;

  const extensionGuard = useUnsavedChangesGuard(Boolean(extensionDialog) && Boolean(extensionAt || extensionReason),
    extendExpirationMutation.isPending, { blockSearchChanges: true, blockStateChanges: true,
      preventExitWhileSaving: true, registerBeforeClose: Boolean(extensionDialog) });
  const scheduleGuard = useUnsavedChangesGuard(Boolean(scheduleDialog) && Boolean(scheduleAt || scheduleReason),
    scheduleMutation.isPending, { blockSearchChanges: true, blockStateChanges: true,
      preventExitWhileSaving: true, registerBeforeClose: Boolean(scheduleDialog) });
  const closeSchedule = () => { void scheduleGuard.discardThen(() => {
    setScheduleDialog(null); setScheduleAt(''); setScheduleReason('');
  }); };
  useEffect(() => {
    if (!scheduleDialog) return;
    const escape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); closeSchedule(); }
    };
    document.addEventListener('keydown', escape, true);
    return () => document.removeEventListener('keydown', escape, true);
  });
  const closeExtension = () => { void extensionGuard.discardThen(() => {
    setExtensionDialog(null); setExtensionAt(''); setExtensionReason('');
  }); };
  useEffect(() => {
    if (!extensionDialog) return;
    const escape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); closeExtension(); }
    };
    document.addEventListener('keydown', escape, true);
    return () => document.removeEventListener('keydown', escape, true);
  });

  return {
    isBusy,
    isProcessing: isBusy,
    dispatchReasonMode,
    approveMutation,
    rejectMutation,
    applyNowMutation,
    scheduleMutation,
    revertMutation,
    retryDispatchMutation,
    retryBatch: retryBatchMutation.mutateAsync,
    extendExpirationMutation,
    acknowledgeExpirationMutation,
    // Dialog state
    scheduleDialog,
    scheduleAt,
    setScheduleAt,
    scheduleReason,
    setScheduleReason,
    extensionDialog,
    setExtensionDialog,
    extensionAt,
    setExtensionAt,
    extensionReason,
    setExtensionReason,
    openTaskSchedule: (id: EntityId, title: string) => {
      void scheduleGuard.discardThen(() => { setScheduleDialog({ ids: [id], title }); setScheduleAt(''); setScheduleReason(''); });
    },
    openBatchSchedule: (ids: EntityId[]) => {
      void scheduleGuard.discardThen(() => { setScheduleDialog({ ids, title: `${ids.length} tareas seleccionadas` }); setScheduleAt(''); setScheduleReason(''); });
    },
    closeSchedule,
    confirmSchedule: async () => {
      if (!scheduleDialog || !scheduleAt || !dispatchReasonMode || (dispatchReasonMode === 'Required' && !scheduleReason.trim()) || scheduleReason.length > 4000) return;
      const cleanScheduleAt = scheduleAt.length > 16 ? scheduleAt.slice(0, 16) : scheduleAt;
      const utcScheduledAt = systemLocalDateTimeToUtc(cleanScheduleAt, ianaId);
      await scheduleMutation.mutateAsync({
        ids: scheduleDialog.ids,
        scheduledAt: utcScheduledAt,
        reason: scheduleReason.trim() || null,
      });
      scheduleGuard.markSaved(); setScheduleDialog(null); setScheduleAt(''); setScheduleReason('');
    },
    openExpirationExtension: (taskId: EntityId, title: string, reasonMode: OperationReasonMode | null) => {
      void extensionGuard.discardThen(() => {
        setExtensionDialog({ taskId, title, reasonMode }); setExtensionAt(''); setExtensionReason('');
      });
    },
    closeExpirationExtension: closeExtension,
    confirmExpirationExtension: async () => {
      if (!extensionDialog || !extensionAt || !extensionDialog.reasonMode
        || (extensionDialog.reasonMode === 'Required' && !extensionReason.trim())
        || extensionReason.length > 4000) return;
      await extendExpirationMutation.mutateAsync({
        id: extensionDialog.taskId,
        newExpirationAt: extensionAt,
        reason: extensionDialog.reasonMode === 'Hidden' ? null : extensionReason.trim() || null,
      });
    },
    approveTask: async (id: EntityId, comment?: string, workflowId?: string, expectedLevel?: number, target?: ApprovalDecisionTarget) => {
      return approveMutation.mutateAsync({ id, comment, workflowId, expectedLevel, target });
    },
    rejectTask: async (id: EntityId, comment: string, workflowId?: string, expectedLevel?: number, target?: ApprovalDecisionTarget) => {
      return rejectMutation.mutateAsync({ id, comment, workflowId, expectedLevel, target });
    },
    applyNowTask: async (id: EntityId, reason: string | null) => {
      return applyNowMutation.mutateAsync({ ids: [id], reason });
    },
    applyBatch: async (ids: EntityId[], reason: string | null) => {
      return applyNowMutation.mutateAsync({ ids, reason });
    },
    revertTask: async (id: EntityId, reason: string) => {
      return revertMutation.mutateAsync({ id, reason });
    },
    retryDispatchTask: async (task: AccessChangeTask, reason: string | null) => {
      return retryDispatchMutation.mutateAsync({ task, reason });
    },
    acknowledgeAgileExpiration: async (id: EntityId) => {
      if (!await confirmFormSubmission('edit', { title: 'Confirmar vencimiento Agile',
        confirmLabel: 'Confirmar', message: '¿Quiere confirmar este vencimiento Agile?' })) return;
      await acknowledgeExpirationMutation.mutateAsync(id);
    },
    closeScheduleDialog: closeSchedule,
    closeExtensionDialog: closeExtension,
  };
}
