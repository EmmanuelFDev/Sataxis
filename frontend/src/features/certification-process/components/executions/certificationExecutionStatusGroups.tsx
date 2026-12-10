import {
  AlertCircle,
  AlertTriangle,
  CheckCircle2,
  Clock,
  Pause,
  CircleX,
  ShieldAlert,
  Zap,
} from 'lucide-react';
import type {
  CampaignRunRow,
  CertificationRunStatus,
} from '../../domain/certificationExecution.types';
import {
  DATA_TABLE_GROUP_BACKGROUNDS,
  type DataTableGroupDefinition,
} from '@/shared/ui/DataTable';

export const CERTIFICATION_EXECUTION_STATUS_GROUPS = [
  {
    type: 'Idle',
    title: 'Inactiva',
    icon: <Clock className="size-3.5 text-slate-400" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
  {
    type: 'Queued',
    title: 'En cola',
    icon: <Clock className="size-3.5 text-slate-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
  {
    type: 'Running',
    title: 'En ejecución',
    icon: <Zap className="size-3.5 text-blue-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info,
  },
  {
    type: 'PendingVerification',
    title: 'Pendiente de verificación',
    icon: <ShieldAlert className="size-3.5 text-purple-400" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.pendingVerification,
  },
  {
    type: 'Paused',
    title: 'Pausada',
    icon: <Pause className="size-3.5 text-secondary-color" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
  },
  {
    type: 'Cancelled',
    title: 'Cancelada',
    icon: <CircleX className="size-3.5 text-secondary-color" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
  {
    type: 'CompletedWithIncidents',
    title: 'Con incidentes',
    icon: <AlertTriangle className="size-3.5 text-amber-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
  },
  {
    type: 'Completed',
    title: 'Completada',
    icon: <CheckCircle2 className="size-3.5 text-emerald-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.success,
  },
  {
    type: 'Verified',
    title: 'Verificada',
    icon: <CheckCircle2 className="size-3.5 text-emerald-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.success,
  },
  {
    type: 'Failed',
    title: 'Fallida',
    icon: <AlertCircle className="size-3.5 text-rose-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger,
  },
] satisfies readonly DataTableGroupDefinition<CertificationRunStatus>[];

export function resolveCertificationExecutionStatus(
  run: Pick<CampaignRunRow, 'status'>,
): CertificationRunStatus {
  return run.status;
}
