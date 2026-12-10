import { loadGovernedEntityStates } from '@/shared/governed-operations/loadGovernedEntityStates';
import { applyGovernedEntityStates } from '@/shared/governed-operations/governedEntityState';
import { api } from "../../../services/api";
import { getReportDownload, saveReportDownload } from '../../reports-catalog/api/reportsCatalogRepository';
import type { ReportRun, ReportRunListResponse } from "../domain/reportRunTypes";
import type { ColumnSort } from '../../../shared/ui/DataTable/SortableHeader';

export async function listReportRuns({
  page, pageSize, search, format, status, entityType,
  requestedFrom, requestedTo, completedFrom, completedTo, sort,
}: {
  page: number;
  pageSize: number;
  search: string;
  format: string;
  status: string;
  entityType: string;
  requestedFrom: string;
  requestedTo: string;
  completedFrom: string;
  completedTo: string;
  sort: ColumnSort | null;
}, signal?: AbortSignal) {
  const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  if (search.trim()) params.set('search', search.trim());
  if (format) params.set('format', format);
  if (status) params.set('status', status);
  if (entityType) params.set('entityType', entityType);
  if (requestedFrom) params.set('requestedFrom', requestedFrom);
  if (requestedTo) params.set('requestedTo', requestedTo);
  if (completedFrom) params.set('completedFrom', completedFrom);
  if (completedTo) params.set('completedTo', completedTo);
  if (sort) { params.set('sortBy', sort.field); params.set('sortDir', sort.direction); }
  const pageResult = await api.raw<ReportRunListResponse>(`/api/reports/runs?${params}`, { signal: signal });
  const states = await loadGovernedEntityStates('ReportRun', pageResult.items.map(run => run.id), signal);
  return { ...pageResult, items: applyGovernedEntityStates(pageResult.items, states) };
}
export async function loadReportRun(id: string, signal?: AbortSignal) {
  const run = await api.raw<ReportRun>(`/api/reports/runs/${id}`, { signal: signal });
  const states = await loadGovernedEntityStates('ReportRun', [id], signal);
  const result = applyGovernedEntityStates([run], states)[0];
  if (!result) throw new Error('El reporte fue eliminado.');
  return result;
}
export const downloadReportRun = getReportDownload;
export const saveReportRun = saveReportDownload;

export type ReportWorkbookPreview = {
  sheetNames: string[];
  sheetIndex: number;
  page: number;
  pageSize: number;
  total: number;
  columnCount: number;
  rows: string[][];
};

export const loadReportWorkbookPreview = (id: string, sheet: number, page: number, pageSize: number, signal?: AbortSignal) =>
  api.raw<ReportWorkbookPreview>(`/api/reports/runs/${id}/workbook-preview?sheet=${sheet}&page=${page}&pageSize=${pageSize}`, { signal: signal });
