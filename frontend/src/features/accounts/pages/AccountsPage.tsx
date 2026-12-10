import { useMemo } from 'react';
import { KeyRound } from 'lucide-react';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { FeedbackMessages } from '@/shared/components/FeedbackMessages';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { accountListColumns } from '@/features/reports-catalog/report-columns/technicalAccessListColumns';
import { AccountDetailDrawer } from '../components/AccountDetailDrawer';
import { AccountsTable } from '../components/AccountsTable';
import { useAccounts } from '../hooks/useAccounts';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { useResourcePermission } from '@/features/auth/AuthContext';

export function AccountsPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps = {}) {
  if (!useResourcePermission('Account.Read')) {
    return <PageContainer><p role="status">No tenés permiso para consultar cuentas.</p></PageContainer>;
  }
  return <AccountsCatalog pageSize={pageSize} />;
}

function AccountsCatalog({ pageSize }: { pageSize: number }) {
  const controller = useAccounts(pageSize);
  const reportContext = useMemo<Readonly<Record<string, string>>>(() => ({
    search: controller.submittedSearch.trim(),
    status: controller.statusFilter === 'All' ? '' : controller.statusFilter,
    technicalPlatformId: controller.technicalPlatformId || '',
    personId: controller.personId || '',
    sortBy: controller.sortBy,
    sortDir: controller.sortDir,
  }), [
    controller.personId,
    controller.sortBy,
    controller.sortDir,
    controller.statusFilter,
    controller.submittedSearch,
    controller.technicalPlatformId,
  ]);
  return (
    <PageContainer className="accountsPage">
      <FeedbackMessages messages={[{ key: 'error', variant: 'error', value: controller.error }]} />
      <AccountsTable controller={controller} onView={controller.openView} pageHeader={
        <PageHeader title="Cuentas"
          description="Consulta de cuentas registradas, su plataforma técnica y la identidad asociada."
          icon={<IconBadge icon={<KeyRound size={20} />}
            textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
            bgColor="bg-[#e4eafd]" className="rounded-lg shrink-0" />}
        />
      } breadcrumbActionsSlot={
        <CatalogReportExportAction
          reportCode="LIST_ACCOUNTS"
          title="Listado de Cuentas"
          columns={accountListColumns}
          total={controller.total}
          loading={controller.loading}
          filters={reportContext}
        />
      } />
      <AccountDetailDrawer accountId={controller.selectedAccountId} onClose={controller.closeDialog} />
    </PageContainer>
  );
}
