import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { reportTemplates } from '../../reportCatalogDefinitions';
import type { ReportColumn } from '../../reportsCatalogTypes';
import { renderReportCell } from './reportCellPresenters';
import { reportDataTableColumns } from './reportDataTableColumns';
import { resolveReportTableColumns } from './resolveReportTableColumns';
import { reportTableProfile, reportTableProfiles } from './reportTableProfiles';
import type { ReportDisplayColumn, ReportTableRow } from './reportTableTypes';

function runtimeColumns(columns: ReportColumn[]): ReportColumn[] {
  return columns.map(column => ({
    ...column,
    valueKind: column.valueKind ?? 'Text',
    valueDomain: column.valueDomain ?? null,
    emptyValue: column.emptyValue ?? '—',
    technical: column.technical ?? false,
  }));
}

const expectedStableColumns: Record<string, { left: string[]; right: string[] }> = {
  LIST_PERSONS: { left: ['nombre'], right: ['estado'] },
  APPROVAL_HISTORY: { left: ['solicitud', 'accion'], right: ['resultado_solicitud'] },
  AUD_LOGIN: { left: ['usuario'], right: ['resultado'] },
  AUD_ACTIVITY: { left: ['fecha', 'accion'], right: ['resultado'] },
  LOAD_EVENTS: { left: ['accion'], right: ['resultado'] },
  CERT_CAMPAIGN_RESULTS: { left: ['campaña'], right: ['resultado'] },
  CERT_DEVIATIONS: { left: ['desvio'], right: ['estado'] },
  ORG_PERSONNEL_BY_POSITION: { left: ['legajo'], right: ['estado_laboral'] },
  ORG_STRUCTURE: { left: ['nombre'], right: ['estado'] },
  ACCESS_BY_PERSON: { left: ['cuenta'], right: [] },
  ACCESS_BY_TECHNICAL_PLATFORM: { left: ['plataforma_tecnica'], right: [] },
  PLATFORM_CHANGE_EVIDENCE: { left: ['cuenta'], right: [] },
  EXPECTED_MODEL: { left: ['puesto'], right: ['estado'] },
  SOD_CONFLICTS: { left: ['regla'], right: ['estado'] },
};

