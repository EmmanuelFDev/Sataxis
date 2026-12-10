import { useAccountDiscoveryPermissions } from '../../account-discovery/useAccountDiscoveryPermissions';
import { FeedbackMessages } from '../../../shared/components/FeedbackMessages';
import { CampaignKpis } from '../components/CampaignKpis';
import { CampaignRunSummary } from '../components/CampaignRunSummary';
import { CampaignRunsTable } from '../components/CampaignRunsTable';
import { CampaignsHeader } from '../components/CampaignsHeader';
import { CampaignsTable } from '../components/CampaignsTable';
import { CampaignsProvider, useCampaignsContext } from '../context/CampaignsContext';
import { sataxisPrompt } from '../../dialogs/SataxisDialogs';

export function CampaignsPage() { return <CampaignsProvider><CampaignsContent /></CampaignsProvider>; }
function CampaignsContent() { const { canRead } = useAccountDiscoveryPermissions(); const { error, message, selectedRun, displayTimeZone, retryingId, verifyingId, retryFailedSources, verifyRun, closeRun } = useCampaignsContext(); const run = selectedRun?.run ?? {}; async function requestVerification() { const comment = await sataxisPrompt('Comentario obligatorio de la verificación de la ejecución', '', { title: 'Verificar ejecución', confirmLabel: 'Verificar' }); if (comment === null) return; await verifyRun(run, comment); } return <div className="campaign103Page"><CampaignsHeader /><FeedbackMessages messages={[{ key: 'campaign-error', variant: 'error', value: error }, { key: 'campaign-message', variant: 'success', value: message }]} /><CampaignKpis /><CampaignsTable /><CampaignRunsTable />{selectedRun && <CampaignRunSummary canManageDiscovery={canRead} detail={selectedRun} ianaTimeZone={displayTimeZone ?? 'UTC'} onClose={closeRun} onRetry={() => void retryFailedSources(run)} retrying={retryingId !== ''} onVerify={() => void requestVerification()} verifying={verifyingId !== ''} />}</div>; }
