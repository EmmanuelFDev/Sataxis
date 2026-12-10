import { describe, expect, it } from 'vitest';
import {
  getOperationalEffectiveProgress,
  getWorkerEffectiveStatusMeta,
} from './workerOperationStatus';

describe('getOperationalEffectiveProgress', () => {
  it('usa los trabajos derivados y marca visualStatus Failed cuando el trabajo raíz completó con errores derivados', () => {
    const item = {
      status: 'Completed',
      progressPercent: 100,
      progressCurrent: 12,
      progressTotal: 12,
      childSummary: {
        total: 380,
        pending: 0,
        running: 0,
        paused: 0,
        completed: 376,
        failed: 1,
        rejected: 0,
        cancelled: 3,
      },
    };

    expect(getOperationalEffectiveProgress(item)).toEqual({
      percent: 100,
      current: 380,
      total: 380,
      activeDerived: 0,
      failedDerived: 1,
      usesDerivedWork: true,
      visualStatus: 'Failed',
    });
    expect(getWorkerEffectiveStatusMeta(item)).toMatchObject({
      label: 'Completado (con errores derivados)',
      glowColor: 'rose',
    });
  });

  it('conserva el avance completo cuando los errores derivados están en el historial', () => {
    const item = {
      status: 'Completed',
      childSummary: { total: 13, completed: 1, failed: 12, failedRequiringAttention: 0, historicalFailed: 12 },
      overallSummary: { status: 'Failed' },
    };

    expect(getOperationalEffectiveProgress(item)).toMatchObject({
      percent: 100, current: 13, failedDerived: 0, visualStatus: 'Completed',
    });
    expect(getWorkerEffectiveStatusMeta(item)).toMatchObject({
      label: 'Completado (con errores históricos)', glowColor: 'slate',
    });
    expect(getWorkerEffectiveStatusMeta({
      ...item, childSummary: { ...item.childSummary, failedRequiringAttention: 1, historicalFailed: 11 },
    }).glowColor).toBe('rose');
  });

  it('usa el avance parcial y visualStatus Running cuando el trabajo raíz terminó pero siguen derivados activos', () => {
    const item = {
      status: 'Completed',
      progressPercent: 100,
      progressCurrent: 12,
      progressTotal: 12,
      childSummary: {
        total: 20,
        pending: 8,
        running: 2,
        paused: 0,
        completed: 9,
        failed: 1,
        rejected: 0,
        cancelled: 0,
      },
    };

    expect(getOperationalEffectiveProgress(item)).toEqual({
      percent: 50,
      current: 10,
      total: 20,
      activeDerived: 10,
      failedDerived: 1,
      usesDerivedWork: true,
      visualStatus: 'Running',
    });
  });

  it('mantiene visualStatus Completed cuando todos los derivados finalizaron sin errores', () => {
    const item = {
      status: 'Completed',
      progressPercent: 100,
      progressCurrent: 12,
      progressTotal: 12,
      childSummary: {
        total: 20,
        pending: 0,
        running: 0,
        paused: 0,
        completed: 20,
        failed: 0,
        rejected: 0,
        cancelled: 0,
      },
    };

    expect(getOperationalEffectiveProgress(item)).toEqual({
      percent: 100,
      current: 20,
      total: 20,
      activeDerived: 0,
      failedDerived: 0,
      usesDerivedWork: true,
      visualStatus: 'Completed',
    });
  });

  it('conserva el progreso propio del trabajo raíz mientras sigue en ejecución o cuando no tiene derivados', () => {
    const runningRoot = {
      status: 'Running',
      progressPercent: 50,
      progressCurrent: 6,
      progressTotal: 12,
      childSummary: {
        total: 10,
        pending: 10,
        running: 0,
        paused: 0,
        completed: 0,
        failed: 0,
        rejected: 0,
        cancelled: 0,
      },
    };

    expect(getOperationalEffectiveProgress(runningRoot)).toEqual({
      percent: 50,
      current: 6,
      total: 12,
      activeDerived: 10,
      failedDerived: 0,
      usesDerivedWork: false,
      visualStatus: 'Running',
    });
  });
});
