import type { EntityId } from '@/shared/entityId';
import { useLocation, useNavigate } from 'react-router-dom';
import { PersonApplicationConnectorAccountRecipientsPanel } from './PersonApplicationConnectorAccountRecipientsPanel';
import { PersonDeferredLogicalAccountResolution } from './PersonDeferredLogicalAccountResolution';

export interface PersonAccountsTabProps {
  personId?: EntityId | null;
  personName?: string;
  personEmployeeNumber?: string;
  enabled?: boolean;
  isEditing?: boolean;
}

export function PersonAccountsTab({
  personId,
  personName,
  personEmployeeNumber,
  enabled = true,
  isEditing = true,
}: PersonAccountsTabProps) {
  const location = useLocation();
  const navigate = useNavigate();
  const resolutionDeviationId = (location.state as { resolveLogicalAccountDeviationId?: unknown } | null)
    ?.resolveLogicalAccountDeviationId;
  const closeResolution = () => {
    const state = location.state && typeof location.state === 'object'
      ? { ...location.state as Record<string, unknown>, resolveLogicalAccountDeviationId: null }
      : null;
    navigate(`${location.pathname}${location.search}`, { replace: true, state });
  };
  return (
    <div className="flex h-full min-h-0 flex-1 flex-col pt-0">
      <PersonApplicationConnectorAccountRecipientsPanel
        personId={personId}
        personName={personName}
        personEmployeeNumber={personEmployeeNumber}
        enabled={enabled}
        disabled={!isEditing}
      />
      {typeof resolutionDeviationId === 'string' && resolutionDeviationId && (
        <PersonDeferredLogicalAccountResolution
          deviationId={resolutionDeviationId}
          onClose={closeResolution}
        />
      )}
    </div>
  );
}

export default PersonAccountsTab;
