// @vitest-environment jsdom

import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import type { EntityId } from '@/shared/entityId';
import type {
  CertificationPersonResult,
  CertificationPersonResultMetrics,
} from '../domain/campaignTypes';
import { CertificationCurrentStatusMap } from './CertificationRunOutcomeSummary';

afterEach(cleanup);

function buildPersonResult(
  metrics: Partial<CertificationPersonResultMetrics> = {},
): CertificationPersonResult {
  return {
    person: {
      personPublicId: '00000000-0000-0000-0000-000000000001' as EntityId,
      personName: 'Ana Martínez',
      employeeNumber: 'SATAXIS-TEST-0105',
      capturedAt: '2026-12-09T13:35:17Z',
      formalAssignments: [],
      laborRoles: [],
      agileRoles: [],
    },
    metrics: {
      status: 'CoverageIncomplete',
      totalItems: 4,
      evaluatedCount: 0,
      compliantCount: 0,
      findingCount: 0,
      accountFindingCount: 0,
      totalDeviationCount: 0,
      notEvaluableCount: 4,
      evidenceComplete: false,
      withoutApplicableAccess: false,
      ...metrics,
    },
    historicalContextAvailable: true,
  };
}

describe('CertificationCurrentStatusMap', () => {
  it('muestra un estado neutral cuando no existen accesos evaluados', () => {
    render(<CertificationCurrentStatusMap personResults={[buildPersonResult()]} />);

    expect(screen.getByText('Sin evaluaciones disponibles')).toBeTruthy();
    expect(screen.getByText('No hay identidades con accesos evaluados para determinar desvíos.')).toBeTruthy();
    expect(screen.queryByText('No se detectaron identidades con desvíos')).toBeNull();
  });

  it('reserva el estado exitoso para evaluaciones completas sin desvíos', () => {
    render(<CertificationCurrentStatusMap personResults={[
      buildPersonResult({
        status: 'CertifiedWithoutFindings',
        totalItems: 4,
        evaluatedCount: 4,
        compliantCount: 4,
        notEvaluableCount: 0,
        evidenceComplete: true,
      }),
    ]} />);

    expect(screen.getByText('No se detectaron identidades con desvíos')).toBeTruthy();
    expect(screen.getByText('Las identidades evaluadas no presentan problemas de acceso.')).toBeTruthy();
    expect(screen.queryByText('Sin evaluaciones disponibles')).toBeNull();
  });
});
