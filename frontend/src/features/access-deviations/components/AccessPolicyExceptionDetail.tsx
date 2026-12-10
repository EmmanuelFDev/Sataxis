import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { Ban, Clock3, ExternalLink } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { Pill } from '@/shared/ui/Pill/Pill';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { workerOperationNavigation } from '@/features/worker-operations/domain/workerOperationsNavigation';
import { accessModelChangeTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import type { AccessPolicyException } from '../domain/accessPolicyExceptionTypes';
import {
  accessPolicyExceptionLifecycleLabel,
  accessPolicyExceptionLifecycleTone,
} from '../domain/accessPolicyExceptionPresentation';

export interface AccessPolicyExceptionDetailProps {
  item: AccessPolicyException;
  busy: boolean;
  revokeReady: boolean;
  onRevoke: (item: AccessPolicyException) => Promise<boolean>;
}

function TaskLink({ taskId, children, target = 'model' }: {
  taskId: string;
  children: string;
  target?: 'model' | 'worker';
}) {
  return (
    <Link
      {...(target === 'worker' ? workerOperationNavigation(taskId) : accessModelChangeTaskNavigation(taskId))}
      className="inline-flex items-center gap-1 text-xs font-medium text-blue-600 hover:underline"
    >
      <ExternalLink className="size-3.5" />
      {children}
    </Link>
  );
}

function DetailSection({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="flex flex-col gap-3 border-t border-soft pt-5 first:border-t-0 first:pt-0">
      <h3 className="text-sm font-semibold text-primary-color">{title}</h3>
      {children}
    </section>
  );
}

function DetailValue({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="flex min-w-0 flex-col gap-0.5 py-1">
      <dt className="text-xs font-medium text-secondary-color">{label}</dt>
      <dd className="break-words text-sm font-medium text-primary-color">{children ?? '—'}</dd>
    </div>
  );
}

export function AccessPolicyExceptionDetail({
  item,
  busy,
  revokeReady,
  onRevoke,
}: AccessPolicyExceptionDetailProps) {
  const governedWorkActive = (item.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  const revokeDisabled = !revokeReady || !item.canRevoke || governedWorkActive || busy;

  return (
    <div className="flex h-full min-h-0 flex-col gap-5 overflow-y-auto p-6 pt-4">
      <div className="flex flex-col gap-2">
        <div className="flex flex-wrap items-center gap-2">
          <Pill size="xs" variant="slate" showIcon glowColor={accessPolicyExceptionLifecycleTone(item)}>
            {accessPolicyExceptionLifecycleLabel(item)}
          </Pill>
        </div>
        <p className="text-xs text-secondary-color">Información de solo lectura de la excepción seleccionada.</p>
      </div>

      <OperationalAlerts
        governedOperations={item.governedOperations ?? []}
        pendingOperations={item.pendingOperations}
      />

      <DetailSection title="Excepción">
        <dl className="grid grid-cols-1 gap-x-6 gap-y-3 sm:grid-cols-2">
          <div className="sm:col-span-2">
            <DetailValue label="Justificación">{item.justification || 'Sin justificación'}</DetailValue>
          </div>
          <DetailValue label="Vencimiento">
            <span className="inline-flex items-center gap-2">
                <Clock3 className="size-4 text-secondary-color" />
                <DateCell value={item.expiresAt} />
            </span>
          </DetailValue>
          <DetailValue label="Estado de aplicación">
            {item.isEffective ? 'Efectiva' : 'No efectiva'}
          </DetailValue>
        </dl>
      </DetailSection>

      {(item.changeTaskId || item.reconciliationTaskId || item.expirationReconciliationTaskId) && (
        <DetailSection title="Trazabilidad">
          <div className="flex flex-col items-start gap-2">
              {item.changeTaskId && <TaskLink taskId={item.changeTaskId}>Ir a tarea gobernada</TaskLink>}
              {item.reconciliationTaskId && <TaskLink taskId={item.reconciliationTaskId}>Ir a reconciliación</TaskLink>}
              {item.expirationReconciliationTaskId && (
                <TaskLink target="worker" taskId={item.expirationReconciliationTaskId}>Ir a trabajo de vencimiento</TaskLink>
              )}
          </div>
        </DetailSection>
      )}

      <DetailSection title="Acciones">
          <div className="flex items-center justify-between gap-3 rounded-lg border border-soft bg-muted/20 p-3">
            <div>
              <p className="text-sm font-medium text-primary-color">Revocar excepción</p>
              <p className="text-xs text-secondary-color">
                {item.revokeBlockReason || 'La revocación se procesará de acuerdo con la política vigente.'}
              </p>
            </div>
            <Button
              size="sm"
              variant="destructive"
              disabled={revokeDisabled}
              onClick={() => void onRevoke(item)}
            >
              <Ban className="size-4" />
              {busy ? 'Revocando...' : 'Revocar'}
            </Button>
          </div>
      </DetailSection>
    </div>
  );
}
