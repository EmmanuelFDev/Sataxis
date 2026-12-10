import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef, useState } from 'react';
import { z } from 'zod';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { notifyError, notifySuccess } from '@/shared/hooks/useToastNotification';
import { saveReportRun } from '@/features/reports-history/api/reportsHistoryRepository';
import type { EntityId } from '@/shared/entityId';
import { CERTIFICATION_PDF_SECTION_OPTIONS, DEFAULT_CERTIFICATION_PDF_SECTIONS, certificationPdfExportRequestSchema,
  type CertificationPdfExportRequest, type CertificationPdfSections } from '../domain/certificationPdfExport.types';

export interface CertificationPdfExportResult {
  reportId: string; queueItemId: string;
  status: 'Pending' | 'Running' | 'Completed' | 'Failed' | 'Cancelled'; message: string;
}

const storedExportSchema = certificationPdfExportRequestSchema.extend({
  notifyOnCompletion: z.boolean().optional(),
});
type StoredExport = z.infer<typeof storedExportSchema>;

function readStoredExport(key: string): StoredExport | null {
  try {
    const stored = sessionStorage.getItem(key);
    if (!stored) return null;
    const parsed = storedExportSchema.safeParse(JSON.parse(stored));
    return parsed.success ? parsed.data : null;
  } catch { return null; }
}

function storeExport(key: string, request: StoredExport) {
  try { sessionStorage.setItem(key, JSON.stringify(request)); } catch { /* La consulta de la exportación sigue disponible. */ }
}

export function useCertificationPdfExport(runId: EntityId, userId: EntityId | undefined) {
  const storageKey = `certification-pdf:${userId ?? ''}:${runId}`;
  const [request, setRequest] = useState(() => readStoredExport(storageKey));
  const requestId = request?.requestId ?? '';
  const queryClient = useQueryClient();
  const path = `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/export`;
  const status = useQuery({
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.pdfExport(runId, requestId),
    queryFn: ({ signal }) => api.raw<CertificationPdfExportResult>(`${path}/${requestId}`, { signal }),
    enabled: Boolean(requestId && userId), retry: false,
    refetchInterval: query => query.state.status === 'error' || query.state.data && ['Completed', 'Failed', 'Cancelled'].includes(query.state.data.status) ? false : 2000,
  });
  const mutation = useMutation({
    mutationFn: (next: CertificationPdfExportRequest) => api.post<CertificationPdfExportResult>(path, next),
    onSuccess: async (result, next) => {
      queryClient.setQueryData(DOMAIN_QUERIES.certificationCampaignRuns.keys.pdfExport(runId, next.requestId), result);
      await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.reportRuns.keys.domain });
      if (result.status !== 'Completed') notifySuccess(result.message);
    },
    onError: (error: Error) => notifyError(error.message),
  });
  const announced = useRef('');
  useEffect(() => {
    if (!request || !status.data) return;
    const stored = readStoredExport(storageKey);
    if (stored && stored.requestId !== request.requestId) return;
    if (request.notifyOnCompletion === undefined
      && (status.data.status === 'Pending' || status.data.status === 'Running')) {
      const pending = { ...request, notifyOnCompletion: true };
      storeExport(storageKey, pending);
      setRequest(pending);
      return;
    }
    if (status.data.status !== 'Completed' || request.notifyOnCompletion !== true
      || stored?.notifyOnCompletion === false || announced.current === request.requestId) return;
    announced.current = request.requestId;
    storeExport(storageKey, { ...request, notifyOnCompletion: false });
    notifySuccess('El PDF de certificación está listo para descargar.');
    void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.reportRuns.keys.domain });
  }, [status.data, queryClient, request, storageKey]);
  const download = useMutation({
    mutationFn: async (reportId: string) => {
      await saveReportRun(reportId, `sataxis-certificacion-${runId}.pdf`);
    },
    onError: (error: Error) => notifyError(error.message),
  });
  const isPending = mutation.isPending || !status.isError && (status.data?.status === 'Pending' || status.data?.status === 'Running');
  function generate(sections: CertificationPdfSections) {
    if (isPending) return false;
    if (!CERTIFICATION_PDF_SECTION_OPTIONS.some(option => sections[option.key])) {
      notifyError('Seleccione al menos una sección para exportar.');
      return false;
    }
    // Una falla de transporte conserva la solicitud y su selección. Cambiar secciones crea otra solicitud.
    const terminated = status.data && ['Completed', 'Failed', 'Cancelled'].includes(status.data.status);
    const sameSections = request && CERTIFICATION_PDF_SECTION_OPTIONS.every(option => request.sections[option.key] === sections[option.key]);
    const next = { requestId: requestId && !terminated && sameSections ? requestId : crypto.randomUUID(), sections: { ...sections } };
    const pending = { ...next, notifyOnCompletion: true };
    setRequest(pending);
    storeExport(storageKey, pending);
    mutation.mutate(next);
    return true;
  }
  return { generate, download, result: status.data, isPending, requestedSections: request?.sections ?? DEFAULT_CERTIFICATION_PDF_SECTIONS,
    error: mutation.error ?? status.error };
}
