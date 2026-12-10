// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { TableSelectionProvider } from '@/shared/ui/TableSelection';
import { api } from '@/services/api';
import { NotificationEventInformation } from './NotificationEventInformation';
import { NotificationListItem } from './NotificationListItem';
import type { NotificationEventSummary, UserNotification } from './notificationTypes';

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

const event: NotificationEventSummary = {
  operation: 'Activar Identidad', resource: 'Ana Martínez',
  primaryResource: { kind: 'person', id: 'person-id', label: 'Ana Martínez', parentId: null }, outcome: '',
  facts: [{ label: 'Alcance', value: 'Texto secundario extenso del proceso', valueType: 'Text' }],
};

it('el texto natural remoto respeta la exclusión de datos secundarios del resumen de proceso', () => {
  render(<MemoryRouter><NotificationEventInformation event={event} natural showFacts={false} showOutcome={false} /></MemoryRouter>);
  expect(screen.getByLabelText('Datos del evento').textContent).toContain('Activar Identidad');
  expect(screen.queryByText('Texto secundario extenso del proceso')).toBeNull();
});

it('permite desplegar el texto natural largo sin perder sus valores', () => {
  vi.spyOn(HTMLElement.prototype, 'scrollHeight', 'get').mockReturnValue(300);
  vi.spyOn(HTMLElement.prototype, 'clientHeight', 'get').mockReturnValue(96);
  render(<MemoryRouter><NotificationEventInformation event={event} natural maxCollapsedLines={4} /></MemoryRouter>);
  const toggle = screen.getByRole('button', { name: 'Ver más: datos del evento' });
  expect(toggle.getAttribute('aria-expanded')).toBe('false');
  fireEvent.click(toggle);
  expect(screen.getByRole('button', { name: 'Ver menos: datos del evento' }).getAttribute('aria-expanded')).toBe('true');
  expect(screen.getByText('Texto secundario extenso del proceso')).toBeTruthy();
});

it('conserva resumen, resultado histórico y selección con las acciones remotas de la tarjeta', () => {
  const notice: UserNotification = {
    id: 'final', kind: 'ProcessResult', title: 'Identidad activada: revisión finalizada con errores',
    summary: 'Resumen conservado', processSummary: 'Ana Martínez quedó activa y la revisión finalizó con errores.',
    severity: 'Error', occurredAt: '2026-11-24T12:00:00Z', receivedAt: '2026-11-24T12:00:00Z',
    isRead: true, readAt: null, isArchived: false, reference: 'Ana Martínez', sourceType: 'Catalog', sourceId: 'task',
    resourceType: 'Person', resourceId: 'person', rowVersion: 'AQ==', resourceDeleted: false,
    canApprove: false, canReject: false, requiresAction: false, approvalWorkflowId: null, approvalLevel: null,
    receiptReason: 'Solicitante', event,
    state: { code: 'Recovered', label: 'Recuperado', severity: 'Success', description: '',
      changedAt: '2026-11-24T13:00:00Z', decidedAt: null, decidedBy: null },
  };
  const archive = vi.fn(); const open = vi.fn(); const selected = vi.fn();
  vi.spyOn(api, 'raw').mockResolvedValue({ ianaId: 'America/Buenos_Aires', windowsId: 'Argentina Standard Time' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const navigateResource = vi.fn();
  render(<QueryClientProvider client={client}><MemoryRouter><TableSelectionProvider items={[notice]} enabled onSelectedIdsChange={selected}>
    <NotificationListItem notice={notice} busy={false} onRead={vi.fn()} onArchive={archive} onOpen={open}
      onNavigateResource={navigateResource} />
  </TableSelectionProvider></MemoryRouter></QueryClientProvider>);
  expect(screen.getByLabelText('Resultado de este intento').textContent).toBe('Finalizado con errores');
  expect(screen.getByLabelText('Seguimiento actual').textContent).toContain('Recuperado');
  expect(screen.getByLabelText('resumen del proceso').textContent).toBe(notice.processSummary);
  expect(screen.queryByText('Texto secundario extenso del proceso')).toBeNull();
  const resourceLink = screen.getByRole('link', { name: event.resource });
  expect(resourceLink.className).toContain('font-semibold');
  fireEvent.click(resourceLink);
  expect(navigateResource).toHaveBeenCalledOnce();
  expect(selected).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('listitem'));
  expect(selected).toHaveBeenLastCalledWith(['final']);
  fireEvent.click(screen.getByRole('button', { name: /^Archivar/ }));
  expect(archive).toHaveBeenCalledOnce(); expect(open).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Ver detalle' }));
  expect(open).toHaveBeenCalledOnce();
});
