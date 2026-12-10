import React, { useMemo } from 'react';
import { CircleDot, User, CheckCircle2, ShieldCheck } from 'lucide-react';
import { KpiStrip, MiniCircularGauge, type KpiMetricItem } from '@/shared/ui/KpiStrip';
import { SystemUserCell } from '@/shared/ui/ReportUserCell/ReportUserCell';
import type { AccessRemediationTask } from '../../../domain/accessRemediationTask.types';
import {
  getRemediationStatusPresentation,
  resolveRemediationOperationalStatus,
} from '../../../domain/accessRemediationTask.presentation';

export interface AccessRemediationTaskStatsProps {
  task: AccessRemediationTask;
  bordered?: boolean;
  showIcons?: boolean;
  className?: string;
}

export const AccessRemediationTaskStats: React.FC<AccessRemediationTaskStatsProps> = ({
  task,
  bordered = true,
  showIcons = false,
  className = '',
}) => {
  const items = useMemo<KpiMetricItem[]>(() => {
    const operationalStatus = resolveRemediationOperationalStatus(task);
    const statusMeta = getRemediationStatusPresentation(operationalStatus);
    const pct = task.executionProgressPercent;
    const hasApprovals = task.requiredApprovalCount > 0;
    const isVerified = task.status === 'Verified';
    const verificationFailed = Boolean(task.verifiedAt) && task.status === 'Failed';

    return [
      // 1. Estado
      {
        id: 'detail-status',
        label: 'ESTADO',
        icon: showIcons ? <CircleDot className="size-3" /> : undefined,
        value: (
          <span className="text-xs font-semibold">
            {statusMeta.label}
          </span>
        ),
        tooltipTitle: 'Estado de la operación',
        tooltipDescription: `Estado de la operación de acceso: ${statusMeta.label}`,
      },
      // 2. Progreso
      {
        id: 'detail-progress',
        label: 'PROGRESO',
        icon: showIcons ? (
          <MiniCircularGauge
            value={pct}
            size={13}
            strokeWidth={4.5}
            colorClass={
              operationalStatus === 'Completed' || operationalStatus === 'Verified'
                ? 'stroke-emerald-500'
                : operationalStatus === 'Failed'
                  ? 'stroke-rose-500'
                  : 'stroke-primary'
            }
          />
        ) : undefined,
        value: (
          <div className="flex items-baseline gap-1">
            <span className="text-sm font-bold text-primary-color">
              {Math.round(pct)}%
            </span>
          </div>
        ),
      },
      // 3. Aprobación
      {
        id: 'detail-approval',
        label: 'APROBACIÓN',
        icon: showIcons ? <CheckCircle2 className="size-3" /> : undefined,
        value: hasApprovals ? (
          <div className="flex items-baseline gap-1">
            <span className="text-sm font-bold text-primary-color">
              {task.approvalCount}
            </span>
            <span className="text-xs text-secondary-color">
              de {task.requiredApprovalCount} requeridas
            </span>
          </div>
        ) : (
          <span className="text-xs text-secondary-color">No requerida</span>
        ),
      },
      // 4. Responsable
      {
        id: 'detail-responsible',
        label: 'RESPONSABLE',
        icon: showIcons ? <User className="size-3" /> : undefined,
        value: task.responsibleSysUser
          ? <SystemUserCell username={task.responsibleSysUser} personName={task.responsiblePersonName}
            accountDisplayName={task.responsibleAccountDisplayName} />
          : <span className="text-xs font-semibold">Sin asignar</span>,
      },
      // 5. Verificación
      {
        id: 'detail-verification',
        label: 'VERIFICACIÓN',
        icon: showIcons ? <ShieldCheck className="size-3" /> : undefined,
        value: isVerified ? (
          <span className="text-xs font-semibold text-emerald-600 ">
            Verificada
          </span>
        ) : verificationFailed ? (
          <span className="text-xs font-semibold text-rose-600 ">
            Fallida
          </span>
        ) : (
          <span className="text-xs text-secondary-color">
            {task.status === 'VerificationPending' ? 'Pendiente' : task.verifiedAt ? 'Realizada' : 'No verificada'}
          </span>
        ),
      },
    ];
  }, [task, showIcons]);

  return (
    <div className={`w-full py-1 ${className}`}>
      <KpiStrip
        items={items}
        gap={bordered ? 'gap-2.5 sm:gap-3' : 'gap-8 sm:gap-10'}
        bordered={bordered}
      />
    </div>
  );
};
