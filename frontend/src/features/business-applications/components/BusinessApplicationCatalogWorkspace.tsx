import { useCanExportReport } from '@/features/reports-catalog/hooks/useReportAccess';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { type AnyRecord } from '@/utils/display';
import { AppWindow } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useBusinessApplications } from '../context/BusinessApplicationsContext';
import { BusinessApplicationDetailWorkspace } from './BusinessApplicationDetailWorkspace';
import { BusinessApplicationDialogs } from './BusinessApplicationDialogs';
import { useBusinessApplicationColumns } from './BusinessApplicationsTable';
import { ReportExportAction } from '@/features/reports-catalog/components/ReportExportAction';
import { useReportExportRequest } from '@/features/reports-catalog/hooks/useReportExportRequest';
import { applicationListColumns } from '@/features/reports-catalog/report-columns/applicationListColumns';
import { evaluateReportExportCapabilities } from '@/features/reports-catalog/reportExportCapacity';
import { isActiveConfiguredStatus } from '@/shared/status/configuredStatus';

export function BusinessApplicationCatalogWorkspace() {
  const {
    canEditApplication,
    applicationPermissions,
    detail,
    search,
    setSearch,
    openApplication,
    createApplication,
    closeApplication,
    businessProcessMap,
    filteredApplications,
    sort,
    changeSort,
    statusFilter,
    setStatusFilter,
    page,
    setPage,
    pageSize,
    setPageSize,
    total,
    loadingList,
    refreshingList,
    loadList,
    toggleApplicationStatus,
    deleteApplication,
    statusChangingId,
    appDraft,
    savingApplication,
    loadingDetail,
    reportContext,
  } = useBusinessApplications();

  const [exportFormat, setExportFormat] = useState('EXCEL');
  const reportExport = useReportExportRequest();
  const canExportReport = useCanExportReport('LIST_APPLICATIONS');
  const exportColumns = useMemo(() => applicationListColumns.map(column => column.key), []);
  const exportCapabilities = useMemo(
    () => evaluateReportExportCapabilities(total, exportColumns.length),
    [exportColumns.length, total],
  );

  const isCreating = Boolean(appDraft && !appDraft.id);
  const navigate = async (item: AnyRecord) => {
    return openApplication(item, appDraft && canEditApplication ? 'edit' : 'view');
  };
  const columns = useBusinessApplicationColumns({
    businessProcessMap, onOpen: item => { void openApplication(item, 'view'); },
    onToggleStatus: toggleApplicationStatus,
    canToggleStatus: status => isActiveConfiguredStatus(status) ? applicationPermissions.deactivate : applicationPermissions.activate,
    onDelete: applicationPermissions.delete ? deleteApplication : undefined, statusChangingId, loading: loadingList || savingApplication,
    sort, onSort: changeSort
  });
  return <PageContainer>
    <SplitLayout<AnyRecord>
      pageHeader={<PageHeader
        title="Aplicaciones"
        description="Definición de aplicaciones, responsables y conexiones de acceso."
        icon={<IconBadge icon={<AppWindow size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" className="rounded-lg shrink-0" />
        }
      />}
      breadcrumbActionsSlot={canExportReport ? (
        <ReportExportAction
          format={exportFormat}
          capabilities={exportCapabilities}
          disabled={loadingList || total === 0}
          pending={reportExport.exporting}
          onFormatChange={setExportFormat}
          onExport={() => reportExport.exportReport({
            reportCode: 'LIST_APPLICATIONS',
            title: 'Listado de Aplicaciones',
            format: exportFormat,
            selectedColumns: exportColumns,
            filters: reportContext,
          })}
        />
      ) : undefined}
      rows={filteredApplications} columns={columns} loading={loadingList}
      getRowId={row => String(row.id)} getItemTitle={row => String(row.name || row.code || 'Aplicación')}
      total={total} page={page} pageSize={pageSize} pageSizeOptions={[10, 20, 50, 100]}
      onPageChange={(nextPage, nextSize) => { setPageSize(nextSize); setPage(nextSize === pageSize ? nextPage : 1); }}
      selected={detail?.application ?? null}
      manager={{
        selectedItem: detail?.application ?? null, isOpen: Boolean(detail || isCreating), isCreating,
        isEditing: Boolean(appDraft), openView: navigate,
        openEdit: canEditApplication ? item => openApplication(item, 'edit') : undefined,
        openModal: applicationPermissions.create ? createApplication : undefined, closeModal: closeApplication
      }}
      layoutMode="modal" modalMinHeight="compact" modalHeight="auto" modalWidth="medium" expandedMaxWidth="extra-wide" hasTabs
      entitySingular="Aplicación" entityPlural="aplicaciones" paginationMode="normal"
      enableItemNavigation={!savingApplication && !loadingDetail} onNavigatePrevious={navigate} onNavigateNext={navigate}
      createAction={applicationPermissions.create ? { label: 'Crear', tooltip: 'Crear aplicación', disabled: savingApplication } : undefined}
      showColumnHeaders showListHeader={false}
      searchSlot={<SearchInput value={search} onSearchChange={value => { setSearch(value); setPage(1); }} placeholder="Buscar aplicación o Plataforma Técnica..." />}
      filterSlot={<PillGroup groups={{
        id: 'status', options: [
          { label: 'Todos', value: 'all' }, { label: 'Activos', value: 'active' }, { label: 'Inactivos', value: 'inactive' },
        ], value: statusFilter, onChange: value => { setStatusFilter(value as typeof statusFilter); setPage(1); }
      }} />}
      actionsSlot={<RefreshButton onRefresh={() => void loadList()} loading={refreshingList} />}
      editSlot={<BusinessApplicationDetailWorkspace />}
      createSlot={applicationPermissions.create ? <BusinessApplicationDetailWorkspace /> : undefined} createTitle="Crear Aplicación"
    />
    <BusinessApplicationDialogs />
  </PageContainer>;
}
