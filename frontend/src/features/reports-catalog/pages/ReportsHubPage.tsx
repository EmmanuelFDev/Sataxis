import { useResourcePermission } from '@/features/auth/AuthContext';
import { useMemo, useState } from 'react';
import { BarChart3, FileText, LayoutGrid, List } from 'lucide-react';
import { Navigate, useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SplitFilterBar } from '@/shared/ui/SplitLayout/components/SplitFilterBar';
import Button from '@/components/ui/AxisButton/Button';
import { EmptyState } from '@/shared/ui/EmptyState';
import { ReportCatalogError } from '../components/ReportCatalogError';
import { ReportTypeList } from '../components/ReportTypeList';
import { useReportDefinitionsQuery } from '../hooks/useReportDefinitionsQuery';
import { groupByCategory } from '../reportCatalogModel';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import { readReportsCatalogNavigationState } from '../reportsCatalogNavigation';

type ReportsHubView = 'grid' | 'list';

function hasDefinitionNavigation(value: unknown) {
  if (!value || typeof value !== 'object') return false;
  return typeof (value as { reportDefinitionId?: unknown }).reportDefinitionId === 'string';
}

export function ReportsHubPage() {
  const canRead = useResourcePermission('ReportCenter.Read');
  const canReadDefinition = useResourcePermission('ReportDefinition.Read');
  const location = useLocation();
  if (!canRead && canReadDefinition && hasDefinitionNavigation(location.state)) {
    return <Navigate replace to={{ pathname: '/reports/view', search: location.search }} state={location.state} />;
  }
  return canRead ? <AuthorizedReportsHubPage /> : (
    <PageContainer><p className="p-4 text-secondary-color">No tenés permiso para consultar el Centro de reportes.</p></PageContainer>
  );
}

function AuthorizedReportsHubPage() {
  const navigate = useNavigate();
  const location = useLocation();
  const [searchParams] = useSearchParams();
  const [search, setSearch] = useState('');
  const [view, setView] = useState<ReportsHubView>('grid');
  const reports = useReportDefinitionsQuery();
  const navigation = readReportsCatalogNavigationState(location.state);
  const hasRequestedReport = Boolean(
    navigation?.templateCode
    || navigation?.certification
    || searchParams.get('template')
    || searchParams.get('report')
    || searchParams.get('code')
    || ['campaignName', 'campaign', 'campaignId', 'certificationCampaignId', 'runId']
      .some(key => searchParams.get(key)?.trim())
    || hasDefinitionNavigation(location.state),
  );

  const groups = useMemo(() => {
    const query = normalizeSearchText(search);
    const filtered = query
      ? reports.availableTemplates.filter(report => (
        [report.name, report.description, report.category, report.code]
          .some(value => normalizeSearchText(value).includes(query))
      ))
      : reports.availableTemplates;
    return groupByCategory(filtered);
  }, [reports.availableTemplates, search]);
  const visibleReports = groups.flatMap(group => (
    group.items.map(report => ({ ...report, category: group.category }))
  ));

  if (hasRequestedReport) {
    return (
      <Navigate
        replace
        to={{ pathname: '/reports/view', search: location.search }}
        state={location.state}
      />
    );
  }

  return (
    <PageContainer>
      <PageHeader
        title="Centro de reportes"
        description="Consulte reportes de auditoría, certificación y gobierno de accesos. Configure criterios de búsqueda, selección de columnas y formatos de exportación."
        icon={<IconBadge icon={<BarChart3 size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" className="rounded-lg shrink-0" />}
      />

      <div className="flex min-h-0 flex-1 flex-col gap-2 pt-1">
        <SplitFilterBar
          hideOnMobile={false}
          filterSlot={(
            <div className="hidden sm:block">
              <PillGroup
                variant="segmented"
                wrap={false}
                groups={{
                  id: 'reports-hub-view',
                  value: view,
                  onChange: value => setView(value as ReportsHubView),
                  options: [
                    { value: 'grid', label: 'Grilla', icon: <LayoutGrid className="size-3.5" /> },
                    { value: 'list', label: 'Lista', icon: <List className="size-3.5" /> },
                  ],
                }}
              />
            </div>
          )}
          search={search}
          onSearchChange={setSearch}
          searchPlaceholder="Buscar por nombre, categoría o descripción..."
        />

        {reports.error && (
          <div className="layoutPadding-x">
            <ReportCatalogError
              error={reports.error}
              onRetry={() => void reports.refresh()}
            />
          </div>
        )}

        {!reports.error && visibleReports.length > 0 && (
          <div className="min-h-0 flex-1 overflow-y-auto sataxis-custom-scrollbar">
            <ReportTypeList
              layout={view}
              className="px-0 pb-2 pt-0"
              items={visibleReports.map(report => ({ ...report, id: report.code }))}
              onSelect={report => navigate('/reports/view', { state: { templateCode: report.id } })}
            />
          </div>
        )}

        {!reports.isLoading && !reports.error && groups.length === 0 && (
          <div className="layoutPadding-x flex flex-1">
            <EmptyState
              size="lg"
              className="w-full flex-1"
              icon={<FileText className="size-4" />}
              title="No se encontraron reportes"
              description="Intente con otro término de búsqueda, categoría o descripción."
              action={search.trim() ? (
                <Button type="button" variant="ghost" size="sm" onClick={() => setSearch('')}>
                  Limpiar búsqueda
                </Button>
              ) : undefined}
            />
          </div>
        )}
      </div>
    </PageContainer>
  );
}
