import type { ApprovalDecisionTarget } from '@/shared/governed-operations/approvalFlow';
import { useEffect, useRef, useState } from 'react';
import { useQueryClient, type QueryClient } from '@tanstack/react-query';
import { z } from 'zod';
import { useAuth } from '@/features/auth/AuthContext';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { accessChangeTasksApi } from '@/features/access-change-tasks/api/accessChangeTasksApi';
import { accessRemediationTasksApi } from '@/features/access-change-tasks/api/accessRemediationTasksApi';
import { notificationsApi } from './notificationsApi';
import { applyAcceptedNotificationDecision } from './notificationDecisionCache';
import { useRefreshNotifications } from './useNotifications';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { NotificationBulkAction, NotificationBulkRequest, NotificationBulkResult, NotificationReasonDraft, NotificationSummary, UserNotification } from './notificationTypes';
import { notificationKinds } from './notificationTypes';
import { governedModelTaskFeedback } from '@/shared/governed-operations/governedModelChangeFeedback';
import { isGovernedOperationQuery } from '@/shared/governed-operations/governedOperationQuery';

const receiptSchema = z.object({ expiresAt: z.number(), request: z.object({
  operationId: z.string().uuid(), action: z.enum(['Read', 'Unread', 'Archive', 'Restore']), ids: z.array(z.string()).optional(),
  selection: z.object({
    search: z.string(),
    read: z.enum(['All', 'Read', 'Unread']),
    kind: z.union([z.literal(''), z.enum(notificationKinds)]).default(''),
    severity: z.union([z.literal(''), z.enum(['Information', 'Attention', 'Success', 'Warning', 'Error'])]).default(''),
    archived: z.boolean(),
    requiresAction: z.boolean().default(false),
  }).optional(),
  excludedIds: z.array(z.string().uuid()).optional(),
}) });
function readReceipt(key: string): NotificationBulkRequest | null {
  try { const parsed = receiptSchema.safeParse(JSON.parse(sessionStorage.getItem(key) ?? 'null')); return parsed.success && parsed.data.expiresAt > Date.now() ? parsed.data.request : null; }
  catch { return null; }
}
function receiptMessage(result: NotificationBulkResult) { return `${result.modified} avisos actualizados; ${result.omitted} omitidos; ${result.pending} pendientes.`; }

function updateArchivedSummary(client: QueryClient, notice: UserNotification, archived: boolean) {
  const direction = archived ? 1 : -1;
  client.setQueriesData<NotificationSummary>({ queryKey: DOMAIN_QUERIES.notifications.keys.summary }, current => {
    if (!current) return current;
    const inboxCount = current.inboxCount ?? current.totalCount;
    const archivedCount = current.archivedCount ?? Math.max(0, current.totalCount - inboxCount);
    return {
      ...current,
      inboxCount: Math.max(0, inboxCount - direction),
      archivedCount: Math.max(0, archivedCount + direction),
      unreadCount: Math.max(0, current.unreadCount + (notice.isRead ? 0 : -direction)),
    };
  });
}

function updateBulkArchivedSummary(client: QueryClient, action: NotificationBulkAction, modified: number) {
  if (!modified || action === 'Read' || action === 'Unread') return;
  const direction = action === 'Archive' ? 1 : -1;
  client.setQueriesData<NotificationSummary>({ queryKey: DOMAIN_QUERIES.notifications.keys.summary }, current => {
    if (!current) return current;
    const inboxCount = current.inboxCount ?? current.totalCount;
    const archivedCount = current.archivedCount ?? Math.max(0, current.totalCount - inboxCount);
    return {
      ...current,
      inboxCount: Math.max(0, inboxCount - direction * modified),
      archivedCount: Math.max(0, archivedCount + direction * modified),
    };
  });
}

