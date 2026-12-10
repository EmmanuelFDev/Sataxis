import React from 'react';
import { AccessSynchronizationPrerequisites } from '@/shared/governed-operations/AccessSynchronizationPrerequisites';
import { SystemUserCell } from '@/shared/ui/ReportUserCell/ReportUserCell';
import {
  User,
  Key,
  Layers,
  Shield,
  AlertTriangle,
  Clock,
  Briefcase,
  Flag,
  Calendar,
} from 'lucide-react';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import { Pill } from '@/shared/ui/Pill/Pill';
import { t } from '@/utils/display';
import type { AccessRemediationTask } from '../../../domain/accessRemediationTask.types';
import {
  getSeverityPresentation,
} from '../../../domain/accessRemediationTask.presentation';

export interface AccessRemediationSummaryTabProps {
  task: AccessRemediationTask;
}

export const AccessRemediationSummaryTab: React.FC<AccessRemediationSummaryTabProps> = ({ task }) => {
  const sevMeta = getSeverityPresentation(task.severity);

  return (
    <AdaptiveGrid
      cols={{ base: 1, md: 2 }}
      breakpoints={{ md: 660 }}
      gap="gap-x-10 gap-y-6"
      className="items-start"
    >
      {/* Columna Izquierda: Identidad y Acceso */}
      <div className="space-y-6">
        {task.administrativeClosure
          ? <LabelAccordion title="Seguimiento cerrado" defaultOpen>
            <LinearPropertyRow label="Motivo">{task.administrativeClosure.reason}</LinearPropertyRow>
          </LabelAccordion>
          : <AccessSynchronizationPrerequisites items={task.synchronizationPrerequisites} />}
        <LabelAccordion title="Identidad y Acceso Alcanzado" defaultOpen>
          <LinearPropertyRow
            label="Identidad afectada"
            tooltip="Identidad identificada en el modelo de SATAxis."
            icon={<User className="w-3.5 h-3.5" />}
          >
            <span>{task.person || 'Sin identidad asociada'}</span>
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Cuenta técnica"
            tooltip="Cuenta en el sistema o plataforma destino."
            icon={<Key className="w-3.5 h-3.5" />}
          >
            <span>{task.account || 'Sin cuenta asignada'}</span>
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Aplicación de negocio"
            tooltip="Aplicación de negocio vinculada a la cuenta o acceso."
            icon={<Briefcase className="w-3.5 h-3.5" />}
          >
            <span>{task.application || 'Sin aplicación específica'}</span>
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Acceso técnico"
            tooltip="Rol técnico o Permiso técnico que debe remediarse."
            icon={<Layers className="w-3.5 h-3.5" />}
          >
            <span>{task.role || task.technicalPermission || 'Acceso general'}</span>
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Responsable asignado"
            tooltip="Usuario del sistema a cargo de gestionar o verificar la operación."
            icon={<User className="w-3.5 h-3.5" />}
          >
            {task.responsibleSysUser
              ? <SystemUserCell username={task.responsibleSysUser} personName={task.responsiblePersonName}
                  accountDisplayName={task.responsibleAccountDisplayName} />
              : <span>Sin responsable asignado</span>}
          </LinearPropertyRow>
        </LabelAccordion>
      </div>

      {/* Columna Derecha: Clasificación, Política y Campaña */}
      <div className="space-y-6">
        <LabelAccordion title="Clasificación y Contexto" defaultOpen>
          <LinearPropertyRow
            label="Tipo de operación"
            tooltip="Tipo de operación técnica prevista para regularizar el acceso."
            icon={<Layers className="w-3.5 h-3.5" />}
          >
            <span className="font-normal text-primary-color">
              {task.operationLabel}
            </span>
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Severidad del desvío"
            tooltip="Nivel de severidad asignado al desvío de acceso."
            icon={<AlertTriangle className="w-3.5 h-3.5" />}
          >
            <Pill variant="slate" showIcon glowColor={sevMeta.variant} size="xs">
              {sevMeta.label}
            </Pill>
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Criticidad"
            tooltip="Criticidad de la certificación que detectó la operación."
            icon={<Shield className="w-3.5 h-3.5" />}
          >
            <span>{task.criticality?.trim() ? t(task.criticality) : 'Normal'}</span>
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Fecha límite (vencimiento)"
            tooltip="Fecha máxima permitida por política para completar la remediación."
            icon={<Clock className="w-3.5 h-3.5" />}
          >
            <OperationalDateCell value={task.dueDate} fallback="Sin vencimiento configurado" />
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Política efectiva de gobierno"
            tooltip="Regla o política que determina aprobaciones y modo de despacho."
            icon={<Flag className="w-3.5 h-3.5" />}
          >
            <span>{task.effectiveGovernancePolicyName || 'Política estándar de remediación'}</span>
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Campaña relacionada"
            tooltip="Campaña y ejecución de certificación de accesos que originó la remediación."
            icon={<Calendar className="w-3.5 h-3.5" />}
          >
            {task.campaignName ? (
              <div className="flex flex-col text-xs">
                <span className="font-normal text-primary-color">{task.campaignName}</span>
                {task.runNumber && (
                  <span className="text-secondary-color">Ejecución #{task.runNumber}</span>
                )}
              </div>
            ) : (
              'Operación originada directamente'
            )}
          </LinearPropertyRow>
        </LabelAccordion>
      </div>
    </AdaptiveGrid>
  );
};
