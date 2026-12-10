import type { ReactNode } from 'react';
import { SegmentedRadialGaugeCard } from '@/shared/ui/Dashboard/SegmentedRadialGaugeCard';

export interface CampaignProgressSummary {
  evaluated: number;
  partiallyEvaluated: number;
  notEvaluated: number;
  failed: number;
  total: number;
}

export interface CampaignProgressCardProps {
  progress: CampaignProgressSummary;
  headerRight?: ReactNode;
  className?: string;
}

/** Presenta el avance operativo de campañas sin confundir evaluación con cumplimiento. */
export function CampaignProgressCard({
  progress,
  headerRight,
  className,
}: CampaignProgressCardProps) {
  const percentage = progress.total > 0
    ? Math.round((progress.evaluated / progress.total) * 100)
    : 0;

  return (
    <SegmentedRadialGaugeCard
      className={className}
      title="Avance de campañas de certificación"
      description="Campañas completamente evaluadas sobre el total del período"
      total={progress.total}
      scoreLabel={progress.total > 0 ? `${percentage}%` : '—'}
      statusText={progress.total > 0 ? 'evaluadas' : 'Sin campañas en el período'}
      headerRight={headerRight}
      segments={[
        { id: 'evaluated', label: 'Evaluadas', value: progress.evaluated, color: '#34d399' },
        { id: 'partial', label: 'Parciales', value: progress.partiallyEvaluated, color: '#b8cbc5' },
        { id: 'not-evaluated', label: 'Sin evaluar', value: progress.notEvaluated, color: '#b8cbc5' },
        { id: 'failed', label: 'Con error', value: progress.failed, color: '#b8cbc5' },
      ]}
    />
  );
}

export default CampaignProgressCard;
