import { Button } from '@/components/ui/button';
import { Loader } from '@/components/ui/Loaders/Loader';
import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { DetailHeader } from '@/shared/ui/DetailHeader/DetailHeader';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { KpiStrip } from '@/shared/ui/KpiStrip';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { MinimalAccordionSection } from '@/shared/ui/MinimalAccordion/MinimalAccordion';
import { Tab } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import { X } from 'lucide-react';
import { useMemo, useState } from 'react';
import { AnyRecord, isTechnicalScheduleExpression, t, technicalJsonForDisplay, technicalTextForDisplay } from '../../../utils/display';
import { ModelActionReasonModal } from '@/shared/governed-operations/ModelActionReasonModal';
import type { Connector, ConnectorRun, ConnectorRunWarning } from '../connectorTypes';
import { useConnectorRunDiagnostic } from '../hooks/useConnectorRunDiagnostic';
import { useConnectorRunWarnings } from '../hooks/useConnectorRunWarnings';
import { ExternalOperationDiagnosticSummary } from '@/shared/diagnostics/ExternalOperationDiagnosticDetails';
import { connectorExecutionSummary, parseConnectorPreviewFailure, type ExternalOperationDiagnostic } from '@/shared/diagnostics/externalOperationDiagnostic';
import { ConnectorOutputTable } from './ConnectorOutputTable';

function connectorName(connector: AnyRecord) {
  return String(connector.name ?? connector.Name ?? connector.code ?? connector.Code ?? 'Conector');
}

interface ConnectorOutputDrawerProps {
  title: string;
  data: unknown;
  onClose: () => void;
  variant?: 'output' | 'run';
  diagnostic?: ExternalOperationDiagnostic;
  diagnosticNotice?: string;
  warnings?: ConnectorRunWarning[];
  warningCount?: number;
  warningsLoading?: boolean;
  warningsError?: boolean;
}

export function ConnectorOutputDrawer({
  title,
  data,
  onClose,
  variant = 'output',
  diagnostic,
  diagnosticNotice,
  warnings = [],
  warningCount = 0,
  warningsLoading = false,
  warningsError = false,
}: ConnectorOutputDrawerProps) {
  const [activeTab, setActiveTab] = useState('summary');
  const rows = useMemo(() => extractOutputRows(data), [data]);
  const columns = useMemo(() => outputColumns(rows), [rows]);
  const metrics = extractOutputMetrics(data);
  const isRunDetail = variant === 'run';
  return (
    <Drawer open onOpenChange={open => { if (!open) onClose(); }} swipeDirection="right">
      <DrawerContent
        style={{ width: '74rem', maxWidth: 'calc(100vw - 1rem)' }}
        minWidth={560}
        storageKey="sataxis.connector-output-drawer-width"
        className="border border-soft rounded-2xl m-2 bg-white shadow-2xl p-0 flex flex-col overflow-hidden outline-none"
      >
        <div className="flex min-h-0 flex-1 flex-col bg-background">
          <DetailHeader>
            <DetailHeader.Top>
              <DetailHeader.Identity>
                <DetailHeader.Avatar gradient="from-blue-600 via-indigo-600 to-violet-600" />
                <DetailHeader.Headings>
                  <DetailHeader.Title className="whitespace-normal">{title}</DetailHeader.Title>
                  <DetailHeader.Subtitle>
                    {isRunDetail
                      ? 'Resultado operativo, volumen procesado y tiempos de la validación.'
                      : 'Lectura de la plataforma, resumen de validación y detalle técnico.'}
                  </DetailHeader.Subtitle>
                </DetailHeader.Headings>
              </DetailHeader.Identity>
              <DetailHeader.Actions>
                <Button type="button" variant="ghost" size="icon" aria-label="Cerrar salida" onClick={onClose}>
                  <X className="size-4" />
                </Button>
              </DetailHeader.Actions>
            </DetailHeader.Top>
            <DetailHeader.Kpis>
              <KpiStrip gap="gap-2.5 sm:gap-3" items={metrics.map(metric => ({
                id: metric.label,
                label: metric.label,
                value: metric.value,
              }))} />
            </DetailHeader.Kpis>
          </DetailHeader>

          <div className="flex min-h-0 flex-1 flex-col overflow-hidden">
            <DrawerTabs
              value={activeTab}
              onValueChange={setActiveTab}
              contentClassName="flex-1 min-h-0 flex flex-col overflow-hidden"
            >
              <Tab name="summary" label="Resumen" contentLayout="edge-to-edge">
                <section className="flex min-h-0 flex-1 flex-col">
                  {isRunDetail ? (
                    <div className="min-h-0 flex-1 space-y-5 overflow-y-auto p-4 sataxis-custom-scrollbar">
                      <ConnectorRunSummary run={asRecord(data)} diagnostic={diagnostic} />
                      {diagnosticNotice && <p className="text-sm text-secondary-color">{diagnosticNotice}</p>}
                      {(warningCount > 0 || warnings.length > 0) && (
                        <ConnectorRunWarnings
                          warnings={warnings}
                          expectedCount={warningCount}
                          loading={warningsLoading}
                          failed={warningsError}
                        />
                      )}
                    </div>
                  ) : diagnostic ? (
                    <div className="min-h-0 flex-1 overflow-y-auto p-4 sataxis-custom-scrollbar">
                      <ExternalOperationDiagnosticSummary diagnostic={diagnostic} />
                    </div>
                  ) : diagnosticNotice ? (
                    <p className="p-4 text-sm text-secondary-color">{diagnosticNotice}</p>
                  ) : rows.length > 0 ? (
                    <ConnectorOutputTable rows={rows} columns={columns} />
                  ) : (
                    <div className="p-4">
                      <div className="rounded-xl border border-soft px-4 py-10 text-center">
                        <strong className="block text-primary-color">Sin registros de muestra</strong>
                        <span className="text-secondary-color">La validación no devolvió filas para mostrar.</span>
                      </div>
                    </div>
                  )}
                </section>
              </Tab>
              <Tab name="technical" label="Detalle técnico">
                <div className="min-h-0 flex-1 overflow-y-auto sataxis-custom-scrollbar">
                  <pre className="connectorOutputBlock max-h-none whitespace-pre-wrap break-words rounded-xl border border-soft bg-background-muted/20 p-4">{formatOutput(diagnostic ? { result: data, diagnostic } : data)}</pre>
                </div>
              </Tab>
            </DrawerTabs>
          </div>

          <div className="flex shrink-0 justify-end border-t border-soft px-5 py-3 bg-background-muted/10">
            <Button type="button" variant="ghost" size="sm" onClick={onClose}>Cerrar</Button>
          </div>
        </div>
      </DrawerContent>
    </Drawer>
  );
}

