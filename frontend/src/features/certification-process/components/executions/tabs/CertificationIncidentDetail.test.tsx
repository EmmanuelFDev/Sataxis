// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { CertificationRunIncidentSummaryDto } from '../../../domain/certificationExecution.types';
import { CertificationIncidentDetail } from './CertificationIncidentDetail';

beforeEach(() => { vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} }); });
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

it('muestra las Aplicaciones históricas y permite abrir la causa técnica SAP sin inventar accesos afectados', async () => {
  const row: CertificationRunIncidentSummaryDto = {
    id: 'incident-1', personId: null, personName: 'Ana Fernández', employeeNumber: 'QA-1',
    nextStep: 'Revisar el descubrimiento y obtener nueva evidencia.', rootItemId: 'item-1', relatedItemCount: 1, relatedDeviationCount: 0,
    incident: {
      id: 'incident-1', reasonCode: 'AccountDiscoveryIncomplete', title: 'Incidencia de descubrimiento de Cuentas',
      message: 'Falló la enumeración SAP.', severity: 'Error', affectsResult: true, accountName: '', connectorName: 'SAP',
      applications: ['Gestión Comercial histórica', 'Pagos'], affectedAccessCount: 0,
      diagnostic: {
        id: 'diagnostic-1', occurredAt: '2026-11-06T16:40:20Z', correlationId: 'correlation-1', trace: '',
        context: { provider: 'SapRoles', operation: 'Consultar nombres de Cuentas SAP', phase: 'Ejecutar RFC', rfcName: 'RFC_READ_TABLE', tableName: 'USR02' },
        causes: [{ type: 'SAP.Middleware.Connector.RfcAbapException', nativeCode: 'NOT_AUTHORIZED', message: 'SAP rechazó la consulta.' }],
      },
    },
  };
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={client}><MemoryRouter><CertificationIncidentDetail row={row} runId="run-1" /></MemoryRouter></QueryClientProvider>);
  expect(screen.getByText('Gestión Comercial histórica, Pagos')).toBeTruthy();
  expect(screen.queryByText('Sin Aplicación identificada')).toBeNull();
  await userEvent.click(screen.getByRole('button', { name: 'Detalle técnico del error' }));
  expect(screen.getByText('NOT_AUTHORIZED')).toBeTruthy();
  expect(screen.getByText('RFC_READ_TABLE')).toBeTruthy();
  expect(screen.getByText('USR02')).toBeTruthy();
  expect(screen.getByText('Ejecutar RFC')).toBeTruthy();
  expect(screen.getByText('No hay accesos conocidos vinculados. La incidencia conserva su impacto en la evaluación.')).toBeTruthy();
});
