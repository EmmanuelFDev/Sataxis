import { useState, useCallback } from 'react';
import { searchByOrganizationUnitId } from '../api/organizationUnitPositionsRepository';

export interface ResolveOrganizationUnitPositionInput {
  organizationUnitId: string;
  positionId: string;
}

export interface ResolveOrganizationUnitPositionResult {
  organizationUnitPositionId: string | null;
}

export function useOrganizationUnitPositionResolver() {
  const [isResolving, setIsResolving] = useState(false);

  const resolveOrganizationUnitPosition = useCallback(
    async ({
      organizationUnitId,
      positionId,
    }: ResolveOrganizationUnitPositionInput): Promise<ResolveOrganizationUnitPositionResult> => {
      setIsResolving(true);
      try {
        const { items } = await searchByOrganizationUnitId(organizationUnitId, 1, 200);
        const match = items.find((item) => String(item.positionId) === String(positionId));
        return {
          organizationUnitPositionId: match ? String(match.id) : null,
        };
      } finally {
        setIsResolving(false);
      }
    },
    [],
  );

  return {
    resolveOrganizationUnitPosition,
    isResolving,
  };
}