interface ConnectorDialogsProps {
  pendingDelete: Connector | null;
  testOutput: { title: string; data: unknown } | null;
  runDetail: ConnectorRun | null;
  onCancelDelete: () => void;
  onConfirmDelete: (reason: string | null) => Promise<boolean>;
  onCloseTestOutput: () => void;
  onCloseRunDetail: () => void;
}

export function ConnectorDialogs(props: ConnectorDialogsProps) {
  return (
    <>
      {props.pendingDelete && (
        <ModelActionReasonModal item={{
          id: props.pendingDelete.id,
          name: connectorName(props.pendingDelete),
          status: String(props.pendingDelete.status ?? 'Inactive')
        }} entityType="Connector" entityLabel="conector"
          action="Delete" onClose={props.onCancelDelete} onSave={(_, reason) => props.onConfirmDelete(reason)} />
      )}
      {props.testOutput && (
        <ConnectorOutputDrawer
          title={props.testOutput.title}
          data={props.testOutput.data}
          diagnostic={parseConnectorPreviewFailure(props.testOutput.data)?.details.diagnostic}
          onClose={props.onCloseTestOutput}
        />
      )}
      {props.runDetail?.id && (
        <ConnectorRunOutputDrawer
          runId={props.runDetail.id}
          status={props.runDetail.status}
          warningCount={props.runDetail.warningCount}
          title={`Salida de validación · ${props.runDetail.runNumber ?? props.runDetail.id ?? ''}`}
          data={props.runDetail}
          onClose={props.onCloseRunDetail}
        />
      )}
    </>
  );
}

