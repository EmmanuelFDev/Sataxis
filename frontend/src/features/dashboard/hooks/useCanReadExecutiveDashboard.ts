import { useGrantedResourcePermissions } from '@/features/auth/AuthContext';

const executiveDashboardPermissions = [
  'Dashboard.ReadExecutive', 'Person.Read', 'Account.Read', 'TechnicalPlatform.Read',
  'BusinessApplication.Read', 'TechnicalRole.Read', 'TechnicalPermission.Read',
  'CertificationCampaign.Read', 'CertificationCampaignRun.Read', 'AccessDeviation.Read',
  'ChangeTask.Read', 'Connector.Read', 'ScheduledJob.Read', 'AgileTribe.Read', 'AgileSquad.Read',
];

export function useCanReadExecutiveDashboard() {
  const grants = useGrantedResourcePermissions();
  return executiveDashboardPermissions.every(permission => grants?.includes(permission));
}
