import { describe, expect, it } from 'vitest';
import type { ReportTableRow } from './reportTableTypes';
import { approvalReportRowGrouping, DEFAULT_APPROVAL_REPORT_GROUPING } from './approvalReportGrouping';

const rows: ReportTableRow[] = [
  {
    _rowId: 'row-1',
    ciclo: 'cycle-1',
    solicitud: 'fa830c76-2bfd-47d7-85ab-66c28899ab0e',
    accion: 'Desactivar Persona',
    recurso: 'Ana Benítez',
  },
  {
    _rowId: 'row-2',
    ciclo: 'cycle-1',
    solicitud: 'fa830c76-2bfd-47d7-85ab-66c28899ab0e',
    accion: 'Desactivar Persona',
    recurso: 'Ana Benítez',
  },
  {
    _rowId: 'row-3',
    ciclo: 'cycle-2',
    solicitud: '33dd9870-7151-4c67-9d02-64cbc49ba370',
    accion: 'Actualizar Persona',
    recurso: 'Ana Herrera',
  },
];

describe('agrupación de Solicitudes de aprobación', () => {
  it('inicia sin agrupación', () => {
    expect(DEFAULT_APPROVAL_REPORT_GROUPING).toBe('none');
  });

  it('separa las decisiones por ID de solicitud usando el encabezado canónico de DataTable', () => {
    const grouping = approvalReportRowGrouping('APPROVAL_HISTORY', 'decisiones', 'request', rows);

    expect(grouping?.showCount).toBe(true);
    expect(grouping?.getRowType(rows[0])).toBe('fa830c76-2bfd-47d7-85ab-66c28899ab0e');
    expect(grouping?.groups.map(group => ({ type: group.type, title: group.title }))).toEqual([
      {
        type: 'fa830c76-2bfd-47d7-85ab-66c28899ab0e',
        title: 'Solicitud fa830c76 · Desactivar Persona · Ana Benítez',
      },
      {
        type: '33dd9870-7151-4c67-9d02-64cbc49ba370',
        title: 'Solicitud 33dd9870 · Actualizar Persona · Ana Herrera',
      },
    ]);
  });

  it('no agrega separadores cuando la vista ya está consolidada por solicitud', () => {
    expect(approvalReportRowGrouping('APPROVAL_HISTORY', 'solicitudes', 'request', rows)).toBeUndefined();
  });

  it('permite retirar la agrupación desde el control canónico', () => {
    expect(approvalReportRowGrouping('APPROVAL_HISTORY', 'decisiones', 'none', rows)).toBeUndefined();
  });
});