function formatOutput(data: unknown) { return technicalJsonForDisplay(data); }
function asRecord(value: unknown): Record<string, unknown> { return value && typeof value === 'object' && !Array.isArray(value) ? value as Record<string, unknown> : {}; }
function extractOutputRows(data: unknown): Record<string, unknown>[] {
  const record = asRecord(data);
  const candidates = [record.sampleRows, record.records, record.rows, record.items, record.sample, record.preview, record.data, record.result];
  for (const candidate of candidates) {
    if (Array.isArray(candidate)) return candidate.filter(item => item && typeof item === 'object').map(item => sanitizeOutputRecord(item as Record<string, unknown>));
    const nested = asRecord(candidate);
    const nestedCandidates = [nested.records, nested.rows, nested.items, nested.sample, nested.preview];
    const nestedArray = nestedCandidates.find(Array.isArray);
    if (Array.isArray(nestedArray)) return nestedArray.filter(item => item && typeof item === 'object').map(item => sanitizeOutputRecord(item as Record<string, unknown>));
  }
  const flat = Object.entries(record).filter(([, value]) => ['string', 'number', 'boolean'].includes(typeof value));
  return flat.length ? [sanitizeOutputRecord(Object.fromEntries(flat))] : [];
}
function sanitizeOutputRecord(record: Record<string, unknown>) {
  return Object.fromEntries(Object.entries(record)
    .filter(([key, value]) => !key.toLowerCase().includes('cron') && !(key.toLowerCase().includes('schedule') && isTechnicalScheduleExpression(value)))
    .map(([key, value]) => [key, typeof value === 'string' ? technicalTextForDisplay(value) : value]));
}
function outputColumns(rows: Record<string, unknown>[]) {
  const columns: string[] = [];
  for (const row of rows) {
    for (const key of Object.keys(row)) if (!columns.includes(key)) columns.push(key);
  }
  return columns.length ? columns : ['Resultado'];
}
function extractOutputMetrics(data: unknown) {
  const record = asRecord(data);
  const status = record.status ?? record.Status ?? record.success ?? record.Success;
  const statusLabel = typeof status === 'boolean' ? (status ? 'Correcto' : 'Fallido') : t(status);
  const base = [
    { label: 'Estado', value: statusLabel },
    { label: 'Leídos', value: String(record.recordsRead ?? record.RecordsRead ?? record.count ?? record.total ?? extractOutputRows(data).length) },
    { label: 'Normalizados', value: String(record.recordsNormalized ?? record.RecordsNormalized ?? record.normalized ?? '-') },
    { label: 'Errores', value: String(record.errorCount ?? record.ErrorCount ?? record.errorsCount ?? 0) },
  ];
  if (typeof record.accessCount === 'number') {
    return [
      base[0],
      { label: 'Usuarios', value: String(record.userCount ?? 'No disponible') },
      { label: 'Accesos', value: String(record.accessCount) },
      base[3],
    ];
  }
  if (record.groupCount !== undefined || record.userCount !== undefined) {
    return [
      base[0],
      { label: 'Grupos', value: String(record.groupCount ?? '-') },
      { label: 'Usuarios', value: String(record.userCount ?? '-') },
      base[3],
    ];
  }
  return base;
}

function ConnectorRunSummary({ run, diagnostic }: { run: Record<string, unknown>; diagnostic?: ExternalOperationDiagnostic }) {
  const runNumber = displayValue(run.runNumber ?? run.RunNumber ?? run.id ?? run.Id);
  const status = t(displayValue(run.status ?? run.Status));
  const summary = connectorExecutionSummary(status, technicalTextForDisplay(displayValue(run.summary ?? run.Summary)));
  const startedAt = displayDateValue(run.startedAt ?? run.StartedAt);
  const finishedAt = displayDateValue(run.finishedAt ?? run.FinishedAt);

  return (
    <div className="space-y-5">
      <MinimalAccordionSection title="Resultado" defaultOpen className="py-0">
        <div className="border-y border-soft py-3">
          {diagnostic ? <ExternalOperationDiagnosticSummary diagnostic={diagnostic} /> : <p className="whitespace-pre-wrap break-words text-sm font-normal leading-relaxed text-primary-color">
            {summary}
          </p>}
        </div>
      </MinimalAccordionSection>

      <LabelAccordion title="Ejecución" defaultOpen>
        <LinearPropertyRow label="Validación">{runNumber || '—'}</LinearPropertyRow>
        <LinearPropertyRow label="Estado">{status || '—'}</LinearPropertyRow>
        <LinearPropertyRow label="Inicio">
          <DateCell value={startedAt} fallback="-" />
        </LinearPropertyRow>
        <LinearPropertyRow label="Fin">
          <DateCell value={finishedAt} fallback={finishedAt ? '—' : 'En ejecución'} />
        </LinearPropertyRow>
        <LinearPropertyRow label="Duración">{formatDuration(startedAt, finishedAt)}</LinearPropertyRow>
      </LabelAccordion>
    </div>
  );
}

