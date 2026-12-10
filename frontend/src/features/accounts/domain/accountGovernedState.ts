import type { Account, AccountGovernedState } from "../api/accountContracts";
import { applyGovernedEntityStates } from "@/shared/governed-operations/governedEntityState";

export function applyAccountStates(accounts: readonly Account[], states: readonly AccountGovernedState[] | undefined): Account[] {
  const stateById = new Map(states?.map(state => [state.entityId, state]) ?? []);
  return applyGovernedEntityStates(accounts, states).map(account => {
    const state = stateById.get(account.id);
    return state ? { ...account, status: state.status, updatedAt: state.updatedAt, rowVersion: state.rowVersion } : account;
  });
}
