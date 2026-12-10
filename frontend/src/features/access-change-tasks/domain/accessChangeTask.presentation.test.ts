import { expect, it } from 'vitest';
import { mapAccessChangeTask } from './accessChangeTask.mapper';
import {
  getAccessChangeTaskEffectiveProgress,
  getModelChangeStatusPresentation,
} from './accessChangeTask.presentation';

const taskId = '11111111-1111-4111-8111-111111111111';

function completedTaskWithChildren(childSummary: {
  total: number;
  pending: number;
  running: number;
  paused: number;
  completed: number;
  failed: number;
  rejected: number;
  cancelled: number;
}) {
  return mapAccessChangeTask({
    id: taskId,
    status: 'Completed',
    progressPercent: 100,
    progressCurrent: 9,
    progressTotal: 9,
    childSummary: {
      ...childSummary,
      firstUnfinishedChildPublicId: null,
      firstFailedChildPublicId: null,
    },
  });
}

it('prioriza los trabajos derivados activos sobre el cierre histórico de la tarea principal', () => {
  const task = completedTaskWithChildren({
    total: 27,
    pending: 15,
    running: 2,
    paused: 0,
    completed: 9,
    failed: 1,
    rejected: 0,
    cancelled: 0,
  });

  expect(getModelChangeStatusPresentation(task)).toMatchObject({
    baseLabel: 'En ejecución',
    qualifier: '(trabajos derivados)',
  });
  expect(getAccessChangeTaskEffectiveProgress(task)).toMatchObject({
    percent: 37,
    current: 10,
    total: 27,
    activeDerived: 17,
    failedDerived: 1,
    usesDerivedWork: true,
    visualStatus: 'Running',
  });
});

it('muestra el resultado definitivo cuando ya no quedan trabajos derivados activos', () => {
  const task = completedTaskWithChildren({
    total: 27,
    pending: 0,
    running: 0,
    paused: 0,
    completed: 9,
    failed: 18,
    rejected: 0,
    cancelled: 0,
  });

  expect(getModelChangeStatusPresentation(task)).toMatchObject({
    baseLabel: 'Completada',
    qualifier: '(con errores derivados)',
  });
  expect(getAccessChangeTaskEffectiveProgress(task)).toMatchObject({
    percent: 100,
    current: 27,
    total: 27,
    activeDerived: 0,
    failedDerived: 18,
    usesDerivedWork: true,
    visualStatus: 'Failed',
  });
});
