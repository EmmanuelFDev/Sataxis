// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import type { ReactNode } from 'react';
import { GC_TIMES, DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { NotificationDetail, UserNotification } from './notificationTypes';
import { NotificationApprovalListItem } from './NotificationApprovalListItem';

const queryState = vi.hoisted(() => ({
  data: undefined as NotificationDetail | undefined,
  isPending: false,
  isFetching: false,
  isError: false,
}));

vi.mock('./useNotifications', () => ({ useNotificationDetail: () => queryState }));
vi.mock('./NotificationListItem', () => ({
  NotificationListItem: ({ inlineAction }: { inlineAction: ReactNode }) => <div>{inlineAction}</div>,
}));

const notice: UserNotification = {
  id: 'notice-1',
  kind: 'ApprovalPending',
  title: 'Solicitud de aprobación',
  summary: 'Cambio pendiente',
  severity: 'Attention',
  occurredAt: '2026-11-25T12:00:00Z',
  receivedAt: '2026-11-25T12:00:00Z',
  isRead: false,
  readAt: null,
  isArchived: false,
  reference: 'REF-1',
  sourceType: 'Model',
  sourceId: 'task-1',
  resourceType: 'Person',
  resourceId: 'person-1',
  rowVersion: 'AQ==',
  resourceDeleted: false,
  canApprove: true,
  canReject: true,
  requiresAction: true,
  approvalWorkflowId: 'workflow-1',
  approvalLevel: 1,
  event: { operation: 'Modificar identidad', resource: 'Ana', facts: [], primaryResource: null, outcome: 'Pendiente' },
  state: { code: 'Pending', label: 'Pendiente', severity: 'Attention', description: '', decidedAt: null, decidedBy: null },
};

afterEach(() => {
  cleanup();
  queryState.data = undefined;
  queryState.isPending = false;
  queryState.isFetching = false;
  queryState.isError = false;
});

it('conserva la respuesta del detalle durante remontes breves', () => {
  expect(DOMAIN_QUERIES.notifications.item.gcTime).toBe(GC_TIMES.short);
});

it('mantiene textarea y decisiones visibles durante la revalidación en segundo plano', () => {
  queryState.data = {
    notification: notice,
    currentStatus: 'Pending',
    businessReference: 'REF-1',
    approvalSteps: [],
    approvalFlow: {
      workflowId: 'workflow-1',
      operationLabel: 'Modificar identidad',
      policyName: 'Política de prueba',
      status: 'Pending',
      requiredApprovalCount: 1,
      approvalCount: 0,
      currentLevel: 1,
      canApprove: true,
      canReject: true,
    },
  };
  queryState.isFetching = true;

  render(<NotificationApprovalListItem
    notice={notice}
    expanded
    comment="Comentario conservado"
    busy={false}
    onExpandedChange={() => {}}
    onCommentChange={() => {}}
    onDecide={() => {}}
    onOpen={() => {}}
    onRead={() => {}}
    onArchive={() => {}}
  />);

  expect((screen.getByRole('textbox', { name: 'Comentario de la decisión' }) as HTMLTextAreaElement).value)
    .toBe('Comentario conservado');
  expect(screen.getByRole('button', { name: 'Aprobar' })).toBeTruthy();
  expect(screen.getByRole('button', { name: 'Rechazar' })).toBeTruthy();
  expect(screen.queryByText('Consultando las acciones disponibles…')).toBeNull();
});
