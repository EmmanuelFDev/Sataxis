// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it } from 'vitest';
import { ConnectorRunWarnings } from './ConnectorDialogs';
import { ConnectorRunWarningsSummary, resolveStatusGroup } from './ConnectorRunsTable';

afterEach(cleanup);

describe('detalle de advertencias de una ejecución de Conector', () => {
  it('muestra el código y el mensaje de cada advertencia', () => {
    render(<ConnectorRunWarnings
      expectedCount={2}
      loading={false}
      failed={false}
      warnings={[
        {
          connectorRunId: '11111111-1111-4111-8111-111111111111',
          code: 'UNMAPPED_ACCESS',
          title: 'Accesos sin correspondencia',
          message: 'Se encontraron accesos sin correspondencia.',
        },
        {
          connectorRunId: '11111111-1111-4111-8111-111111111111',
          code: 'INCOMPLETE_COVERAGE',
          title: 'Cobertura incompleta',
          message: 'La cobertura de la captura quedó incompleta.',
        },
      ]}
    />);

    expect(screen.getByText('2 advertencias')).toBeTruthy();
    expect(screen.getByText('Accesos sin correspondencia')).toBeTruthy();
    expect(screen.getByText('Código técnico: UNMAPPED_ACCESS')).toBeTruthy();
    expect(screen.getByText('Se encontraron accesos sin correspondencia.')).toBeTruthy();
    expect(screen.getByText('Cobertura incompleta')).toBeTruthy();
    expect(screen.getByText('Código técnico: INCOMPLETE_COVERAGE')).toBeTruthy();
    expect(screen.getByText('La cobertura de la captura quedó incompleta.')).toBeTruthy();
  });

  it('clasifica como advertencia una ejecución completada cuyo conteo lo indica', () => {
    expect(resolveStatusGroup('Completed', 0, 1)).toBe('warning');
    expect(resolveStatusGroup('Completed', 0, 0)).toBe('completed');
  });

  it('resume la primera advertencia, muestra +N y expone todas en el tooltip', async () => {
    render(<ConnectorRunWarningsSummary
      warningCount={2}
      warnings={[
        {
          connectorRunId: '11111111-1111-4111-8111-111111111111',
          code: 'UNMAPPED_ACCESS',
          title: 'Accesos sin correspondencia',
          message: 'Dos accesos no pudieron atribuirse al catálogo.',
        },
        {
          connectorRunId: '11111111-1111-4111-8111-111111111111',
          code: 'INCOMPLETE_COVERAGE',
          title: 'Cobertura incompleta',
          message: 'La captura no tuvo cobertura completa.',
        },
      ]}
    />);

    const trigger = screen.getByText('Accesos sin correspondencia +1');
    await userEvent.setup().hover(trigger);
    expect(await screen.findByText('Cobertura incompleta')).toBeTruthy();
    expect(await screen.findByText('La captura no tuvo cobertura completa.')).toBeTruthy();
  });
});
