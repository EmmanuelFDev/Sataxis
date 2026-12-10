/** Resume los contratos existentes de tarea, ejecución y operaciones sin mostrar JSON crudo. */
export function executionResultSummary(value: string, fallback = "Sin resultado informado todavía."): string {
  function read(input: unknown, depth: number): string[] {
    if (depth > 4 || input === null || input === undefined) return [];
    if (typeof input === "string") {
      try { return read(JSON.parse(input), depth + 1); }
      catch { return input.trim() ? [input] : []; }
    }
    if (Array.isArray(input)) return input.flatMap((entry) => read(entry, depth + 1));
    if (typeof input !== "object") return [];
    const row = input as Record<string, unknown>;
    const field = (name: string) => Object.entries(row).find(([key]) => key.toLowerCase() === name.toLowerCase())?.[1];
    const operations = field("operations");
    if (Array.isArray(operations) && operations.length) return operations.flatMap((entry) => read(entry, depth + 1));
    const nested = field("resultJson") || field("currentFailure");
    if (nested) {
      const messages = read(nested, depth + 1);
      if (messages.length) return messages;
    }
    const affected = field("affectedPersons");
    const reconciled = field("reconciledPersons");
    const isCount = (count: unknown): count is number => typeof count === "number" && Number.isSafeInteger(count) && count >= 0;
    if (isCount(affected) && isCount(reconciled)) {
      const failed = field("failed");
      const queued = field("queued");
      const applied = field("applied") ?? field("processed");
      const failures = isCount(failed) && failed <= reconciled ? ` Fallos de reconciliación: ${failed}.` : "";
      const initialScope = ` Alcance inicial: ${affected} Identidades.`;
      const separatedExecution = " La ejecución y verificación de accesos se informan por separado.";
      if (isCount(queued) && queued > 0 && (!isCount(applied) || applied === 0)) {
        const phase = field("dryRun") === true ? "Planificación simulada del modelo" : "Planificación del modelo";
        return [`${phase}: ${queued} reconciliaciones individuales programadas para un alcance vigente de ${reconciled} Identidades.${initialScope}${failures}${separatedExecution}`];
      }
      if (isCount(applied)) {
        const processed = Math.min(reconciled, applied + (isCount(failed) ? failed : 0));
        const phase = field("dryRun") === true ? "Simulación de reconciliación del modelo" : "Reconciliación del modelo";
        return [`${phase}: ${processed} de ${reconciled} Identidades procesadas.${initialScope}${failures}${separatedExecution}`];
      }
      const phase = field("dryRun") === true ? "Simulación del modelo" : "Modelo de acceso";
      return [`${phase}: alcance vigente resuelto en ${reconciled} Identidades.${initialScope}${failures}${separatedExecution}`];
    }
    const message = field("message") ?? field("summary") ?? field("resumen") ?? field("errorMessage") ?? field("error");
    return typeof message === "string" && message.trim() ? [message] : [];
  }
  return [...new Set(read(value, 0))].join(" | ") || fallback;
}
