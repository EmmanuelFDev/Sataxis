import { mergeReportColumnMetadata, isTrailingReportStatusColumn } from '../../reportCatalogModel';
import type { ReportColumn } from '../../reportsCatalogTypes';
import { reportColumnLayout, reportColumnPresentation } from './reportColumnPresentation';
import { reportTableProfile } from './reportTableProfiles';
import type { ReportDisplayColumn, ReportTableProfile } from './reportTableTypes';

const ACCESS_COMPOSITE_COLUMNS: readonly {
  sourceKeys: readonly string[];
  label: string;
  presenter: ReportDisplayColumn['presenter'];
  sortable?: boolean;
}[] = [
  {
    sourceKeys: ['plataforma_tecnica', 'aplicacion'],
    label: 'Plataforma / Aplicación',
    presenter: 'accessScope',
  },
  {
    sourceKeys: ['cuenta', 'persona'],
    label: 'Cuenta / Identidad',
    presenter: 'accessOwner',
  },
  {
    sourceKeys: ['roles_esperados', 'permisos_esperados'],
    label: 'Accesos esperados',
    presenter: 'expectedAccess',
    sortable: false,
  },
  {
    sourceKeys: ['roles_observados', 'permisos_observados'],
    label: 'Accesos observados',
    presenter: 'observedAccess',
    sortable: false,
  },
];

const ACCESS_SOURCE_KEYS = new Set(ACCESS_COMPOSITE_COLUMNS.flatMap(column => column.sourceKeys));

export function normalizeReportColumnLabel(label: string, key: string) {
  const normalized = label.trim().replace(/\s+/g, ' ');
  return normalized || `Columna sin título (${key})`;
}

function orderTrailingStatuses(columns: ReportColumn[]) {
  return [
    ...columns.filter(column => !isTrailingReportStatusColumn(column.key)),
    ...columns.filter(column => isTrailingReportStatusColumn(column.key)),
  ];
}

function configuredColumns(responseColumns: ReportColumn[], selectedColumns: ReportColumn[]) {
  if (selectedColumns.length === 0) return orderTrailingStatuses(responseColumns);
  return orderTrailingStatuses(mergeReportColumnMetadata(selectedColumns, responseColumns));
}

function composeAccessColumns(columns: ReportColumn[], accessOwnerFirst: boolean) {
  const byKey = new Map(columns.map(column => [column.key, column]));
  const result: Array<ReportColumn & {
    sourceKeys?: readonly string[];
    presenter?: ReportDisplayColumn['presenter'];
    label?: string;
    sortable?: boolean;
  }> = [];
  const [scopeColumn, ownerColumn, ...comparisonColumns] = ACCESS_COMPOSITE_COLUMNS;
  const composites = accessOwnerFirst ? [ownerColumn, scopeColumn, ...comparisonColumns] : ACCESS_COMPOSITE_COLUMNS;
  composites.forEach(composite => {
    const source = composite.sourceKeys
      .map(key => byKey.get(key))
      .find((column): column is ReportColumn => Boolean(column));
    if (!source) return;
    result.push({
      ...source,
      label: composite.label,
      presenter: composite.presenter,
      sortable: composite.sortable ?? source.sortable,
      sourceKeys: composite.sourceKeys.filter(key => byKey.has(key)),
    });
  });

  const additional = columns.filter(column => !ACCESS_SOURCE_KEYS.has(column.key) && column.key !== 'comparacion_accesos');
  result.push(...additional.filter(column => !isTrailingReportStatusColumn(column.key)));
  const comparison = byKey.get('comparacion_accesos');
  if (comparison) result.push(comparison);
  result.push(...additional.filter(column => isTrailingReportStatusColumn(column.key)));
  return result;
}

function displayColumn(column: ReportColumn & {
  sourceKeys?: readonly string[];
  presenter?: ReportDisplayColumn['presenter'];
}, profile: ReportTableProfile): ReportDisplayColumn {
  const basePresentation = column.presenter ? { presenter: column.presenter } : reportColumnPresentation(column);
  const presentation = { ...basePresentation, ...profile.columnPresenters?.[column.key] };
  const layout = {
    ...reportColumnLayout(column, presentation),
    ...profile.columnLayouts?.[column.key],
  };
  return {
    ...column,
    emptyValue: profile.emptyValue ?? column.emptyValue,
    label: normalizeReportColumnLabel(column.label, column.key),
    ...presentation,
    ...layout,
    emphasizePrimary: profile.emphasizedColumns?.includes(column.key) ?? presentation.emphasizePrimary,
    sourceKeys: column.sourceKeys ?? [column.key],
    pinned: profile.pinnedColumns?.left?.includes(column.key)
      ? 'left'
      : profile.pinnedColumns?.right?.includes(column.key)
        ? 'right'
        : undefined,
  };
}

function profileWithVisibleEdgePinning(
  profile: ReportTableProfile,
  columns: readonly ReportColumn[],
): ReportTableProfile {
  if (!profile.pinVisibleEdges || columns.length <= 1) return profile;

  const visibleKeys = new Set(columns.map(column => column.key));
  const configuredLeft = profile.pinnedColumns?.left?.filter(key => visibleKeys.has(key)) ?? [];
  const configuredRight = profile.pinnedColumns?.right?.filter(key => visibleKeys.has(key)) ?? [];
  return {
    ...profile,
    pinnedColumns: {
      left: configuredLeft.length > 0
        ? configuredLeft
        : [columns[0].key],
      right: configuredRight.length > 0
        ? configuredRight
        : [columns.at(-1)!.key],
    },
  };
}

export function resolveReportTableColumns(
  reportCode: string,
  responseColumns: ReportColumn[],
  selectedColumns: ReportColumn[],
): ReportDisplayColumn[] {
  const profile = reportTableProfile(reportCode);
  const resolved = configuredColumns(responseColumns, selectedColumns);
  const composed = profile.compose === 'accessComparison'
    ? composeAccessColumns(resolved, profile.accessOwnerFirst ?? false)
    : resolved;
  const effectiveProfile = profileWithVisibleEdgePinning(profile, composed);
  return composed.map(column => displayColumn(column, effectiveProfile));
}
