import { describe, expect, it } from 'vitest';
import { executionResultSummary } from './executionResultSummary';

describe('executionResultSummary', () => {
  it('presenta la causa de un fallo sin operaciones ni resultado interno', () => {
    expect(executionResultSummary(JSON.stringify({
      failureCode: 'ACCOUNT_RECIPIENT_REQUIRED', externalMutationStarted: false,
      message: 'Falta vincular una Cuenta receptora.', resultJson: '',
    }))).toBe('Falta vincular una Cuenta receptora.');
  });

  it('conserva el resumen de resultados anteriores al cambio de contrato', () => {
    expect(executionResultSummary(JSON.stringify({
      error: 'La Cuenta dejó de estar disponible.', phase: 'AntesDePlataforma',
    }))).toBe('La Cuenta dejó de estar disponible.');
  });

  it('presenta el fallo actual conservado junto a evidencia de un intento anterior', () => {
    expect(executionResultSummary(JSON.stringify({
      externalMutationStarted: true,
      currentFailure: JSON.stringify({ message: 'La consulta de verificación falló.' }),
    }))).toBe('La consulta de verificación falló.');
  });

  it('conserva el resumen de operaciones y elimina duplicados', () => {
    expect(executionResultSummary(JSON.stringify({ operations: [
      { Message: 'Permiso consultado.' }, { Message: 'Permiso consultado.' },
      { Message: 'Rol ausente.' },
    ] }))).toBe('Permiso consultado. | Rol ausente.');
  });

  it('usa la causa conocida como fallback de un resultado histórico vacío', () => {
    expect(executionResultSummary('{"externalMutationStarted":false,"resultJson":""}',
      'Falta vincular una Cuenta receptora.')).toBe('Falta vincular una Cuenta receptora.');
  });

  it('conserva el fallback cuando no existe diagnóstico', () => {
    expect(executionResultSummary('{}', 'Sin diagnóstico.')).toBe('Sin diagnóstico.');
  });
});
