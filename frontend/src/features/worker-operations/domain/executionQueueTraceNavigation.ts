import { accessModelChangeTaskNavigation, accessRemediationTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import type { EntityId } from '@/shared/entityId';
import { workerOperationNavigation } from './workerOperationsNavigation';

// Contrato de GovernedExecutionQueueJobTypes.All: sólo estos orígenes tienen detalle de modelo.
const modelJobTypes = new Set([
  'PositionModelApplication',
  'RoleModelApplication',
  'LaborRoleModelApplication',
  'PermissionModelApplication',
  'AgileRoleModelApplication',
  'AgileStructureModelApplication',
  'PersonAgileRoleAssignmentApplication',
  'PersonAgileRoleAssignmentRemoval',
  'AgilePersonLifecycle',
  'OrganizationUnitPositionLifecycle',
  'FormalOrganizationLifecycle',
  'TechnicalCatalogLifecycle',
  'OperationalCatalogLifecycle',
  'AccessModelReconciliation',
].map(jobType => jobType.toLowerCase()));

export function executionQueueTraceNavigation(item: {
  id: EntityId;
  kind: 'task' | 'job' | 'origin';
  type: string;
}) {
  if (item.kind === 'task') return accessRemediationTaskNavigation(item.id);
  if (item.kind === 'origin' && modelJobTypes.has(item.type.toLowerCase())) {
    return accessModelChangeTaskNavigation(item.id);
  }
  return workerOperationNavigation(item.id);
}
