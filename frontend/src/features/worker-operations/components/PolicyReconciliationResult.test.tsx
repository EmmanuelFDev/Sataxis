// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it } from 'vitest';
import { readPolicyReconciliationResult } from '../domain/policyReconciliationResult';
import { PolicyReconciliationResult } from './PolicyReconciliationResult';

const origin = '2ae01f31-4c33-4be3-9ab1-3ce541b86cf6';
const permission = 'e0b77244-b4a1-45f6-ad9e-c73257c073e9';
const evidence = {
  OriginTaskId: origin, ApplicationId: 'a2b99eb2-91d0-471b-aedd-e60f3fad5206',
  ConnectorId: 'c07001c5-a761-4778-869e-5304e8c07fe4', EvaluatedAt: '2026-11-16T20:00:00Z',
  Status: 'MissingAccount', GrantRoleIds: [], GrantPermissionIds: [permission],
};

function workerResult(requirement?: typeof evidence) {
  return JSON.stringify({ Reconciliation: {
    PersonId: 'e9005c3a-3923-4f35-b0d2-63fe65facded', PersonName: 'Identidad de prueba',
    Outcome: 'NeedsAttention', Message: 'Hay un receptor pendiente.',
    EvaluatedRecipients: 0, GeneratedTasks: 0, ReusedTasks: 0, MissingRecipients: 1,
    PhysicalCoverage: 'NotChecked', Tasks: [], Issues: [],
    Deviations: [{
      DeviationId: 'c1e0e860-ba4e-47ae-97ab-136eb4670db9',
      DeviationNumber: 'CTA-REC-1-1-SIN', DeviationType: 'MissingRecipientAccount', Status: 'Open',
      LogicalAccountRequirement: requirement,
    }],
  } });
}

afterEach(cleanup);

it('conserva la causa exacta y muestra el enlace al desvío de Cuenta', () => {
  const value = workerResult(evidence);
  expect(readPolicyReconciliationResult(value)?.deviations[0].logicalAccountRequirement)
    .toMatchObject({ originTaskId: origin, grantRoleIds: [], grantPermissionIds: [permission] });
  render(<MemoryRouter><PolicyReconciliationResult value={value} /></MemoryRouter>);
  expect(screen.getByRole('link', { name: 'Falta una Cuenta lógica · Ir a incidencia CTA-REC-1-1-SIN' })).toBeTruthy();
});

it('conserva el enlace y las métricas en resultados anteriores a la evidencia causal', () => {
  render(<MemoryRouter><PolicyReconciliationResult value={workerResult()} /></MemoryRouter>);
  expect(screen.getByRole('link', { name: 'Ir a incidencia CTA-REC-1-1-SIN' })).toBeTruthy();
  expect(screen.getByText(/Receptores evaluados/)).toBeTruthy();
});
