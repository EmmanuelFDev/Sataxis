import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import { SHOW_FORBIDDEN_REFERENCES } from '@/shared/constants/forbiddenPresentation';
import type { AnyRecord } from '../../../utils/display';
import { formatUtcInSystemTimeZone } from '../../../services/systemTimeZone';
import type { CampaignTimelineEventEntry, RunDetail } from './campaignTypes';

export function get(row: AnyRecord | undefined, ...keys: string[]) { if (!row) return undefined; for (const key of keys) { if (Object.prototype.hasOwnProperty.call(row, key)) return row[key]; const realKey = Object.keys(row).find(k => k.toLowerCase() === key.toLowerCase()); if (realKey) return row[realKey]; } return undefined; }
export function text(row: AnyRecord | undefined, ...keys: string[]) { const value = get(row, ...keys); return value == null ? '' : String(value); }
export function number(row: AnyRecord | undefined, ...keys: string[]) { for (const key of keys) { const parsed = Number(get(row, key)); if (Number.isFinite(parsed)) return parsed; } return 0; }
export function dateTime(value: string, ianaTimeZone: string) { if (!value || value === '-') return '-'; return formatUtcInSystemTimeZone(value, ianaTimeZone); }
export function arrayFromPayload(value: unknown): AnyRecord[] { if (Array.isArray(value)) return value as AnyRecord[]; const row = value as AnyRecord | null; return Array.isArray(row?.items) ? row.items as AnyRecord[] : Array.isArray(row?.data) ? row.data as AnyRecord[] : Array.isArray(row?.rows) ? row.rows as AnyRecord[] : []; }
export function runFrom(value: RunDetail | null | undefined): AnyRecord { const run = value?.run; return run && typeof run === 'object' ? run as AnyRecord : (value as AnyRecord) ?? {}; }
export function statusLabel(row: AnyRecord | undefined) { const campaignStatus = text(row, 'Status', 'status').toLowerCase(); if (/scheduled|program/.test(campaignStatus)) return 'Programada'; const raw = text(row, 'LastRunStatus', 'lastRunStatus', 'Status', 'status') || 'Ready'; const status = raw.toLowerCase(); if (/pendingverification/.test(status)) return 'Pendiente de verificación'; if (/verified/.test(status)) return 'Verificada'; if (/completedwithincidents/.test(status)) return 'Finalizada con incidencias'; if (/noevidence/.test(status)) return 'Finalizada sin evidencia'; if (/draft|notstarted|ready|lista/.test(status)) return 'Lista para ejecutar'; if (/completed|finaliz|closed|cerrad/.test(status)) return 'Completada'; if (/running|ejec/.test(status)) return 'En ejecución'; if (/pending|queued|cola/.test(status)) return 'En espera'; if (/scheduled|program/.test(status)) return 'Programada'; if (/paused|disabled|deshab/.test(status)) return 'Pausada'; if (/failed|error/.test(status)) return 'Con error'; return raw; }
export function scopeLabel(value: string) { const scope = value.replace(/[\s_-]/g, '').toLowerCase(); const labels: Record<string, string> = { organizationaltotechnical: 'Origen organizativo → alcance técnico', technicaltoorganizational: 'Origen técnico → alcance organizativo', organizationunit: 'Unidad organizativa', unidadorganizativa: 'Unidad organizativa', costcenter: 'Centro de costo', position: 'Posición laboral', functionalposition: 'Posición laboral', laborrole: 'Rol laboral', person: 'Identidad', account: 'Cuenta', technicalplatform: 'Plataforma Técnica', application: 'Aplicación', technicalrole: 'Rol técnico', role: 'Rol técnico', technicalpermission: 'Permiso técnico', permission: 'Permiso técnico', criticalpermissions: 'Permisos críticos', tribe: 'Tribe', tribu: 'Tribe', squad: 'Squad', chapter: 'Chapter', guild: 'Guild', agilerole: 'Rol Agile' }; return labels[scope] ?? (value || '-'); }
export function dedupeRows(rows: AnyRecord[]) { const map = new Map<string, AnyRecord>(); for (const row of rows) { const key = text(row, 'id') || [text(row, 'CampaignName', 'campaignName'), text(row, 'StartedAt', 'startedAt'), text(row, 'FinishedAt', 'finishedAt')].join('|'); if (!map.has(key)) map.set(key, row); } return Array.from(map.values()); }
export function countByResult(rows: AnyRecord[], result: string) { const target = result.toLowerCase(); return rows.filter(row => text(row, 'AccessComparisonResult', 'accessComparisonResult', 'result').toLowerCase() === target).length; }
export function runFindingCount(row: AnyRecord) { const explicit = get(row, 'DeviationCount', 'deviationCount'); if (explicit !== undefined && explicit !== null && explicit !== '') return number(row, 'DeviationCount', 'deviationCount'); return number(row, 'MissingCount', 'missingCount') + number(row, 'ExcessCount', 'excessCount') + number(row, 'ForbiddenCount', 'forbiddenCount') + number(row, 'OrphanCount', 'orphanCount'); }
export function campaignRunMetrics(run: AnyRecord, items: AnyRecord[], accessDeviations: AnyRecord[]) {
  const hasItemDetail = items.length > 0;
  const itemMetrics = {
    total: items.length,
    compliant: countByResult(items, 'compliant'),
    missing: countByResult(items, 'missing'),
    excess: countByResult(items, 'excess'),
    forbidden: countByResult(items, 'forbidden'),
    orphan: countByResult(items, 'orphan'),
    unmapped: countByResult(items, 'unmapped'),
    notEvaluable: countByResult(items, 'notevaluable')
  };
  const storedMetrics = {
    total: number(run, 'TotalItems', 'totalItems'),
    compliant: number(run, 'CompliantCount', 'compliantCount'),
    missing: number(run, 'MissingCount', 'missingCount'),
    excess: number(run, 'ExcessCount', 'excessCount'),
    forbidden: number(run, 'ForbiddenCount', 'forbiddenCount'),
    orphan: number(run, 'OrphanCount', 'orphanCount'),
    unmapped: 0,
    notEvaluable: number(run, 'NotEvaluableCount', 'notEvaluableCount')
  };
  const metrics = hasItemDetail ? itemMetrics : storedMetrics;
  const evaluated = hasItemDetail
    ? Math.max(0, metrics.total - metrics.notEvaluable)
    : number(run, 'EvaluatedCount', 'evaluatedCount');
  const findings = metrics.missing + metrics.excess + metrics.forbidden + metrics.orphan + metrics.unmapped;
  const inconsistencies: string[] = [];

  if (hasItemDetail) {
    const comparisons: Array<[string, string[], number]> = [
      ['Ítems', ['TotalItems', 'totalItems'], metrics.total],
      ['Evaluados', ['EvaluatedCount', 'evaluatedCount'], evaluated],
      ['Conformes', ['CompliantCount', 'compliantCount'], metrics.compliant],
      ['Faltantes', ['MissingCount', 'missingCount'], metrics.missing],
      ['Excesivos', ['ExcessCount', 'excessCount'], metrics.excess],
      [SHOW_FORBIDDEN_REFERENCES ? 'Prohibidos' : 'Desvíos de acceso', ['ForbiddenCount', 'forbiddenCount'], metrics.forbidden],
      [SHOW_ORPHAN_REFERENCES ? 'Huérfanos' : 'Desvíos adicionales', ['OrphanCount', 'orphanCount'], metrics.orphan],
      ['No evaluables', ['NotEvaluableCount', 'notEvaluableCount'], metrics.notEvaluable]
    ];
    for (const [label, keys, calculated] of comparisons) {
      const raw = get(run, ...keys);
      if (raw === undefined || raw === null || raw === '') continue;
      const stored = Number(raw);
      if (Number.isFinite(stored) && stored !== calculated)
        inconsistencies.push(`${label}: ejecución ${stored.toLocaleString('es-AR')}, detalle ${calculated.toLocaleString('es-AR')}.`);
    }
    const storedDeviationRaw = get(run, 'DeviationCount', 'deviationCount');
    if (storedDeviationRaw !== undefined && storedDeviationRaw !== null && storedDeviationRaw !== '') {
      const storedDeviationCount = Number(storedDeviationRaw);
      if (Number.isFinite(storedDeviationCount) && storedDeviationCount !== accessDeviations.length)
        inconsistencies.push(`Desvíos: ejecución ${storedDeviationCount.toLocaleString('es-AR')}, detalle ${accessDeviations.length.toLocaleString('es-AR')}.`);
    }
    if (accessDeviations.length !== findings)
      inconsistencies.push(`Desvíos: ${findings.toLocaleString('es-AR')} ítems con desvío y ${accessDeviations.length.toLocaleString('es-AR')} desvíos registrados.`);
  }

  return { ...metrics, evaluated, findings, inconsistencies };
}
export function severityRank(value: string) { const normalized = value.toLowerCase(); if (/critical|crític/.test(normalized)) return 4; if (/high|alto|alta/.test(normalized)) return 3; if (/medium|medio|media/.test(normalized)) return 2; if (/low|bajo|baja/.test(normalized)) return 1; return 0; }
export function severityDistribution(items: AnyRecord[], accessDeviations: AnyRecord[]) { const usesFindings = accessDeviations.length > 0; const findingResults = ['missing', 'excess', 'forbidden', 'orphan', 'unmapped']; const source = usesFindings ? accessDeviations : items.filter(row => findingResults.includes(text(row, 'AccessComparisonResult', 'accessComparisonResult').toLowerCase())); const counts = { critical: 0, high: 0, medium: 0, low: 0 }; for (const row of source) { const classification = usesFindings ? text(row, 'Severity', 'severity') : text(row, 'Criticality', 'criticality'); const rank = severityRank(classification); if (rank >= 4) counts.critical += 1; else if (rank === 3) counts.high += 1; else if (rank === 2) counts.medium += 1; else counts.low += 1; } return [{ label: 'Crítica', value: counts.critical, tone: 'critical' }, { label: 'Alta', value: counts.high, tone: 'danger' }, { label: 'Media', value: counts.medium, tone: 'warning' }, { label: 'Baja', value: counts.low, tone: 'success' }]; }
export function overallSeverity(accessDeviations: AnyRecord[], items: AnyRecord[]) { const usesFindings = accessDeviations.length > 0; const findingResults = ['missing', 'excess', 'forbidden', 'orphan', 'unmapped']; const source = usesFindings ? accessDeviations : items.filter(row => findingResults.includes(text(row, 'AccessComparisonResult', 'accessComparisonResult').toLowerCase())); return source.reduce((max, row) => Math.max(max, severityRank(usesFindings ? text(row, 'Severity', 'severity') : text(row, 'Criticality', 'criticality'))), 0); }
export function severityLabel(value: string | number) { const rank = typeof value === 'number' ? value : severityRank(value); return rank >= 4 ? 'Crítica' : rank === 3 ? 'Alta' : rank === 2 ? 'Media' : rank === 1 ? 'Baja' : 'Sin desvíos'; }
export function severityTone(value: string | number) { const rank = typeof value === 'number' ? value : severityRank(value); return rank >= 4 ? 'critical' : rank === 3 ? 'danger' : rank === 2 ? 'warning' : rank === 1 ? 'success' : 'neutral'; }
export function findingLabel(value: string) { const normalized = value.toLowerCase(); if (normalized.includes('missing')) return 'Acceso faltante'; if (normalized.includes('excess') || normalized.includes('unauthorized')) return 'Acceso excesivo'; if (normalized.includes('forbidden')) return SHOW_FORBIDDEN_REFERENCES ? 'Acceso prohibido' : 'Desvío de acceso'; if (normalized.includes('orphan')) return SHOW_ORPHAN_REFERENCES ? 'Cuenta huérfana' : 'Desvío de Cuenta'; if (normalized.includes('unmapped')) return 'Acceso sin mapear'; return value || 'Desvío de acceso'; }
export function durationLabel(start: string, end: string) { const from = new Date(start); const to = new Date(end); if (Number.isNaN(from.getTime()) || Number.isNaN(to.getTime())) return 'Duración no informada'; const seconds = Math.max(0, Math.round((to.getTime() - from.getTime()) / 1000)); if (seconds < 60) return `${seconds} s`; const minutes = Math.floor(seconds / 60); return `${minutes} min ${seconds % 60} s`; }
export function certificationEventStageLabel(stage: string): string {
  const labels: Record<string, string> = {
    EvaluationStarted: 'Evaluación iniciada',
    EvaluationCompleted: 'Evaluación completada',
    EvaluationCompletedWithIncidents: 'Evaluación completada con incidencias',
    EvaluationFailed: 'Evaluación fallida',
    ScopeResolved: 'Alcance resuelto',
    EvidenceCaptured: 'Evidencia capturada',
    PerformanceMeasured: 'Métricas de ejecución registradas',
    Queued: 'En cola',
    Completed: 'Completada',
    Failed: 'Fallida',
    Cancelled: 'Cancelada',
  };
  return Object.hasOwn(labels, stage) ? labels[stage] : 'Evento de certificación';
}
export function eventView(value: CampaignTimelineEventEntry, _index: number) {
  if (typeof value === 'string') return { id: '', stage: 'Evento de certificación', message: value, time: '' };
  return { id: value.id ?? '', stage: value.title || certificationEventStageLabel(value.stage || value.step || ''),
    message: value.message || value.summary || '-', time: value.occurredAt || value.timestamp || value.createdAt || '' };
}
