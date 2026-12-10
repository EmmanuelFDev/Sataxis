import { describe, expect, it, vi } from 'vitest';
import { mapAccessChangeTask } from './accessChangeTask.mapper';
import { evaluateModelTaskCapabilities } from './accessChangeTask.capabilities';
import { retryLocalApplications } from './retryLocalApplications';
import type { EntityId } from '@/shared/entityId';

const failed = (id: EntityId | number) => ({
  ...mapAccessChangeTask({ id: String(id) }),
  executor: 'Api' as const, applicationStatus: 'Failed' as const, applicationRowVersion: 'v1',
  decisionCapability: { ...mapAccessChangeTask({ id: String(id) }).decisionCapability, canRetryDispatch: true },
});
const applied = (id: EntityId | number) => ({ ...failed(id), applicationStatus: 'Applied' as const, applicationRowVersion: 'v2' });
const list = (n: number) => Array.from({ length: n }, (_, i) => failed(i + 1));
const operations = () => ({
  validate: vi.fn(async (items: { id: EntityId }[]) => ({ count: items.length })),
  retry: vi.fn(async (id: EntityId): Promise<ReturnType<typeof mapAccessChangeTask>> => applied(id)),
  read: vi.fn(async (id: EntityId): Promise<ReturnType<typeof mapAccessChangeTask>> => applied(id)),
  active: () => true,
});

describe('Reintento local por ficha', () => {
  it('acepta 200 fichas con permiso y separa los resultados', async () => {
    const ops = operations();
    ops.retry.mockResolvedValueOnce({ ...failed(1), applicationRowVersion: 'v2' });
    const results = await retryLocalApplications(list(200), ops);
    expect(ops.validate).toHaveBeenCalledOnce();
    expect(ops.retry).toHaveBeenCalledTimes(200);
    expect(results[0].result).toBe('Fallida');
    expect(results.filter(x => x.result === 'Aplicada')).toHaveLength(199);
    expect(ops.read).not.toHaveBeenCalled();
  });

  it('rechaza toda selección mixta, repetida, incompleta o sin autoridad antes de escribir', async () => {
    const ops = operations();
    const denied = failed(2);
    denied.decisionCapability.canRetryDispatch = false;
    expect(evaluateModelTaskCapabilities(failed(1)).canBulkSelect.allowed).toBe(true);
    expect(evaluateModelTaskCapabilities(denied).canBulkSelect.allowed).toBe(false);
    for (const tasks of [[], list(201), [failed(1), failed(1)], [failed(1), denied], [failed(1), applied(2)],
      [failed(1), { ...failed(2), executor: 'Worker' as const }], [{ ...failed(1), applicationRowVersion: '' }]]) {
      await expect(retryLocalApplications(tasks, ops)).rejects.toThrow();
    }
    expect(ops.validate).not.toHaveBeenCalled();
    ops.validate.mockRejectedValueOnce(new Error('Cambió una versión'));
    await expect(retryLocalApplications(list(2), ops)).rejects.toThrow('Cambió una versión');
    expect(ops.retry).not.toHaveBeenCalled();
  });

  it('al salir tras seis confirmaciones deja las otras cuatro sin iniciar', async () => {
    const ops = operations();
    ops.active = () => ops.retry.mock.calls.length < 6;
    const outcomes = await retryLocalApplications(list(10), ops);
    expect(outcomes.slice(0, 6).every(x => x.result === 'Aplicada')).toBe(true);
    expect(outcomes.slice(6).every(x => x.result === 'No iniciada')).toBe(true);
    expect(ops.retry).toHaveBeenCalledTimes(6);
  });

  it('consulta la séptima si se corta la conexión y frena ante resultado incierto', async () => {
    const ops = operations();
    ops.retry.mockImplementation(async id => {
      if (String(id) === '7') throw new Error('Desconexión');
      return applied(id);
    });
    ops.read.mockResolvedValueOnce(failed(7));
    const outcomes = await retryLocalApplications(list(10), ops);
    expect(ops.read).toHaveBeenCalledWith('7');
    expect(ops.retry).toHaveBeenCalledTimes(7);
    expect(outcomes.slice(6).map(x => x.result)).toEqual(['Por confirmar', 'No iniciada', 'No iniciada', 'No iniciada']);
  });

  it('continúa si la consulta confirma la escritura y nunca la repite', async () => {
    const ops = operations();
    ops.retry.mockRejectedValueOnce(new Error('Desconexión'));
    const outcomes = await retryLocalApplications(list(2), ops);
    expect(ops.retry.mock.calls.map(([id]) => id)).toEqual(['1', '2']);
    expect(outcomes.map(x => x.result)).toEqual(['Aplicada', 'Aplicada']);
  });
});
