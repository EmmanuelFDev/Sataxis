import { AppWindow, Clock, FileText, Layers, Server, ShieldCheck } from 'lucide-react';
import { useState } from 'react';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { CertificationSummarySectionHeader } from '@/features/campaigns/components/CertificationSummarySectionHeader';
import { CampaignRunScopeSelection } from '@/features/campaigns/components/CampaignRunScopeSelection';
import { CampaignRunSeveritiesAccordion } from '@/features/campaigns/components/CampaignRunSummary';
import type { CertificationPersonResult } from '@/features/campaigns/domain/campaignTypes';
import { dateTime, durationLabel } from '@/features/campaigns/domain/campaignPresentation';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { Pill } from '@/shared/ui/Pill/Pill';
import type { CertificationCampaignRunHeaderDto } from '../../../domain/certificationExecution.types';
import { useCertificationRunCoverageQuery } from '../../../hooks/useCertificationRunCoverageQuery';
import { CertificationRunCoverageResult } from './CertificationRunCoverageQuery';
import { CertificationRunOutcomeQuery } from './CertificationRunOutcomeQuery';
import { CertificationStatusMapQuery } from './CertificationStatusMapQuery';

function scopeCount(summary: string, noun: RegExp, fallback: number | undefined): string | null {
  for (const segment of summary.split(/\s*·\s*/).slice(1)) {
    const match = segment.trim().match(new RegExp(`^([\\d.,]+)\\s*${noun.source}`, 'i'));
    if (match) return match[1];
  }
  return fallback === undefined ? 'Consultando...' : fallback > 0 ? fallback.toLocaleString('es-AR') : null;
}

export function CertificationRunSummaryQuery({ header, ianaTimeZone, onOpenIncidents, onOpenPersonResult }: {
  header: CertificationCampaignRunHeaderDto;
  ianaTimeZone: string;
  onOpenIncidents: () => void;
  onOpenPersonResult?: (person: CertificationPersonResult) => void;
}) {
  const { run, overview, campaignScope } = header;
  const [coverageView, setCoverageView] = useState<'platforms' | 'organization-units'>('platforms');
  const severities = header.findingSeverities;
  const platform = useCertificationRunCoverageQuery(run.id, 'platform');
  const organization = useCertificationRunCoverageQuery(run.id, 'organization');
  const summary = campaignScope?.summary ?? '';
  const platforms = scopeCount(summary, /plataforma/i, platform.query.data?.unfilteredTotal);
  const applications = scopeCount(summary, /aplicaci/i, campaignScope?.technicalScopeApplications?.length ?? 0);
  const permissions = scopeCount(summary, /permiso/i, overview.totalAccesses);
  const severityRows = [
    { label: 'Crítica', value: severities.critical, tone: 'critical' },
    { label: 'Alta', value: severities.high, tone: 'danger' },
    { label: 'Media', value: severities.medium, tone: 'warning' },
    { label: 'Baja', value: severities.low, tone: 'success' },
  ];
  return <div className="mx-auto w-full max-w-[1280px] space-y-6 md:px-4">
    <div className="grid w-full grid-cols-1 items-start gap-8 xl:grid-cols-[minmax(0,1fr)_320px] xl:gap-8">
      <div className="min-w-0">
        <CertificationRunOutcomeQuery runId={run.id} overview={overview} evidenceSources={header.evidenceSources} onOpenIncidents={onOpenIncidents} />
        <section className="mt-6 border-t border-soft pt-6" data-certification-tour="coverage">
          <CertificationSummarySectionHeader
            title={coverageView === 'platforms' ? 'Cobertura por plataforma' : 'Cobertura por unidad organizativa'}
            subtitle={coverageView === 'platforms'
              ? 'Cobertura de Identidades y accesos evaluados en cada Plataforma.'
              : 'Población histórica según la unidad de la asignación formal principal. Incluye Identidades sin accesos aplicables.'}
            controls={<PillGroup variant="segmented" wrap className="justify-end" groups={{
              id: 'certification-coverage-view', value: coverageView,
              onChange: value => { if (value === 'platforms' || value === 'organization-units') setCoverageView(value); },
              options: [
                { label: 'Plataformas', value: 'platforms', icon: <Server className="size-3.5" /> },
                { label: 'Unidades organizativas', value: 'organization-units', icon: <Layers className="size-3.5" /> },
              ],
            }} />}
          />
          <div>
            {coverageView === 'platforms' ? <CertificationRunCoverageResult state={platform} title="Cobertura por plataforma"
              subtitle="Cobertura de Identidades y accesos evaluados en cada Plataforma."
              displayMode="pagination" itemLabel={{ singular: 'plataforma', plural: 'plataformas' }} hideHeader />
              : <CertificationRunCoverageResult state={organization} title="Cobertura por unidad organizativa"
                subtitle="Población histórica según la unidad de la asignación formal principal. Incluye Identidades sin accesos aplicables."
                displayMode="pagination" itemLabel={{ singular: 'unidad', plural: 'unidades' }} hideHeader />}
          </div>
        </section>
      </div>
      <aside className="min-w-0 border-soft xl:border-l xl:pl-8 pt-4">
        <div className="pb-5"><CampaignRunScopeSelection summary={header.scopeSelectionSummary} compact />
          <CertificationStatusMapQuery key={String(run.id)} runId={run.id} onPersonSelect={onOpenPersonResult} /></div>
        <div className="border-t border-soft py-5">
          <LabelAccordion title="Propiedades" icon={<Layers />} className="certificationSummaryProperties" defaultOpen
            action={run.retryOfRunId ? <div className="flex items-center gap-2"><Pill size="sm" variant="slate">Reintento de ejecución</Pill></div> : undefined}>
            <div className="space-y-3"><div className="space-y-0">
              {platforms && <LinearPropertyRow label="Plataformas" icon={<Server className="size-3.5" />}
                tooltip={`${platforms} plataformas técnicas incluidas en el alcance.`}><span>{platforms} plataformas</span></LinearPropertyRow>}
              {applications && <LinearPropertyRow label="Aplicaciones" icon={<AppWindow className="size-3.5" />}
                tooltip={`${applications} aplicaciones de negocio cubiertas en la evaluación.`}><span>{applications} aplicaciones</span></LinearPropertyRow>}
              {permissions && <LinearPropertyRow label="Permisos" icon={<ShieldCheck className="size-3.5" />}
                tooltip={`${permissions} permisos y roles técnicos evaluados.`}><span>{permissions} permisos</span></LinearPropertyRow>}
              <LinearPropertyRow label="Duración" icon={<Clock className="size-3.5" />}
                tooltip={`Iniciado: ${dateTime(run.startedAt, ianaTimeZone)} · Finalizado: ${dateTime(run.finishedAt ?? '', ianaTimeZone)}`}>
                <span>{durationLabel(run.startedAt, run.finishedAt ?? '')}</span></LinearPropertyRow>
              {run.verifiedAt && <LinearPropertyRow label="Motivo" icon={<FileText className="size-3.5" />} tooltip="Motivo de la verificación">
                <span>{run.verificationComment || 'Sin comentario informado.'}</span></LinearPropertyRow>}
            </div></div>
          </LabelAccordion>
        </div>
        <div className="border-t border-soft pt-5"><CampaignRunSeveritiesAccordion severities={severityRows}
          totalFindings={overview.accessFindings + overview.nonAccessFindings} overview={overview} /></div>
      </aside>
    </div>
  </div>;
}
