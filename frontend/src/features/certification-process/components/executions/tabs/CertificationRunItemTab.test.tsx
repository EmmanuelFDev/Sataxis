// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import type { CertificationEvaluationDto } from '../../../domain/certificationExecution.types';
import { CertificationRunItemTab } from './CertificationRunItemTab';

afterEach(cleanup);

it('conserva el nombre y código del Ítem y distingue falta de evidencia de ausencia de acceso', () => {
  const item: CertificationEvaluationDto = {
    canonicalKey: 'key', personId: null, accountId: null, technicalPlatformId: null, businessApplicationId: null,
    businessApplicationPublicId: null, accessKind: 'TechnicalRole', accessId: null, accessCode: 'COB', accessDisplayName: 'Cobranza',
    accessComparisonResult: 'NotEvaluable', expected: true, observed: false, criticality: 'High', recommendation: 'Revisar la fuente',
    evaluationExplanation: 'La fuente no está disponible', expectedSources: [], observedSources: [], evidenceAvailable: false,
    personName: 'Ana', employeeNumber: '1', accountName: 'ana', technicalPlatformName: 'AD', applicationName: 'Ventas',
    organizationUnitName: 'Ventas', certificationItemId: 'item-7', fulfillmentTarget: null, effectiveCapabilities: null,
    technicalRoleResolutions: null, evaluationReasonCode: 'Unavailable', recipientResolution: null,
  };
  render(<CertificationRunItemTab item={item} />);
  expect(screen.getByText('Cobranza (COB)')).toBeTruthy();
  expect(screen.getByText('Sin evidencia disponible')).toBeTruthy();
  expect(screen.queryByText('No')).toBeNull();
  expect(screen.queryByRole('button')).toBeNull();
});

it('informa la falta del Ítem exacto sin sustituirlo por otro resultado', () => {
  render(<CertificationRunItemTab item={null} />);
  expect(screen.getByRole('status').textContent).toContain('no está disponible en esta ejecución');
  expect(screen.queryByText('Acceso observado')).toBeNull();
});
