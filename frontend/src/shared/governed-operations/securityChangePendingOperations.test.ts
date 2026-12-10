import { expect, it, vi } from 'vitest';
import { mapAccessChangeTask, mapAccessChangeOperationalPage } from '@/features/access-change-tasks/domain/accessChangeTask.mapper';
import { mapAccessRemediationTask } from '@/features/access-change-tasks/domain/accessRemediationTask.mapper';
import { getAccessChangeTaskColumns } from '@/features/access-change-tasks/components/model/accessChangeTaskColumns';
import { getAccessRemediationTaskColumns } from '@/features/access-change-tasks/components/remediation/accessRemediationTaskColumns';
import { governedOperationSummarySchema } from './governedOperationSchema';
import { governedOperationStatusTooltip } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusPill';
import { hasActiveGovernedEntityWork, visibleEntityOperations } from './governedEntityState';
import type { SysGroup } from '@/features/sysgroups/sysGroupTypes';
import type { SysRoleRow } from '@/features/sysroles/sysRolesModel';

const id = '11111111-1111-4111-8111-111111111111';
const related = governedOperationSummarySchema.parse({ taskId: id, entityType: 'SysUser', jobType: 'OperationalCatalogLifecycle',
  operationType: 'UpdateSystemAssignments', actionLabel: 'Asignación y edición', status: 'Paused', presentationState: 'PendingApproval',
  summary: '', elementTypeLabel: 'Usuario del Sistema', elementLabel: 'Usuario qa', requestedAt: '2026-11-03T12:00:00Z',
  availableAt: '2026-11-03T12:00:00Z', isPending: true, isTerminal: false, applied: false, effectiveState: 'Pending',
  childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 }, operationApprovals: [
    { entityType: 'SysUser', operationType: 'UpdateSystemAssignments', operationLabel: 'Asignación', status: 'Pending', requiredApprovalCount: 1, approvalCount: 0 },
    { entityType: 'SysUser', operationType: 'UpdateAttributes', operationLabel: 'Edición', status: 'NotRequired', requiredApprovalCount: 0, approvalCount: 0 },
  ] });

it('Grupos y Roles presentan cambios de membresía sin convertirlos en bloqueos propios', () => {
  const group: Pick<SysGroup, 'governedOperations' | 'pendingOperations'> = { governedOperations: [], pendingOperations: [related] };
  const role: Pick<SysRoleRow, 'governedOperations' | 'pendingOperations'> = group;
  for (const row of [group, role]) {
    expect(visibleEntityOperations(row)).toEqual([related]);
    expect(hasActiveGovernedEntityWork(row)).toBe(false);
    expect(governedOperationStatusTooltip(row.pendingOperations![0])).toContain('Edición: sin aprobación requerida');
  }
});

it('la solicitud de modelo conserva un resumen por solicitud y el desglose de sus operaciones', () => {
  const task = mapAccessChangeTask({ id, status: 'Completed', pendingOperations: [{ ...related, presentationState: 'RequiresAttention',
    childSummary: { ...related.childSummary, total: 3, failed: 2, completed: 1 } }] });
  expect(task.id).toBe(id); expect(task.status).toBe('Completed'); expect(task.pendingOperations).toHaveLength(1);
  expect(task.pendingOperations![0].taskId).toBe(id); expect(task.pendingOperations![0].childSummary.failed).toBe(2);
  expect(task.pendingOperations![0].operationApprovals).toEqual(related.operationApprovals);
  expect(mapAccessChangeOperationalPage({ items: [{ id, pendingOperations: [related] }], total: 1, page: 1, pageSize: 20 }).items[0].pendingOperations).toEqual([related]);
});

it('la tarea de acceso conserva su circuito nativo y retira el resumen al quedar sin pendientes', () => {
  const native = { ...related, taskKind: 'AccessRemediationTask' as const };
  expect(mapAccessRemediationTask({ id, pendingOperations: [native] }).pendingOperations).toEqual([native]);
  expect(mapAccessRemediationTask({ id, pendingOperations: [] }).pendingOperations).toEqual([]);
});

it('ambas tablas conservan su estado y menú original e incorporan la celda común antes de acciones', () => {
  const model = getAccessChangeTaskColumns({ onOpenDetail: vi.fn() });
  const access = getAccessRemediationTaskColumns({ onOpenDetail: vi.fn() });
  for (const columns of [model, access]) {
    expect(columns.filter(column => column.field === 'status')).toHaveLength(1);
    expect(columns.filter(column => column.field === 'governance')).toHaveLength(1);
    expect(columns.at(-1)?.field).toBe('actions');
  }
});
