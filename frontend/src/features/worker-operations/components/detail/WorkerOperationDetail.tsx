import { useResourcePermission } from '@/features/auth/AuthContext';
import { ChangeReviewSection } from '@/shared/governed-operations/ChangeReviewSection';
import { CopyButton } from '@/shared/ui/Buttons/CopyButton';
import { DetailHeader } from '@/shared/ui/DetailHeader/DetailHeader';
import { DetailPanelError } from '@/shared/ui/SplitLayout/DetailPanelError';
import { DetailPanelLoading } from '@/shared/ui/SplitLayout/DetailPanelLoading';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { SplitHeaderButton } from '@/shared/ui/SplitLayout/SplitHeaderButton';
import { Tab } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import { Activity, ArrowLeft, FileText, GitBranch, Layers, X } from 'lucide-react';
import type React from 'react';
import { useHistoryEntryViewState } from '@/shared/hooks/useHistoryEntryViewState';
import type { WorkerQueueItem } from '../../domain/workerOperation.types';
import { translateQueueName, workerOperationTitle } from '../../domain/workerOperationPresentation';
import { WorkerOperationActionsMenu } from '../queue/WorkerOperationActionsMenu';
import { WorkerOperationEventsTab } from './WorkerOperationEventsTab';
import { WorkerOperationFlowTab } from './WorkerOperationFlowTab';
import { WorkerOperationResultTab } from './WorkerOperationResultTab';
import { WorkerOperationStats } from './WorkerOperationStats';
import { WorkerOperationSummaryTab } from './WorkerOperationSummaryTab';
import { useNavigate } from 'react-router-dom';
import { resolveWorkerOperationalTaskLink } from '../WorkerOperationalTaskLink';

export interface WorkerOperationDetailProps {
  item: WorkerQueueItem | null;
  isLoading?: boolean;
  error?: string | null;
  onBack: () => void;
  onClose: () => void;
  onPause?: (item: WorkerQueueItem) => void;
  onResume?: (item: WorkerQueueItem) => void;
  onRetry?: (item: WorkerQueueItem) => void;
  onCancel?: (item: WorkerQueueItem) => void;
  onObserve?: (item: WorkerQueueItem) => void;
  onCloseAdministrative?: (item: WorkerQueueItem) => void;
  onRecoverOperability?: (item: WorkerQueueItem) => void;
  onResolveExternalOutcome?: (item: WorkerQueueItem) => void;
  className?: string;
}

