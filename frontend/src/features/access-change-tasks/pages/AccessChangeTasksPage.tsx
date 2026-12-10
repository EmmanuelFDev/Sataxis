import { useResourcePermission } from '@/features/auth/AuthContext';
import { useState } from 'react';
import { Layers, ShieldCheck, Workflow } from 'lucide-react';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { Tabs, Tab } from '@/shared/ui/Tabs/Tabs';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import { RememberedViewStateScope } from '@/shared/hooks/useRememberedViewState';
import { useAccessChangeTaskRouteSelection, type AccessChangeTaskTab } from '../hooks/useAccessChangeTaskRouteSelection';
import { ACCESS_CHANGE_TASK_TAB_LABELS } from '../domain/accessChangeTasksNavigation';
import { useAccessChangeTasksRealtime } from '../hooks/useAccessChangeTasksRealtime';
import { useAccessChangeTasksQuery } from '../hooks/useAccessChangeTasksQuery';
import { useAccessChangeTaskGovernanceQuery } from '../hooks/useAccessChangeTaskGovernanceQuery';
import { useAccessRemediationTasksQuery } from '../hooks/useAccessRemediationTasksQuery';
import { AccessChangeTasksKpis } from '../components/overview/AccessChangeTasksKpis';
import { AccessChangeTasksCatalog } from '../components/model/AccessChangeTasksCatalog';
import { AccessRemediationTasksCatalog } from '../components/remediation/AccessRemediationTasksCatalog';
import type { PageSizeProps } from '@/shared/pagination';

export function AccessChangeTasksPage({ pageSize = 20 }: PageSizeProps) {
  const canRead = useResourcePermission('ChangeTask.Read');
  if (!canRead) return <PageContainer><p role="status">No tenés permiso para consultar Tareas de cambios.</p></PageContainer>;
  return <AccessChangeTasksContent pageSize={pageSize} />;
}

function AccessChangeTasksContent({ pageSize }: Required<PageSizeProps>) {
  const { data: systemTimeZone } = useSystemTimeZone();
  const businessTimeZone = systemTimeZone?.ianaId ?? 'UTC';

  const {
    activeTab,
    selection,
    selectTab,
    selectItem,
    clearSelection,
  } = useAccessChangeTaskRouteSelection();

  // Status filters driven by KPI clicks or initial state
  const [modelStatusFilter, setModelStatusFilter] = useState('');
  const [remediationStatusFilter, setRemediationStatusFilter] = useState('');

  const selectedModelId = selection?.kind === 'model' ? selection.id : null;
  const selectedRemediationId =
    selection?.kind === 'remediation' ? selection.id : null;

  const handleSelectModelTask = (id: string | null) => {
    if (id) selectItem('model', id);
    else clearSelection();
  };

  const handleSelectRemediationTask = (id: string | null) => {
    if (id) selectItem('access', id);
    else clearSelection();
  };

  // Realtime subscription with selected IDs for invalidation
  useAccessChangeTasksRealtime({
    selectedModelTaskId: selectedModelId,
    selectedRemediationTaskId: selectedRemediationId,
  });

  // Sólo consultar los indicadores de la familia que está visible.
  const modelQuery = useAccessChangeTasksQuery({
    page: 1,
    pageSize: 1,
    status: modelStatusFilter,
  }, { enabled: activeTab === 'model' });

  const remediationQuery = useAccessRemediationTasksQuery({
    page: 1,
    pageSize: 1,
    status: remediationStatusFilter,
  }, { enabled: activeTab === 'access' });
  const governanceQuery = useAccessChangeTaskGovernanceQuery();

  const modelTotals = modelQuery.data?.totals;
  const remediationTotals = remediationQuery.data?.totals;

  return (
    <RememberedViewStateScope>
      <PageContainer>
        <PageHeader
          BorderBottom={false}
          title="Tareas de cambios"
          description="Gobierno, ejecución y verificación de cambios y operaciones."
          icon={
            <IconBadge
              icon={<Workflow size={20} />}
              textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
              bgColor="bg-[#e4eafd]"
              className="shrink-0 rounded-lg"
            />
          }
        />

        <div className='px-4'>
          {/* KPI Strip unificado */}
          <AccessChangeTasksKpis
            view={activeTab}
            modelTotals={modelTotals}
            remediationTotals={remediationTotals}
            isLoading={activeTab === 'model' ? modelQuery.isLoading : remediationQuery.isLoading}
            onFilterModelStatus={(st) => setModelStatusFilter(st)}
            onFilterRemediationStatus={(st) => setRemediationStatusFilter(st)}
          />
        </div>

        {/* Contenedor de Tabs y Catálogos */}
        <div className="flex-1 min-h-0 flex flex-col mt-0">
          <Tabs
            value={activeTab}
            onValueChange={(val) => selectTab(val as AccessChangeTaskTab)}
            className="h-full flex flex-col mb-0"
            headerClassName='px-2 mx-0'
            contentClassName="flex-1 min-h-0 flex flex-col pt-3"
          >
            <Tab
              name="model"
              label={ACCESS_CHANGE_TASK_TAB_LABELS.model}
              icon={<Layers className="size-4" />}
            >
              <div className="h-full flex flex-col">
                <AccessChangeTasksCatalog
                  initialPageSize={pageSize}
                  initialStatusFilter={modelStatusFilter}
                  selectedTaskId={selectedModelId}
                  onSelectTask={handleSelectModelTask}
                  businessTimeZone={businessTimeZone}
                  currentSysUserCanApprove={governanceQuery.data?.currentSysUserCanApprove === true}
                />
              </div>
            </Tab>

            <Tab
              name="access"
              label={ACCESS_CHANGE_TASK_TAB_LABELS.access}
              icon={<ShieldCheck className="size-4" />}
            >
              <div className="h-full flex flex-col">
                <AccessRemediationTasksCatalog
                  initialPageSize={pageSize}
                  initialStatusFilter={remediationStatusFilter}
                  selectedTaskId={selectedRemediationId}
                  onSelectTask={handleSelectRemediationTask}
                  businessTimeZone={businessTimeZone}
                />
              </div>
            </Tab>
          </Tabs>
        </div>
      </PageContainer>
    </RememberedViewStateScope>
  );
}

export default AccessChangeTasksPage;
