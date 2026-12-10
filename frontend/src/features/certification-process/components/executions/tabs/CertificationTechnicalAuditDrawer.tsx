import { useDeferredValue, useMemo, useState } from 'react';
import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { runFrom, text, dateTime } from '@/features/campaigns/domain/campaignPresentation';
import { technicalJsonForDisplay } from '@/utils/display';
import type { RunDetail } from '@/features/campaigns/domain/campaignTypes';
import { CodeBlock } from '@/shared/ui/CodeBlock/CodeBlock';
import { Code2, Loader2, X } from 'lucide-react';
import Button from '@/components/ui/AxisButton/Button';
import { TooltipIconButton } from '@/components/TooltipIconButton';

export interface CertificationTechnicalAuditDrawerProps {
  detail: RunDetail;
  ianaTimeZone: string;
}

/** Boton en el breadcrumb + Drawer con el detalle tecnico y datos de auditoria. */
export function CertificationTechnicalAuditDrawer({
  detail,
  ianaTimeZone,
}: CertificationTechnicalAuditDrawerProps) {
  const [open, setOpen] = useState(false);
  const run = runFrom(detail);
  const campaignEvents = detail.eventDetails?.length ? detail.eventDetails : detail.events ?? [];
  const runId = text(run, 'id');

  const deferredOpen = useDeferredValue(open);
  const jsonCode = useMemo(() => {
    if (!deferredOpen) return '';
    return technicalJsonForDisplay({
      run,
      campaign: detail.campaign ?? {},
      campaignScope: detail.campaignScope ?? {},
      personResults: detail.personResults ?? [],
      evidenceSources: detail.evidenceSources ?? [],
      certificationEvidencePackage: detail.certificationEvidencePackage ?? {},
      events: campaignEvents,
    });
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [deferredOpen]);

  return (
    <>
      <TooltipIconButton
        tooltipText="Detalle tecnico y auditoria"
        onClick={() => setOpen(true)}
        className="gap-1 !px-2 text-xs font-medium text-secondary-color"
      >
        <Code2 className="size-3.5 shrink-0" />
        <span className="hidden lg:inline">Auditoria</span>
      </TooltipIconButton>

      <Drawer open={open} onOpenChange={(isOpen) => { if (!isOpen) setOpen(false); }} swipeDirection="right">
        <DrawerContent style={{ width: '52rem', maxWidth: '94vw' }} className="border border-soft rounded-2xl m-2 bg-[#fffefe] shadow-2xl p-0 flex flex-col overflow-hidden outline-none">
          <div className="flex items-center justify-between px-6 py-4 border-b border-soft shrink-0">
            <div className="flex items-center gap-2 min-w-0">
              <Code2 className="size-4 text-secondary-color shrink-0" />
              <div className="flex flex-col min-w-0">
                <span className="text-sm font-semibold text-primary-color">Detalle tecnico y datos de auditoria</span>
                <span className="text-xs text-secondary-color truncate">ID: {runId || '-'}</span>
              </div>
            </div>
            <button type="button" onClick={() => setOpen(false)} className="p-1.5 rounded-lg text-secondary-color hover:text-primary-color hover:bg-muted transition-colors cursor-pointer shrink-0" aria-label="Cerrar">
              <X className="w-4 h-4" />
            </button>
          </div>
          <div className="flex-1 min-h-0 overflow-y-auto sataxis-custom-scrollbar flex flex-col gap-5 p-6 text-sm">
            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3.5">
              <div className="flex flex-col gap-0.5">
                <span className="text-xs text-secondary-color">ID de ejecucion</span>
                <strong className="font-mono text-primary-color text-xs break-all">{runId || '-'}</strong>
              </div>
              <div className="flex flex-col gap-0.5">
                <span className="text-xs text-secondary-color">Version de evaluacion</span>
                <strong className="font-mono text-primary-color text-xs">{text(run, 'EvaluationVersion', 'evaluationVersion') || '-'}</strong>
              </div>
              <div className="flex flex-col gap-0.5">
                <span className="text-xs text-secondary-color">Inicio</span>
                <strong className="text-primary-color text-xs">{dateTime(text(run, 'StartedAt', 'startedAt'), ianaTimeZone)}</strong>
              </div>
              <div className="flex flex-col gap-0.5">
                <span className="text-xs text-secondary-color">Fin</span>
                <strong className="text-primary-color text-xs">{dateTime(text(run, 'FinishedAt', 'finishedAt'), ianaTimeZone)}</strong>
              </div>
            </div>
            {deferredOpen && jsonCode ? (
              <CodeBlock
                code={jsonCode}
                language="json"
                filename="auditoria-tecnica.json"
                maxHeight="max-h-[60vh]"
                wrapLines={false}
              />
            ) : (
              <div className="flex flex-col items-center justify-center gap-2 rounded-xl border border-soft bg-zinc-50/60 h-48 text-secondary-color">
                <Loader2 className="size-5 animate-spin" />
                <span className="text-xs">Cargando datos de auditoria...</span>
              </div>
            )}
          </div>
          <div className="flex items-center justify-end border-t border-soft px-6 py-3 bg-muted/10 shrink-0">
            <Button variant="ghost" size="sm" onClick={() => setOpen(false)}>Cerrar</Button>
          </div>
        </DrawerContent>
      </Drawer>
    </>
  );
}