export const WorkerOperationDetail: React.FC<WorkerOperationDetailProps> = ({
  item,
  isLoading = false,
  error = null,
  onBack,
  onClose,
  onPause,
  onResume,
  onRetry,
  onCancel,
  onObserve,
  onCloseAdministrative,
  onRecoverOperability,
  onResolveExternalOutcome,
  className = '',
}) => {
  const navigate = useNavigate();
  const canReadLogs = useResourcePermission('Worker.ReadLogs');
  const [activeTab, setActiveTab] = useHistoryEntryViewState<'resumen' | 'flujo' | 'resultado' | 'eventos'>(
    `worker-task:${item?.id ?? ''}:tab`, 'resumen', Boolean(item), true,
  );

  if (isLoading && !item) {
    return (
      <div className={`p-6 flex flex-col h-full items-center justify-center ${className}`}>
        <DetailPanelLoading message="Cargando detalle del trabajo..." />
      </div>
    );
  }

  if (!item) {
    return (
      <div className={`p-6 flex flex-col h-full ${className}`}>
        <header className="flex items-center justify-between pb-4 mb-4 border-b border-soft shrink-0">
          <h3 className="text-sm font-semibold text-primary-color">Detalle del trabajo</h3>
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
          <DetailPanelError message={error || 'El trabajo no está disponible o no existe.'} />
        </div>
      </div>
    );
  }

  return (
    <div className={`flex flex-col h-full bg-background ${className}`}>
      <SplitLayout.DetailActions>
        <SplitHeaderButton
          onClick={onBack}
          title="Atrás"
        >
          <ArrowLeft className="w-4 h-4" />
        </SplitHeaderButton>
      </SplitLayout.DetailActions>

      {/* Header componible del drawer */}
      <DetailHeader>
        <DetailHeader.Top>
          <DetailHeader.Identity>
            <DetailHeader.Avatar
              gradient="from-blue-600 via-indigo-600 to-violet-600"
            />
            <DetailHeader.Headings>
              <DetailHeader.Title>
                <span>{workerOperationTitle(item)}</span>
              </DetailHeader.Title>
              <DetailHeader.Subtitle>
                <div className="flex items-center gap-1.5 whitespace-nowrap">
                  <span>{item.queueName ? translateQueueName(item.queueName) : 'Cola de trabajo'}</span>
                  <span>·</span>
                  <span className="select-text font-mono text-xs">{item.id}</span>
                  <CopyButton
                    text={String(item.id)}
                    label="Copiar ID público"
                    copiedLabel="Copiado"
                    showText={false}
                    tooltipText="Copiar ID público"
                    size="xs"
                    className="!border-0 !bg-transparent !p-0.5"
                  />
                  {item.priority ? <span>· Prioridad {item.priority}</span> : null}
                </div>
              </DetailHeader.Subtitle>
            </DetailHeader.Headings>
          </DetailHeader.Identity>

          <DetailHeader.Actions>
            {(() => {
              const operationalTaskLink = resolveWorkerOperationalTaskLink(item.operationalTask);
              return (
                <WorkerOperationActionsMenu
                  item={item}
                  onPause={onPause}
                  onResume={onResume}
                  onRetry={onRetry}
                  onCancel={onCancel}
                  onObserve={onObserve}
                  onCloseAdministrative={onCloseAdministrative}
                  onRecoverOperability={onRecoverOperability}
                  onResolveExternalOutcome={onResolveExternalOutcome}
                  operationalTaskAction={
                    operationalTaskLink
                      ? {
                          label: operationalTaskLink.label,
                          onClick: () => navigate(operationalTaskLink.to, { state: operationalTaskLink.state }),
                        }
                      : undefined
                  }
                />
              );
            })()}
          </DetailHeader.Actions>
        </DetailHeader.Top>

        <DetailHeader.Kpis>
          <WorkerOperationStats item={item} showIcons />
        </DetailHeader.Kpis>
      </DetailHeader>

      {error && <p role="alert" className="px-4 py-2 text-sm text-secondary-color">
        No se pudo actualizar el detalle. Se conservan los últimos datos disponibles.
      </p>}
      {/* Tabs funcionales del drawer */}
      <div className="flex-1 min-h-0 flex flex-col overflow-hidden pb-2">
        <DrawerTabs
          className="mx-0 h-full"
          contentClassName="flex-1 min-h-0 flex flex-col overflow-y-auto"
          resetOnOpen={false}
          value={activeTab === 'eventos' && !canReadLogs ? 'resumen' : activeTab}
          onValueChange={(val) => setActiveTab(val as typeof activeTab)}
        >
          <Tab
            name="resumen"
            label="Resumen"
            icon={<Layers className="w-3.5 h-3.5" />}
          >
            <div>
              {item.changeContext && <ChangeReviewSection context={item.changeContext} />}
              <WorkerOperationSummaryTab item={item} />
            </div>
          </Tab>

          <Tab
            name="flujo"
            label="Flujo y dependencias"
            icon={<GitBranch className="w-3.5 h-3.5" />}
          >
            <div className="flex-1 min-h-0 flex flex-col h-full">
              <WorkerOperationFlowTab item={item} />
            </div>
          </Tab>

          <Tab
            name="resultado"
            label="Solicitud y resultado"
            icon={<FileText className="w-3.5 h-3.5" />}
          >
            <div>
              <WorkerOperationResultTab item={item} />
            </div>
          </Tab>

          {canReadLogs && <Tab
            name="eventos"
            label="Eventos"
            icon={<Activity className="w-3.5 h-3.5" />}
          >
            <div>
              {activeTab === 'eventos' && (
                <WorkerOperationEventsTab itemId={item.id} />
              )}
            </div>
          </Tab>}
        </DrawerTabs>
      </div>
    </div>
  );
};
