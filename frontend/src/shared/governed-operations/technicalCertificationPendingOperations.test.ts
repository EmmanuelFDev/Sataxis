import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { governedOperationStatusLabel } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusPill';
import { governedOperationSummarySchema } from './governedOperationSchema';
import { applyGovernedEntityStates, entityOperationMetadataSchema, hasActiveGovernedEntityWork, mergePreservingGovernedEntityMetadata, visibleEntityOperations } from './governedEntityState';
import { loadGovernedEntityStates } from './loadGovernedEntityStates';
import { operationTaskNavigation } from './operationTaskNavigation';

const id = '11111111-1111-4111-8111-111111111111';
const task = governedOperationSummarySchema.parse({ taskId: id, taskKind: 'WorkerTask', entityType: 'ReportRun',
  jobType: 'ReportGeneration', operationType: 'Generate', status: 'Paused', presentationState: 'Paused',
  requestedAt: '2026-11-03T12:00:00Z', availableAt: '2026-11-03T12:00:00Z', isPending: true, isTerminal: false,
  summary: '', applied: false, effectiveState: 'Pending', childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 } });

afterEach(() => vi.restoreAllMocks());

it.each([['Paused', 'En pausa'], ['Running', 'En ejecución'], ['DerivedWorkRunning', 'Trabajos derivados en curso']])('la ejecución nativa en %s no repite el tipo como operación', (state, label) => {
  expect(governedOperationStatusLabel({ ...task, actionLabel: 'Ejecución', elementTypeLabel: 'Ejecución', presentationState: state }))
    .toBe(`Ejecución - ${label}`);
});

it('la metadata canónica conserva tareas nativas sin convertirlas en bloqueos de edición', () => {
  const metadata = entityOperationMetadataSchema.parse({ governedOperations: [], pendingOperations: [task] });
  expect(visibleEntityOperations(metadata)).toEqual([task]);
  expect(hasActiveGovernedEntityWork(metadata)).toBe(false);
  expect(visibleEntityOperations({ governedOperations: [task], pendingOperations: [] })).toEqual([]);
  expect(visibleEntityOperations({ governedOperations: [task] })).toEqual([task]);
});

it('un estado autoritativo vacío retira la última tarea; un ID ausente conserva caché y versión', () => {
  const row = { id, name: 'Borrador', rowVersion: 'ORIGINAL', governedOperations: [], pendingOperations: [task] };
  expect(applyGovernedEntityStates([row], undefined)[0]).toEqual(row);
  expect(applyGovernedEntityStates([row], [])[0]).toEqual(row);
  const [finished] = applyGovernedEntityStates([row], [{ entityId: id, isDeleted: false,
    governedOperations: [], pendingOperations: [] }]);
  expect(finished.pendingOperations).toEqual([]);
  expect(finished.name).toBe(row.name); expect(finished.rowVersion).toBe(row.rowVersion);
});

it('una lectura funcional posterior no borra la actividad operativa ya reconciliada', () => {
  const current = { id, name: 'Anterior', governedOperations: [], pendingOperations: [task] };
  const fresh = { id, name: 'Actualizado', governedOperations: [], pendingOperations: [] };
  expect(mergePreservingGovernedEntityMetadata(current, fresh)).toEqual({
    ...fresh,
    governedOperations: [],
    pendingOperations: [task],
  });
});

it.each([
  ['WorkerTask', '/worker-operations'], ['AccessRemediationTask', '/access-change-tasks'], ['ExecutionQueueItem', '/access-change-tasks'],
] as const)('Ver tarea conserva el circuito propio de %s', (taskKind, pathname) => {
  expect(operationTaskNavigation({ ...task, taskKind }).to).toBe(pathname);
});

it('la lectura por conjunto deduplica IDs, limita lotes y conserva el AbortSignal', async () => {
  const request = vi.spyOn(api, 'raw').mockResolvedValue([]);
  const ids = Array.from({ length: 1001 }, (_, index) => String(index + 1));
  const signal = new AbortController().signal;
  expect(await loadGovernedEntityStates('ReportRun', [...ids, ...ids], signal)).toEqual([]);
  expect(request).toHaveBeenCalledTimes(2);
  const calls = request.mock.calls;
  expect(calls[0][0]).toBe('/api/governedoperations/ReportRun/states');
  expect(JSON.parse(String(calls[0][1]?.body)).ids).toHaveLength(1000);
  expect(JSON.parse(String(calls[1][1]?.body)).ids).toEqual(['1001']);
  expect(calls[0][1]?.signal).toBe(signal);
  request.mockClear();
  await loadGovernedEntityStates('CertificationCampaignRun', []);
  expect(request).not.toHaveBeenCalled();
});
