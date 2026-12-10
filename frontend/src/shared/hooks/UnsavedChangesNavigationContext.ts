import { createContext } from 'react';
import type { Location } from 'react-router-dom';

export type RetainedDraftNavigation = (current: Location, next: Location) => boolean;

export interface UnsavedChangesNavigationState {
  dirty: boolean;
  saving: boolean;
  blockSearchChanges: boolean;
  blockStateChanges: boolean;
  shouldBlockStateChange?: (currentState: unknown, nextState: unknown) => boolean;
  preventExitWhileSaving?: boolean;
  onDiscardConfirmed?: () => void;
}

export type UnsavedChangesStateReader = () => UnsavedChangesNavigationState;

export const UnsavedChangesNavigationContext = createContext<{
  register: (readState: UnsavedChangesStateReader) => () => void;
  confirmDeparture?: (scope?: ReadonlySet<UnsavedChangesStateReader>) => Promise<boolean>;
  /** Sólo para pasos que mantienen montados e intactos los borradores actuales. */
  retainDraftsDuring?: (matches: RetainedDraftNavigation) => () => void;
  shouldBlockStateChange?: UnsavedChangesNavigationState['shouldBlockStateChange'];
  preventExitWhileSaving?: boolean;
} | null>(null);
