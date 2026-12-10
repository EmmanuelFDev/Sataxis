import type { EntityId } from '@/shared/entityId';

export const certificationScopeOrientations = {
  organizationalToTechnical: 'OrganizationalToTechnical',
  technicalToOrganizational: 'TechnicalToOrganizational',
} as const;

export const organizationalDimensionTypes = [
  'Company',
  'OrganizationUnit',
  'Position',
  'LaborRole',
  'Person',
  'Tribe',
  'Squad',
  'Chapter',
  'Guild',
  'AgileRole',
] as const;

export const technicalDimensionTypes = [
  'TechnicalPlatform',
  'Application',
  'Connector',
  'TechnicalRole',
  'TechnicalPermission',
] as const;

export type CertificationScopeOrientation = typeof certificationScopeOrientations[keyof typeof certificationScopeOrientations];
export type OrganizationalDimensionType = typeof organizationalDimensionTypes[number];
export type TechnicalDimensionType = typeof technicalDimensionTypes[number];

export const certificationDimensionLabels: Record<OrganizationalDimensionType | TechnicalDimensionType, string> = {
  Company: 'Empresa',
  OrganizationUnit: 'Unidad organizativa',
  Position: 'Posición laboral',
  LaborRole: 'Rol laboral',
  Person: 'Identidad',
  Tribe: 'Tribe',
  Squad: 'Squad',
  Chapter: 'Chapter',
  Guild: 'Guild',
  AgileRole: 'Rol Agile',
  TechnicalPlatform: 'Plataforma técnica',
  Application: 'Aplicación',
  Connector: 'Conector',
  TechnicalRole: 'Rol técnico',
  TechnicalPermission: 'Permiso técnico',
};

export type OrganizationalDimension = {
  type: OrganizationalDimensionType;
  includedIds: EntityId[];
  excludedIds?: EntityId[];
  includeDescendants?: boolean;
};

export type TechnicalDimension = {
  type: TechnicalDimensionType;
  includedIds: EntityId[];
  excludedIds?: EntityId[];
};

export type OrganizationalSelection = {
  all: boolean;
  dimensions: OrganizationalDimension[];
};

export type TechnicalSelection = {
  all: boolean;
  dimensions: TechnicalDimension[];
};

export type CertificationScopeDefinition = {
  orientation: CertificationScopeOrientation;
  organizationalSelection: OrganizationalSelection;
  technicalSelection: TechnicalSelection;
};

const organizationalTypeSet = new Set<string>(organizationalDimensionTypes);
const technicalTypeSet = new Set<string>(technicalDimensionTypes);

export function isOrganizationalDimensionType(type: string): type is OrganizationalDimensionType {
  return organizationalTypeSet.has(type);
}

export function isTechnicalDimensionType(type: string): type is TechnicalDimensionType {
  return technicalTypeSet.has(type);
}

export function validateCertificationScopeDefinition(definition: CertificationScopeDefinition): string[] {
  const errors: string[] = [];

  if (!Object.values(certificationScopeOrientations).includes(definition.orientation)) {
    errors.push('La orientación debe ser OrganizationalToTechnical o TechnicalToOrganizational.');
  }

  errors.push(...validateCertificationScopeSelection(definition.organizationalSelection, 'organizativa'));
  errors.push(...validateCertificationScopeSelection(definition.technicalSelection, 'técnica'));

  return errors;
}

export function normalizeCertificationScopeDefinition(definition: CertificationScopeDefinition): CertificationScopeDefinition {
  const errors = validateCertificationScopeDefinition(definition);
  if (errors.length > 0) throw new Error(errors.join(' '));

  return {
    orientation: definition.orientation,
    organizationalSelection: {
      all: definition.organizationalSelection.all,
      dimensions: definition.organizationalSelection.dimensions.map((dimension) => ({
        type: dimension.type,
        includedIds: uniqueIds(dimension.includedIds),
        excludedIds: uniqueIds(dimension.excludedIds),
        includeDescendants: dimension.type === 'OrganizationUnit' && Boolean(dimension.includeDescendants),
      })),
    },
    technicalSelection: {
      all: definition.technicalSelection.all,
      dimensions: definition.technicalSelection.dimensions.map((dimension) => ({
        type: dimension.type,
        includedIds: uniqueIds(dimension.includedIds),
        excludedIds: uniqueIds(dimension.excludedIds),
      })),
    },
  };
}

export function validateCertificationScopeSelection(
  selection: OrganizationalSelection | TechnicalSelection,
  category: 'organizativa' | 'técnica',
): string[] {
  const errors: string[] = [];
  const allowsDescendants = category === 'organizativa';
  const allowedTypes = allowsDescendants ? organizationalTypeSet : technicalTypeSet;
  if (!selection || !Array.isArray(selection.dimensions)) {
    errors.push(`La selección ${category} es obligatoria.`);
    return errors;
  }

  if (!selection.all && selection.dimensions.length === 0) {
    errors.push(`La selección ${category} vacía no significa Todos; activá Incluir todo o agregá una dimensión.`);
  }

  const seenTypes = new Set<string>();
  let hasInclusion = selection.all;
  for (const dimension of selection.dimensions) {
    const type = String(dimension?.type ?? '').trim();
    const label = isOrganizationalDimensionType(type) || isTechnicalDimensionType(type)
      ? certificationDimensionLabels[type] : type || '(vacía)';
    if (type === 'CostCenter') {
      errors.push('Centro de Costos no es una dimensión válida para certificaciones.');
      continue;
    }
    if (!allowedTypes.has(type)) {
      errors.push(`La dimensión '${label}' no pertenece a la selección ${category}.`);
      continue;
    }
    if (seenTypes.has(type)) errors.push(`La dimensión ${category} '${label}' está repetida.`);
    seenTypes.add(type);

    const includedIds = Array.isArray(dimension.includedIds) ? dimension.includedIds : [];
    const excludedIds = Array.isArray(dimension.excludedIds) ? dimension.excludedIds : [];
    if ([...includedIds, ...excludedIds].some((id) => typeof id !== 'string' || id.trim().length === 0)) {
      errors.push(`La dimensión '${label}' contiene identificadores inválidos.`);
    }
    if (selection.all && includedIds.length > 0) {
      errors.push(`La dimensión '${label}' no puede incluir elementos específicos cuando Incluir todo está activado.`);
    }
    if (selection.all && selection.dimensions.length > 0 && excludedIds.length === 0) {
      errors.push(`La dimensión '${label}' debe excluir al menos un elemento cuando Incluir todo está activado.`);
    }
    if (includedIds.length === 0 && excludedIds.length === 0) {
      errors.push(`La dimensión '${label}' debe contener al menos un elemento incluido o excluido.`);
    }
    if (excludedIds.length > 0 && !hasInclusion && includedIds.length === 0) {
      errors.push(`Para excluir en la dimensión '${label}', incluí elementos en una dimensión anterior o en la actual, o activá Incluir todo.`);
    }
    hasInclusion ||= includedIds.length > 0;

    const includeDescendants = 'includeDescendants' in dimension && Boolean(dimension.includeDescendants);
    if (includeDescendants && (!allowsDescendants || type !== 'OrganizationUnit')) {
      errors.push('Incluir descendientes sólo se admite para la dimensión Unidad organizativa.');
    }
  }
  return errors;
}

function uniqueIds(ids?: EntityId[]) {
  return [...new Set(ids ?? [])];
}
