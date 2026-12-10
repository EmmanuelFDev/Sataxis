import { useResourcePermission } from '@/features/auth/AuthContext';

export function useAccountDiscoveryPermissions() {
  const canReadAccount = useResourcePermission('Account.Read');
  const canReadPerson = useResourcePermission('Person.Read');
  const canReadConnector = useResourcePermission('Connector.Read');
  const canReadDiscovery = useResourcePermission('Account.ReadDiscovery');
  const canPreviewDiscovery = useResourcePermission('Account.PreviewDiscovery');
  const canPreviewData = useResourcePermission('Connector.PreviewData');
  const canResolveOwnership = useResourcePermission('Account.ResolveDiscoveryOwnership');
  const canUpdateOwnership = useResourcePermission('Account.UpdateOwnership');
  const canEvaluateNamePolicy = useResourcePermission('Account.EvaluateNamePolicy');
  const canReadSources = canReadAccount && canReadPerson && canReadConnector;
  const canRead = canReadSources && canReadDiscovery;

  return {
    canRead,
    canPreview: canReadSources && canPreviewDiscovery && canPreviewData,
    canResolve: canRead && canResolveOwnership && canUpdateOwnership,
    canEvaluate: canReadAccount && canReadPerson && canEvaluateNamePolicy,
  };
}
