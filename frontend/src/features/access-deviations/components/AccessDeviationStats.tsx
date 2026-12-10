import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { KpiStrip, type KpiMetricItem } from '@/shared/ui/KpiStrip/KpiStrip';
import { CalendarClock, CheckCircle2, CircleDot, Clock, Monitor, Wrench } from 'lucide-react';
import React, { useMemo } from 'react';
import {
  formatDeviationDate,
  translateDeviationValue,
} from '../domain/accessDeviationPresentation';
import type {
  AccessDeviation,
} from '../domain/accessDeviationTypes';
import { canResolveRecipientAccount } from './AccessDeviationRecipientResolution';
import { canRemediateAccessDeviation } from '../domain/canRemediateAccessDeviation';

export interface AccessDeviationStatsProps {
  deviation: AccessDeviation;
  /** Si true, encierra cada métrica en una tarjeta con borde suave */
  bordered?: boolean;
  /** Si true, muestra iconos representativos junto a la etiqueta de cada métrica */
  showIcons?: boolean;
  className?: string;
}

function formatTimeOnly(date: Date, timeZone?: string): string {
  try {
    return new Intl.DateTimeFormat('es-AR', {
      hour: '2-digit',
      minute: '2-digit',
      hourCycle: 'h23',
      timeZone: timeZone || undefined,
    }).format(date);
  } catch {
    return '';
  }
}

function formatDeviationAge(createdAt: string | null | undefined, timeZone?: string): string {
  if (!createdAt) return 'Sin registro';
  const createdDate = new Date(createdAt);
  if (isNaN(createdDate.getTime())) return 'Sin registro';

  const now = new Date();
  const diffMs = now.getTime() - createdDate.getTime();
  if (diffMs < 0) return 'Hoy';

  const timeStr = formatTimeOnly(createdDate, timeZone);
  const timeSuffix = timeStr ? `, ${timeStr} hs` : '';

  // Usar fechas en la zona horaria del sistema para calcular días de calendario reales
  const nowDateStr = now.toLocaleDateString('en-CA', { timeZone });
  const createdDateStr = createdDate.toLocaleDateString('en-CA', { timeZone });

  const nowMidnight = new Date(`${nowDateStr}T00:00:00`);
  const createdMidnight = new Date(`${createdDateStr}T00:00:00`);

  const calendarDays = Math.round(
    (nowMidnight.getTime() - createdMidnight.getTime()) / (1000 * 60 * 60 * 24)
  );

  if (calendarDays === 0) {
    const diffHours = Math.floor(diffMs / (1000 * 60 * 60));
    if (diffHours < 1) {
      const diffMinutes = Math.floor(diffMs / (1000 * 60));
      return diffMinutes <= 1 ? 'Hace un momento' : `Hace ${diffMinutes} min`;
    }
    return `Hoy${timeSuffix}`;
  }

  if (calendarDays === 1) return `Ayer${timeSuffix}`;
  if (calendarDays < 7) return `Hace ${calendarDays} días${timeSuffix}`;
  if (calendarDays < 14) return 'Hace 1 semana';
  if (calendarDays < 30) return `Hace ${Math.floor(calendarDays / 7)} semanas`;
  const months = Math.floor(calendarDays / 30);
  return months === 1 ? 'Hace 1 mes' : `Hace ${months} meses`;
}

function formatDeviationDue(dueDateStr: string | null | undefined, timeZone?: string): string {
  if (!dueDateStr) return 'Sin límite';
  const dueDate = new Date(dueDateStr);
  if (isNaN(dueDate.getTime())) return 'Sin límite';

  const now = new Date();
  const timeStr = formatTimeOnly(dueDate, timeZone);
  const timeSuffix = timeStr ? `, ${timeStr} hs` : '';

  const nowDateStr = now.toLocaleDateString('en-CA', { timeZone });
  const dueDateStrFormatted = dueDate.toLocaleDateString('en-CA', { timeZone });

  const nowMidnight = new Date(`${nowDateStr}T00:00:00`);
  const dueMidnight = new Date(`${dueDateStrFormatted}T00:00:00`);

  const calendarDays = Math.round(
    (dueMidnight.getTime() - nowMidnight.getTime()) / (1000 * 60 * 60 * 24)
  );

  if (calendarDays < -1) return `Venció hace ${Math.abs(calendarDays)} días${timeSuffix}`;
  if (calendarDays === -1) return `Venció ayer${timeSuffix}`;
  if (calendarDays === 0) return `Vence hoy${timeSuffix}`;
  if (calendarDays === 1) return `Vence mañana${timeSuffix}`;
  return `Vence en ${calendarDays} días${timeSuffix}`;
}

