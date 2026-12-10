// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { mapAccessRemediationTask } from '../../domain/accessRemediationTask.mapper';
import { AccessRemediationActionDialog } from './AccessRemediationActionDialog';
import { accessRemediationTasksApi } from '../../api/accessRemediationTasksApi';
import type { ApprovalFlow } from '@/shared/governed-operations/approvalFlow';

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it.each(['approve', 'reject'] as const)('la tarea de acceso envía la única designación sin combo al %s', async action => {
  const target = { obligationId: 'designacion', cycleId: 'ciclo', rowVersion: 'version' };
  const approvalFlow: ApprovalFlow = { workflowId: 'flujo', operationLabel: 'Otorgar', policyName: 'Accesos', status: 'Pending',
    requiredApprovalCount: 1, approvalCount: 0, currentLevel: 1, canApprove: true, canReject: true,
    eligibleObligationIds: [target.obligationId], steps: [{ ...target, level: 1, approver: 'Aprobadores de acceso', approverType: 'Group',
      status: 'Pending', decidedBy: null, decidedAt: null, comment: null }] };
  const dto = { id: 'task', taskNumber: '1', status: 'PendingApproval', approvalFlow };
  vi.spyOn(accessRemediationTasksApi, 'getById').mockResolvedValue(dto);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const submit = vi.fn();
  render(<QueryClientProvider client={client}>
    <AccessRemediationActionDialog dialog={{ action, task: mapAccessRemediationTask(dto) }}
      form={{ comment: 'Revisión registrada', responsibleSysUserId: '', resultSummary: '', evidenceReference: '', expiresAt: '', remoteExecutionFinished: false }}
      responsibleUsers={[]} onChange={vi.fn()} onCancel={vi.fn()} onSubmit={submit} />
  </QueryClientProvider>);
  const button = screen.getByRole('button', { name: action === 'approve' ? 'Aprobar' : 'Rechazar' });
  await waitFor(() => expect((button as HTMLButtonElement).disabled).toBe(false));
  expect(screen.queryByRole('combobox')).toBeNull();
  fireEvent.click(button);
  expect(submit).toHaveBeenCalledExactlyOnceWith('flujo', 1, target);
  client.clear();
});

describe('Motivo del recálculo', () => {
  it.each([
    ['Hidden', false, false],
    ['Optional', true, false],
    ['Required', true, true],
  ] as const)('respeta el modo %s', (mode, visible, disabled) => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    const task = mapAccessRemediationTask({ id: 'task', taskNumber: '1', status: 'Created' });
    render(<QueryClientProvider client={client}>
      <AccessRemediationActionDialog dialog={{ action: 'recalculate', task }}
        form={{ comment: '', responsibleSysUserId: '', resultSummary: '', evidenceReference: '', expiresAt: '', remoteExecutionFinished: false }}
        responsibleUsers={[]} dispatchReasonMode={mode} onChange={vi.fn()} onCancel={vi.fn()} onSubmit={vi.fn()} />
    </QueryClientProvider>);
    expect(Boolean(screen.queryByRole('textbox', { name: /^Motivo/ }))).toBe(visible);
    expect((screen.getByRole('button', { name: 'Recalcular' }) as HTMLButtonElement).disabled).toBe(disabled);
  });
});

describe('Motivo al asignar responsable', () => {
  it.each([
    ['Hidden', false, false],
    ['Optional', true, false],
    ['Required', true, true],
  ] as const)('respeta el modo %s', (mode, visible, disabled) => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    const task = mapAccessRemediationTask({ id: 'task', taskNumber: '1', status: 'Created' });
    render(<QueryClientProvider client={client}>
      <AccessRemediationActionDialog dialog={{ action: 'assign', task }}
        form={{ comment: '', responsibleSysUserId: 'user', resultSummary: '', evidenceReference: '', expiresAt: '', remoteExecutionFinished: false }}
        responsibleUsers={[{ id: 'user', username: 'responsable' }]} dispatchReasonMode={mode}
        onChange={vi.fn()} onCancel={vi.fn()} onSubmit={vi.fn()} />
    </QueryClientProvider>);
    expect(Boolean(screen.queryByRole('textbox', { name: /^Motivo/ }))).toBe(visible);
    expect((screen.getByRole('button', { name: 'Asignar' }) as HTMLButtonElement).disabled).toBe(disabled);
  });
});