describe('arquitectura declarativa de tablas de reportes', () => {
  it('declara un perfil para cada reporte y resuelve todas sus columnas fuente', () => {
    expect(reportTemplates).toHaveLength(14);
    expect(Object.keys(reportTableProfiles)).toHaveLength(reportTemplates.length);

    reportTemplates.forEach(template => {
      expect(Object.hasOwn(reportTableProfiles, template.code)).toBe(true);
      const resolved = resolveReportTableColumns(
        template.code,
        runtimeColumns(template.columns),
        template.columns,
      );
      const representedKeys = new Set(resolved.flatMap(column => column.sourceKeys));
      expect([...new Set(template.columns.map(column => column.key))].every(key => representedKeys.has(key))).toBe(true);
      expect(resolved.every(column => column.label.trim() && column.presenter && column.minWidth > 0)).toBe(true);
      expect(reportTableProfile(template.code).horizontalNavigation).toBe('viewport');

      if (resolved.length > 1) {
        const leftPinned = resolved.filter(column => column.pinned === 'left');
        const rightPinned = resolved.filter(column => column.pinned === 'right');
        expect(leftPinned.map(column => column.key)).toEqual(expectedStableColumns[template.code].left);
        expect(rightPinned.map(column => column.key)).toEqual(expectedStableColumns[template.code].right);
      }
    });
  });

  it('aplica el mismo viewport a reportes personalizados y recalcula los bordes al ocultar columnas', () => {
    const columns = runtimeColumns([
      { key: 'uno', label: 'Uno' },
      { key: 'dos', label: 'Dos' },
      { key: 'tres', label: 'Tres' },
      { key: 'cuatro', label: 'Cuatro' },
      { key: 'cinco', label: 'Cinco' },
    ] as ReportColumn[]);
    const initial = resolveReportTableColumns('CUSTOM_REPORT', columns, columns);
    expect(reportTableProfile('CUSTOM_REPORT').horizontalNavigation).toBe('viewport');
    expect(initial.filter(column => column.pinned === 'left').map(column => column.key)).toEqual(['uno']);
    expect(initial.filter(column => column.pinned === 'right').map(column => column.key)).toEqual(['cinco']);

    const reduced = resolveReportTableColumns('CUSTOM_REPORT', columns, [columns[1], columns[2], columns[4]]);
    expect(reduced.filter(column => column.pinned === 'left').map(column => column.key)).toEqual(['dos']);
    expect(reduced.filter(column => column.pinned === 'right').map(column => column.key)).toEqual(['cinco']);
  });

  it.each([
    { code: 'ACCESS_BY_PERSON', ownerFirst: true, firstSourceKeys: ['cuenta', 'persona'] },
    { code: 'ACCESS_BY_TECHNICAL_PLATFORM', ownerFirst: false, firstSourceKeys: ['plataforma_tecnica', 'aplicacion'] },
  ])('$code ordena sus columnas compuestas según el foco del reporte', ({ code, ownerFirst, firstSourceKeys }) => {
    const template = reportTemplates.find(item => item.code === code)!;
    const resolved = resolveReportTableColumns(template.code, runtimeColumns(template.columns), template.columns);
    const owner = { label: 'Cuenta / Identidad', presenter: 'accessOwner', minWidth: 245 };
    const scope = { label: 'Plataforma / Aplicación', presenter: 'accessScope', minWidth: 210 };

    expect(resolved.slice(0, 4).map(column => ({
      label: column.label,
      presenter: column.presenter,
      minWidth: column.minWidth,
    }))).toEqual([
      ...(ownerFirst ? [owner, scope] : [scope, owner]),
      { label: 'Accesos esperados', presenter: 'expectedAccess', minWidth: 260 },
      { label: 'Accesos observados', presenter: 'observedAccess', minWidth: 260 },
    ]);
    expect(resolved.at(-1)?.key).toBe('comparacion_accesos');

    const hidden: string[][] = [];
    const tableColumns = reportDataTableColumns(resolved, {
      sort: null,
      onSortChange: () => undefined,
      onHideColumns: keys => hidden.push(keys),
    });
    const header = tableColumns[0]?.renderHeader?.({} as never) as React.ReactElement<{
      menuActions: Array<{ onSelect: () => void }>;
    }>;
    header.props.menuActions[0]?.onSelect();
    expect(hidden).toEqual([firstSourceKeys]);
  });

  it.each(reportTemplates)(
    '$code clasifica correctamente el ancho de su presentación predeterminada',
    template => {
      const selectedColumns = template.defaultColumns
        .map(key => template.columns.find(column => column.key === key))
        .filter((column): column is ReportColumn => Boolean(column));
      const resolved = resolveReportTableColumns(
        template.code,
        runtimeColumns(selectedColumns),
        selectedColumns,
      );

      // Hasta siete columnas constituyen una presentación de escritorio compacta.
      // Las vistas más densas conservan sus mínimos y habilitan el scroll real.
      if (resolved.length <= 7) {
        expect(resolved.reduce((total, column) => total + column.minWidth, 0))
          .toBeLessThanOrEqual(1400);
      } else {
        expect(resolved.reduce((total, column) => total + column.minWidth, 0))
          .toBeGreaterThan(1400);
      }
    },
  );

  it('presenta también el Nombre del listado de Usuarios con la celda canónica de usuario y Persona', () => {
    const columns: ReportColumn[] = [{ key:'nombre',label:'Nombre' },{ key:'usuario',label:'Usuario' }];
    const resolved = resolveReportTableColumns('LIST_SYS_USERS',runtimeColumns(columns),columns);
    expect(resolved.map(column => column.presenter)).toEqual(['user','user']);
    const row: ReportTableRow = { _rowId:'1',nombre:'aperez\nAna Pérez',usuario:'aperez\nAna Pérez' };
    const markup = renderToStaticMarkup(<>{renderReportCell(resolved[0],row)}</>);
    expect(markup).toContain('aperez'); expect(markup).toContain('Ana Pérez');
  });

  it('prioriza los presenters canónicos y conserva los vacíos entregados por backend', () => {
    const template = reportTemplates.find(item => item.code === 'AUD_LOGIN')!;
    const resolved = resolveReportTableColumns(template.code, runtimeColumns(template.columns.map(column => (
      column.key === 'fecha' ? { ...column, valueKind: 'DateTime' } : column
    ))), template.columns);

    expect(resolved.find(column => column.key === 'fecha')?.presenter).toBe('date');
    expect(resolved.find(column => column.key === 'fecha')?.width).toBe(145);
    expect(resolved.find(column => column.key === 'usuario')?.presenter).toBe('user');
    expect(resolved.find(column => column.key === 'resultado')?.presenter).toBe('status');

    const emptyColumn: ReportDisplayColumn = {
      key: 'detalle', label: 'Detalle', valueKind: 'Text', emptyValue: '—', technical: false,
      presenter: 'text', minWidth: 130, flex: 1, sourceKeys: ['detalle'],
    };
    const row = { _rowId: '1', detalle: '—' } as ReportTableRow;
    expect(renderToStaticMarkup(<>{renderReportCell(emptyColumn, row)}</>)).toContain('—');
  });

  it('usa la jerarquía canónica de título y subtítulo en los reportes de accesos', () => {
    const template = reportTemplates.find(item => item.code === 'ACCESS_BY_PERSON')!;
    const resolved = resolveReportTableColumns(template.code, runtimeColumns(template.columns), template.columns);
    const owner = resolved.find(column => column.presenter === 'accessOwner')!;
    const scope = resolved.find(column => column.presenter === 'accessScope')!;
    const expected = resolved.find(column => column.presenter === 'expectedAccess')!;
    const row = {
      _rowId: 'access-1',
      cuenta: 'abenitez_pr1',
      persona: 'Ana Benítez',
      plataforma_tecnica: 'SQL Server',
      aplicacion: 'Mercado de Cambio',
      roles_esperados: 'Operador',
      permisos_esperados: 'Consultar',
    } as ReportTableRow;

    const ownerMarkup = renderToStaticMarkup(<>{renderReportCell(owner, row)}</>);
    const scopeMarkup = renderToStaticMarkup(<>{renderReportCell(scope, row)}</>);
    const expectedMarkup = renderToStaticMarkup(<>{renderReportCell(expected, row)}</>);

    expect(ownerMarkup).toContain('font-bold');
    expect(ownerMarkup).toContain('abenitez_pr1');
    expect(ownerMarkup).toContain('Ana Benítez');
    expect(scopeMarkup).toContain('font-bold');
    expect(scopeMarkup).toContain('SQL Server');
    expect(scopeMarkup).toContain('Mercado de Cambio');
    expect(expectedMarkup).toContain('font-bold');
  });

  it('mantiene las fechas compactas en todos los reportes', () => {
    reportTemplates.forEach(template => {
      const resolved = resolveReportTableColumns(template.code, runtimeColumns(template.columns), template.columns);
      resolved
        .filter(column => column.presenter === 'date')
        .forEach(column => {
          expect(column.minWidth).toBe(145);
          expect(column.width).toBe(145);
          expect(column.flex).toBe(0);
        });
    });
  });

  it('centra las columnas canónicas de estado en todos los reportes', () => {
    reportTemplates.forEach(template => {
      const resolved = resolveReportTableColumns(template.code, runtimeColumns(template.columns), template.columns);
      resolved
        .filter(column => column.presenter === 'status')
        .forEach(column => expect(column.align).toBe('center'));
    });
  });

  it('permite leer la verificación completa y desplazar la tabla de evidencia', () => {
    const template = reportTemplates.find(item => item.code === 'PLATFORM_CHANGE_EVIDENCE')!;
    const selected = template.columns.filter(column => template.defaultColumns.includes(column.key));
    const resolved = resolveReportTableColumns(template.code, runtimeColumns(selected), selected);
    const verification = resolved.find(column => column.key === 'verificacion')!;
    expect(verification.minWidth).toBeGreaterThanOrEqual(220);
    expect(renderToStaticMarkup(<>{renderReportCell(verification, {
      _rowId: '1', verificacion: 'No · Verificación fallida',
    } as ReportTableRow)}</>)).toContain('No · Verificación fallida');
  });

  it('deja Estado al final sin fijar Verificación en cambios de plataforma', () => {
    const template = reportTemplates.find(item => item.code === 'PLATFORM_CHANGE_EVIDENCE')!;
    const resolved = resolveReportTableColumns(template.code, runtimeColumns(template.columns), template.columns);

    expect(resolved.at(-1)?.key).toBe('estado');
    expect(resolved.find(column => column.key === 'verificacion')?.pinned).toBeUndefined();
  });

  it('presenta el ID de solicitud con el patrón copiable de operaciones', () => {
    const template = reportTemplates.find(item => item.code === 'APPROVAL_HISTORY')!;
    const selected = template.columns.filter(column => column.key === 'solicitud');
    const [column] = resolveReportTableColumns(template.code, runtimeColumns(selected), selected);
    expect(column.presenter).toBe('publicId');

    const markup = renderToStaticMarkup(<>{renderReportCell(column, {
      _rowId: '1',
      solicitud: 'fa830c76-2bfd-47d7-85ab-66c28899ab0e',
    } as ReportTableRow)}</>);
    expect(markup).toContain('fa830c76');
    expect(markup).toContain('Copiar id de solicitud');
  });
});
