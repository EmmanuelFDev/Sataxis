import type { ExecutionQueueItemLog } from "../../worker-operations/workerOperationsTypes";
import type { WorkerLogQueryParams } from "../../worker-operations/api/workerOperationsApi";
import type { WorkerLogPageCounters, WorkerLogRow } from "./workerLog.types";
import { translateLogLevel, translateQueueName } from "../../worker-operations/workerOperationsUtils";
import { isTechnicalScheduleExpression, technicalJsonForDisplay, technicalTextForDisplay } from "../../../utils/display";
import { normalizeSearchText } from "../../../shared/utils/textSearch";
import { z } from "zod";
import { parseWorkerLogDetailsV2, type WorkerLogDetailsV2 } from "./workerLogDetailsContract";

export type ParsedLogDiagnostic =
  | { kind: "none" }
  | { kind: "message"; message: string }
  | { kind: "structured"; message: string; payloadJson: string }
  | { kind: "legacy-incomplete"; message: string };

export type ParsedLogDetails = {
  summary: string;
  action: string;
  businessData: Array<[string, string]>;
  technicalData: Array<[string, string]>;
  diagnostic: ParsedLogDiagnostic;
};
export const levelOptions = [{ value: "", label: "Todos" }, { value: "Information", label: "Información" }, { value: "Warning", label: "Advertencias" }, { value: "Error", label: "Errores" }, { value: "Debug", label: "Diagnóstico técnico" }];
export function logKey(log: ExecutionQueueItemLog) { return `${log.timestamp}|${log.executionQueueItemId ?? ''}|${log.level}|${log.message}|${log.correlationId ?? ''}`; }
export function mergeLogs(incoming: ExecutionQueueItemLog[], current: ExecutionQueueItemLog[]) { const map = new Map<string, ExecutionQueueItemLog>(); for (const log of incoming) map.set(logKey(log), log); for (const log of current) { const key = logKey(log); if (!map.has(key)) map.set(key, log); } return Array.from(map.values()).sort((a, b) => b.timestamp.localeCompare(a.timestamp)); }
export function toWorkerLogRow(log: ExecutionQueueItemLog): WorkerLogRow { return { ...log, id: logKey(log) }; }
export function countWorkerLogLevels(logs: ExecutionQueueItemLog[]): WorkerLogPageCounters { const counters = { error: 0, warning: 0, information: 0 }; for (const log of logs) { const normalized = String(log.level || "").toLowerCase(); if (normalized.includes("error") || normalized.includes("critical")) counters.error++; else if (normalized.includes("warning")) counters.warning++; else counters.information++; } return counters; }
export function hasWorkerLogTechnicalDetails(log: ExecutionQueueItemLog) { const details = log.detailsJson?.trim(); return Boolean(log.correlationId || (details && details !== "{}" && details !== "null")); }
export function workerLogMatchesFilters(log: ExecutionQueueItemLog, filters: WorkerLogQueryParams) { if (!filters.level && log.level === "Debug") return false; if (filters.level && log.level !== filters.level) return false; if (filters.queueName && log.queueName !== filters.queueName) return false; if (filters.executionQueueItemId && log.executionQueueItemId !== filters.executionQueueItemId) return false; const timestamp = Date.parse(log.timestamp); if (filters.from && (!Number.isFinite(timestamp) || timestamp < Date.parse(filters.from))) return false; if (filters.to && (!Number.isFinite(timestamp) || timestamp > Date.parse(filters.to))) return false; const search = normalizeSearchText(filters.search); if (!search) return true; return [log.message, log.detailsJson, log.jobType, log.correlationId].some((value) => normalizeSearchText(value).includes(search)); }
function stringValue(value: unknown) { if (value === null || value === undefined) return ""; if (typeof value === "object") return technicalJsonForDisplay(value); return technicalTextForDisplay(value); }
const diagnosticMessageKeys = new Set(["message", "mensaje", "summary", "resumen", "reason", "motivo"]);
const jsonRecordSchema = z.record(z.unknown());
const legacyDetailsSchema = z.object({
  resumen: z.unknown().optional(), summary: z.unknown().optional(), motivo: z.unknown().optional(),
  accionRecomendada: z.unknown().optional(), userAction: z.unknown().optional(), action: z.unknown().optional(),
  datos: z.unknown().optional(), businessData: z.unknown().optional(),
  tecnico: z.unknown().optional(), technical: z.unknown().optional(),
  diagnostico: z.unknown().optional(), diagnostic: z.unknown().optional(),
});

