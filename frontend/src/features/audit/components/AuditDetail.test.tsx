// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { AuditDetail } from './AuditDetail';

it.each([
  ['Move', 'PersonOrganizationalAssignment', 'Organización formal', 'Traslado', 'Unidad/Posición', 'Sucursal 6 / Cajero', 'Sucursal 10 / Cajero'],
  ['UpdateAttributes', 'ActionGovernancePolicy', 'Configuración', 'Modificación de atributos', 'Operaciones', 'Activar', 'Activar\nDesactivar'],
] as const)('muestra los cambios de %s aunque el evento tenga una categoría propia', async (
  action, targetEntityType, category, title, field, before, after,
) => {
  const read = vi.spyOn(api, 'raw').mockImplementation(async path => path.startsWith('/api/auditlogs/changes?') ? {
    changePresentation: 'Comparison',
    changes: [{ field, before, after }],
  } : { ianaId: 'America/Buenos_Aires' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const view = render(<MemoryRouter><QueryClientProvider client={client}>
    <AuditDetail row={{
      id: 'audit-move', timestamp: '2026-11-11T18:42:42Z', username: 'SATAxis.Worker',
      action, targetEntityType, result: 'Success',
      correlationId: 'prueba', category, changeReference: 'referencia-protegida',
    }} onCopy={async () => {}} />
  </QueryClientProvider></MemoryRouter>);
  try {
    expect(screen.getByRole('heading', { name: title })).toBeTruthy();
    fireEvent.click(screen.getByRole('tab', { name: 'Cambios' }));
    const table = within(await screen.findByRole('region', { name: 'Datos afectados' }));
    expect(table.getAllByRole('columnheader').map(header => header.textContent?.trim()))
      .toEqual(['Campo', 'Antes', 'Después']);
    expect(table.getByText(before)).toBeTruthy();
    expect(table.getByText(after.replace('\n', ' '))).toBeTruthy();
    expect(read).toHaveBeenCalledWith(
      '/api/auditlogs/changes?reference=referencia-protegida',
      { signal: expect.any(AbortSignal) },
    );
  } finally {
    view.unmount();
    client.clear();
    read.mockRestore();
  }
});

it('omite Antes del detalle técnico cuando el snapshot anterior está vacío', () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const view = render(<MemoryRouter><QueryClientProvider client={client}>
    <AuditDetail row={{
      id: 'audit-create', timestamp: '2026-11-24T14:00:00Z', username: 'admin',
      action: 'Create', targetEntityType: 'Position', result: 'Success', correlationId: 'alta',
      category: 'CambioDatos', oldValuesJson: '{}', newValuesJson: '{"name":"Responsable"}',
    }} onCopy={async () => {}} />
  </QueryClientProvider></MemoryRouter>);
  try {
    fireEvent.click(screen.getByRole('tab', { name: 'Detalle técnico' }));
    expect(screen.queryByText('Antes')).toBeNull();
    expect(screen.getByText('Después')).toBeTruthy();
    expect(screen.getByText(/Responsable/)).toBeTruthy();
  } finally {
    view.unmount();
    client.clear();
  }
});

it.each([
  ['Create', true, 'Reserva inicial de Identidad', 'Inactivo'],
  ['ApplyPersonCreation', false, 'Alta de identidad aplicada', 'Activo'],
] as const)('distingue %s y muestra los valores de esa etapa', async (action, isPersonCreationReservation, title, status) => {
  const read = vi.spyOn(api, 'raw').mockImplementation(async path => path.startsWith('/api/auditlogs/changes?') ? {
    changePresentation: 'Values',
    changes: [{ field: 'Estado laboral', before: 'Sin valor', after: status, afterHasValue: true }],
  } : { ianaId: 'America/Buenos_Aires' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const view = render(<MemoryRouter><QueryClientProvider client={client}>
    <AuditDetail row={{
      id: action, timestamp: '2026-11-11T18:39:43Z', username: 'SATAxis.Worker',
      action, targetEntityType: 'Person', result: 'Success', correlationId: 'alta',
      category: isPersonCreationReservation ? 'CambioDatos' : 'Actividad',
      isPersonCreationReservation, changeReference: 'referencia-protegida',
    }} onCopy={async () => {}} />
  </QueryClientProvider></MemoryRouter>);
  try {
    expect(screen.getByRole('heading', { name: title })).toBeTruthy();
    fireEvent.click(screen.getByRole('tab', { name: 'Cambios' }));
    const table = within(await screen.findByRole('region', { name: 'Datos afectados' }));
    expect(table.getAllByRole('columnheader').map(header => header.textContent?.trim())).toEqual(['Campo', 'Valor']);
    expect(table.getByText(status)).toBeTruthy();
    expect(screen.queryByText('Valores registrados durante la reserva, antes de que se aplicara el alta.') !== null)
      .toBe(isPersonCreationReservation);
  } finally {
    view.unmount();
    client.clear();
    read.mockRestore();
  }
});