export const AccessDeviationStats: React.FC<AccessDeviationStatsProps> = ({
  deviation,
  bordered = true,
  showIcons = false,
  className = '',
}) => {
  const timeZone = useDisplayTimeZone();
  const rawPlatform = deviation.technicalPlatformLabel;

  // Extraer nombre legible de la plataforma sin códigos internos redundantes
  const cleanPlatform = rawPlatform
    ? (rawPlatform.includes(' · ') ? rawPlatform.split(' · ')[0] : rawPlatform)
    : '—';

  const items = useMemo<KpiMetricItem[]>(() => {
    // 0. Estado abierto o cerrado como KPI
    const isClosed = deviation.status === 'Closed' || deviation.status === 'Remediated';
    const statusLabel = translateDeviationValue(deviation.status) || (isClosed ? 'Cerrado' : 'Abierto');

    const statusItem: KpiMetricItem = {
      id: 'kpi-status',
      label: 'ESTADO',
      icon: showIcons ? (isClosed ? <CheckCircle2 className="size-3" /> : <CircleDot className="size-3" />) : undefined,
      value: (
        <span className="text-xs font-normal text-secondary-color">
          {statusLabel}
        </span>
      ),
      tooltipTitle: 'Estado del desvío',
      tooltipDescription: `Estado actual: ${statusLabel}`,
    };

    // 1. Antigüedad en formato relativo de calendario civil
    const detectionDate = deviation.lastDetectedAt ?? deviation.createdAt;
    const ageText = formatDeviationAge(detectionDate, timeZone);

    // 2. Plazo o días restantes hasta el vencimiento
    const dueText = formatDeviationDue(deviation.dueDate, timeZone);

    // 3. Acciones requeridas de gestión
    const canResolve = canResolveRecipientAccount(deviation);
    const isResolved = ['Remediated', 'Closed', 'FalsePositive', 'AcceptedRisk'].includes(deviation.status);
    const actionLabel = isResolved ? 'Resuelto'
      : deviation.status === 'PendingRemediation' ? 'Consultar tarea'
        : canRemediateAccessDeviation(deviation)
          ? deviation.deviationType === 'MissingRequiredAccess' ? 'Asignar acceso' : 'Revocar acceso'
          : 'Revisar hallazgo';

    const actionElement = canResolve ? (
      <div className="flex items-baseline gap-1">
        <span className="text-sm font-bold text-primary-color">1</span>
        <span className="text-[11px] font-normal text-secondary-color">por vincular</span>
      </div>
    ) : (
      <span className="text-xs font-normal text-secondary-color">{actionLabel}</span>
    );

    return [
      statusItem,
      {
        id: 'kpi-age',
        label: deviation.caseId ? 'Última detección' : 'Detección',
        icon: showIcons ? <Clock className="size-3" /> : undefined,
        value: (
          <span className="text-xs font-normal text-secondary-color">
            {ageText}
          </span>
        ),
        tooltipTitle: 'Fecha de detección',
        tooltipDescription: detectionDate
          ? `Detectado el ${formatDeviationDate(detectionDate, timeZone)}`
          : 'Sin fecha de detección registrada',
      },
      {
        id: 'kpi-due',
        label: 'PLAZO',
        icon: showIcons ? <CalendarClock className="size-3" /> : undefined,
        value: (
          <span className="text-xs font-normal text-secondary-color">
            {dueText}
          </span>
        ),
        tooltipTitle: 'Vencimiento operativo',
        tooltipDescription: deviation.dueDate
          ? `Fecha límite: ${formatDeviationDate(deviation.dueDate, timeZone)}`
          : 'Este desvío no cuenta con fecha límite asignada',
      },
      {
        id: 'kpi-action',
        label: 'ACCIONES',
        icon: showIcons ? <Wrench className="size-3" /> : undefined,
        value: actionElement,
        tooltipTitle: 'Acciones de resolución',
        tooltipDescription: canResolve
          ? (SHOW_ORPHAN_REFERENCES ? 'Cuenta receptora huérfana pendiente de vincular al destinatario' : 'Cuenta receptora pendiente de vincular al destinatario')
          : isResolved ? 'La resolución quedó registrada; consulte la evidencia y el historial.'
            : 'Consulte la pestaña Resolución para ver la acción disponible o el estado de su tarea.',
      },
      {
        id: 'kpi-platform',
        label: 'PLATAFORMA',
        icon: showIcons ? <Monitor className="size-3" /> : undefined,
        value: (
          <span
            className="text-xs font-normal text-secondary-color truncate max-w-[150px] leading-tight"
            title={rawPlatform || undefined}
          >
            {cleanPlatform}
          </span>
        ),
        tooltipTitle: 'Plataforma técnica',
        tooltipDescription: rawPlatform || 'Sin plataforma especificada',
      },
    ];
  }, [deviation, rawPlatform, cleanPlatform, timeZone, showIcons]);

  return (
    <div className={`w-full py-0.5 ${className}`}>
      <KpiStrip
        items={items}
        gap={bordered ? 'gap-2.5 sm:gap-3' : 'gap-8 sm:gap-10'}
        bordered={bordered}
      />
    </div>
  );
};

export default AccessDeviationStats;
