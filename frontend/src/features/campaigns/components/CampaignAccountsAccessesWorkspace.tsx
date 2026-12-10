import { useState } from 'react';
import { KeyRound, UsersRound } from 'lucide-react';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { CertificationEvidenceSourceDto } from '@/features/certification-process/domain/certificationExecution.types';
import { AccountDiscoveryRunPanel } from '../../account-discovery/AccountDiscoveryRunPanel';
import { UnclassifiedExternalAccessesPanel } from './UnclassifiedExternalAccessesPanel';

type AccountsAccessesTab = 'accounts' | 'external';

export function CampaignAccountsAccessesWorkspace({
  runId,
  ianaTimeZone,
  canManageDiscovery,
  evidenceSources,
}: {
  runId: string;
  ianaTimeZone: string;
  canManageDiscovery: boolean;
  evidenceSources: CertificationEvidenceSourceDto[];
}) {
  const [activeTab, setActiveTab] = useState<AccountsAccessesTab>(canManageDiscovery ? 'accounts' : 'external');

  return (
    <section className="flex min-h-0 min-w-0 flex-1 flex-col" aria-label="Cuentas y accesos externos">
      <Tabs<AccountsAccessesTab>
        value={activeTab}
        onValueChange={setActiveTab}
        ariaLabel="Cuentas y accesos externos"
        alwaysShowHeader
        className="min-h-0 flex-1"
        contentClassName="min-h-0 flex-1 overflow-hidden"
      >
        <Tab name="accounts" label="Cuentas" icon={UsersRound} hidden={!canManageDiscovery} contentLayout="edge-to-edge">
          <AccountDiscoveryRunPanel runId={runId} ianaTimeZone={ianaTimeZone} tabPanel />
        </Tab>
        <Tab name="external" label="Accesos externos" icon={KeyRound} contentLayout="edge-to-edge">
          <UnclassifiedExternalAccessesPanel runId={runId} evidenceSources={evidenceSources} tabPanel />
        </Tab>
      </Tabs>
    </section>
  );
}
