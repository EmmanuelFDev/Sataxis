import type { Location } from 'react-router-dom';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';

export type EntityOperationView = 'actions' | 'status' | 'approve' | 'reject' | 'apply' | 'retryDispatch' | 'retryRoot' | 'retryChildren' | 'closeAdministrative' | 'recover' | 'pause' | 'resume' | 'cancel';

export interface EntityOperationHistoryStep {
  selectionId: string;
  entryId: string;
  originEntryKey: string;
  view: EntityOperationView;
}

interface EntityOperationNavigationState { entityOperation?: EntityOperationHistoryStep }

export function entityOperationStep(location: Location): EntityOperationHistoryStep | undefined {
  return (location.state as EntityOperationNavigationState | null)?.entityOperation;
}

function parentState(location: Location) {
  const state = { ...location.state } as EntityOperationNavigationState;
  delete state.entityOperation;
  return state;
}

/** Estos pasos sólo cambian la ventana de la operación; la ficha queda intacta. */
export function retainsEntityOperationParent(origin: Location, selectionId: string) {
  const belongs = (location: Location) => location.key === origin.key
    || entityOperationStep(location)?.selectionId === selectionId;
  return (current: Location, next: Location) => belongs(current) && belongs(next)
    && current.pathname === origin.pathname && next.pathname === origin.pathname
    && current.search === next.search && current.hash === next.hash
    && isDeepEqual(parentState(current), parentState(next));
}