function findDiagnosticMessage(value: unknown): string {
  if (typeof value === "string") {
    const clean = value.trim();
    if (!clean) return "";
    try {
      const parsed = JSON.parse(clean) as unknown;
      if (parsed !== clean) return findDiagnosticMessage(parsed);
    } catch {
      return technicalTextForDisplay(clean);
    }
    return technicalTextForDisplay(clean);
  }
  if (Array.isArray(value)) {
    for (const item of value) {
      const message = findDiagnosticMessage(item);
      if (message) return message;
    }
    return "";
  }

  const parsedRecord = jsonRecordSchema.safeParse(value);
  if (!parsedRecord.success) return "";
  const record = parsedRecord.data;
  for (const [key, item] of Object.entries(record)) {
    if (diagnosticMessageKeys.has(key.toLowerCase()) && typeof item === "string") {
      return technicalTextForDisplay(item);
    }
  }

  for (const key of ["error", "diagnostic", "diagnostico", "reconciliation", "result", "resultado", "resultjson", "technicaldetails"]) {
    const nested = Object.entries(record).find(([candidate]) => candidate.toLowerCase() === key)?.[1];
    const message = findDiagnosticMessage(nested);
    if (message) return message;
  }

  return "";
}

function isIncompleteSerializedJson(value: string) {
  const clean = value.trim();
  return clean.startsWith("{") || clean.startsWith("[") || clean.includes("\\u0022")
    || clean.includes("detalle truncado") || clean.includes("Exportar técnico");
}

function parseLegacyDiagnostic(value: unknown, depth = 0): ParsedLogDiagnostic {
  if (value === null || value === undefined || depth > 4) return { kind: "none" };
  if (typeof value !== "string") {
    const message = findDiagnosticMessage(value)
      || "El trabajo conserva un resultado técnico estructurado.";
    return { kind: "structured", message, payloadJson: technicalJsonForDisplay(value) };
  }

  const clean = value.trim();
  if (!clean) return { kind: "none" };
  try {
    const parsed = JSON.parse(clean) as unknown;
    if (typeof parsed === "string" && parsed !== clean) return parseLegacyDiagnostic(parsed, depth + 1);
    return parseLegacyDiagnostic(parsed, depth + 1);
  } catch {
    if (isIncompleteSerializedJson(clean)) {
      return {
        kind: "legacy-incomplete",
        message: "El detalle histórico está incompleto. Consulte el registro técnico original.",
      };
    }
    return { kind: "message", message: technicalTextForDisplay(clean) };
  }
}

export function truncateText(value: string, max: number) { return value.length <= max ? value : `${value.slice(0, max)}\n… detalle truncado …`; }
function entries(value: unknown): Array<[string, string]> {
  const parsed = jsonRecordSchema.safeParse(value);
  if (!parsed.success) return [];
  return Object.entries(parsed.data)
    .filter(([key, item]) => item !== null && item !== undefined && String(item).trim() !== ""
      && !key.toLowerCase().includes("cron")
      && !(key.toLowerCase().includes("schedule") && isTechnicalScheduleExpression(item))
      && !isTechnicalScheduleExpression(item))
    .slice(0, 12)
    .map(([key, item]) => [key, truncateText(stringValue(item), 320)]);
}

function structuredDiagnostic(details: WorkerLogDetailsV2): ParsedLogDiagnostic {
  const diagnostic = details.diagnostico;
  if (!diagnostic) return { kind: "none" };
  if (diagnostic.datos !== null && diagnostic.datos !== undefined) {
    return {
      kind: "structured",
      message: diagnostic.mensaje,
      payloadJson: technicalJsonForDisplay(diagnostic.datos),
    };
  }
  const message = diagnostic.mensaje || diagnostic.texto || "El trabajo conserva un diagnóstico técnico.";
  return { kind: "message", message };
}

