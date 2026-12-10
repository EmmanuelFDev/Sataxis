import { describe, expect, it } from 'vitest';
import { mapPositionListItem } from '@/features/positions/domain/positionMapper';
import { positionListItemDtoSchema } from '@/features/positions/api/positionSchemas';
import { mapLaborRoleListItem } from '@/features/labor-roles/domain/laborRoleMapper';
import { laborRoleListItemDtoSchema } from '@/features/labor-roles/api/laborRoleSchemas';
import { mapCostCenter } from '@/features/cost-centers/domain/costCenterMapper';
import { costCenterDtoSchema } from '@/features/cost-centers/api/costCenterSchemas';
import { organizationUnitDtoSchema } from '@/features/organization-units/api/organizationUnitSchemas';
import { mapAgileStructureSummaryBase } from '@/features/agile-governance/structures/shared/api/agileStructureMapperSupport';
import { governedOperationStatusTooltip } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusPill';
import { applyGovernedEntityStates, hasActiveGovernedEntityWork } from './governedEntityState';
import { governedOperationSummarySchema, hasActiveGovernedOperationWork, hasVisibleGovernedOperation } from './governedOperationSchema';
import { governedOperationFallbackInterval } from './governedOperationFallback';

const id = '11111111-1111-4111-8111-111111111111';
const related = governedOperationSummarySchema.parse({
  taskId: '22222222-2222-4222-8222-222222222222', entityType: 'Person', operationType: 'Deactivate',
  actionLabel: 'Desactivación y edición', elementLabel: 'Identidad Ana Prueba',
  jobType: 'AgilePersonLifecycle', status: 'Paused', presentationState: 'PendingApproval', summary: '',
  requestedAt: '2026-11-03T20:00:00Z', availableAt: '2026-11-03T20:00:00Z',
  isPending: true, isTerminal: false, applied: false, effectiveState: 'Pending',
  operationApprovals: [
    { entityType: 'Person', operationType: 'Deactivate', operationLabel: 'Desactivación', status: 'Pending', requiredApprovalCount: 1, approvalCount: 0 },
    { entityType: 'Person', operationType: 'UpdateAttributes', operationLabel: 'Edición', status: 'NotRequired', requiredApprovalCount: 0, approvalCount: 0 },
  ], childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 },
});
const dto = { id, code: 'TEST', name: 'Entidad', description: '', status: 'Active', companyId: null,
  createdAt: '2026-11-03T20:00:00Z', createdBy: null, updatedAt: null, updatedBy: null,
  deletedAt: null, deletedBy: null, isDeleted: false, deletionPending: false, deletionTaskId: null,
  rowVersion: 'AQIDBAUGBwg=', governedOperations: [], pendingOperations: [related] };

describe('Tareas relacionadas de Organización formal y Agile', () => {
  it('una tarea que no bloquea sigue visible y actualiza; una propia bloqueante conserva su autoridad', () => {
    const nonBlocking = { ...related, blocksEntityOperations: false };
    expect(hasActiveGovernedOperationWork(nonBlocking)).toBe(false);
    expect(hasVisibleGovernedOperation(nonBlocking)).toBe(true);
    expect(governedOperationFallbackInterval([nonBlocking])).toBe(15_000);
    const ownFailed = { ...related, status: 'Failed', isPending: false, isTerminal: true, presentationState: 'Failed', blocksEntityOperations: true };
    expect(hasActiveGovernedOperationWork(ownFailed)).toBe(true);
    expect(hasVisibleGovernedOperation(ownFailed)).toBe(true);
    const nativeFailed = { ...ownFailed, taskKind: 'WorkerTask' as const, blocksEntityOperations: false };
    expect(hasVisibleGovernedOperation(nativeFailed)).toBe(true);
    expect(governedOperationFallbackInterval([nativeFailed])).toBe(false);
    expect(hasVisibleGovernedOperation({ ...nativeFailed, status: 'Completed', presentationState: 'Applied' })).toBe(false);
  });
  it.each([
    ['Posición', () => mapPositionListItem(positionListItemDtoSchema.parse(dto))],
    ['Rol laboral', () => mapLaborRoleListItem(laborRoleListItemDtoSchema.parse(dto))],
    ['Centro de costo', () => mapCostCenter(costCenterDtoSchema.parse(dto))],
    ['Unidad', () => organizationUnitDtoSchema.parse({ ...dto, organizationUnitTypeId: id,
      typeCode: 'TYPE', typeName: 'Tipo', parentOrganizationUnitId: null, responsiblePersonId: null })],
  ] as const)('%s conserva la identidad y las aprobaciones de la tarea relacionada sin bloquear su ficha', (_name, map) => {
    const row = map();
    expect(row.governedOperations).toEqual([]);
    expect(row.pendingOperations).toEqual([related]);
    expect(hasActiveGovernedEntityWork(row)).toBe(false);
    expect(governedOperationStatusTooltip(row.pendingOperations![0])).toContain('Edición: sin aprobación requerida');
  });

  it('las estructuras Agile conservan el resumen completo y el contador de cambios propios', () => {
    const row = mapAgileStructureSummaryBase({ id, code: 'AGILE', name: 'Estructura', parentName: '', ownerName: '',
      status: 'Activo', validFrom: null, validTo: null, memberCount: 1, structureRoleConfigurationCount: 1, pendingChangeCount: 0,
      governedOperations: [], pendingOperations: [related] });
    expect(row.pendingOperations).toEqual([related]);
    expect(row.pendingChangeCount).toBe(0); expect(hasActiveGovernedEntityWork(row)).toBe(false);
  });

  it('actualizar aprobaciones o retirar una tarea relacionada conserva los datos del registro y sus bloqueos propios', () => {
    const row = { id, name: 'Nombre vigente', governedOperations: [], pendingOperations: [related] };
    const approved = { ...related, presentationState: 'WaitingManual',
      operationApprovals: related.operationApprovals?.map(item => item.requiredApprovalCount > 0
        ? { ...item, status: 'Approved', approvalCount: 1 } : item) };
    const [updated] = applyGovernedEntityStates([row], [{ entityId: id, isDeleted: false,
      governedOperations: [], pendingOperations: [approved] }]);
    expect(updated.name).toBe(row.name); expect(hasActiveGovernedEntityWork(updated)).toBe(false);
    expect(updated.pendingOperations[0].operationApprovals?.[0].status).toBe('Approved');
    const [completed] = applyGovernedEntityStates([updated], [{ entityId: id, isDeleted: false,
      governedOperations: [], pendingOperations: [] }]);
    expect(completed.pendingOperations).toEqual([]); expect(completed.name).toBe(row.name);
  });
});
