import { describe, expect, it } from 'vitest';
import { parseModelResult } from './accessChangeTask.mapper';
import { getModelChangeResultLines } from './accessChangeTask.presentation';
import type { AccessChangeTask } from './accessChangeTask.types';

function task(result: object, snapshot: { appliedAt: string | null; revertedAt: string | null }) {
  return { errorMessage: '', waitingForExecutionQueueItemId: null, waitingForResource: '',
    workerDispatch: null, childSummary: null, summary: '', snapshot,
    parsedResult: parseModelResult(JSON.stringify(result)) } as AccessChangeTask;
}

describe('resultado del cambio de modelo', () => {
  it('distingue el modelo aplicado de las reconciliaciones programadas', () => {
    const lines = getModelChangeResultLines(task({ applied: 0, reconciledPersons: 2, queued: 2 },
      { appliedAt: '2026-11-07T00:00:00Z', revertedAt: null }));
    expect(lines).toContain('Cambio del modelo aplicado.');
    expect(lines).toContain('2 reconciliaciones encoladas.');
    expect(lines.join(' ')).not.toContain('0 cambios aplicados');
    expect(lines.join(' ')).not.toContain('0 identidades procesadas');
  });

  it('presenta cero identidades cuando no había población y conserva la reversión', () => {
    const lines = getModelChangeResultLines(task({ applied: 0, reconciledPersons: 0, queued: 0 },
      { appliedAt: '2026-11-07T00:00:00Z', revertedAt: '2026-11-07T01:00:00Z' }));
    expect(lines).toContain('Cambio del modelo revertido.');
    expect(lines).toContain('0 identidades procesadas correctamente.');
    expect(lines).not.toContain('Cambio del modelo aplicado.');
  });

  it('no confunde una bandera booleana con una cantidad de identidades', () => {
    expect(parseModelResult('{"applied":true}').applied).toBeNull();
  });
});
