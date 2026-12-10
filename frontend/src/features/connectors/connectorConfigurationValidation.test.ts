import { describe, expect, it } from 'vitest';
import type { AccountPolicyView } from '../account-discovery/accountPolicyTypes';
import {
  CONNECTOR_ERROR_FIELDS_BY_TAB,
  MISSING_GLOBAL_ACCOUNT_POLICY_MESSAGE,
  validateGlobalAccountPolicyAvailability,
} from './connectorConfigurationValidation';
import { findFirstTabWithError } from '@/shared/ui/Tabs/useTabErrorNavigation';

const policyView = (configured: boolean): AccountPolicyView => ({
  connectorId: null,
  mode: 'Global',
  source: 'Global',
  policy: configured ? { expression: '{{EmployeeNumber}}', caseSensitive: false } : null,
  revision: '',
  requiredVariables: [],
  coverageMessage: '',
});

describe('validateGlobalAccountPolicyAvailability', () => {
  it('bloquea el guardado frontend cuando se selecciona una política global inexistente', () => {
    expect(validateGlobalAccountPolicyAvailability('Global', policyView(false)))
      .toBe(MISSING_GLOBAL_ACCOUNT_POLICY_MESSAGE);
  });

  it('permite una política global configurada y los modos explícitos alternativos', () => {
    expect(validateGlobalAccountPolicyAvailability('Global', policyView(true))).toBeNull();
    expect(validateGlobalAccountPolicyAvailability('Custom', policyView(false))).toBeNull();
    expect(validateGlobalAccountPolicyAvailability('Disabled', policyView(false))).toBeNull();
  });

  it('dirige el error de la política global al tab de nombres de cuentas', () => {
    expect(findFirstTabWithError(
      { accountNamePolicyMode: MISSING_GLOBAL_ACCOUNT_POLICY_MESSAGE },
      CONNECTOR_ERROR_FIELDS_BY_TAB,
    )).toBe('account-policy');
  });
});
