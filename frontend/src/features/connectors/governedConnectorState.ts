import { z } from 'zod';
import { api } from '@/services/api';
import {
  applyGovernedEntityStates as applySharedGovernedEntityStates,
  governedEntityStateSchema,
  hasActiveGovernedEntityWork,
  type GovernedEntityState,
} from '@/shared/governed-operations/governedEntityState';
import type { Connector, TechnicalConnection } from './connectorTypes';

export type TechnicalCatalogGovernedKind = 'connectors' | 'technicalconnections';

export type { GovernedEntityState };

export async function loadTechnicalCatalogGovernedStates(
  kind: TechnicalCatalogGovernedKind, signal?: AbortSignal
): Promise<GovernedEntityState[]> {
  const response = await api.raw<unknown>(`/api/${kind}/governedstates`, { signal: signal });
  return z.array(governedEntityStateSchema).parse(response);
}

export function hasActiveTechnicalCatalogWork(
  item: Connector | TechnicalConnection | null | undefined,
): boolean {
  return hasActiveGovernedEntityWork(item);
}

export function applyGovernedEntityStates<T extends Connector | TechnicalConnection>(
  items: readonly T[],
  states: readonly GovernedEntityState[] | undefined,
): T[] {
  return applySharedGovernedEntityStates(items, states);
}
