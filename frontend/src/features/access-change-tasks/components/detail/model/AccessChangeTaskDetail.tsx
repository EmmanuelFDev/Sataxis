import { getDerivedFailureCounts } from '@/features/worker-operations/domain/workerOperationStatus';
import { useHistoryEntryViewState } from '@/shared/hooks/useHistoryEntryViewState';
import { useEffect } from 'react';
import { X, Layers, GitBranch, FileText, Activity, AlertTriangle } from 'lucide-react';
import { Tab } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import { DetailPanelError } from '@/shared/ui/SplitLayout/DetailPanelError';
import { DetailPanelLoading } from '@/shared/ui/SplitLayout/DetailPanelLoading';
import { DetailHeader } from '@/shared/ui/DetailHeader/DetailHeader';
import { CopyButton } from '@/shared/ui/Buttons/CopyButton';
import type { AccessChangeTask } from '../../../domain/accessChangeTask.types';
import { useAccessChangeTaskDetailQuery } from '../../../hooks/useAccessChangeTaskDetailQuery';
import { AccessChangeTaskActionsMenu } from '../../model/AccessChangeTaskActionsMenu';
import { AccessChangeTaskStats } from './AccessChangeTaskStats';
import { AccessChangeTaskSummaryTab } from './AccessChangeTaskSummaryTab';
import { AccessChangeTaskImpactTab } from './AccessChangeTaskImpactTab';
import { AccessChangeTaskResultTab } from './AccessChangeTaskResultTab';
import { AccessChangeTaskEventsTab } from './AccessChangeTaskEventsTab';
import { AccessChangeTaskFailuresTab } from './AccessChangeTaskFailuresTab';
import { AccessChangeTaskRetryFailuresDialog } from './AccessChangeTaskRetryFailuresDialog';
import { useAccessChangeTaskFailureRetry } from './useAccessChangeTaskFailureRetry';

export interface AccessChangeTaskDetailProps {
  taskId: string;
  initialTask?: AccessChangeTask | null;
  currentSysUserCanApprove?: boolean;
  onClose: () => void;
  onApprove?: (task: AccessChangeTask) => void;
  onReject?: (task: AccessChangeTask) => void;
  onSchedule?: (task: AccessChangeTask) => void;
  onApplyNow?: (task: AccessChangeTask) => void;
  onRevert?: (task: AccessChangeTask) => void;
  onRetryDispatch?: (task: AccessChangeTask) => void;
  onExtendExpiration?: (task: AccessChangeTask) => void;
  onAcknowledgeExpiration?: (task: AccessChangeTask) => void;
  className?: string;
}

export function AccessChangeTaskDetail(props: AccessChangeTaskDetailProps) {
  const query = useAccessChangeTaskDetailQuery(props.taskId);
  return <AccessChangeTaskDetailView {...props} query={query} />;
}

