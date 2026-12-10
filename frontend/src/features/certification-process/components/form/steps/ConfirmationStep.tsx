import { Button } from '@/components/ui/button';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { KpiStatCard } from '@/shared/ui/Dashboard';
import { EmptyState } from '@/shared/ui/EmptyState';
import { Pill } from '@/shared/ui/Pill/Pill';
import { Eye, FileCheck, Sparkles } from 'lucide-react';
import type { PreviewResponse } from '../../../certificationProcessModel';
import type { CertificationFormState } from '../../../domain/certificationDraftMapper';

export interface ConfirmationStepProps {
  formState: CertificationFormState;
  previewData: PreviewResponse | null;
  isPreviewing: boolean;
  onResolve?: () => void;
  onViewPreview?: () => void;
}

/**
 * Paso 4 del Wizard: Confirmación y Universo Resuelto.
 * Mantiene la sección de vista previa visible permanentemente con su estado (generado o no),
 * botón de acción contextual y métricas consolidadas.
 */
export function ConfirmationStep({
  formState,
  previewData,
  isPreviewing,
  onResolve,
  onViewPreview,
}: ConfirmationStepProps) {
  const personsCount = previewData ? previewData.persons.length : 0;
  const accountsCount = previewData ? previewData.accounts.length : 0;
  const accessCount = previewData
    ? previewData.expectedRowsTotal
    : 0;
  const connectorsCount = previewData ? previewData.connectors.length : 0;
  const scheduledStart = formState.recurrence.startLocal;
  const executionDate = formState.executionMode === 'RunNow'
    ? 'Al ejecutar'
    : scheduledStart
      ? `${formatUtcInSystemTimeZone(scheduledStart.slice(0, 10), 'UTC')}, ${scheduledStart.slice(11, 16)}`
      : '-';

  return (
    <div className="flex flex-col gap-6">
      {/* Sección permanente de estado de Vista Previa */}
      <EmptyState
        size="md"
        icon={<FileCheck className="size-8 stroke-1" />}
        iconTone={previewData ? 'success' : 'neutral'}
        title={previewData ? 'Vista previa generada' : 'Vista previa no generada'}
        description={
          previewData
            ? 'El alcance consolidado de identidades, cuentas y accesos fue resuelto contra la base de auditoría.'
            : 'El alcance consolidado de identidades, cuentas y accesos se calculará al resolver la campaña contra la base de auditoría.'
        }
        action={(onResolve || onViewPreview) && (
          <Button
            variant="outline"
            size="sm"
            onClick={previewData ? (onViewPreview ?? onResolve) : onResolve}
            disabled={isPreviewing}
          >
            {previewData ? (
              <>
                <Eye className="size-3.5 mr-1 text-secondary-color" />
                Ver vista previa
              </>
            ) : (
              <>
                <Sparkles className="size-3.5 mr-1 text-secondary-color" />
                {isPreviewing ? 'Generando...' : 'Generar vista previa'}
              </>
            )}
          </Button>
        )}
      />

      {/* 4 KPIs Consolidados cuando ya está generado el preview */}
      {previewData && (
        <div className="grid grid-cols-2 md:grid-cols-4 gap-3 animate-in fade-in duration-150">
          <KpiStatCard
            className="border-soft bg-zinc-50/50 hover:bg-zinc-50 dark:hover:bg-zinc-800/30"
            title="Identidades"
            value={String(personsCount)}
            description={
              <span>
                {formState.organizationalAll
                  ? 'Población activa total'
                  : 'Población acotada por alcance'}
              </span>
            }
          />
          <KpiStatCard
            className="border-soft bg-zinc-50/50 hover:bg-zinc-50 dark:hover:bg-zinc-800/30"
            title="Cuentas"
            value={String(accountsCount)}
            description={
              <span className="text-secondary-color">Asociadas a identidades activas</span>
            }
          />
          <KpiStatCard
            className="border-soft bg-zinc-50/50 hover:bg-zinc-50 dark:hover:bg-zinc-800/30"
            title="Accesos"
            value={String(accessCount)}
            description={<span>Permisos y roles auditables</span>}
          />
          <KpiStatCard
            className="border-soft bg-zinc-50/50 hover:bg-zinc-50 dark:hover:bg-zinc-800/30"
            title="Conectores"
            value={String(connectorsCount)}
            description={
              <span className="text-secondary-color font-medium text-[11px]">
                Conectores encontrados
              </span>
            }
          />
        </div>
      )}

      {/* Resumen de Configuración y Dimensiones */}
      <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
        <div className="p-4 rounded-xl border border-soft bg-zinc-50/40 flex flex-col gap-2">
          <span className="text-xs font-bold text-primary-color">Resumen de Parámetros</span>
          <div className="flex items-center justify-between text-xs py-1 border-b border-soft">
            <span className="text-secondary-color">Nombre:</span>
            <span className="font-semibold text-primary-color truncate max-w-[200px]">
              {formState.campaignName || '-'}
            </span>
          </div>
          <div className="flex items-center justify-between text-xs py-1 border-b border-soft">
            <span className="text-secondary-color">Responsable:</span>
            <span className="font-semibold text-primary-color">
              {formState.owner?.name || 'Sin asignar'}
            </span>
          </div>
          <div className="flex items-center justify-between text-xs py-1 border-b border-soft">
            <span className="text-secondary-color">Fecha de ejecución:</span>
            <span className="font-semibold text-primary-color">
              {executionDate}
            </span>
          </div>
          <div className="flex items-center justify-between text-xs py-1 border-b border-soft">
            <span className="text-secondary-color">Criterio Cierre:</span>
            <span className="font-semibold text-primary-color">
              {formState.requireFullDecision ? 'Decisión Completa' : 'Parcial'}
            </span>
          </div>
          <div className="flex items-center justify-between text-xs py-1">
            <span className="text-secondary-color">Modo:</span>
            <Pill size="xs" variant="default">
              {formState.executionMode === 'RunNow' ? 'Inmediato' : 'Programado'}
            </Pill>
          </div>
        </div>

        <div className="p-4 rounded-xl border border-soft bg-zinc-50/40 flex flex-col gap-2">
          <span className="text-xs font-bold text-primary-color">Dimensiones a evaluar</span>
          <div className="flex items-center justify-between text-xs py-1 border-b border-soft">
            <span className="text-secondary-color">Origen:</span>
            <span className="font-semibold text-primary-color">
              {formState.organizationalAll
                ? 'Toda la población activa'
                : `${formState.organizationalDimensions.length} dimensiones`}
            </span>
          </div>
          <div className="flex items-center justify-between text-xs py-1 border-b border-soft">
            <span className="text-secondary-color">Alcance Técnico:</span>
            <span className="font-semibold text-primary-color">
              {formState.technicalAll
                ? 'Todo el catálogo activo'
                : `${formState.technicalDimensions.length} dimensiones`}
            </span>
          </div>
          <div className="flex items-center justify-between text-xs py-1">
            <span className="text-secondary-color">Orientación:</span>
            <span className="text-xs text-secondary-color">
              {formState.orientation === 'OrganizationalToTechnical'
                ? 'Organizativo → Técnico'
                : 'Técnico → Organizativo'}
            </span>
          </div>
        </div>
      </div>
    </div>
  );
}
