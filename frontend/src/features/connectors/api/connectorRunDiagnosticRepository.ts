import { z } from 'zod';
import { api } from '@/services/api';
import { externalOperationDiagnosticSchema } from '@/shared/diagnostics/externalOperationDiagnostic';

const responseSchema = z.object({ diagnostic: externalOperationDiagnosticSchema.nullable() });

export async function findConnectorRunDiagnostic(runId: string, signal?: AbortSignal) {
  signal?.throwIfAborted();
  const result = responseSchema.parse(await api.raw<unknown>(
    `/api/connectorruns/${encodeURIComponent(runId)}/diagnostic`, { signal }));
  signal?.throwIfAborted();
  if (result.diagnostic && result.diagnostic.context.runId !== runId)
    throw new Error('La respuesta contiene un diagnóstico de otra ejecución.');
  return result.diagnostic;
}
