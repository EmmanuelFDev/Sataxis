// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import { mapAccessRemediationTask } from './accessRemediationTask.mapper';
import { AccessRemediationTaskStats } from '../components/detail/remediation/AccessRemediationTaskStats';

afterEach(cleanup);

const denied = { allowed: false, blockReason: '', visible: false };
const allowed = { allowed: true, blockReason: '', visible: true };
const capabilities = { canAssign: denied, canApprove: denied, canReject: denied, canReopen: denied,
  canRecalculate: denied, canCompleteManual: allowed, canRegisterException: denied,
  canVerify: denied, canObserve: denied, canRecoverSap: denied, canQueue: denied, canBulkSelect: denied };

it.each<[string, number, boolean]>([['Created', 0, true], ['Created', 1, false], ['PendingApproval', 0, false]])(
  'conserva la autoridad y las aprobaciones en registro manual %s/%s', (status, required, expected) => {
    const task = mapAccessRemediationTask({ id: 'manual', status, requiredApprovalCount: required,
      approvalCount: 0, isAutomatic: false, actionCapabilities: capabilities });
    expect(task.capabilities.canCompleteManual.allowed).toBe(expected);
  },
);

it.each([['Failed', 'Fallida'], ['Verified', 'Verificada'], ['Closed', 'Realizada']])(
  'presenta el resultado de la verificación %s sin inferir éxito de la fecha', (status, label) => {
    const task = mapAccessRemediationTask({ id: 'manual', status, verifiedAt: '2026-11-05T22:43:00Z' });
    render(<AccessRemediationTaskStats task={task} />);
    expect(screen.getAllByText(label).length).toBeGreaterThan(0);
    if (status !== 'Verified') expect(screen.queryByText('Verificada')).toBeNull();
  },
);
