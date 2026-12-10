import { BusinessApplicationsWorkspace } from '../components/BusinessApplicationsWorkspace';
import { BusinessApplicationsProvider } from '../context/BusinessApplicationsContext';
import type { ActiveTab } from '../domain/businessApplicationModel';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';

export function BusinessApplicationsPage({ initialTab = 'general', pageSize = DEFAULT_PAGE_SIZE }: { initialTab?: ActiveTab; pageSize?: number } = {}) {
  if (!useResourcePermission('BusinessApplication.Read')) {
    return <PageContainer><p role="status">No tenés permiso para consultar aplicaciones.</p></PageContainer>;
  }
  return (
    <BusinessApplicationsProvider initialTab={initialTab} pageSize={pageSize}>
      <BusinessApplicationsWorkspace />
    </BusinessApplicationsProvider>
  );
}
