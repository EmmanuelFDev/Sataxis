import { z } from 'zod';

export const externalOperationDiagnosticSchema = z.object({
  id: z.string(), occurredAt: z.string(), correlationId: z.string(),
  context: z.object({
    provider: z.string(), operation: z.string(), phase: z.string(),
    runId: z.string().nullable().optional(), rfcName: z.string().optional(), tableName: z.string().optional(),
  }),
  causes: z.array(z.object({ type: z.string(), message: z.string(), nativeCode: z.string() })),
  trace: z.string(),
});

export type ExternalOperationDiagnostic = z.infer<typeof externalOperationDiagnosticSchema>;

export function connectorExecutionSummary(status: string | undefined, summary?: string | null, errorCount = 0): string {
  if (['failed', 'error', 'fallida', 'fallido', 'falladas'].includes(status?.trim().toLowerCase() ?? '') || errorCount > 0)
    return 'La ejecución registró errores. Abrí la salida del Conector para consultar el diagnóstico.';
  return summary?.trim() || 'Sin resultado informado.';
}

export function externalOperationErrorSummary(diagnostic: ExternalOperationDiagnostic): { message: string; recommendation: string } {
  const codes = new Set(diagnostic.causes.map(cause => cause.nativeCode));
  switch (diagnostic.context.provider) {
    case 'SqlServer':
    case 'SQL Server':
      if (codes.has('18456')) return {
        message: 'SQL Server rechazó la autenticación.',
        recommendation: 'Revisá la credencial configurada y sus permisos antes de volver a ejecutar la operación.',
      };
      if (codes.has('4060')) return {
        message: 'No se pudo abrir la base de datos configurada en SQL Server.',
        recommendation: 'Revisá el nombre y la disponibilidad de la base y los permisos de la credencial configurada.',
      };
      if (codes.has('-2')) return {
        message: 'La operación en SQL Server superó el tiempo de espera.',
        recommendation: 'Revisá la disponibilidad del destino y el diagnóstico técnico antes de volver a ejecutar la operación.',
      };
      return {
        message: ['26', '40', '53', '64', '10060', '11001'].some(code => codes.has(code))
          ? 'No se pudo establecer la conexión con SQL Server.' : 'No se pudo completar la operación en SQL Server.',
        recommendation: 'Revisá la disponibilidad del servidor, la red y la configuración de la conexión. El detalle técnico conserva la causa informada por el proveedor.',
      };
    case 'ActiveDirectoryLdap':
    case 'LDAP':
      return { message: 'No se pudo completar la operación en Active Directory.',
        recommendation: 'Revisá la disponibilidad del directorio, la conexión y los permisos de la credencial configurada.' };
    case 'GenericOdbc':
    case 'ODBC':
      return { message: 'No se pudo completar la operación mediante ODBC.',
        recommendation: 'Revisá la conexión ODBC, la disponibilidad del destino y el diagnóstico técnico del controlador.' };
    case 'SapRoles':
    case 'SapHana':
      return { message: 'No se pudo completar la operación en SAP.',
        recommendation: 'Revisá la disponibilidad del destino, la conexión y la operación indicada en el detalle técnico.' };
    default:
      return { message: 'No se pudo completar la operación en la plataforma externa.',
        recommendation: 'Revisá la conexión y el diagnóstico técnico antes de volver a ejecutar la operación.' };
  }
}

const previewFailureSchema = z.object({
  success: z.literal(false), message: z.string(), recordsRead: z.number(),
  errorCount: z.number().int().nonnegative(),
  sampleRows: z.array(z.never()),
  details: z.object({ diagnostic: externalOperationDiagnosticSchema }),
});

export function parseConnectorPreviewFailure(value: unknown) {
  const parsed = previewFailureSchema.safeParse(value);
  return parsed.success ? parsed.data : null;
}

export function connectorPreviewErrorResponse(error: unknown) {
  const parsed = z.object({ payload: previewFailureSchema }).safeParse(error);
  return parsed.success ? parsed.data.payload : null;
}

export function parseExternalOperationDiagnostic(json: string): ExternalOperationDiagnostic | null {
  try {
    const parsed = externalOperationDiagnosticSchema.safeParse(JSON.parse(json));
    return parsed.success ? parsed.data : null;
  } catch { return null; }
}
