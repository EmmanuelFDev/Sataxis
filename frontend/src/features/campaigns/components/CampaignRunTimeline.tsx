import {
  ScrollTimeline,
  type ScrollTimelineItem,
} from '@/shared/ui/ScrollTimeline/ScrollTimeline';
import { GlobeAltIcon } from '@heroicons/react/24/outline';
import {
  Activity,
  AlertTriangle,
  Ban,
  CheckCircle2,
  Clock,
  Database,
  Play
} from 'lucide-react';
import { useMemo } from 'react';
import { dateTime, eventView } from '../domain/campaignPresentation';
import type { CampaignTimelineEventEntry } from '../domain/campaignTypes';

export interface CampaignRunTimelineProps {
  events: readonly CampaignTimelineEventEntry[];
  runId: string;
  ianaTimeZone: string;
  eventOffset?: number;
}

export type { CampaignTimelineEventEntry } from '../domain/campaignTypes';

function getStageIcon(stage: string) {
  const normalized = stage.toLowerCase();
  if (normalized.includes('iniciad') || normalized.includes('started')) {
    return <Play className="w-3.5 h-3.5 text-placeholder-color fill-placeholder-color/20" />;
  }
  if (normalized.includes('alcance') || normalized.includes('scope')) {
    return <GlobeAltIcon className="w-4 h-4 text-blue-500" />;
  }
  if (normalized.includes('evidencia') || normalized.includes('evidence')) {
    return <Database className="w-3.5 h-3.5 text-amber-700" />;
  }
  if (normalized.includes('cola') || normalized.includes('queued')) {
    return <Clock className="w-3.5 h-3.5 text-amber-500" />;
  }
  if (normalized.includes('completad') || normalized.includes('completed')) {
    return <CheckCircle2 className="w-3.5 h-3.5 text-emerald-500" />;
  }
  if (normalized.includes('fall') || normalized.includes('failed')) {
    return <AlertTriangle className="w-3.5 h-3.5 text-rose-500" />;
  }
  if (normalized.includes('cancel') || normalized.includes('cancelled')) {
    return <Ban className="w-3.5 h-3.5 text-zinc-400" />;
  }
  if (normalized.includes('finalizada')) {
    return <CheckCircle2 className="w-3.5 h-3.5 text-emerald-600" />;
  }
  return <Activity className="w-3.5 h-3.5 text-gray-500" />;
}

function getTemporalGroup(timeStr?: string): string {
  if (!timeStr) return '';
  const date = new Date(timeStr);
  if (isNaN(date.getTime())) return '';

  const now = new Date();
  const diffMs = now.getTime() - date.getTime();
  const diffDays = Math.floor(diffMs / (1000 * 60 * 60 * 24));

  if (diffDays <= 7) return 'Esta semana';
  if (diffDays <= 14) return 'Semana pasada';
  if (diffDays <= 30) return 'Mes pasado';
  return '';
}

export function CampaignRunTimeline({
  events,
  runId,
  ianaTimeZone,
  eventOffset = 0,
}: CampaignRunTimelineProps) {
  const items = useMemo<ScrollTimelineItem[]>(() => {
    if (events.length === 0) {
      return [{
        id: `${runId}:registered`,
        title: 'Ejecución registrada',
        description: 'La ejecución fue registrada. La bitácora técnica ampliada permanece disponible en Auditoría.',
        icon: <Clock className="w-3.5 h-3.5" />,
      }];
    }

    const mapped = events.map((value, index) => {
      const event = eventView(value, index + eventOffset);
      const timeMs = event.time ? new Date(event.time).getTime() : 0;
      return {
        id: `${runId}:${event.id || index + eventOffset}`,
        title: event.stage,
        description: event.message,
        meta: event.time ? dateTime(event.time, ianaTimeZone) : undefined,
        icon: getStageIcon(event.stage),
        groupLabel: getTemporalGroup(event.time),
        timeMs: isNaN(timeMs) ? 0 : timeMs,
        originalIndex: index,
      };
    });

    mapped.sort((a, b) => {
      if (a.timeMs && b.timeMs) return a.timeMs - b.timeMs;
      return a.originalIndex - b.originalIndex;
    });

    return mapped;
  }, [events, ianaTimeZone, runId, eventOffset]);

  return (
    <ScrollTimeline
      title='Actividad'
      items={items}
      containedScroll={false}
      className="min-h-0 px-4 max-w-none flex-1"
    />
  );
}
