import {
  visibleEntityOperations,
  entityOperationMetadataSchema,
  type GovernedEntityRecord,
} from '@/shared/governed-operations/governedEntityState';
import { useCertificationManualExecutionReason } from '@/features/certification-process/hooks/useCertificationManualExecutionReason';
import type { EntityId } from '@/shared/entityId';
import { projectCertificationSchedule } from '../../certification-process/domain/certificationScheduleRequest';
import { useEffect, useMemo, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../../services/api';
import { addDaysToSystemDate, systemLocalDateTimeToUtc, useSystemTimeZone, utcToSystemDateTimeInput } from '../../../services/systemTimeZone';
import { useDisplayTimeZone } from '../../../services/displayTimeZone';
import { DOMAIN_QUERIES } from '../../../shared/constants/queryKeys';
import { nextColumnSort, type ColumnSort } from '../../../shared/ui/DataTable/SortableHeader';
import type { AnyRecord } from '../../../utils/display';
import { arrayFromPayload, dedupeRows, text } from '../domain/campaignPresentation';
import type { CampaignExecutionPage, CampaignExecutionRange, CampaignResponse, ExecuteResponse, ExecutionQueueItem, RunDetail } from '../domain/campaignTypes';
import { governedOperationCollectionQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

const executionPageSize = 25;

type RecurrenceChange = {
  frequency: string;
  weekDay?: string;
  dayMode?: string;
  dayOfMonth?: number;
  weekOrdinal?: string;
  monthInterval: number;
  month?: number;
  startLocal: string;
  endLocalDate?: string;
  maxOccurrences?: number;
};

function defaultExecutionRange(systemLocalNow: string): CampaignExecutionRange {
  const to = systemLocalNow.slice(0, 10);
  return { from: addDaysToSystemDate(`${to}T00:00`, -29), to };
}

function executionQuery(range: CampaignExecutionRange, page: number, ianaId: string, sort: ColumnSort | null) {
  const startedFrom = systemLocalDateTimeToUtc(`${range.from}T00:00`, ianaId);
  const nextDate = addDaysToSystemDate(`${range.to}T00:00`, 1);
  const startedToExclusive = systemLocalDateTimeToUtc(`${nextDate}T00:00`, ianaId);
  const query = new URLSearchParams({
    startedFrom,
    startedToExclusive,
    page: String(page),
    pageSize: String(executionPageSize),
  });
  if (sort) { query.set('sortBy', sort.field); query.set('sortDir', sort.direction); }
  return query.toString();
}

async function loadOperationalCampaigns(): Promise<AnyRecord[]> {
  return arrayFromPayload(await api.raw<CampaignResponse>('/api/certificationcampaigns/operational'));
}

function governedOperationsOf(campaigns: AnyRecord[] | undefined): GovernedOperationSummary[] {
  return campaigns?.flatMap(campaign => visibleEntityOperations(entityOperationMetadataSchema.parse(campaign))) ?? [];
}

function campaignOperationRecord(campaign: AnyRecord): GovernedEntityRecord {
  return {
    id: text(campaign, 'id'),
    ...entityOperationMetadataSchema.parse(campaign),
  };
}

export function useCampaigns() {
  const { requestManualReason } = useCertificationManualExecutionReason();
  const systemTimeZone = useSystemTimeZone();
  const displayTimeZone = useDisplayTimeZone();
  const queryClient = useQueryClient();
  const campaignsQuery = useQuery({
    ...DOMAIN_QUERIES.certificationCampaigns.operational,
    queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.operational,
    queryFn: loadOperationalCampaigns,
    meta: governedOperationCollectionQueryMeta<AnyRecord[], GovernedEntityRecord>(
      'CertificationCampaign',
      data => data.map(campaignOperationRecord),
      (data, operationRecords) => {
        const operationsById = new Map(operationRecords.map(record => [String(record.id), record]));
        return data.map(campaign => {
          const operationRecord = operationsById.get(text(campaign, 'id'));
          if (!operationRecord) return campaign;
          return {
            ...campaign,
            governedOperations: operationRecord.governedOperations ?? [],
            pendingOperations: operationRecord.pendingOperations ?? [],
          };
        });
      },
    ),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      governedOperationsOf(currentQuery.state.data),
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      governedOperationsOf(currentQuery.state.data),
    ),
    refetchIntervalInBackground: false,
  });
  const loadSequence = useRef(0);
  const [executionSort, setExecutionSort] = useState<ColumnSort | null>(null);
  async function scheduleDraftRecurrence(campaign: AnyRecord) {
    const id = text(campaign, 'id');
    if (!id) return;
    setChangingId(id);
    setError('');
    setMessage('');
    try {
      const response = await api.raw<Record<string, unknown>>(`/api/certificationworkbench/campaigns/${id}/schedule`, {
        method: 'POST',
        body: JSON.stringify({
          recurrenceFrequency: String(campaign.recurrenceFrequency ?? campaign.RecurrenceFrequency ?? ''),
          recurrenceWeekDay: campaign.recurrenceWeekDay ?? campaign.RecurrenceWeekDay ?? undefined,
          recurrenceDayMode: campaign.recurrenceDayMode ?? campaign.RecurrenceDayMode ?? undefined,
          recurrenceDayOfMonth: campaign.recurrenceDayOfMonth ?? campaign.RecurrenceDayOfMonth ?? undefined,
          recurrenceWeekOrdinal: campaign.recurrenceWeekOrdinal ?? campaign.RecurrenceWeekOrdinal ?? undefined,
          recurrenceMonthInterval: Number(campaign.recurrenceMonthInterval ?? campaign.RecurrenceMonthInterval ?? 1),
          recurrenceMonth: campaign.recurrenceMonth ?? campaign.RecurrenceMonth ?? undefined,
          recurrenceStartLocal: String(campaign.recurrenceStartLocal ?? campaign.RecurrenceStartLocal ?? ''),
          recurrenceEndLocalDate: campaign.recurrenceEndLocalDate ?? campaign.RecurrenceEndLocalDate ?? undefined,
          recurrenceMaxOccurrences: campaign.recurrenceMaxOccurrences ?? campaign.RecurrenceMaxOccurrences ?? undefined,
          rowVersion: String(campaign.rowVersion ?? campaign.RowVersion ?? ''),
        }),
      });
      setMessage(String(response.message ?? 'La recurrencia fue activada.'));
      await loadAll();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'No se pudo activar la recurrencia.');
    } finally {
      setChangingId('');
    }
  }

  const campaigns = campaignsQuery.data ?? [];
  const [runs, setRuns] = useState<AnyRecord[]>([]);
  const [selectedRun, setSelectedRun] = useState<RunDetail | null>(null);
  const [loading, setLoading] = useState(false);
  const [runningId, setRunningId] = useState('');
  const [retryingId, setRetryingId] = useState('');
  const [verifyingId, setVerifyingId] = useState('');
  const [changingId, setChangingId] = useState('');
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [executionRange, setExecutionRange] = useState<CampaignExecutionRange>(() => systemTimeZone.data ? defaultExecutionRange(utcToSystemDateTimeInput(systemTimeZone.data.utcNow, displayTimeZone)) : { from: '', to: '' });
  const [executionPage, setExecutionPage] = useState<CampaignExecutionPage>({
    items: [], page: 1, pageSize: executionPageSize, totalCount: 0, totalPages: 0,
    startedFrom: '', startedToExclusive: '', verifiedCount: 0, runningCount: 0, currentDeviationCount: 0,
    campaignsWithoutCurrentResultCount: 0,
  });

  async function loadAll(targetPage = executionPage.page, targetRange = executionRange, targetSort = executionSort) {
    if (!systemTimeZone.data || !targetRange.from || !targetRange.to) return;
    const sequence = ++loadSequence.current;
    setLoading(true);
    setError('');
    try {
      const [campaignResponse, runResponse] = await Promise.all([
        queryClient.fetchQuery({
          ...DOMAIN_QUERIES.certificationCampaigns.operational,
          queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.operational,
          queryFn: loadOperationalCampaigns,
          staleTime: 0,
        }),
        queryClient.fetchQuery({
          ...DOMAIN_QUERIES.certificationCampaignRuns.table,
          queryKey: [...DOMAIN_QUERIES.certificationCampaignRuns.keys.table, targetRange, targetPage, displayTimeZone, targetSort],
          queryFn: ({ signal }) => api.raw<CampaignExecutionPage>(`/api/certificationcampaigns/executions?${executionQuery(targetRange, targetPage, displayTimeZone, targetSort)}`, { signal: signal }),
        }),
      ]);
      if (sequence !== loadSequence.current) return;
      void campaignResponse;
      setExecutionPage(runResponse);
      setRuns(dedupeRows(runResponse.items ?? []));
    } catch (err) {
      if (sequence === loadSequence.current) setError(err instanceof Error ? err.message : 'No se pudieron cargar campañas y ejecuciones.');
    } finally {
      if (sequence === loadSequence.current) setLoading(false);
    }
  }
  useEffect(() => {
    if (!systemTimeZone.data) return;
    const initialRange = executionRange.from && executionRange.to ? executionRange
      : defaultExecutionRange(utcToSystemDateTimeInput(systemTimeZone.data.utcNow, displayTimeZone));
    if (!executionRange.from || !executionRange.to) setExecutionRange(initialRange);
    void loadAll(1, initialRange);
  }, [systemTimeZone.data, displayTimeZone]);
  useEffect(() => () => { loadSequence.current++; }, []);

  async function changeExecutionSort(field: string) {
    const next = nextColumnSort(executionSort, field);
    setExecutionSort(next);
    await loadAll(1, executionRange, next);
  }

  async function applyExecutionRange(from: string, to: string) {
    if (!from || !to) { setError('Ingresá las dos fechas del rango de ejecuciones.'); return; }
    if (from > to) { setError('La fecha inicial no puede ser posterior a la fecha final.'); return; }
    const range = { from, to };
    setExecutionRange(range);
    await loadAll(1, range);
  }

  async function changeExecutionPage(page: number) {
    const targetPage = Math.min(Math.max(1, page), Math.max(1, executionPage.totalPages));
    await loadAll(targetPage, executionRange);
  }

  async function waitForQueue(executionQueueItemId: EntityId) { const deadline = Date.now() + 10 * 60 * 1000; while (Date.now() < deadline) { const item = await api.raw<ExecutionQueueItem>(`/api/executionqueue/${executionQueueItemId}`); const status = String(item.status ?? '').toLowerCase(); const progress = Number(item.progressPercent ?? 0); const progressMessage = String(item.progressMessage ?? '').trim(); setMessage(progressMessage || `Campaña en procesamiento por SATAxis Worker (${progress}%).`); if (status === 'completed') { setMessage('Campaña procesada correctamente. Los resultados y la evidencia ya están disponibles.'); return; } if (status === 'failed' || status === 'cancelled') throw new Error(String(item.errorMessage ?? `La ejecución finalizó con estado ${status}.`)); await new Promise(resolve => window.setTimeout(resolve, 2000)); } setMessage('La campaña continúa procesándose en el servicio Windows SATAxis Worker. Puede seguirla desde el monitor de colas.'); }
  async function executeCampaign(campaign: AnyRecord) { const id = text(campaign, 'id'); if (!id) return; const reason = await requestManualReason(text(campaign, 'name'), text(campaign, 'status') === 'Draft'); if (reason === null) return; setRunningId(id); setError(''); setMessage(''); try { const response = await api.raw<ExecuteResponse>(`/api/certificationcampaigns/${id}/execute`, { method: 'POST', body: JSON.stringify({ reason }) }); const executionQueueItemId = response.queueItem?.id; setMessage(response.message || 'La campaña fue enviada al servicio Windows SATAxis Worker.'); if (executionQueueItemId) await waitForQueue(executionQueueItemId); await loadAll(); } catch (err) { setMessage(''); setError(err instanceof Error ? err.message : 'No se pudo ejecutar la campaña.'); } finally { setRunningId(''); } }
  async function retryFailedSources(run: AnyRecord) { const id = text(run, 'id'); if (!id) return; setRetryingId(id); setError(''); setMessage('Reintento de fuentes fallidas enviado al Worker.'); try { const response = await api.raw<ExecuteResponse>(`/api/certificationcampaigns/runs/${id}/retryfailedsources`, { method: 'POST' }); const executionQueueItemId = response.queueItem?.id; setMessage(response.message || 'El reintento fue enviado al servicio Windows SATAxis Worker.'); if (executionQueueItemId) await waitForQueue(executionQueueItemId); await loadAll(); setSelectedRun(null); } catch (err) { setError(err instanceof Error ? err.message : 'No se pudieron reintentar las fuentes fallidas.'); } finally { setRetryingId(''); } }
  async function scheduleDraftCampaign(campaign: AnyRecord, startAt: string) { const id = text(campaign, 'id'); if (!id) return; setChangingId(id); setError(''); setMessage(''); try { const response = await api.raw<Record<string, unknown>>(`/api/certificationworkbench/campaigns/${id}/schedule`, { method: 'POST', body: JSON.stringify({ startAt, rowVersion: String(campaign.rowVersion ?? '') }) }); setMessage(String(response.message ?? 'La campaña fue programada.')); await loadAll(); } catch (err) { setError(err instanceof Error ? err.message : 'No se pudo programar la campaña.'); } finally { setChangingId(''); } }
  async function reprogramCampaign(campaign: AnyRecord, startAt: string, reason: string) { const id = text(campaign, 'id'); if (!id) return; setChangingId(id); setError(''); setMessage(''); try { const response = await api.raw<Record<string, unknown>>(`/api/certificationworkbench/campaigns/${id}/schedule`, { method: 'PUT', body: JSON.stringify({ ...projectCertificationSchedule({ startAt, rowVersion: String(campaign.rowVersion ?? campaign.RowVersion ?? '') }), reason }) }); setMessage(String(response.message ?? 'La campaña fue reprogramada.')); await loadAll(); } catch (err) { setError(err instanceof Error ? err.message : 'No se pudo reprogramar la campaña.'); } finally { setChangingId(''); } }
  async function reprogramRecurrence(campaign: AnyRecord, recurrence: RecurrenceChange, reason: string) { const id = text(campaign, 'id'); if (!id) return; setChangingId(id); setError(''); setMessage(''); try { const response = await api.raw<Record<string, unknown>>(`/api/certificationworkbench/campaigns/${id}/schedule`, { method: 'PUT', body: JSON.stringify({ ...projectCertificationSchedule({ recurrenceFrequency: recurrence.frequency, recurrenceWeekDay: recurrence.weekDay, recurrenceDayMode: recurrence.dayMode, recurrenceDayOfMonth: recurrence.dayOfMonth, recurrenceWeekOrdinal: recurrence.weekOrdinal, recurrenceMonthInterval: recurrence.monthInterval, recurrenceMonth: recurrence.month, recurrenceStartLocal: recurrence.startLocal, recurrenceEndLocalDate: recurrence.endLocalDate, recurrenceMaxOccurrences: recurrence.maxOccurrences, rowVersion: String(campaign.rowVersion ?? campaign.RowVersion ?? '') }), reason }) }); setMessage(String(response.message ?? 'La recurrencia fue reprogramada.')); await loadAll(); } catch (err) { setError(err instanceof Error ? err.message : 'No se pudo reprogramar la recurrencia.'); } finally { setChangingId(''); } }
  async function cancelScheduledCampaign(campaign: AnyRecord, reason: string) { const id = text(campaign, 'id'); if (!id) return; setChangingId(id); setError(''); setMessage(''); try { const response = await api.raw<Record<string, unknown>>(`/api/certificationworkbench/campaigns/${id}/cancel`, { method: 'POST', body: JSON.stringify({ reason, rowVersion: String(campaign.rowVersion ?? '') }) }); setMessage(String(response.message ?? 'La campaña fue cancelada.')); await loadAll(); } catch (err) { setError(err instanceof Error ? err.message : 'No se pudo cancelar la campaña.'); } finally { setChangingId(''); } }
  async function deleteCampaign(campaign: AnyRecord, operationReason: string) { const id = text(campaign, 'id'); if (!id) throw new Error('La campaña no tiene un identificador válido.'); setChangingId(id); setError(''); setMessage(''); try { const response = await api.raw<Record<string, unknown>>(`/api/certificationcampaigns/${id}`, { method: 'DELETE', body: JSON.stringify({ operationReason }) }); setMessage(String(response.message ?? 'La eliminación de la campaña fue procesada.')); await loadAll(); return response; } catch (err) { setError(err instanceof Error ? err.message : 'No se pudo eliminar la campaña.'); throw err; } finally { setChangingId(''); } }
  async function controlRecurrence(campaign: AnyRecord, action: 'pause' | 'resume' | 'cancel', reason: string) { const id = text(campaign, 'id'); if (!id) return; setChangingId(id); setError(''); setMessage(''); try { const response = await api.raw<Record<string, unknown>>(`/api/certificationworkbench/campaigns/${id}/recurrence/${action}`, { method: 'POST', body: JSON.stringify({ reason, rowVersion: String(campaign.rowVersion ?? campaign.RowVersion ?? '') }) }); setMessage(String(response.message ?? 'La recurrencia fue actualizada.')); await loadAll(); } catch (err) { setError(err instanceof Error ? err.message : 'No se pudo actualizar la recurrencia.'); } finally { setChangingId(''); } }
  async function openRun(run: AnyRecord) { const id = text(run, 'id'); if (!id) return; setError(''); try { const detail = await api.raw<RunDetail>(`/api/certificationcampaigns/runs/${id}`); setSelectedRun({ ...detail, items: detail.items?.length ? detail.items : detail.evaluations?.map(evaluation => ({ ...evaluation })) ?? [], accessDeviations: detail.accessDeviations ?? [] }); } catch (err) { setError(err instanceof Error ? err.message : 'No se pudo cargar el detalle de la ejecución.'); } }
  async function verifyRun(run: AnyRecord, comment: string) { const id = text(run, 'id'); if (!id) return; if (!comment.trim()) { setError('Ingresá un comentario para dejar constancia de la verificación de la Ejecución.'); return; } setVerifyingId(id); setError(''); setMessage(''); try { const response = await api.raw<Record<string, unknown>>(`/api/certificationworkbench/runs/${id}/verify`, { method: 'POST', body: JSON.stringify({ comment: comment.trim(), rowVersion: String(run.rowVersion ?? run.RowVersion ?? '') }) }); setMessage(String(response.message ?? 'La Ejecución fue verificada.')); await loadAll(); await openRun(run); } catch (err) { setError(err instanceof Error ? err.message : 'No se pudo verificar la Ejecución.'); } finally { setVerifyingId(''); } }

  const kpis = useMemo(() => ({
    configured: campaigns.length,
    executed: executionPage.totalCount,
    running: executionPage.runningCount,
    accessDeviations: executionPage.currentDeviationCount,
    campaignsWithoutCurrentResult: executionPage.campaignsWithoutCurrentResultCount,
  }), [campaigns, executionPage]);
  return { campaigns, runs, selectedRun, displayTimeZone, executionSort, changeExecutionSort, systemTimeZone: systemTimeZone.data, loading: loading || campaignsQuery.isLoading, runningId, retryingId, verifyingId, changingId, message, error: error || (campaignsQuery.error instanceof Error ? campaignsQuery.error.message : ''), kpis, executionRange, executionPage, loadAll, applyExecutionRange, changeExecutionPage, executeCampaign, retryFailedSources, verifyRun, scheduleDraftCampaign, scheduleDraftRecurrence, reprogramCampaign, reprogramRecurrence, cancelScheduledCampaign, deleteCampaign, controlRecurrence, openRun, closeRun: () => setSelectedRun(null) };
}
