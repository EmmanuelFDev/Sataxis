import { combineGovernedOperationQueryMeta, governedOperationDependencyRefreshQueryMeta,
  type GovernedOperationQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { GovernedRealtimeEntityType } from '@/shared/governed-operations/governedResourceState.types';

// Los contadores y las vigencias efectivas dependen de la Persona y del contexto Agile completo.
const populationChanges = ['Person', 'PersonAgileRoleAssignment', 'AgileRole',
  'AgileStructureRoleConfiguration', 'Tribe', 'Squad', 'Chapter', 'Guild'] as const;

export function withAgilePopulationDependencies(entityType: GovernedRealtimeEntityType, meta: GovernedOperationQueryMeta) {
  return combineGovernedOperationQueryMeta(meta, governedOperationDependencyRefreshQueryMeta(
    ...populationChanges.filter(type => type !== entityType),
  ));
}
