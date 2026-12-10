import {
  DATA_TABLE_GROUP_BACKGROUNDS,
  type DataTableGroupDefinition,
} from '@/shared/ui/DataTable';
import {
  AlertCircle,
  CalendarClock,
  CheckCircle2,
  FileEdit,
  Pause,
  ShieldAlert,
  XCircle,
  Zap,
} from 'lucide-react';
import {
  CAMPAIGN_PENDING_EXECUTION_STATUS,
  CERTIFICATION_CAMPAIGN_STATUSES,
  type CampaignRow,
  type CampaignDisplayStatus,
} from '../../certificationProcessModel';
import { resolveCampaignDisplayStatus } from '../../domain/campaignDisplayStatus';

export const CAMPAIGN_STATUS_GROUPS = [
  {
    type: CERTIFICATION_CAMPAIGN_STATUSES.Draft,
    title: 'Borrador',
    icon: <FileEdit className="size-3.5 text-slate-500" />,
  },
  {
    type: CERTIFICATION_CAMPAIGN_STATUSES.Scheduled,
    title: 'Programada',
    icon: <CalendarClock className="size-3.5 text-indigo-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info,
  },
  {
    type: CAMPAIGN_PENDING_EXECUTION_STATUS,
    title: 'En espera',
    icon: <CalendarClock className="size-3.5 text-secondary-color" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
  },
  {
    type: CERTIFICATION_CAMPAIGN_STATUSES.Running,
    title: 'En ejecución',
    icon: <Zap className="size-3.5 text-blue-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info,
  },
  {
    type: CERTIFICATION_CAMPAIGN_STATUSES.Paused,
    title: 'Pausada',
    icon: <Pause className="size-3.5 text-amber-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
  },
  {
    type: CERTIFICATION_CAMPAIGN_STATUSES.PendingVerification,
    title: 'Pendiente de verificación',
    icon: <ShieldAlert className="size-3.5 text-purple-400/80" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.pendingVerification,
  },
  {
    type: CERTIFICATION_CAMPAIGN_STATUSES.Completed,
    title: 'Finalizada',
    icon: <CheckCircle2 className="size-3.5 text-emerald-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.success,
  },
  {
    type: CERTIFICATION_CAMPAIGN_STATUSES.Cancelled,
    title: 'Cancelada',
    icon: <XCircle className="size-3.5 text-slate-400" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
  {
    type: CERTIFICATION_CAMPAIGN_STATUSES.Failed,
    title: 'Fallida',
    icon: <AlertCircle className="size-3.5 text-rose-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger,
  },
] satisfies readonly DataTableGroupDefinition<CampaignDisplayStatus>[];

export function resolveCampaignStatusGroup(
  campaign: CampaignRow,
  launchPending = false,
): CampaignDisplayStatus {
  return resolveCampaignDisplayStatus(campaign, launchPending);
}