function parseStructuredDetails(details: WorkerLogDetailsV2): ParsedLogDetails {
  return {
    summary: truncateText(details.resumen, 300),
    action: truncateText(details.accionRecomendada, 320),
    businessData: entries(details.datos).slice(0, 6),
    technicalData: entries(details.tecnico).slice(0, 8),
    diagnostic: structuredDiagnostic(details),
  };
}

const emptyParsedDetails: ParsedLogDetails = {
  summary: "", action: "", businessData: [], technicalData: [], diagnostic: { kind: "none" },
};

export function parseDetails(value: string): ParsedLogDetails {
  if (!value || value === "{}") return emptyParsedDetails;
  try {
    const raw = JSON.parse(value) as unknown;
    const structured = parseWorkerLogDetailsV2(raw);
    if (structured) return parseStructuredDetails(structured);

    const legacy = legacyDetailsSchema.safeParse(raw);
    if (!legacy.success) {
      return { ...emptyParsedDetails, summary: "El detalle histórico no tiene un formato reconocible." };
    }
    const parsed = legacy.data;
    return {
      summary: truncateText(stringValue(parsed.resumen ?? parsed.summary ?? parsed.motivo), 300),
      action: truncateText(stringValue(parsed.accionRecomendada ?? parsed.userAction ?? parsed.action), 320),
      businessData: entries(parsed.datos ?? parsed.businessData).slice(0, 6),
      technicalData: entries(parsed.tecnico ?? parsed.technical)
        .filter(([key]) => !["parametros", "parameters"].includes(key.toLowerCase())).slice(0, 8),
      diagnostic: parseLegacyDiagnostic(parsed.diagnostico ?? parsed.diagnostic),
    };
  } catch {
    return {
      ...emptyParsedDetails,
      summary: isIncompleteSerializedJson(value)
        ? "El detalle histórico está incompleto. Consulte el registro técnico original."
        : truncateText(value, 360),
    };
  }
}
export function humanizeKey(value: string) { return value.replace(/([a-z])([A-Z])/g, "$1 $2").replace(/[_-]+/g, " ").replace(/^./, (letter) => letter.toUpperCase()); }
export function functionalMessage(message: string) { return technicalTextForDisplay(({ "test-data.load": "Carga de datos de prueba solicitada", "test-data.activate": "Activación de datos de prueba solicitada", "test-data.deactivate": "Desactivación de datos de prueba solicitada", "test-data.remove": "Retiro de datos de prueba solicitado", "CertificationCampaign RetryFailedSources": "Reintento de fuentes fallidas de certificación", "Trabajo recuperado por watchdog de cola.": "El trabajo perdió su reserva y fue preparado para reintento" } as Record<string, string>)[message] ?? message); }
export function translateStatusForLog(status: string) { return ({ Queued: "En cola", Running: "Ejecutando", Retry: "Reintento", Paused: "Pausado", Completed: "Finalizado", Failed: "Error", Cancelled: "Cancelado", Scheduled: "Programado" } as Record<string, string>)[status] ?? status; }
function csvValue(value: unknown) { const text = String(value ?? "").replace(/"/g, '""'); return /[;\n"]/.test(text) ? `"${text}"` : text; }
export function toCsv(logs: ExecutionQueueItemLog[]) { const rows = logs.map((log) => [log.timestamp ?? "", translateLogLevel(log.level), log.executionQueueItemId ?? "", log.queueName ? translateQueueName(log.queueName) : "", functionalMessage(log.message ?? ""), technicalJsonForDisplay(log.detailsJson ?? "")]); return [["Fecha", "Nivel", "Trabajo", "Cola", "Mensaje", "Detalle técnico"], ...rows].map((row) => row.map(csvValue).join(";")).join("\n"); }
