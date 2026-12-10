// @vitest-environment jsdom

import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CertificationRunCoverageRow } from '../domain/certificationRunCoverage.types';
import { CertificationRunCoveragePanel } from './CertificationRunCoveragePanel';

vi.mock('@/shared/ui/DataGrid/DataGrid', () => ({
  DataGrid: ({ rows }: { rows: CertificationRunCoverageRow[] }) => (
    <div data-testid="coverage-grid" data-row-count={rows.length} />
  ),
}));

afterEach(cleanup);

function coverageRow(index: number): CertificationRunCoverageRow {
  return {
    id: String(index),
    label: `Alcance ${index}`,
    people: 1,
    completelyEvaluatedPeople: 1,
    coverageIncompletePeople: 0,
    applicableAccesses: 1,
    evaluatedAccesses: 1,
    compliantAccesses: 1,
    notEvaluableAccesses: 0,
    accessFindings: 0,
    accountFindings: 0,
    hasIncompleteEvidence: false,
  };
}

describe('CertificationRunCoveragePanel', () => {
  it('reserva el alto de la página y muestra el paginador completo', () => {
    render(<CertificationRunCoveragePanel
      title="Cobertura por plataforma"
      subtitle="Cobertura evaluada."
      rows={Array.from({ length: 6 }, (_, index) => coverageRow(index + 1))}
      displayMode="pagination"
      itemLabel={{ singular: 'plataforma', plural: 'plataformas' }}
    />);

    expect(screen.getByTestId('coverage-grid').parentElement?.style.minHeight).toBe('376px');
    expect(screen.getByText('6 coberturas')).toBeTruthy();
    expect(screen.getByText('página 1 de 2')).toBeTruthy();
    expect(screen.getByText('Registros por página')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Ir a la primera página' })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Ir a la última página' })).toBeTruthy();
  });
});
