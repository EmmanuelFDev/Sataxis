import { DOMAIN_QUERIES, QUERY_KEYS } from '../constants/queryKeys';
import { ORGANIZATION_POPULATION_CATALOGS, type OrganizationCatalog } from './invalidateOrganizationCatalogs';

/**
 * Entidades del dominio de SATAxis que pueden sufrir mutaciones.
 */
export type DomainEntity = keyof typeof QUERY_KEYS;

/**
 * Consulta principal que puede refrescarse inmediatamente tras una mutación.
 * Los detalles, selectores y dependencias se marcan stale sin provocar red.
 */
export const DOMAIN_PRIMARY_QUERY_KEY: Record<DomainEntity, readonly unknown[]> = {
  persons: QUERY_KEYS.persons.table,
  responsibles: QUERY_KEYS.responsibles.domain,
  organizationUnits: QUERY_KEYS.organizationUnits.catalog,
  organizationUnitTypes: QUERY_KEYS.organizationUnitTypes.table,
  businessProcesses: QUERY_KEYS.businessProcesses.table,
  costCenters: QUERY_KEYS.costCenters.table,
  organizationTree: QUERY_KEYS.organizationTree.tree,
  organizationUnitPositions: QUERY_KEYS.organizationUnitPositions.table,
  positions: QUERY_KEYS.positions.table,
  laborRoles: QUERY_KEYS.laborRoles.table,
  dashboard: QUERY_KEYS.dashboard.domain,
};

/**
 * Grafo Declarativo de Dependencias de Dominio.
 * Mapea cada entidad mutada con el conjunto de QueryKeys canónicas que deben ser invalidadas
 * para que todos los listados, catálogos secundarios y vistas compuestas se rehidraten en vivo.
 */
export const DOMAIN_DEPENDENCY_GRAPH: Record<DomainEntity, readonly (readonly unknown[])[]> = {
  persons: [
    QUERY_KEYS.persons.domain,
    QUERY_KEYS.responsibles.domain,
    QUERY_KEYS.organizationTree.domain,
  ],
  responsibles: [
    QUERY_KEYS.responsibles.domain,
    QUERY_KEYS.persons.domain,
    QUERY_KEYS.organizationUnits.domain,
    QUERY_KEYS.organizationTree.domain,
    ['technicalplatforms'] as const,
    DOMAIN_QUERIES.agileStructures.keys.domain,
  ],
  organizationUnits: [
    QUERY_KEYS.organizationUnits.domain,
    QUERY_KEYS.organizationTree.domain,
    DOMAIN_QUERIES.persons.keys.organizationScopeTable,
  ],
  organizationUnitTypes: [
    QUERY_KEYS.organizationUnitTypes.domain,
    QUERY_KEYS.organizationUnits.domain,
    QUERY_KEYS.organizationTree.domain,
    DOMAIN_QUERIES.persons.keys.organizationScopeTable,
  ],
  businessProcesses: [
    QUERY_KEYS.businessProcesses.domain,
    DOMAIN_QUERIES.agileStructures.keys.domain,
    ['applications'] as const,
  ],
  costCenters: [
    QUERY_KEYS.costCenters.domain,
    QUERY_KEYS.persons.domain,
  ],
  organizationTree: [
    QUERY_KEYS.organizationTree.domain,
    QUERY_KEYS.organizationUnits.domain,
  ],
  organizationUnitPositions: [
    QUERY_KEYS.organizationUnitPositions.domain,
    QUERY_KEYS.organizationTree.domain,
    DOMAIN_QUERIES.persons.keys.organizationScopeTable,
    ['person-abm-lookups'] as const,
    ['identity-governance'] as const,
  ],
  positions: [
    QUERY_KEYS.positions.domain,
    QUERY_KEYS.organizationUnitPositions.domain,
    QUERY_KEYS.organizationTree.domain,
    DOMAIN_QUERIES.persons.keys.organizationScopeTable,
    ['identity-governance'] as const,
  ],
  laborRoles: [
    QUERY_KEYS.laborRoles.domain,
    QUERY_KEYS.positions.domain,
    QUERY_KEYS.organizationUnitPositions.domain,
    QUERY_KEYS.persons.domain,
    QUERY_KEYS.organizationTree.domain,
    ['identity-governance'] as const,
  ],
  dashboard: [
    QUERY_KEYS.dashboard.domain,
  ],
};

/** Dependencias visibles de la vista compuesta, sin despertar otros catálogos globales. */
export const DOMAIN_ORGANIZATION_CATALOGS: Partial<Record<DomainEntity, readonly OrganizationCatalog[]>> = {
  persons: ORGANIZATION_POPULATION_CATALOGS,
  organizationUnits: [...ORGANIZATION_POPULATION_CATALOGS, 'tree'],
  organizationUnitTypes: [...ORGANIZATION_POPULATION_CATALOGS, 'tree'],
  organizationUnitPositions: ORGANIZATION_POPULATION_CATALOGS,
  organizationTree: [...ORGANIZATION_POPULATION_CATALOGS, 'tree'],
  positions: ['persons', 'positions', 'laborRoles', 'technicalRoles', 'technicalPermissions'],
  laborRoles: ['persons', 'positions', 'laborRoles', 'technicalRoles', 'technicalPermissions'],
  responsibles: ['persons', 'tree'],
};
