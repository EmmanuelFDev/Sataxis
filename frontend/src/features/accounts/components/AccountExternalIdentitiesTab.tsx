import { useMemo } from 'react';
import { CircleUserRound } from 'lucide-react';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { ListSelector, type ListSelectorItem } from '@/shared/ui/ItemListSelector';
import type { AccountTechnicalConnectionGovernedState } from '../api/accountContracts';
import { accountConnectionResolutionLabel } from '../domain/accountConnectionModel';

const ignoreSelectionChange = () => undefined;

function resolutionVariant(status: string): ListSelectorItem['badgeVariant'] {
  if (['Resolved', 'Verified', 'Linked'].includes(status)) return 'green';
  if (['Failed', 'Error', 'Ambiguous'].includes(status)) return 'red';
  return 'gray';
}

export function AccountExternalIdentitiesTab({ connections }: { connections: AccountTechnicalConnectionGovernedState[] }) {
  const timeZone = useDisplayTimeZone();
  const items = useMemo<ListSelectorItem[]>(() => connections.map(connection => {
    const lastCheck = connection.lastReconciledAt
      ? formatUtcInSystemTimeZone(connection.lastReconciledAt, timeZone)
      : 'Pendiente';
    return {
      id: `${connection.technicalConnectionId}:${connection.connectorId}:${connection.externalAccountId ?? 'pending'}`,
      name: connection.externalAccountId || connection.observedAccountName || 'Identidad externa pendiente',
      secondaryText: [
        `Conexión: ${connection.technicalConnectionName}`,
        `Conector: ${connection.connectorName}`,
        connection.externalAccountIdType && `Tipo: ${connection.externalAccountIdType}`,
        connection.externalScope && `Ámbito: ${connection.externalScope}`,
        `Última comprobación: ${lastCheck}`,
      ].filter(Boolean).join(' · '),
      category: 'Identidad externa',
      badge: accountConnectionResolutionLabel(connection.resolutionStatus),
      badgeVariant: resolutionVariant(connection.resolutionStatus),
    };
  }), [connections, timeZone]);

  return (
    <AssignmentSectionLayout
      title="Identidades externas"
      subtitle="Solo lectura. Muestra los identificadores observados por Conexión y Conector, con su resolución y última comprobación."
      className="h-full min-h-0 flex-1 p-0 overflow-hidden"
    >
      <ListSelector
        className="h-full min-h-0 flex-1"
        panelLabel="Registradas"
        panelCount={items.length}
        items={items}
        selectedIds={[]}
        onSelectionChange={ignoreSelectionChange}
        readOnly
        hideActions
        hideSelectionIndicator
        searchPlaceholder="Buscar por identificador, Conexión o Conector"
        maxHeight="auto"
        emptyIcon={<CircleUserRound className="h-6 w-6 text-placeholder-color opacity-50" />}
      />
    </AssignmentSectionLayout>
  );
}
