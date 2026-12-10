// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import { ExternalOperationDiagnosticDetails, ExternalOperationDiagnosticSummary } from './ExternalOperationDiagnosticDetails';
import { connectorExecutionSummary, externalOperationErrorSummary, type ExternalOperationDiagnostic } from './externalOperationDiagnostic';

const diagnostic: ExternalOperationDiagnostic = {
  id: 'diagnostic', occurredAt: '2026-11-22T01:00:00Z', correlationId: 'correlation',
  context: { provider: 'SQL Server', operation: 'Probar conexión y consultar vista previa', phase: 'No determinada' },
  causes: [
    { type: 'Microsoft.Data.SqlClient.SqlException', message: 'Could not open a connection to SQL Server', nativeCode: '64' },
    { type: 'SQL Server', message: 'Could not open a connection to SQL Server', nativeCode: '64' },
  ], trace: 'Traza original',
};
afterEach(cleanup);

it.each(['Failed', 'Fallida', 'Completed', 'Running'])(
  'no expone excepciones técnicas en el resumen del Conector con errores y estado %s', status => {
    expect(connectorExecutionSummary(status, diagnostic.causes[0].message, 1))
      .toBe('La ejecución registró errores. Abrí la salida del Conector para consultar el diagnóstico.');
  },
);

it('conserva el resumen informativo de una captura correcta', () => {
  expect(connectorExecutionSummary('Completed', 'Se capturaron diez registros.', 0)).toBe('Se capturaron diez registros.');
});

it('muestra una sola explicación en español sin repetir el diagnóstico original en el resumen', () => {
  render(<ExternalOperationDiagnosticSummary diagnostic={diagnostic} />);
  expect(screen.getAllByText('No se pudo establecer la conexión con SQL Server.')).toHaveLength(1);
  expect(screen.queryByText('Could not open a connection to SQL Server')).toBeNull();
  expect(diagnostic.causes).toHaveLength(2);
});

it('conserva la cadena original bajo un detalle técnico cerrado inicialmente', () => {
  render(<ExternalOperationDiagnosticDetails diagnostic={diagnostic} />);
  expect(screen.queryByText('Could not open a connection to SQL Server')).toBeNull();
  fireEvent.click(screen.getByRole('button', { name: 'Detalle técnico del error' }));
  expect(screen.getAllByText('Could not open a connection to SQL Server')).toHaveLength(2);
  expect(screen.getByText('Microsoft.Data.SqlClient.SqlException')).toBeTruthy();
  expect(screen.getByText('correlation')).toBeTruthy();
});

it.each([
  ['18456', 'SQL Server rechazó la autenticación.'],
  ['4060', 'No se pudo abrir la base de datos configurada en SQL Server.'],
  ['-2', 'La operación en SQL Server superó el tiempo de espera.'],
  ['99999', 'No se pudo completar la operación en SQL Server.'],
])('distingue la causa SQL %s mediante el código informado', (code, expected) => {
  expect(externalOperationErrorSummary({ ...diagnostic, causes: [{ ...diagnostic.causes[0], nativeCode: code }] }).message).toBe(expected);
});

it.each([
  ['SQL Server', 'No se pudo establecer la conexión con SQL Server.'],
  ['SqlServer', 'No se pudo establecer la conexión con SQL Server.'],
  ['LDAP', 'No se pudo completar la operación en Active Directory.'],
  ['ActiveDirectoryLdap', 'No se pudo completar la operación en Active Directory.'],
  ['ODBC', 'No se pudo completar la operación mediante ODBC.'],
  ['GenericOdbc', 'No se pudo completar la operación mediante ODBC.'],
  ['SapRoles', 'No se pudo completar la operación en SAP.'],
  ['SapHana', 'No se pudo completar la operación en SAP.'],
  ['Otro proveedor', 'No se pudo completar la operación en la plataforma externa.'],
])('presenta el proveedor %s usado por los adaptadores y el contexto de acceso', (provider, expected) => {
  expect(externalOperationErrorSummary({ ...diagnostic, context: { ...diagnostic.context, provider } }).message).toBe(expected);
});
