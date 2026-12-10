import type { AgileRoleConfigurationSummary } from './agileRoleConfiguration.types';
import { normalizeSearchText } from '@/shared/utils/textSearch';

function tokenizeSearchValue(value: unknown): string[] {
  return normalizeSearchText(value)
    .split(/[^a-z0-9ñ]+/)
    .filter(Boolean);
}

function matchesWordPrefixes(fields: unknown[], searchQuery: string): boolean {
  const searchTerms = tokenizeSearchValue(searchQuery);
  if (searchTerms.length === 0) return true;

  const fieldTerms = fields.flatMap(tokenizeSearchValue);
  return searchTerms.every(searchTerm =>
    fieldTerms.some(fieldTerm => fieldTerm.startsWith(searchTerm)),
  );
}

/** En una estructura fija sólo cambia el Rol Agile de cada relación. */
export function filterStructureRoleConfigurations(
  configurations: readonly AgileRoleConfigurationSummary[],
  searchQuery: string,
): AgileRoleConfigurationSummary[] {
  return configurations.filter(configuration => matchesWordPrefixes([
    configuration.agileRoleName,
    configuration.agileRoleCode,
  ], searchQuery));
}

/** En un Rol Agile fijo sólo cambia la estructura de cada relación. */
export function filterAgileRoleStructureConfigurations(
  configurations: readonly AgileRoleConfigurationSummary[],
  searchQuery: string,
): AgileRoleConfigurationSummary[] {
  return configurations.filter(configuration => matchesWordPrefixes([
    configuration.structureName,
    configuration.structureType,
  ], searchQuery));
}
