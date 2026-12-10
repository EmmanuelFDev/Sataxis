import { describe, expect, it } from 'vitest';
import { reportTemplates } from './reportCatalogDefinitions';
import { reportValueDomainOptions } from './reportFilterCatalog';

describe('filtros de evidencia de cambios de plataforma', () => {
  const template = reportTemplates.find(item => item.code === 'PLATFORM_CHANGE_EVIDENCE');

  it('expone únicamente filtros con contrato real', () => {
    expect(template).toBeDefined();
    expect(template?.filters.map(filter => filter.name)).toEqual([
      'dateFrom',
      'dateTo',
      'provider',
      'account_public_id',
      'person_public_id',
      'operation',
      'evidence_status',
      'verification_status',
    ]);
    expect(template?.filters.some(filter => filter.name === 'technical_platform_public_id')).toBe(false);
    expect(template?.filters.find(filter => filter.name === 'account_public_id')?.type).toBe('account');
    expect(template?.filters.find(filter => filter.name === 'person_public_id')?.type).toBe('person');
    expect(template?.filters.find(filter => filter.name === 'verification_status')?.options).toEqual([
      { value: '', label: 'Todos' },
      { value: 'Executed', label: 'Ejecutada y verificada' },
      { value: 'VerificationFailed', label: 'Verificación fallida' },
      { value: 'Failed', label: 'Operación fallida' },
      { value: 'DryRunCompleted', label: 'Prueba completada' },
    ]);
  });

  it('usa los proveedores técnicos que puede persistir una Conexión Técnica', () => {
    expect(reportValueDomainOptions('PlatformProvider').map(option => option.value)).toEqual([
      'ActiveDirectoryLdap', 'SqlServer', 'OracleDatabase', 'PostgreSql', 'MySql', 'Db2',
      'SapHr', 'SapSuccessFactors', 'SapRoles', 'SapHana', 'GenericRestApi', 'GenericDatabase',
      'GenericOdbc', 'GenericFile', 'AS400Adapter', 'BantotalAdapter', 'PowerShell', 'CommandLine', 'TestData',
    ]);
  });

  it('usa sólo operaciones y estados que escribe la evidencia', () => {
    expect(reportValueDomainOptions('PlatformChangeOperation').map(option => option.value)).toEqual([
      'Query', 'Grant', 'Revoke', 'Verify', 'Rollback', 'RollbackVerification',
    ]);
    expect(reportValueDomainOptions('PlatformEvidenceStatus').map(option => option.value)).toEqual([
      'DryRunCompleted', 'Executed', 'VerificationFailed', 'Failed',
    ]);
  });
});
