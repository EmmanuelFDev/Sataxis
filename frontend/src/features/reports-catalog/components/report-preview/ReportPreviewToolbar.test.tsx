// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { ReportPreviewToolbar } from './ReportPreviewToolbar';

afterEach(cleanup);

it('presenta Resultado de la solicitud sólo como píldoras y no lo duplica en el menú', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={client}>
      <ReportPreviewToolbar
        reportCode="APPROVAL_HISTORY"
        loading={false}
        filterDefinitions={[
          {
            name: 'resultado_solicitud',
            label: 'Resultado de la solicitud',
            type: 'select',
            options: [
              { value: '', label: 'Todos' },
              { value: 'Pendiente', label: 'Pendiente' },
              { value: 'Aprobada', label: 'Aprobada' },
              { value: 'Rechazada', label: 'Rechazada' },
            ],
          },
          {
            name: 'decision',
            label: 'Decisión del nivel',
            type: 'select',
            options: [{ value: '', label: 'Todas' }, { value: 'Aprobada', label: 'Aprobada' }],
          },
        ]}
        filterValues={{}}
        statusFilter="resultado_solicitud"
        onFilterChange={vi.fn()}
        onDateRangeChange={vi.fn()}
      />
    </QueryClientProvider>,
  );

  await userEvent.setup().click(screen.getByRole('button', { name: 'Filtrar' }));
  expect(await screen.findByText('Decisión del nivel')).toBeTruthy();
  expect(screen.queryByText('Resultado de la solicitud')).toBeNull();
  client.clear();
});