function applyOptimisticRead(client: QueryClient, ids: readonly string[], isRead: boolean) {
  const targetIds = new Set(ids);
  if (targetIds.size === 0) return;

  client.setQueriesData<{ items: UserNotification[]; total: number }>({ queryKey: DOMAIN_QUERIES.notifications.keys.table }, current => {
    if (!current) return current;
    return {
      ...current,
      items: current.items.map(item => targetIds.has(item.id) ? { ...item, isRead } : item),
    };
  });

  client.setQueriesData<{ pages: Array<{ items: UserNotification[]; nextCursor?: string }> }>({ queryKey: DOMAIN_QUERIES.notifications.keys.list }, current => {
    if (!current) return current;
    return {
      ...current,
      pages: current.pages.map(page => ({
        ...page,
        items: page.items.map(item => targetIds.has(item.id) ? { ...item, isRead } : item),
      })),
    };
  });

  ids.forEach(id => {
    client.setQueriesData<{ notification: UserNotification }>({ queryKey: DOMAIN_QUERIES.notifications.keys.item(id) }, current => {
      if (!current) return current;
      return { ...current, notification: { ...current.notification, isRead } };
    });
  });

  client.setQueriesData<NotificationSummary>({ queryKey: DOMAIN_QUERIES.notifications.keys.summary }, current => {
    if (!current) return current;
    const delta = isRead ? -ids.length : ids.length;
    return {
      ...current,
      unreadCount: Math.max(0, current.unreadCount + delta),
    };
  });
}

