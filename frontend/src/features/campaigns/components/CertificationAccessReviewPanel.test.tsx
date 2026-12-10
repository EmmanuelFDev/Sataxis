// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import type { ReactNode } from 'react';
import type { CertificationReviewAccess } from '../domain/certificationAccessReview.types';
import { CertificationAccessReviewPanel } from './CertificationAccessReviewPanel';

vi.mock('@/shared/ui/FilterBar/FilterBar', () => ({
  FilterBar: ({ children }: { children: ReactNode }) => <div>{children}</div>,
}));
vi.mock('@/shared/ui/FilterBar/PillGroup', () => ({ default: () => null }));
vi.mock('@/shared/ui/Inputs/ExpandableSearchInput', () => ({ SearchInput: () => null }));
vi.mock('../hooks/useCertificationPersonAccessPage', () => ({ useCertificationPersonAccessPage: () => ({
  query: { isSuccess: true, isError: false, isFetching: false }, rows: [access], page: 1, pageSize: 20,
  total: 1, unfilteredTotal: 1, resultFilter: 'all', search: '', sort: null,
  changeFilter: () => {}, changeSearch: () => {}, changeSort: () => {}, changePage: () => {},
}) }));
vi.mock('./CertificationTableMessage', () => ({
  CertificationTableMessage: ({ children }: { children: ReactNode }) => <div>{children}</div>,
}));
vi.mock('./CertificationAccessesTable', () => ({
  CertificationAccessesTable: ({ accesses, onSelectAccess }: {
    accesses: CertificationReviewAccess[];
    onSelectAccess: (access: CertificationReviewAccess) => void;
  }) => (
    <button type="button" onClick={() => onSelectAccess(accesses[0])}>
      Comentarios de {accesses[0]?.accessDisplayName}
    </button>
  ),
}));
vi.mock('./CertificationAnnotations', () => ({
  CertificationAnnotations: ({ itemId, onClose }: { itemId: string; onClose: () => void }) => (
    <div>
      <span>Comentarios del ítem {itemId}</span>
      <button type="button" onClick={onClose}>Volver a accesos</button>
    </div>
  ),
}));

const access: CertificationReviewAccess = {
  key: 'access-1',
  accountName: 'ana',
  accessKind: 'TechnicalRole',
  accessCode: 'ROL_CAJA',
  accessDisplayName: 'Cajero',
  accessComparisonResult: 'Compliant',
  expected: true,
  observed: true,
  criticality: 'Media',
  recommendation: '',
  evaluationExplanation: 'Acceso conforme',
  evidenceAvailable: true,
  certificationItemId: '11111111-1111-4111-8111-111111111111',
};

const commonProps = {
  runId: '22222222-2222-4222-8222-222222222222',
  personId: '33333333-3333-4333-8333-333333333333',
  maxEvidenceAttachmentBytes: 1024,
  ianaTimeZone: 'America/Buenos_Aires',
  emptyTitle: 'Sin accesos',
  emptyDescription: 'No hay accesos para revisar.',
};

afterEach(cleanup);

it('abre los comentarios del acceso y permite volver al mismo listado compartido', () => {
  render(<CertificationAccessReviewPanel {...commonProps} scopeKey="resultado:persona-1" />);

  fireEvent.click(screen.getByRole('button', { name: 'Comentarios de Cajero' }));
  expect(screen.getByText(`Comentarios del ítem ${access.certificationItemId}`)).toBeTruthy();

  fireEvent.click(screen.getByRole('button', { name: 'Volver a accesos' }));
  expect(screen.getByRole('button', { name: 'Comentarios de Cajero' })).toBeTruthy();
});

it('limpia la revisión seleccionada al cambiar de Persona o rama', () => {
  const view = render(<CertificationAccessReviewPanel {...commonProps} scopeKey="resultado:persona-1" />);
  fireEvent.click(screen.getByRole('button', { name: 'Comentarios de Cajero' }));

  view.rerender(<CertificationAccessReviewPanel {...commonProps} scopeKey="resultado:persona-2" />);

  expect(screen.queryByText(`Comentarios del ítem ${access.certificationItemId}`)).toBeNull();
  expect(screen.getByRole('button', { name: 'Comentarios de Cajero' })).toBeTruthy();
});
