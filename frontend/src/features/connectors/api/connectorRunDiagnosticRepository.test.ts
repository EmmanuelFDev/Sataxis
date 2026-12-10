import { beforeEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { findConnectorRunDiagnostic } from './connectorRunDiagnosticRepository';

vi.mock('@/services/api', () => ({ api: { raw: vi.fn() } }));
const runId = '10000000-0000-4000-8000-000000000001';
const otherRun = '10000000-0000-4000-8000-000000000002';
const diagnostic = { id: 'causa', occurredAt: '2026-11-01T12:00:00Z', correlationId: 'sintética',
  context: { provider: 'SQL Server', operation: 'Leer', phase: 'Conexión', runId },
  causes: [{ type: 'SqlException', message: 'Causa sintética', nativeCode: '18456' }], trace: 'Traza sintética' };
beforeEach(() => vi.resetAllMocks());

it('recupera el diagnóstico por una sola petición y conserva su contenido', async () => {
  vi.mocked(api.raw).mockResolvedValueOnce({ diagnostic });
  const signal = new AbortController().signal;
  expect(await findConnectorRunDiagnostic(runId, signal)).toEqual(diagnostic);
  expect(api.raw).toHaveBeenCalledExactlyOnceWith(`/api/connectorruns/${runId}/diagnostic`, { signal });
});

it('conserva la ausencia confirmada por el servidor', async () => {
  vi.mocked(api.raw).mockResolvedValueOnce({ diagnostic: null });
  expect(await findConnectorRunDiagnostic(runId)).toBeNull();
});

it('no convierte una respuesta incompleta en ausencia', async () => {
  vi.mocked(api.raw).mockResolvedValueOnce({ diagnostic: { id: 'incompleto' } });
  await expect(findConnectorRunDiagnostic(runId)).rejects.toThrow();
});

it('rechaza un diagnóstico de otra ejecución', async () => {
  vi.mocked(api.raw).mockResolvedValueOnce({ diagnostic: { ...diagnostic, context: { ...diagnostic.context, runId: otherRun } } });
  await expect(findConnectorRunDiagnostic(runId)).rejects.toThrow('otra ejecución');
});

it('conserva los errores de consulta para permitir reintentar', async () => {
  vi.mocked(api.raw).mockRejectedValueOnce(new Error('Error de red'));
  await expect(findConnectorRunDiagnostic(runId)).rejects.toThrow('Error de red');
});

it('cancela antes de consultar y después de recibir la respuesta', async () => {
  const first = new AbortController(); first.abort();
  await expect(findConnectorRunDiagnostic(runId, first.signal)).rejects.toMatchObject({ name: 'AbortError' });
  expect(api.raw).not.toHaveBeenCalled();
  const second = new AbortController();
  vi.mocked(api.raw).mockResolvedValueOnce({ diagnostic });
  const reading = findConnectorRunDiagnostic(runId, second.signal); second.abort();
  await expect(reading).rejects.toMatchObject({ name: 'AbortError' });
  expect(api.raw).toHaveBeenCalledTimes(1);
});
