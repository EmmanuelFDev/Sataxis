import { useResourcePermission } from '@/features/auth/AuthContext';
import { useMemo } from 'react';
import { useLocation } from 'react-router-dom';
import { ShieldAlert } from 'lucide-react';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
import { RememberedViewStateScope } from '@/shared/hooks/useRememberedViewState';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { useCertificationRunQuery } from '@/features/certification-process/hooks/useCertificationRunQuery';
import { AccessDeviationsCatalog } from '../components/AccessDeviationsCatalog';
import { AccessDeviationsKpis } from '../components/AccessDeviationsKpis';
import { AccessPolicyExceptionsCatalog } from '../components/AccessPolicyExceptionsCatalog';
import { useAccessDeviationsPage } from '../hooks/useAccessDeviationsPage';
import {
  readAccessDeviationsRouteState,
  type AccessDeviationsTab,
} from '../domain/accessDeviationsNavigation';

export function AccessDeviationsPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps = {}) {
  const canReadDeviations = useResourcePermission('AccessDeviation.Read');
  const canReadExceptions = useResourcePermission('AccessPolicyException.Read');
  if (!canReadDeviations && !canReadExceptions) return <PageContainer><p role="status">No tenés permiso para consultar Desvíos de acceso.</p></PageContainer>;
  return (
    <RememberedViewStateScope>
      <AccessDeviationsPageContent pageSize={pageSize} canReadDeviations={canReadDeviations} canReadExceptions={canReadExceptions} />
    </RememberedViewStateScope>
  );
}

function AccessDeviationsPageContent({ pageSize, canReadDeviations, canReadExceptions }: Required<PageSizeProps> & {
  canReadDeviations: boolean;
  canReadExceptions: boolean;
}) {
  const location = useLocation();
  const navigateEntity = useEntityNavigation();
  const navigationState = useMemo(
    () => readAccessDeviationsRouteState(location.state),
    [location.state],
  );
  const activeTab: AccessDeviationsTab = canReadDeviations && (!canReadExceptions || navigationState?.tab !== 'exceptions')
    ? 'deviations' : 'exceptions';
  const runId = activeTab === 'deviations' ? navigationState?.runId ?? null : null;
  const selectedDeviationId = activeTab === 'deviations'
    ? navigationState?.deviationId ?? null
    : null;
  const selectedExceptionId = activeTab === 'exceptions'
    ? navigationState?.exceptionId ?? null
    : null;
  const hasOpenDetail = Boolean(
    navigationState?.deviationId || navigationState?.exceptionId,
  );
  const runScopeQuery = useCertificationRunQuery(runId, { includeDetail: false });
  const deviationsController = useAccessDeviationsPage({
    deviationIds: runId ? undefined : navigationState?.deviationIds,
    runId: runId ? String(runId) : undefined,
    view: navigationState?.view ?? (runId ? 'history' : 'pending'),
    initialPageSize: pageSize,
    enabled: activeTab === 'deviations',
  });

  const clearExecutionFilter = () => {
    navigateEntity({
      strategy: 'state',
      selection: [
        ['runId', null],
        ['runName', null],
        ['deviationIds', null],
        ['deviationId', null],
        ['exceptionId', null],
      ],
      detailHistory: {
        scope: 'access-deviations:detail',
        open: false,
        currentOpen: hasOpenDetail,
        closeBehavior: 'replace',
      },
    });
  };

  const selectDeviation = (deviationId: string | number) => {
    navigateEntity({
      strategy: 'state',
      selection: [['tab', 'deviations'], ['deviationId', deviationId], ['exceptionId', null]],
      detailHistory: {
        scope: 'access-deviations:detail',
        open: true,
        currentOpen: hasOpenDetail,
      },
    });
  };

  const closeDeviation = () => {
    navigateEntity({
      strategy: 'state',
      selection: [['deviationId', null]],
      detailHistory: {
        scope: 'access-deviations:detail',
        open: false,
        currentOpen: hasOpenDetail,
      },
    });
  };

  const selectException = (exceptionId: string | number) => {
    navigateEntity({
      strategy: 'state',
      selection: [['tab', 'exceptions'], ['exceptionId', exceptionId], ['deviationId', null]],
      detailHistory: {
        scope: 'access-deviations:detail',
        open: true,
        currentOpen: hasOpenDetail,
      },
    });
  };

  const closeException = () => {
    navigateEntity({
      strategy: 'state',
      selection: [['exceptionId', null]],
      detailHistory: {
        scope: 'access-deviations:detail',
        open: false,
        currentOpen: hasOpenDetail,
      },
    });
  };

  const changeActiveTab = (tab: AccessDeviationsTab) => {
    navigateEntity({
      strategy: 'state',
      selection: [
        ['tab', tab],
        ['deviationId', null],
        ['exceptionId', null],
      ],
      detailHistory: {
        scope: 'access-deviations:detail',
        open: false,
        currentOpen: hasOpenDetail,
        closeBehavior: 'replace',
      },
    });
  };

  return (
    <PageContainer>
      <PageHeader
        BorderBottom={false}
        icon={(
          <UserCardIconBadge
            icon={<ShieldAlert size={20} />}
            textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
            bgColor="bg-[#e4eafd]"
          />
        )}
        title={activeTab === 'deviations' ? 'Desvíos detectados' : 'Excepciones de acceso'}
        description="Seguimiento de desvíos de accesos y cuentas, detecciones históricas y excepciones de política."
        actions={canReadDeviations && canReadExceptions && (
          <PillGroup
            variant="segmented"
            maxVisible={0}
            wrap={false}
            groups={{
              id: 'access-deviations-tab',
              value: activeTab,
              onChange: value => changeActiveTab(value as AccessDeviationsTab),
              options: [
                { value: 'deviations', label: 'Desvíos' },
                { value: 'exceptions', label: 'Excepciones' },
              ],
            }}
          />
        )}
      />

      {activeTab === 'deviations' && <div className="px-2">
        <AccessDeviationsKpis
          kpis={deviationsController.kpis}
          isLoading={deviationsController.isLoading}
          view={deviationsController.view}
        />
      </div>}
      <div className="flex min-h-0 flex-1 flex-col overflow-hidden px-1 pt-0">
        {activeTab === 'deviations' ? (
          <>
            <Tabs value={deviationsController.view}
              onValueChange={view => navigateEntity({ strategy: 'state', selection: [['view', view], ['deviationId', null]] })}
              className="flex-none pt-0" headerClassName="mb-2 px-2 mt-[-5px]" contentClassName="hidden">
              <Tab name="pending" label="Pendientes">{null}</Tab>
              <Tab name="history" label="Detecciones acumuladas">{null}</Tab>
            </Tabs>
            <AccessDeviationsCatalog
              controller={{
                ...deviationsController,
                isLoading: deviationsController.isLoading || Boolean(runId && runScopeQuery.loading),
              }}
              selectedDeviationId={selectedDeviationId}
              onSelectDeviation={selectDeviation}
              onCloseDeviation={closeDeviation}
              executionFilter={runId
                ? {
                  name: runScopeQuery.run?.campaignName
                    ?? navigationState?.runName
                    ?? 'Ejecución seleccionada',
                  deviationCount: runScopeQuery.run?.deviationCount ?? navigationState?.deviationIds?.length ?? 0,
                  onClear: clearExecutionFilter,
                }
                : undefined}
            />
          </>
        ) : (
          <AccessPolicyExceptionsCatalog
            initialPageSize={pageSize}
            selectedExceptionId={selectedExceptionId}
            onSelectException={selectException}
            onCloseException={closeException}
          />
        )}
      </div>
    </PageContainer>
  );
}
