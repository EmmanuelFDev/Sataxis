import { useAuth, useResourcePermission } from '@/features/auth/AuthContext';
import { useId, useState } from 'react';
import { ChevronDown, Download, FileDown, ListTodo, Loader2 } from 'lucide-react';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import Button from '@/components/ui/AxisButton/Button';
import { LabeledCheckbox } from '@/components/ui/checkbox';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
import type { EntityId } from '@/shared/entityId';
import { useCertificationPdfExport } from '../../hooks/useCertificationPdfExport';
import { CERTIFICATION_PDF_SECTION_OPTIONS } from '../../domain/certificationPdfExport.types';

export function CertificationPdfExportAction({ runId, available }: { runId: EntityId; available: boolean }) {
  const canExport = useResourcePermission('CertificationCampaignRun.ExportPdf');
  if (!canExport) return null;
  return <CertificationPdfExportControl runId={runId} available={available} />;
}

function CertificationPdfExportControl({ runId, available }: { runId: EntityId; available: boolean }) {
  const { currentSysUser } = useAuth();
  const canReadWorker = useResourcePermission('Worker.Read');
  const canReadReportRuns = useResourcePermission('ReportRun.Read');
  const canDownloadReportRuns = useResourcePermission('ReportRun.Download');
  const canDownload = canReadReportRuns && canDownloadReportRuns;
  const exports = useCertificationPdfExport(runId, currentSysUser?.id);
  const navigateEntity = useEntityNavigation();
  const [open, setOpen] = useState(false);
  const [sections, setSections] = useState(() => ({ ...exports.requestedSections }));
  const panelId = useId();
  const selectedCount = CERTIFICATION_PDF_SECTION_OPTIONS.filter(option => sections[option.key]).length;
  const style = 'gap-1 !px-2 text-xs font-medium text-secondary-color';
  const status = exports.result?.status;
  return <>
    <Popover open={open && available && !exports.isPending} onOpenChange={setOpen}>
      <UiTooltip disabled={open && available && !exports.isPending} suppressAfterClick
        text={!available ? 'El PDF estará disponible cuando termine y se sincronice la Ejecución.'
        : exports.error ? `${exports.error.message} Seleccionar secciones y reintentar exportación PDF.` : exports.isPending ? 'El Worker está preparando el PDF solicitado.'
        : 'Seleccionar las secciones de esta Ejecución para exportar en PDF.'}>
        <PopoverTrigger asChild>
          <Button variant="ghost" size="xs" aria-label="Exportar PDF" disabled={!available || exports.isPending}
            className={`dashboard-action-btn ${style}`}>
            {exports.isPending ? <Loader2 className="size-3.5 animate-spin" /> : <FileDown className="size-3.5" />}
            <span className="hidden lg:inline">Exportar PDF</span><ChevronDown className="size-3" />
          </Button>
        </PopoverTrigger>
      </UiTooltip>
      <PopoverContent side="bottom" align="end" sideOffset={6} collisionPadding={12} aria-labelledby={panelId}
        className="w-80 max-w-[calc(100vw-24px)] max-h-[var(--radix-popover-content-available-height)] overflow-y-auto border-soft text-primary-color">
        <p id={panelId} className="text-sm font-semibold text-primary-color">Secciones a exportar</p>
        <p className="mt-1 text-xs text-secondary-color leading-relaxed">Se incluyen todos los registros de las secciones marcadas, sin los filtros de pantalla.</p>
        <fieldset aria-labelledby={panelId} className="my-3 flex flex-col gap-3">
          {CERTIFICATION_PDF_SECTION_OPTIONS.map(option => <LabeledCheckbox key={option.key} label={option.label}
            checked={sections[option.key]} labelClassName="text-primary-color leading-snug"
            onCheckedChange={checked => setSections(current => ({ ...current, [option.key]: checked }))} />)}
        </fieldset>
        <div className="border-t border-soft pt-3 flex flex-wrap items-center justify-between gap-2">
          <p className="text-xs text-secondary-color" aria-live="polite">{selectedCount === 0 ? 'Seleccione al menos una sección.' : `${selectedCount} de ${CERTIFICATION_PDF_SECTION_OPTIONS.length} secciones`}</p>
          <Button variant="primary" size="sm" disabled={selectedCount === 0 || !available || exports.isPending}
            onClick={() => { if (exports.generate(sections)) setOpen(false); }}><FileDown className="size-3.5" />Exportar</Button>
        </div>
      </PopoverContent>
    </Popover>
    {canDownload && status === 'Completed' && exports.result && <TooltipIconButton tooltipText="Descargar el PDF generado" disabled={exports.download.isPending}
      onClick={() => exports.download.mutate(exports.result!.reportId)} className={style}><Download className="size-3.5" /><span className="hidden lg:inline">Descargar PDF</span></TooltipIconButton>}
    {canReadWorker && exports.result && status !== 'Completed' && <TooltipIconButton tooltipText={status === 'Failed' || status === 'Cancelled' ? 'Ver causa de la exportación en el Worker' : 'Ver progreso de la exportación en el Worker'}
      onClick={() => navigateEntity({ strategy: 'state', pathname: '/worker-operations', preserveCurrentSearch: false,
        selection: [['itemId', exports.result!.queueItemId], ['mode', 'view']] })} className={style}><ListTodo className="size-3.5" /></TooltipIconButton>}
  </>;
}
