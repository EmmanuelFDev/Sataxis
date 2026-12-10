import { describe, expect, it } from 'vitest';
import type { ExecutionQueueItemLog } from '../../worker-operations/workerOperationsTypes';
import { parseDetails, workerLogMatchesFilters } from './workerLogPresentation';

const log: ExecutionQueueItemLog = {
  timestamp: '2026-12-01T15:00:00.000Z',
  level: 'Information',
  message: 'Trabajo completado',
  detailsJson: '{}',
};

describe('workerLogMatchesFilters', () => {
  it('incluye únicamente eventos dentro del período solicitado', () => {
    expect(workerLogMatchesFilters(log, {
      from: '2026-12-01T03:00:00.000Z',
      to: '2026-12-02T02:59:59.999Z',
    })).toBe(true);

    expect(workerLogMatchesFilters(log, {
      from: '2026-12-02T03:00:00.000Z',
    })).toBe(false);

    expect(workerLogMatchesFilters(log, {
      to: '2026-11-30T02:59:59.999Z',
    })).toBe(false);
  });
});

describe('parseDetails', () => {
  it('presenta el contrato v2 sin convertir el diagnóstico estructurado en texto crudo', () => {
    const details = parseDetails(JSON.stringify({
      schemaVersion: 2,
      resumen: '',
      datos: { resultado: 'Correcto', estado: 'Completed', progreso: '100%', intento: '1/3' },
      tecnico: {
        codigo: '', reintentable: null, correlacion: 'corr-1', worker: 'worker-1',
        cola: 'iam-access', tipo: 'AccessRemediationExecution', inicio: null, fin: null,
      },
      accionRecomendada: '',
      diagnostico: {
        tipo: 'ResultadoEstructurado',
        mensaje: 'El permiso fue asignado y verificado.',
        texto: null,
        datos: { operation: 'Grant', verified: true },
      },
    }));

    expect(details.diagnostic).toEqual({
      kind: 'structured',
      message: 'El permiso fue asignado y verificado.',
      payloadJson: '{\n  "operation": "Grant",\n  "verified": true\n}',
    });
  });

  it('interpreta un diagnóstico histórico doblemente serializado cuando todavía es válido', () => {
    const nested = JSON.stringify({
      ResultJson: JSON.stringify({ operation: 'Grant', Message: 'Permiso asignado correctamente.' }),
    });
    const details = parseDetails(JSON.stringify({ diagnostico: nested }));

    expect(details.diagnostic.kind).toBe('structured');
    expect(details.diagnostic.kind === 'structured' && details.diagnostic.message)
      .toBe('Permiso asignado correctamente.');
  });

  it('no expone como diagnóstico funcional un JSON histórico truncado', () => {
    const details = parseDetails(JSON.stringify({
      diagnostico: '{"ResultJson":"{\\u0022operation\\u0022:\\u0022Grant\\u0022… detalle truncado; use Exportar técnico para soporte …',
    }));

    expect(details.diagnostic).toEqual({
      kind: 'legacy-incomplete',
      message: 'El detalle histórico está incompleto. Consulte el registro técnico original.',
    });
  });
});
