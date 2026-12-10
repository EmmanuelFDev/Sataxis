import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  buildAccountConnectorChanges,
  uniqueConnectorIds,
} from '../domain/accountConnectorChanges';

export function useAccountConnectorDraft({
  open,
  accountId,
  originalConnectorIds,
  connectorNames,
}: {
  open: boolean;
  accountId: string;
  originalConnectorIds: string[];
  connectorNames: ReadonlyMap<string, string>;
}) {
  const resetKey = `${open ? 'open' : 'closed'}:${accountId}:${originalConnectorIds.join('|')}`;
  const [selectedConnectorIds, setSelectedConnectorIds] = useState<string[]>(
    uniqueConnectorIds(originalConnectorIds),
  );

  useEffect(() => {
    setSelectedConnectorIds(uniqueConnectorIds(originalConnectorIds));
  }, [resetKey]);

  const changes = useMemo(
    () => buildAccountConnectorChanges(
      originalConnectorIds,
      selectedConnectorIds,
      connectorNames,
      {},
    ),
    [connectorNames, originalConnectorIds, selectedConnectorIds],
  );

  const requestSelectionChange = useCallback((connectorIds: string[]) => {
    setSelectedConnectorIds(uniqueConnectorIds(connectorIds));
  }, []);

  const resetSelection = useCallback((connectorIds: string[]) => {
    setSelectedConnectorIds(uniqueConnectorIds(connectorIds));
  }, []);

  return {
    selectedConnectorIds,
    changes,
    requestSelectionChange,
    resetSelection,
    reasons: {},
    pendingChange: undefined,
    pendingReason: '',
    setPendingReason: () => {},
    confirmPendingReason: () => {},
    cancelPendingSelection: () => {},
  };
}

export default useAccountConnectorDraft;
