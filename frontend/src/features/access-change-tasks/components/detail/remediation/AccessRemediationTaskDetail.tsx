import { ChangeReviewSection } from '@/shared/governed-operations/ChangeReviewSection';
import { CopyButton } from '@/shared/ui/Buttons/CopyButton';
import { DetailHeader } from '@/shared/ui/DetailHeader/DetailHeader';
import { DetailPanelError } from '@/shared/ui/SplitLayout/DetailPanelError';
import { DetailPanelLoading } from '@/shared/ui/SplitLayout/DetailPanelLoading';
import { Tab } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import { Activity, FileText, Layers, ShieldCheck, X } from 'lucide-react';
import { useHistoryEntryViewState } from '@/shared/hooks/useHistoryEntryViewState';
import type {
  AccessRemediationActionKind,
  AccessRemediationTask,
} from '../../../domain/accessRemediationTask.types';
import { useAccessRemediationTaskDetailQuery } from '../../../hooks/useAccessRemediationTaskDetailQuery';
import { AccessRemediationTaskActionsMenu } from '../../remediation/AccessRemediationTaskActionsMenu';
import { AccessRemediationEventsTab } from './AccessRemediationEventsTab';
import { AccessRemediationGovernanceTab } from './AccessRemediationGovernanceTab';
import { AccessRemediationResultTab } from './AccessRemediationResultTab';
import { AccessRemediationSummaryTab } from './AccessRemediationSummaryTab';
import { AccessRemediationTaskStats } from './AccessRemediationTaskStats';

export interface AccessRemediationTaskDetailProps {
  taskId: string;
  initialTask?: AccessRemediationTask | null;
  onClose: () => void;
  onAction?: (action: AccessRemediationActionKind, task: AccessRemediationTask) => void;
  className?: string;
  readOnly?: boolean;
}

export function AccessRemediationTaskDetail(props: AccessRemediationTaskDetailProps) {
  const query = useAccessRemediationTaskDetailQuery(props.taskId);
  return <AccessRemediationTaskDetailView {...props} query={query} />;
}

export function AccessRemediationTaskDetailView({
  taskId,
  onClose,
  onAction,
  className = '',
  readOnly = false,
  query,
}: AccessRemediationTaskDetailProps & { query: ReturnType<typeof useAccessRemediationTaskDetailQuery> }) {
  const [activeTab, setActiveTab] = useHistoryEntryViewState<'resumen' | 'gobierno' | 'resultado' | 'eventos'>(
    `access-task:${taskId}:tab`, 'resumen', true, true,
  );
  const { data: task, isLoading, errorMessage, refetch } = query;

  if (isLoading && !task) {
    return (
      <div className={`p-6 flex flex-col h-full items-center justify-center ${className}`}>
        <DetailPanelLoading message="Cargando detalle de la operación de acceso..." />
      </div>
    );
  }

  if (!task) {
    return (
      <div className={`p-6 flex flex-col h-full ${className}`}>
        <header className="flex items-center justify-between pb-4 mb-4 border-b border-soft shrink-0">
          <h3 className="text-sm font-semibold text-primary-color">Detalle de la operación</h3>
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
          <DetailPanelError message={errorMessage || 'La operación de acceso no existe o no está disponible.'}
            onRetry={() => void refetch()} />
        </div>
      </div>
    );
  }

  const actionTitle = task.operationLabel;

  return (
    <div className={`flex flex-col h-full bg-background ${className}`}>
      {/* Cabecera del Drawer */}
      <DetailHeader>
        <DetailHeader.Top>
          <DetailHeader.Identity>
            <DetailHeader.Avatar
              gradient="from-emerald-600 via-teal-600 to-cyan-600"
            />
            <DetailHeader.Headings>
              <DetailHeader.Title>
                <span>{actionTitle}</span>
              </DetailHeader.Title>

              <DetailHeader.Subtitle>
                <div className="flex items-center gap-1.5 whitespace-nowrap">
                  <span>#{task.taskNumber}</span>
                  <span>·</span>
                  <span>{task.person || 'Sin identidad'} ({task.account || 'Sin cuenta'})</span>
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

          {!readOnly && <DetailHeader.Actions>
            <AccessRemediationTaskActionsMenu
              task={task}
              onAction={onAction}
            />
          </DetailHeader.Actions>}
        </DetailHeader.Top>

        <DetailHeader.Kpis>
          <AccessRemediationTaskStats task={task} showIcons />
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
            <div>
              {task.changeContext && <ChangeReviewSection context={task.changeContext} />}
              <AccessRemediationSummaryTab task={task} />
            </div>
          </Tab>

          <Tab
            name="gobierno"
            label="Gobierno y ejecución"
            icon={<ShieldCheck className="w-3.5 h-3.5" />}
          >
            <div>
              <AccessRemediationGovernanceTab task={task} />
            </div>
          </Tab>

          <Tab
            name="resultado"
            label="Solicitud y resultado"
            icon={<FileText className="w-3.5 h-3.5" />}
          >
            <div>
              <AccessRemediationResultTab task={task} />
            </div>
          </Tab>

          <Tab
            name="eventos"
            label="Eventos"
            icon={<Activity className="w-3.5 h-3.5" />}
          >
            <div>
              {activeTab === 'eventos' && (
                <AccessRemediationEventsTab taskId={task.id} />
              )}
            </div>
          </Tab>
        </DrawerTabs>
      </div>
    </div>
  );
}
