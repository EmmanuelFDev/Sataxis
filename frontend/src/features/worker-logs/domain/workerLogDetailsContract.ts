import { z } from 'zod';

const workerLogBusinessDataV2Schema = z.object({
  resultado: z.string(),
  estado: z.string(),
  progreso: z.string(),
  intento: z.string(),
});

const workerLogTechnicalDataV2Schema = z.object({
  codigo: z.string(),
  reintentable: z.boolean().nullable(),
  correlacion: z.string(),
  worker: z.string(),
  cola: z.string(),
  tipo: z.string(),
  inicio: z.string().nullable(),
  fin: z.string().nullable(),
});

const workerLogDiagnosticV2Schema = z.object({
  tipo: z.string(),
  mensaje: z.string(),
  texto: z.string().nullable(),
  datos: z.unknown().nullable(),
});

const workerLogDetailsV2Schema = z.object({
  schemaVersion: z.literal(2),
  resumen: z.string(),
  datos: workerLogBusinessDataV2Schema,
  tecnico: workerLogTechnicalDataV2Schema,
  accionRecomendada: z.string(),
  diagnostico: workerLogDiagnosticV2Schema.nullable(),
});

export type WorkerLogDetailsV2 = z.infer<typeof workerLogDetailsV2Schema>;

export function parseWorkerLogDetailsV2(value: unknown): WorkerLogDetailsV2 | null {
  const parsed = workerLogDetailsV2Schema.safeParse(value);
  return parsed.success ? parsed.data : null;
}
