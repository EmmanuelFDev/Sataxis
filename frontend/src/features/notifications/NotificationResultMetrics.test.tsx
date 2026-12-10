// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import { NotificationResultMetrics } from './NotificationResultMetrics';
afterEach(cleanup);
it('muestra todas las categorías sin inventar cifras ni agregar explicaciones', () => {
  render(<NotificationResultMetrics groups={[{label:'Accesos',total:3,completed:null,failed:1,warnings:null,rejected:1,cancelled:null,pending:null}]} />);
  expect(screen.getAllByText('—').length).toBeGreaterThan(0);
  expect(screen.getByRole('table').textContent).toContain('Rechazados');
  expect(screen.getByRole('table').textContent).toContain('Pendientes');
  expect(screen.queryByText(/Las clases pueden/)).toBeNull();
});
