import { OrgTreeWorkspace } from '../components/OrgTreeWorkspace';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { useResourcePermission } from '@/features/auth/AuthContext';

export function OrgTreePage() {
  if (!useResourcePermission('OrganizationUnit.Read')) {
    return <PageContainer><p role="status">No tenés permiso para consultar el organigrama.</p></PageContainer>;
  }
  return <OrgTreeWorkspace />;
}
