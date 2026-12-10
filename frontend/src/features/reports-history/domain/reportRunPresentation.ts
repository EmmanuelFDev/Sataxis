import type { ReportRun, ReportFormat } from "./reportRunTypes";
import { formatUtcInSystemTimeZone } from "../../../services/systemTimeZone";

export function parseFilters(row: ReportRun): Record<string, unknown> {
  try {
    const filters: unknown = row.filtersJson ? JSON.parse(row.filtersJson) : {};
    if (!filters || typeof filters !== 'object' || Array.isArray(filters)) return {};
    return filters as Record<string, unknown>;
  } catch { return {}; }
}

export function parseStringFilters(row: ReportRun): Record<string, string> {
  return Object.fromEntries(
    Object.entries(parseFilters(row))
      .filter((entry): entry is [string, string] => typeof entry[1] === 'string'),
  );
}

export function isFailedReportRun(row: ReportRun) {
  const status = String(row.status).toLowerCase();
  return status === "failed" || status === "cancelled" || Boolean(row.error?.trim());
}
export function hasDownloadableEvidence(row: ReportRun) {
  return String(row.status).toLowerCase() === 'completed';
}
export function parseReportRunError(value?: string | null) {
  const raw = String(value ?? "").trim();
  const match = raw.match(/^\[([^\]]+)\]\s*(.*)$/s);
  const parts = (match?.[2] || raw || "La ejecución terminó sin un mensaje funcional.").split(/\s+Acción recomendada:\s*/i);
  return { code: match?.[1] || "RPT_GENERATION_FAILED", summary: parts[0]?.trim() || "No se pudo completar la generación del reporte.", action: parts.slice(1).join(" Acción recomendada: ").trim() || "Revise los filtros, los permisos y la disponibilidad de los datos; luego vuelva a ejecutar." };
}
export function reportRunMeta(row: ReportRun) {
  const filters = parseFilters(row);
  const firstString = (...keys: string[]) => keys.map(key => filters[key]).find((value): value is string => typeof value === 'string' && value.length > 0) || '';
  const campaign = firstString('campaignName', 'campaign', 'customReportName');
  const run = firstString('runId', 'certificationCampaignRunId');
  return { context: campaign || friendlyReportCode(row.reportCode), scope: run ? `Ejecución ${String(run).slice(0, 8)}` : '' };
}
export function periodLabel(row: ReportRun, ianaId: string) {
  if (!row.dateFrom && !row.dateTo) return "-";
  const from = row.dateFrom ? formatUtcInSystemTimeZone(row.dateFrom, ianaId) : "sin inicio";
  const to = row.dateTo ? formatUtcInSystemTimeZone(row.dateTo, ianaId) : "sin fin";
  return `${from} a ${to}`;
}
export function statusTone(status: string) { const value = String(status ?? "").toLowerCase(); return value === "failed" || value === "cancelled" ? "no" : value === "running" || value === "pending" || value === "scheduled" ? "neutral" : "yes"; }
export function translateStatus(status: string) { return ({ Completed: "Completado", Pending: "Pendiente", Running: "En ejecución", Failed: "Fallido", Cancelled: "Cancelado" } as Record<string, string>)[status] ?? status; }
export function friendlyReportCode(code: string) { return ({ APPROVAL_HISTORY: "Solicitudes de aprobación", AUD_LOGIN: "Ingresos a la aplicación", AUD_ACTIVITY: "Auditoría de actividad", LOAD_EVENTS: "Cargas de información", CERT_RUN_DETAIL: "Detalle completo de certificación", CERT_CAMPAIGN_RESULTS: "Informe ejecutivo de certificación", CERT_DEVIATIONS: "Desvíos detectados", ORG_PERSONNEL_BY_POSITION: "Personal por rol laboral", ORG_STRUCTURE: "Organización completa", ACCESS_BY_PERSON: "Accesos por identidad", ACCESS_BY_TECHNICAL_PLATFORM: "Accesos por Plataforma Técnica", EXPECTED_MODEL: "Modelo esperado", SOD_CONFLICTS: "Conflictos SoD", CUSTOM_REPORT: "Reporte personalizado" } as Record<string, string>)[code] ?? code; }
export function formatLabel(format: string, contentType?: string) { if (contentType === "application/pdf") return "PDF"; const value = format.toUpperCase(); return value === "EXCEL" || value === "XLS" || value === "XLSX" ? "Excel" : value === "PDF" ? "PDF imprimible" : value; }
export function extensionFor(format: ReportFormat, contentType?: string) {
  if (contentType === 'application/pdf') return 'pdf';
  switch (format.toUpperCase()) {
    case 'PDF':
    case 'HTML': return 'html';
    case 'JSON': return 'json';
    case 'TXT': return 'txt';
    case 'XLS': return 'xls';
    case 'EXCEL':
    case 'XLSX': return contentType?.includes('spreadsheetml') ? 'xlsx' : 'xls';
    default: return 'csv';
  }
}
export function safeFileName(value: string) { return value.toLowerCase().normalize("NFD").replace(/[\u0300-\u036f]/g, "").replace(/[^a-z0-9]+/g, "-").replace(/(^-|-$)/g, "") || "reporte"; }
export function escapeHtml(value: string) { return value.replace(/[&<>"']/g, (character) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;", "'": "&#39;" }[character] ?? character)); }
export function buildFailureDocument(row: ReportRun) { const error = parseReportRunError(row.error); return `<!doctype html><html lang="es"><head><meta charset="utf-8"><style>body{font-family:Inter,Segoe UI,Arial,sans-serif;padding:28px;color:#172033;background:#f8fafc}.box{max-width:900px;margin:auto;background:#fff;border:1px solid #fecaca;border-radius:18px;padding:22px}.code{display:inline-block;padding:5px 10px;border-radius:999px;background:#991b1b;color:#fff;font-weight:700}h2{margin:14px 0 8px}.action{margin-top:16px;border-left:4px solid #2563eb;background:#eff6ff;padding:12px 14px;border-radius:10px}</style></head><body><section class="box"><span class="code">${escapeHtml(error.code)}</span><h2>No se pudo completar el reporte</h2><p>${escapeHtml(error.summary)}</p><div class="action"><strong>Acción recomendada</strong><p>${escapeHtml(error.action)}</p></div></section></body></html>`; }