export function AccessChangeTaskDetailView({
  taskId,
  currentSysUserCanApprove = false,
  onClose,
  onApprove,
  onReject,
  onSchedule,
  onApplyNow,
  onRevert,
  onRetryDispatch,
  onExtendExpiration,
  onAcknowledgeExpiration,
  className = '',
  query,
}: AccessChangeTaskDetailProps & { query: ReturnType<typeof useAccessChangeTaskDetailQuery> }) {
  const [activeTab, setActiveTab] = useHistoryEntryViewState<'resumen' | 'errores' | 'impacto' | 'resultado' | 'eventos'>(
    `model-task:${taskId}:tab`, 'resumen', true, true,
  );
  const { data: task, isLoading, errorMessage, refetch } = query;
  const failureRetry = useAccessChangeTaskFailureRetry(taskId);
  const { attention, historical } = getDerivedFailureCounts(task?.childSummary);
  const hasDerivedFailures = attention + historical > 0;

  useEffect(() => {
    if (activeTab === 'errores' && task && !hasDerivedFailures) setActiveTab('resumen');
  }, [activeTab, hasDerivedFailures, setActiveTab, task]);

  if (isLoading && !task) {
    return (
      <div className={`p-6 flex flex-col h-full items-center justify-center ${className}`}>
        <DetailPanelLoading message="Cargando detalle del cambio de modelo..." />
      </div>
    );
  }

  if (!task) {
    return (
      <div className={`p-6 flex flex-col h-full ${className}`}>
        <header className="flex items-center justify-between pb-4 mb-4 border-b border-soft shrink-0">
          <h3 className="text-sm font-semibold text-primary-color">Detalle de la tarea</h3>
          <button
            type="button"
            onClick={onClose}
            className="p-1 rounded text-secondary-color hover:text-primary-color cursor-pointer"
            aria-label="Cerrar detalle"
          >
            <X className="w-4 h-4" />
          </button>
        </header>
        <div className="flex-1 flex items-center justify-center">
          <DetailPanelError message={errorMessage || 'La tarea solicitada no existe o no está disponible.'}
            onRetry={() => void refetch()} />
        </div>
      </div>
    );
  }

  return (
    <div className={`flex flex-col h-full bg-background ${className}`}>
      {failureRetry.retryPlan && (
        <AccessChangeTaskRetryFailuresDialog
          taskId={task.id}
          plan={failureRetry.retryPlan}
          onClose={failureRetry.closeDialog}
          onCompleted={failureRetry.complete}
        />
      )}
      {/* Cabecera del Drawer */}
      <DetailHeader>
        <DetailHeader.Top>
          <DetailHeader.Identity>
            <DetailHeader.Avatar
              gradient="from-indigo-600 via-sky-600 to-cyan-600"
            />
            <DetailHeader.Headings>
              <DetailHeader.Title>
                <span>{task.displayTitle}</span>
              </DetailHeader.Title>

              <DetailHeader.Subtitle>
                <div className="flex items-center gap-1.5 whitespace-nowrap">
                  <span>{task.operationTranslated} · {task.displayEntity || 'Modelo'}</span>
                  <span>·</span>
                  <span className="font-mono text-xs select-text">{task.id}</span>
                  <CopyButton
                    text={task.id}
                    label="Copiar ID público"
                    copiedLabel="Copiado"
                    showText={false}
                    tooltipText="Copiar ID público"
                    size="xs"
                    className="!border-0 !bg-transparent !p-0.5"
                  />
                </div>
              </DetailHeader.Subtitle>
            </DetailHeader.Headings>
          </DetailHeader.Identity>

          <DetailHeader.Actions>
            <AccessChangeTaskActionsMenu
              task={task}
              currentSysUserCanApprove={currentSysUserCanApprove}
              onApprove={onApprove}
              onReject={onReject}
              onSchedule={onSchedule}
              onApplyNow={onApplyNow}
              onRevert={onRevert}
              onRetryDispatch={onRetryDispatch}
              onRetryDerivedFailures={() => void failureRetry.prepare()}
              onExtendExpiration={onExtendExpiration}
              onAcknowledgeExpiration={onAcknowledgeExpiration}
            />
          </DetailHeader.Actions>
        </DetailHeader.Top>

        <DetailHeader.Kpis>
          <AccessChangeTaskStats task={task} showIcons />
        </DetailHeader.Kpis>
      </DetailHeader>

      {/* Tabs del Drawer */}
      <div className="flex-1 min-h-0 flex flex-col overflow-hidden pb-2">
        <DrawerTabs
          className="mx-0 h-full"
          contentClassName="flex-1 min-h-0 flex flex-col overflow-y-auto"
          resetOnOpen={false}
          value={activeTab}
          onValueChange={(val) => setActiveTab(val as typeof activeTab)}
        >
          <Tab
            name="resumen"
            label="Resumen"
            icon={<Layers className="w-3.5 h-3.5" />}
          >
            <AccessChangeTaskSummaryTab task={task} onOpenErrors={() => setActiveTab('errores')} />
          </Tab>

          {hasDerivedFailures && (
            <Tab
              name="errores"
              label={attention > 0 ? `Errores (${attention})` : `Errores históricos (${historical})`}
              icon={<AlertTriangle className="w-3.5 h-3.5" />}
            >
              {activeTab === 'errores' && (
                <AccessChangeTaskFailuresTab
                  task={task}
                  preparingRetryTarget={failureRetry.preparingTarget}
                  onRetryAll={() => void failureRetry.prepare()}
                  onRetryOne={(failureId) => void failureRetry.prepare(failureId)}
                />
              )}
            </Tab>
          )}

          <Tab
            name="impacto"
            label="Impacto y secuencia"
            icon={<GitBranch className="w-3.5 h-3.5" />}
          >
            <AccessChangeTaskImpactTab task={task} />
          </Tab>

          <Tab
            name="resultado"
            label="Solicitud y resultado"
            icon={<FileText className="w-3.5 h-3.5" />}
          >
            <AccessChangeTaskResultTab task={task} />
          </Tab>

          <Tab
            name="eventos"
            label="Eventos"
            icon={<Activity className="w-3.5 h-3.5" />}
          >
            {activeTab === 'eventos' && (
              <AccessChangeTaskEventsTab taskId={task.id} />
            )}
          </Tab>
        </DrawerTabs>
      </div>
    </div>
  );
}