function displayValue(value: unknown): string {
  return value === null || value === undefined ? '' : String(value);
}

function displayDateValue(value: unknown): string | null {
  const text = displayValue(value).trim();
  return text || null;
}

function formatDuration(startedAt: string | null, finishedAt: string | null): string {
  if (!startedAt) return '—';
  if (!finishedAt) return 'En ejecución';
  const start = new Date(startedAt).getTime();
  const finish = new Date(finishedAt).getTime();
  if (!Number.isFinite(start) || !Number.isFinite(finish) || finish < start) return '—';
  const totalSeconds = Math.floor((finish - start) / 1000);
  const hours = Math.floor(totalSeconds / 3600);
  const minutes = Math.floor((totalSeconds % 3600) / 60);
  const seconds = totalSeconds % 60;
  if (hours > 0) return `${hours} h ${minutes} min ${seconds} s`;
  if (minutes > 0) return `${minutes} min ${seconds} s`;
  return `${seconds} s`;
}

export function ConnectorRunOutputDrawer({ runId, title, data, status, warningCount = 0, onClose }: {
  runId: string; title: string; data: unknown; status?: string; warningCount?: number; onClose: () => void;
}) {
  const needsDiagnostic = status?.toLowerCase() === 'failed';
  const diagnostic = useConnectorRunDiagnostic(runId, needsDiagnostic);
  const warnings = useConnectorRunWarnings(runId, warningCount > 0);
  return <ConnectorOutputDrawer title={title} data={data} onClose={onClose} variant="run"
    diagnostic={diagnostic.data ?? undefined}
    warnings={warnings.data ?? []}
    warningCount={warningCount}
    warningsLoading={warnings.isFetching}
    warningsError={warnings.isError}
    diagnosticNotice={!needsDiagnostic ? undefined
      : diagnostic.isError ? 'No se pudo consultar el diagnóstico de esta ejecución.'
        : diagnostic.isFetching ? 'Consultando diagnóstico…'
          : !diagnostic.data ? 'Esta ejecución no conserva un diagnóstico detallado. Repita la prueba después de actualizar SATAxis.' : undefined} />;
}

export function ConnectorRunWarnings({ warnings, expectedCount, loading, failed }: {
  warnings: ConnectorRunWarning[];
  expectedCount: number;
  loading: boolean;
  failed: boolean;
}) {
  const displayCount = Math.max(expectedCount, warnings.length);
  return (
    <section aria-label="Advertencias de la ejecución" className="overflow-hidden rounded-xl border border-soft">
      <header className="border-b border-soft px-4 py-3">
        <h3 className="text-sm font-semibold text-primary-color">
          {displayCount === 1 ? '1 advertencia' : `${displayCount} advertencias`}
        </h3>
        <p className="mt-1 text-xs text-secondary-color">Situaciones no bloqueantes detectadas durante la validación.</p>
      </header>
      {loading ? (
        <div className="flex min-h-28 items-center justify-center" aria-label="Cargando advertencias">
          <Loader type="spinner" size={24} withWrapper={false} />
        </div>
      ) : failed ? (
        <p className="px-4 py-5 text-sm text-secondary-color">No se pudo consultar el detalle de las advertencias.</p>
      ) : warnings.length > 0 ? (
        <ul className="m-0 list-none p-0">
          {warnings.map((warning, index) => (
            <li
              key={`${warning.code}-${index}`}
              className="border-b border-soft px-4 py-3 last:border-b-0"
            >
              <strong className="block text-sm font-semibold text-primary-color">{warning.title}</strong>
              <p className="mt-1 whitespace-pre-wrap break-words text-sm text-secondary-color">{warning.message}</p>
              <span className="mt-1.5 block text-xs text-placeholder-color">Código técnico: {warning.code}</span>
            </li>
          ))}
        </ul>
      ) : (
        <p className="px-4 py-5 text-sm text-secondary-color">
          La ejecución informa advertencias, pero no conserva su detalle.
        </p>
      )}
    </section>
  );
}
