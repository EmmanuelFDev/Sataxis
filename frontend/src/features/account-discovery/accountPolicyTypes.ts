import type { MainAccountSource } from '../persons/accounts/domain/mainAccountTypes';

export type AccountNamePolicy = { expression: string; caseSensitive: boolean };
export type AccountPolicyView = {
  connectorId: string | null; mode: string; source: string; policy: AccountNamePolicy | null;
  revision: string; requiredVariables: string[]; coverageMessage: string;
};
export type AccountPolicyPreview = {
  personId: string; policy: AccountNamePolicy;
  pattern: { parts: { kind: string; value: string }[]; inputs: Record<string, string>; caseSensitive: boolean } | null;
  mainAccount: MainAccountSource | null; matchingAccountIndices: number[];
  errorCode: string | null; error: string | null; evaluatedAt: string;
};
