// @vitest-environment jsdom
import { act, cleanup, renderHook } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import type { ReactNode } from 'react';
import type { UserNotification } from './notificationTypes';
import { useNotificationActions } from './useNotificationActions';

const actions = vi.hoisted(() => ({
  approve: vi.fn(), state: vi.fn(), notifyError: vi.fn(), notifySuccess: vi.fn(), refresh: vi.fn(),
}));
vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: { id: 'actor' } }) }));
vi.mock('@/shared/hooks/useToastNotification', () => ({ useToastNotification: () => actions }));
vi.mock('./useNotifications', () => ({ useRefreshNotifications: () => actions.refresh }));
vi.mock('./notificationsApi', () => ({ notificationsApi: actions }));
vi.mock('@/features/access-change-tasks/api/accessChangeTasksApi', () => ({ accessChangeTasksApi: actions }));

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

afterEach(() => { cleanup(); vi.clearAllMocks(); });

it.each(['Failed', 'Applied', 'PendingApproval'])('informa el resultado local %s sin repetir el voto', async applicationStatus => {
  const client = new QueryClient();
  const { result } = renderHook(useNotificationActions, {
    wrapper: ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>,
  });
  actions.approve.mockResolvedValueOnce({ executor: 'Api', approvalStatus: 'Approved', applicationStatus });
  actions.state.mockRejectedValueOnce(new Error('No se pudo marcar como leída.'));
  await act(async () => {
    const first = result.current.approve(notice, '  de acuerdo ');
    expect(await result.current.approve(notice)).toBe(false);
    expect(await first).toBe(true);
  });
  expect(actions.approve).toHaveBeenCalledOnce();
  expect(actions.approve).toHaveBeenCalledWith(notice.sourceId, 'de acuerdo', notice.approvalWorkflowId, 1, undefined);
  expect(actions.refresh).toHaveBeenCalled();
  if (applicationStatus === 'Failed') {
    expect(actions.notifyError).toHaveBeenCalledWith(expect.stringContaining('Aprobación registrada. El cambio no se aplicó.'));
    expect(actions.notifySuccess).not.toHaveBeenCalled();
  } else {
    expect(actions.notifySuccess).toHaveBeenCalledWith(applicationStatus === 'Applied'
      ? 'El cambio se aplicó correctamente.' : 'Se registró la aprobación del nivel.');
    expect(actions.notifyError).not.toHaveBeenCalled();
  }
  client.clear();
});
