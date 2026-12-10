import type { ReactNode } from 'react';
import { Cable, Database, UserRound } from 'lucide-react';
import { cn } from '@/lib/utils';

interface LogicalAccountDestinationProps {
  applicationName?: string;
  connectorName: string;
  technicalConnectionName?: string | null;
  accountName?: string | null;
  accountLabel?: string;
}

function DestinationItem({ icon, label, value }: { icon?: ReactNode; label: string; value: ReactNode }) {
  return <div className="min-w-0">
    <dt className="mb-1 flex items-center gap-1.5 text-xs text-secondary-color">{icon}{label}</dt>
    <dd className="m-0 break-words text-sm text-primary-color">{value}</dd>
  </div>;
}

export function LogicalAccountDestination({ applicationName, connectorName, technicalConnectionName,
  accountName, accountLabel = 'Cuenta' }: LogicalAccountDestinationProps) {
  const columns = 1 + (technicalConnectionName ? 1 : 0) + (accountName ? 1 : 0);
  return <div className="min-w-0 rounded-lg border border-soft bg-background p-4">
    <dl className={cn('m-0 grid min-w-0 grid-cols-1 gap-3',
      columns === 2 && 'sm:grid-cols-2', columns === 3 && 'sm:grid-cols-3')}>
      {applicationName && <div className={cn('min-w-0', columns === 2 && 'sm:col-span-2', columns === 3 && 'sm:col-span-3')}>
        <dt className="mb-1 text-xs text-secondary-color">Aplicación</dt>
        <dd className="m-0 break-words text-sm font-semibold text-primary-color">{applicationName}</dd>
      </div>}
      <DestinationItem icon={<Cable size={14} aria-hidden="true" />} label="Conector" value={connectorName} />
      {technicalConnectionName && <DestinationItem icon={<Database size={14} aria-hidden="true" />}
        label="Conexión Técnica" value={technicalConnectionName} />}
      {accountName && <DestinationItem icon={<UserRound size={14} aria-hidden="true" />}
        label={accountLabel} value={accountName} />}
    </dl>
  </div>;
}
