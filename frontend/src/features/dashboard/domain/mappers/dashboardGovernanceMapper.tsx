import { Calendar } from 'lucide-react';
import type { DashboardListItemProps } from '@/shared/ui/Dashboard/DashboardListItem';
import type { PillVariant } from '@/shared/ui/Pill/Pill';
import type {
  DashboardCampaign,
  DashboardDeviationSeverity,
} from '../types/dashboardApiTypes';
import type { DashboardSeverityItem } from '../types/dashboardViewModels';
import {
  certificationCampaignEditorNavigation,
  certificationCampaignExecutionsNavigation,
} from '@/features/certification-process/domain/certificationCampaignsNavigation';

const CAMPAIGN_STATUS_PRESENTATION: Readonly<
  Record<string, { label: string; tone: PillVariant }>
> = {
  draft: { label: 'Borrador', tone: 'slate' },
  scheduled: { label: 'Programada', tone: 'blue' },
  running: { label: 'En ejecución', tone: 'blue' },
  paused: { label: 'Pausada', tone: 'amber' },
  pendingverification: { label: 'Alerta', tone: 'amber' },
  completed: { label: 'Completada', tone: 'emerald' },
  completedwithincidents: { label: 'Alerta', tone: 'amber' },
  noevidence: { label: 'Alerta', tone: 'amber' },
  closedwithexceptions: { label: 'Alerta', tone: 'amber' },
  failed: { label: 'Error', tone: 'rose' },
  cancelled: { label: 'Cancelada', tone: 'slate' },
  archived: { label: 'Archivada', tone: 'slate' },
  expired: { label: 'Vencida', tone: 'slate' },
  closing: { label: 'Cierre operativo', tone: 'amber' },
};

/** Traduce las campañas recientes sin inferir estados distintos de los informados. */
export function mapToCampaignListItems(
  campaigns: DashboardCampaign[] = [],
): DashboardListItemProps[] {
  const activeStatuses = new Set([
    'running',
    'scheduled',
    'paused',
    'pendingverification',
    'closing',
    'active',
  ]);

  const sorted = [...campaigns].sort((a, b) => {
    const aActive = activeStatuses.has(a.status.toLowerCase()) ? 0 : 1;
    const bActive = activeStatuses.has(b.status.toLowerCase()) ? 0 : 1;
    return aActive - bActive;
  });

  return sorted.map((campaign) => {
    const normalizedStatus = campaign.status.replace(/[\s_-]/g, '').toLowerCase();
    const total = campaign.totalItems;
    const evaluated = campaign.evaluatedItems;
    const notEvaluable = campaign.notEvaluableItems;

    const isDraft = normalizedStatus === 'draft' || normalizedStatus === 'borrador';

    let subtitle: string;
    if (isDraft) {
      subtitle = 'Alta de borrador';
    } else if (normalizedStatus === 'failed' && total === 0) {
      subtitle = 'La ejecución terminó con error antes de generar resultados';
    } else if (notEvaluable > 0 && evaluated === 0) {
      subtitle = normalizedStatus === 'pendingverification'
        ? `No se pudo evaluar ninguno de los ${total} accesos: faltan datos de plataforma`
        : `${total} accesos · ${notEvaluable}`;
    } else if (evaluated > 0 && notEvaluable > 0) {
      subtitle = `${evaluated} de ${total} evaluados · ${campaign.findingItems} desvíos · ${notEvaluable}`;
    } else if (total > 0) {
      subtitle = campaign.findingItems > 0
        ? `${evaluated} de ${total} evaluados · ${campaign.findingItems} desvíos`
        : `${evaluated} de ${total} evaluados · ${campaign.compliantItems} conformes`;
    } else {
      subtitle = 'Sin resultados';
    }

    const presentation = CAMPAIGN_STATUS_PRESENTATION[normalizedStatus] ?? {
      label: campaign.currentStage?.trim() || 'Estado no informado',
      tone: 'slate' as PillVariant,
    };

    const navigation = isDraft
      ? certificationCampaignEditorNavigation(campaign.id, 'edit')
      : certificationCampaignExecutionsNavigation(campaign.id, campaign.name);

    return {
      id: campaign.id,
      icon: <Calendar className="w-3.5 h-3.5 text-zinc-500 dark:text-zinc-400" />,
      title: campaign.name || campaign.code || 'Campaña de certificación',
      subtitle,
      tag: presentation.label,
      tagTone: presentation.tone,
      // El dashboard recibe una campaña, no una ejecución. El alcance viaja en
      // history.state; sólo una fila de ejecución puede producir `runId`.
      ...navigation,
    };
  });
}

/** Calcula la distribución visual de los desvíos por severidad. */
export function mapToDeviationSeverityItems(
  deviationsBySeverity: DashboardDeviationSeverity[] = [],
): DashboardSeverityItem[] {
  const total = deviationsBySeverity.reduce((sum, item) => sum + item.count, 0);
  const config: Record<
    string,
    {
      severity: 'Critical' | 'High' | 'Medium' | 'Low';
      label: string;
      colorClass: string;
    }
  > = {
    critical: { severity: 'Critical', label: 'Crítica', colorClass: 'bg-rose-500' },
    high: { severity: 'High', label: 'Alta', colorClass: 'bg-amber-500' },
    medium: { severity: 'Medium', label: 'Media', colorClass: 'bg-yellow-500' },
    low: { severity: 'Low', label: 'Baja', colorClass: 'bg-blue-500' },
  };

  return deviationsBySeverity.map((item) => {
    const meta = config[item.severity.toLowerCase()] ?? {
      severity: 'Low',
      label: item.severity,
      colorClass: 'bg-zinc-400',
    };

    return {
      severity: meta.severity,
      label: meta.label,
      count: item.count,
      percentage: total > 0 ? Math.round((item.count * 100) / total) : 0,
      colorClass: meta.colorClass,
    };
  });
}
