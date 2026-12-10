// @vitest-environment jsdom
import { cleanup, render, screen, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { ApprovalProgress } from './ApprovalProgress';

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('presenta varios niveles con aprobador, decisor, estado, fecha y comentario en filas separadas', async () => {
  vi.spyOn(api, 'raw').mockResolvedValue({ ianaId: 'America/Buenos_Aires', windowsId: 'Argentina Standard Time' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  render(<QueryClientProvider client={client}><ApprovalProgress steps={[
    { level: 1, approver: 'Administradores', approverType: 'Group', status: 'Approved',
      decidedBy: 'Ana Acosta', decidedAt: '2026-11-06T22:16:45Z', comment: 'Revisado' },
    { level: 2, approver: 'Responsable de seguridad', approverType: 'User', status: 'Pending',
      decidedBy: null, decidedAt: null, comment: null },
  ]} /></QueryClientProvider>);

  const rows = screen.getAllByRole('listitem');
  expect(rows).toHaveLength(2);
  expect(rows[0].className).toContain('border-soft');
  expect(rows[0].className).not.toContain('background-muted');
  expect(rows[0].className).toContain('px-3');
  expect(rows[0].className).toContain('py-3');
  expect(rows[0].textContent).toContain('Grupo aprobador Nivel 1');
  expect(within(rows[0]).getByText('Grupo')).toBeTruthy();
  expect(rows[0].textContent).toContain('Administradores');
  expect(rows[0].textContent).toContain('Decisión tomada por');
  expect(rows[0].textContent).toContain('Ana Acosta');
  expect(rows[0].querySelector('footer')?.className).toContain('text-xs');
  expect(rows[0].querySelector('footer')?.className).not.toContain('border-t');
  expect(rows[0].textContent).not.toContain('Fecha de decisión:');
  const comment = within(rows[0]).getByText('Comentario de decisión');
  expect(comment.nextElementSibling?.textContent).toBe('Revisado');
  const dateFooter = rows[0].querySelector('footer');
  expect(comment).toBeTruthy();
  expect(dateFooter).toBeTruthy();
  expect(comment.compareDocumentPosition(dateFooter!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(rows[1].textContent).toContain('Aprobador Nivel 2');
  expect(rows[1].textContent).toContain('Responsable de seguridad');
  expect(rows[1].textContent).toContain('Pendiente');
  expect(rows[1].querySelector('footer')).toBeNull();
});

it('separa el decisor del aprobador histórico cuando se desconoce la cuenta designada', async () => {
  vi.spyOn(api, 'raw').mockResolvedValue({ ianaId: 'America/Buenos_Aires', windowsId: 'Argentina Standard Time' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  render(<QueryClientProvider client={client}><ApprovalProgress steps={[
    { level: 1, approver: 'Ana Acosta', approverType: 'User', status: 'Approved',
      decidedBy: 'admin', decidedAt: '2026-11-10T20:56:51Z', comment: null },
  ]} /></QueryClientProvider>);

  const row = screen.getByRole('listitem');
  expect(row.textContent).toContain('Aprobador Nivel 1');
  expect(within(row).getByText('Aprobador designado').nextElementSibling?.textContent).toBe('Ana Acosta');
  expect(within(row).getByText('Decisión tomada por').nextElementSibling?.textContent).toBe('admin');
  expect(row.textContent?.match(/Ana Acosta/g)).toHaveLength(1);
});

it.each(['stacked', 'properties'] as const)('identifica el comentario de decisión en %s', layout => {
  render(<ApprovalProgress layout={layout} steps={[{ level: 1, approver: 'Aprobador', status: 'Approved',
    decidedBy: 'admin', decidedAt: null, comment: 'Revisado' }]} />);
  expect(screen.getByText(/Comentario de decisión/)).toBeTruthy();
  expect(screen.getByText('Revisado')).toBeTruthy();
  expect(screen.queryByText(/^Motivo:?$/)).toBeNull();
});

it.each(['stacked', 'properties'] as const)('muestra cuenta y Persona del designado y el decisor en %s', layout => {
  render(<ApprovalProgress layout={layout} steps={[{ level: 1, approver: 'Etiqueta histórica', status: 'Approved',
    approverUsername: 'designado', approverPersonName: 'Ana Acosta',
    decidedBy: 'jgarcia', decidedByPersonName: 'Juan García', decidedAt: null, comment: null }]} />);
  expect(screen.getByText('Cuenta / Persona')).toBeTruthy();
  expect(screen.getByText(/designado/).textContent).toBe('designado (Ana Acosta)');
  expect(screen.getByText(/jgarcia/).textContent).toBe('jgarcia (Juan García)');
  expect(screen.queryByText('Etiqueta histórica')).toBeNull();
});

it.each(['stacked', 'properties'] as const)('no repite la misma cuenta como aprobador y decisor en %s', layout => {
  render(<ApprovalProgress layout={layout} steps={[{ level: 1, approver: 'Ana Acosta', status: 'Approved',
    approverUsername: 'admin', approverPersonName: 'Ana Acosta',
    decidedBy: 'admin', decidedByPersonName: 'Ana Acosta', decidedAt: null, comment: null }]} />);
  const row = screen.getByRole('listitem');
  expect(row.textContent).toContain('admin (Ana Acosta)');
  expect(row.textContent?.match(/admin/g)).toHaveLength(1);
  expect(within(row).queryByText('Decisión tomada por')).toBeNull();
});

it.each(['stacked', 'properties'] as const)('muestra el nombre visible de la cuenta cuando el decisor no tiene Persona en %s', layout => {
  render(<ApprovalProgress layout={layout} steps={[{
    level: 1, approver: 'Seguridad', approverType: 'Group', status: 'Approved',
    decidedBy: 'prueba-aprobador2', decidedByAccountDisplayName: 'Aprobador temporal',
    decidedAt: null, comment: null,
  }]} />);
  expect(screen.getByText('prueba-aprobador2 (Aprobador temporal)')).toBeTruthy();
});

it.each(['stacked', 'properties'] as const)('conserva el nombre visible al presentar una sola vez la cuenta en %s', layout => {
  render(<ApprovalProgress layout={layout} steps={[{
    level: 1, approver: 'prueba-aprobador2', status: 'Approved',
    approverUsername: 'prueba-aprobador2',
    decidedBy: 'prueba-aprobador2', decidedByAccountDisplayName: 'Aprobador temporal',
    decidedAt: null, comment: null,
  }]} />);
  expect(screen.getByText('prueba-aprobador2 (Aprobador temporal)')).toBeTruthy();
  expect(screen.queryByText('Decisión tomada por')).toBeNull();
});