export function useNotificationActions() {
  const { currentSysUser } = useAuth();
  const receiptKey = `sataxis-notification-bulk:v2:${currentSysUser?.id ?? ''}`;
  const [busy, setBusy] = useState(false);
  const actionInProgress = useRef(false);
  const [pending, setPending] = useState<NotificationBulkRequest | null>(() => readReceipt(receiptKey));
  const client = useQueryClient();
  useEffect(() => { setPending(readReceipt(receiptKey)); }, [receiptKey]);
  const refresh = useRefreshNotifications();
  const { notifySuccess, notifyError } = useToastNotification();
  async function runBulk(request: NotificationBulkRequest) {
    const isReadAction = request.action === 'Read' || request.action === 'Unread';
    if (isReadAction && request.ids?.length) {
      applyOptimisticRead(client, request.ids, request.action === 'Read');
    }
    setPending(request);
    if (!isReadAction) setBusy(true);
    sessionStorage.setItem(receiptKey, JSON.stringify({ request, expiresAt: Date.now() + 24 * 60 * 60 * 1000 }));
    try {
      const result = await notificationsApi.bulk(request);
      if (!result.isCompleted) { notifyError(`${receiptMessage(result)} Podés reanudar lo pendiente.`); refresh(); return false; }
      updateBulkArchivedSummary(client, request.action, result.modified);
      setPending(null); sessionStorage.removeItem(receiptKey);
      refresh(); return true;
    } catch (error) {
      if (isReadAction && request.ids?.length) {
        applyOptimisticRead(client, request.ids, request.action !== 'Read');
      }
      try {
        const verified = await notificationsApi.bulkStatus(request.operationId);
        refresh();
        if (verified.isCompleted) { updateBulkArchivedSummary(client, request.action, verified.modified); setPending(null); sessionStorage.removeItem(receiptKey); return true; }
        notifyError(`${receiptMessage(verified)} Podés reanudar lo pendiente.`);
      } catch { notifyError(error instanceof Error ? error.message : 'No se pudo verificar la operación. Podés reanudarla con el mismo comprobante.'); }
      return false;
    }
    finally { if (!isReadAction) setBusy(false); }
  }
  async function bulk(action: NotificationBulkAction, ids: readonly string[]) {
    if (ids.length === 0) {
      notifyError('Seleccioná al menos una notificación.');
      return false;
    }
    return runBulk({ operationId: crypto.randomUUID(), action, ids: [...ids] });
  }
  async function bulkSelection(action: NotificationBulkAction, selection: NotificationBulkRequest['selection'], excludedIds: readonly string[] = []) {
    if (!selection) {
      notifyError('No se pudo determinar el alcance de la selección.');
      return false;
    }
    return runBulk({
      operationId: crypto.randomUUID(),
      action,
      selection,
      excludedIds: excludedIds.length ? [...excludedIds] : undefined,
    });
  }
  async function resumePending() {
    if (!pending) return false;
    return runBulk(pending);
  }
  async function state(id: string, value: boolean, archive: boolean) {
    if (!archive) {
      applyOptimisticRead(client, [id], value);
    } else {
      setBusy(true);
    }
    try {
      const notice = await notificationsApi.state(id, value, archive);
      if (archive) updateArchivedSummary(client, notice, value);
      refresh();
      return true;
    }
    catch (error) {
      if (!archive) {
        applyOptimisticRead(client, [id], !value);
      }
      notifyError(error instanceof Error ? error.message : 'No se pudo actualizar el aviso.');
      return false;
    }
    finally { if (archive) setBusy(false); }
  }
  async function decide(notice: UserNotification, approve: boolean, comment: string, target?: ApprovalDecisionTarget) {
    if (!currentSysUser?.id || busy || actionInProgress.current || (approve ? !notice.canApprove : !notice.canReject)) return false;
    const normalizedComment = comment.trim();
    if (!approve && !normalizedComment) {
      notifyError('Indicá el motivo de la decisión.');
      return false;
    }
    actionInProgress.current = true;
    setBusy(true);
    try {
      if (!notice.approvalWorkflowId || !notice.approvalLevel) throw new Error('Actualizá la notificación antes de decidir.');
      const workflowId = notice.approvalWorkflowId;
      const expectedLevel = notice.approvalLevel;
      let localFeedback: { failed: boolean; message: string } | undefined;
      if (notice.sourceType === 'Model') {
        const result = approve
          ? await accessChangeTasksApi.approve(notice.sourceId, normalizedComment, workflowId, expectedLevel, target)
          : await accessChangeTasksApi.reject(notice.sourceId, normalizedComment, workflowId, expectedLevel, target);
        if (result?.executor === 'Api') {
          void client.invalidateQueries({ predicate: isGovernedOperationQuery });
          if (approve && result.applicationStatus !== 'PendingApproval') {
            const { executor, applicationStatus, approvalStatus } = result;
            localFeedback = {
              failed: applicationStatus === 'Failed',
              message: governedModelTaskFeedback({ executor, applicationStatus, approvalStatus }),
            };
          }
        }
      } else if (notice.sourceType === 'Access') {
        if (approve) await accessRemediationTasksApi.approve(notice.sourceId, normalizedComment, workflowId, expectedLevel, target);
        else await accessRemediationTasksApi.reject(notice.sourceId, normalizedComment, workflowId, expectedLevel, target);
      } else {
        throw new Error('Este aviso no admite una decisión directa.');
      }
      // La decisión ya fue aceptada: reflejar la lectura en el mismo instante.
      // Si persistir ese estado secundario falla, no se presenta falsamente la
      // aprobación como fallida ni se habilita un segundo envío de la decisión.
      await client.cancelQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.domain });
      if (!notice.isRead) applyOptimisticRead(client, [notice.id], true);
      if (!target || !approve) applyAcceptedNotificationDecision(client, notice, approve, currentSysUser.id);
      void client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain });
      void client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.domain });
      void client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain });
      if (!approve && notice.sourceType === 'Access') {
        void client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessDeviations.keys.domain });
      }
      try {
        await notificationsApi.state(notice.id, true, false);
      } catch {
        // La próxima reconciliación realtime/foco vuelve a consultar la fuente
        // autoritativa; la decisión principal ya quedó registrada.
      }
      if (localFeedback?.failed) notifyError(localFeedback.message);
      else if (localFeedback) notifySuccess(localFeedback.message);
      else notifySuccess(approve ? target ? 'Se registró la decisión para la responsabilidad seleccionada.' : 'Se registró la aprobación del nivel.' : 'Se rechazó la solicitud.');
      refresh();
      return true;
    } catch (error) {
      notifyError(error instanceof Error ? error.message : 'No se pudo registrar la aprobación.');
      refresh();
      return false;
    } finally { actionInProgress.current = false; setBusy(false); }
  }
  async function registerReason(notice: UserNotification, draft: NotificationReasonDraft) {
    const reason = draft.text.trim();
    if (!currentSysUser?.id || busy || actionInProgress.current || !reason || !notice.requiresAction
      || notice.kind !== 'AccessReasonPending' || notice.resourceDeleted) return false;
    actionInProgress.current = true;
    setBusy(true);
    try {
      await accessRemediationTasksApi.supplyOperationReason(notice.sourceId, draft.rowVersion, reason);
      notifySuccess('Motivo registrado. La operación espera aprobación.');
      void client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.domain });
      return true;
    } catch (error) {
      notifyError(error instanceof Error ? error.message : 'No se pudo registrar el Motivo.');
      return false;
    } finally {
      actionInProgress.current = false;
      setBusy(false);
      refresh();
    }
  }
  return {
    busy,
    pending,
    bulk,
    bulkSelection,
    resumePending,
    state,
    approve: (notice: UserNotification, comment = '', target?: ApprovalDecisionTarget) => decide(notice, true, comment, target),
    reject: (notice: UserNotification, comment: string, target?: ApprovalDecisionTarget) => decide(notice, false, comment, target),
    registerReason,
  };
}
