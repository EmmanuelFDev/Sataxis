// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { NotificationProcessSummary } from './NotificationProcessSummary';
import { notificationResourceNavigation } from './notificationResourceNavigation';

afterEach(cleanup);

it('destaca cada coincidencia literal exacta del recurso en el resumen', () => {
  render(<NotificationProcessSummary
    summary="Ana García quedó inactiva. Ana García conserva su historial."
    resource="Ana García"
  />);
  const matches = screen.getAllByText('Ana García');
  expect(matches).toHaveLength(2);
  expect(matches.every(match => match.tagName === 'STRONG')).toBe(true);
});

it('no aproxima mayúsculas ni acentos al buscar el valor exacto', () => {
  render(<NotificationProcessSummary summary="Ana García quedó inactiva." resource="ana garcia" />);
  expect(screen.getByLabelText('resumen del proceso').textContent).toBe('Ana García quedó inactiva. Recurso ana garcia.');
  expect(screen.getByText('ana garcia').tagName).toBe('STRONG');
});

it('mantiene texto plano cuando el valor exacto no está presente', () => {
  render(<NotificationProcessSummary summary="Ana García quedó inactiva." resource="Ana Martínez" />);
  expect(screen.getByLabelText('resumen del proceso').textContent).toBe('Ana García quedó inactiva. Recurso Ana Martínez.');
  expect(screen.getByText('Ana Martínez').tagName).toBe('STRONG');
});

it('agrega la entidad navegable con una frase natural cuando el resumen no la contiene', () => {
  const onNavigate = vi.fn();
  const target = notificationResourceNavigation({ kind: 'actionGovernancePolicy', id: 'policy-id', label: 'create_identidad', parentId: null })!;
  render(<MemoryRouter><NotificationProcessSummary summary="El cambio se aplicó." resource="create_identidad"
    resourceKind="actionGovernancePolicy" target={target} onNavigate={onNavigate} /></MemoryRouter>);
  expect(screen.getByLabelText('resumen del proceso').textContent)
    .toBe('El cambio se aplicó. En la política de cambio create_identidad.');
  fireEvent.click(screen.getByRole('link', { name: 'create_identidad' }));
  expect(onNavigate).toHaveBeenCalledWith(target);
});

it('conserva la navegación de la entidad sin propagar el click al contenedor', () => {
  const onNavigate = vi.fn();
  const onContainerClick = vi.fn();
  const target = notificationResourceNavigation({ kind: 'person', id: 'person-id', label: 'Ana García', parentId: null })!;
  render(<MemoryRouter><div onClick={onContainerClick}>
    <NotificationProcessSummary summary="Ana García quedó inactiva." resource="Ana García"
      target={target} onNavigate={onNavigate} />
  </div></MemoryRouter>);
  const link = screen.getByRole('link', { name: 'Ana García' });
  expect(link.className).toContain('font-semibold');
  fireEvent.click(link);
  expect(onNavigate).toHaveBeenCalledWith(target);
  expect(onContainerClick).not.toHaveBeenCalled();
});
