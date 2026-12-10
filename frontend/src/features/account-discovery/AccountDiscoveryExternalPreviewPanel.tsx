import { useState } from 'react';
import { ExternalOperationDiagnosticDetails } from '@/shared/diagnostics/ExternalOperationDiagnosticDetails';
import type { GridColDef } from '@mui/x-data-grid';
import { Button } from '@/components/ui/button';
import { SecondaryButton } from '@/shared/ui/Buttons';
import { FormItem } from '@/shared/ui/FormLayout';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { PopoverModal } from '@/shared/ui/ItemListSelector';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { PersonSelect } from '../persons/selectors/PersonSelect';
import { previewExternalAccountDiscovery } from './accountDiscoveryRepository';
import { accountDiscoveryStatus, accountPolicySource } from './accountDiscoveryPresentation';
import type { AccountDiscoveryExternalPreview } from './accountDiscoveryTypes';
import { useAccountDiscoveryPreviewJob } from './useAccountDiscovery';
import { t } from '@/utils/display';

export function AccountDiscoveryExternalPreviewPanel({
  connectorId,
  mode = 'modal',
}: {
  connectorId: string;
  mode?: 'modal' | 'inline';
}) {
  const [open, setOpen] = useState(false);
  const [personId, setPersonId] = useState(''); const [submitting, setSubmitting] = useState(false); const [error, setError] = useState('');
  const [job, setJob] = useState<{ personId: string; connectorId: string; id: string; requestedAt: number }>();
  const jobMatches = job?.personId === personId && job.connectorId === connectorId;
  const query = useAccountDiscoveryPreviewJob(jobMatches ? job.id : undefined, job?.requestedAt ?? 0);
  const current = jobMatches ? query.data?.result : undefined;
  const pending = jobMatches && !['Completed', 'Failed', 'Cancelled'].includes(query.data?.status ?? '');
  const busy = submitting || pending;
  const canRun = Boolean(personId) && !busy;

  async function preview() {
    if (!canRun) return;
    setSubmitting(true); setError(''); setJob(undefined);
    try { const queued = await previewExternalAccountDiscovery(connectorId, personId);
      setJob({ connectorId, personId, id: queued.executionQueueItemId, requestedAt: Date.now() }); }
    catch (failure) { setError(failure instanceof Error ? failure.message : 'No se pudo probar el descubrimiento.'); }
    finally { setSubmitting(false); }
  }
  type Match = AccountDiscoveryExternalPreview['matches'][number] & { id: string; name: string; candidates: number };
  const columns: GridColDef<Match>[] = [
    { field: 'id', headerName: 'Objeto externo', minWidth: 160, flex: 1 },
    { field: 'name', headerName: 'Nombre original', minWidth: 180, flex: 1 },
    { field: 'candidates', headerName: 'Titulares posibles', width: 140 },
    { field: 'status', headerName: 'Resultado', minWidth: 150, flex: 1, valueFormatter: value => accountDiscoveryStatus(String(value)) },
    { field: 'message', headerName: 'Explicación', minWidth: 240, flex: 2 },
  ];

  const content = (
    <div className="flex flex-col gap-4">
      <FormItem label="Identidad">
        <PersonSelect value={personId} onChange={value => { setPersonId(value); setError(''); }} disabled={busy} placeholder="Seleccionar Identidad" />
      </FormItem>
      {mode === 'inline' && (
        <div className="flex items-center justify-end">
          <Button type="button" variant="primary" size="sm" disabled={!canRun} onClick={() => void preview()}>
            {busy ? 'Probando…' : 'Probar'}
          </Button>
        </div>
      )}
      {error && <InlineCallout tone="danger" size="sm">{error}</InlineCallout>}
      {jobMatches && pending && (
        <div className="flex items-center gap-2 border-t border-zinc-200/70 pt-3 text-xs text-secondary-color">
          <span>Estado: <strong className="font-medium text-primary-color">{t(query.data?.status ?? 'Queued')}</strong></span>
        </div>
      )}
      {jobMatches && (query.error || query.data?.error) && (
        <InlineCallout tone="danger" size="sm">
          {query.error?.message ?? query.data?.error}
        </InlineCallout>
      )}
      {current && (
        <div role="status" className="flex flex-col gap-2.5 border-t border-zinc-200/70 pt-3 text-xs">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span className="font-semibold text-zinc-900">
              {current.enumerationComplete ? 'Lectura y comparación completas' : 'Cobertura incompleta'} · Política {accountPolicySource(current.policy.source)}
            </span>
            <span className="text-secondary-color">
              {current.enumeratedCount.toLocaleString('es-AR')} leídas · {current.comparedCount.toLocaleString('es-AR')} comparadas · {(current.elapsedMilliseconds / 1000).toLocaleString('es-AR')} s
            </span>
          </div>
          {current.error && !current.diagnostic && <InlineCallout tone="danger" size="sm">{current.error}</InlineCallout>}
          {current.diagnostic && <ExternalOperationDiagnosticDetails diagnostic={current.diagnostic} />}
          <p className="text-secondary-color">
            {current.totalMatches} {current.totalMatches === 1 ? 'coincidencia' : 'coincidencias'} (mostrando {current.matches.length}).
          </p>
          <DataGrid
            rows={current.matches.map(match => ({ ...match, id: match.identity.externalId, name: match.identity.name, candidates: match.candidatePersonIds.length }))}
            columns={columns}
            autoHeight
            getRowHeight={() => 'auto'}
            disableVirtualization
            hideFooter
          />
        </div>
      )}
    </div>
  );

  if (mode === 'inline') {
    return (
      <div className="rounded-[20px] bg-[#f7f7f8] border border-zinc-200/80 shadow-[0_1px_2px_rgba(0,0,0,0.03)]">
        <div className="px-4 py-3 flex items-center justify-between gap-3">
          <span className="text-[14px] font-semibold text-zinc-900 truncate">Validación en el Conector</span>
          <span className="text-xs text-zinc-400 font-normal hidden sm:inline truncate">
            Consulta el origen con la configuración guardada sin aplicar cambios.
          </span>
        </div>
        <div className="bg-white rounded-t-[16px] rounded-b-[19px] border-t border-zinc-200/80 p-5">
          {content}
        </div>
      </div>
    );
  }

  return (
    <PopoverModal
      isOpen={open}
      onOpenChange={setOpen}
      title="Validación en el Conector"
      subtitle="Consulta el origen con la configuración guardada para verificar coincidencias sin aplicar cambios."
      maxWidthClass={current ? 'max-w-3xl' : 'max-w-xl'}
      compact
      bodyClassName="max-h-[60dvh] overflow-y-auto sataxis-custom-scrollbar"
      confirmLabel={busy ? 'Probando…' : 'Probar'}
      confirmDisabled={!canRun}
      closeOnConfirm={false}
      onConfirm={() => void preview()}
      cancelLabel="Cerrar"
      trigger={
        <SecondaryButton type="button">
          Probar
        </SecondaryButton>
      }
    >
      {content}
    </PopoverModal>
  );
}
