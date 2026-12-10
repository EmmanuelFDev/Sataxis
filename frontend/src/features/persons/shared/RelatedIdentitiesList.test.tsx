// @vitest-environment jsdom
import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import type { EntityId } from '@/shared/entityId';
import { RelatedIdentitiesList } from './RelatedIdentitiesList';
import { useRelatedIdentitiesInfiniteQuery } from '../hooks/useRelatedIdentitiesInfiniteQuery';

vi.mock('../hooks/useRelatedIdentitiesInfiniteQuery', () => ({
  useRelatedIdentitiesInfiniteQuery: vi.fn(() => ({
    total: 0,
    items: [],
    hasNextPage: false,
    isFetchingNextPage: false,
    fetchNextPage: vi.fn(),
    isLoading: false,
    error: null,
  })),
}));

const positionId = '11111111-1111-4111-8111-111111111111' as EntityId;

afterEach(() => {
  vi.clearAllMocks();
});

it('comparte la búsqueda entre Vigentes, Programados e Historial', () => {
  render(
    <MemoryRouter>
      <RelatedIdentitiesList
        scope={{ kind: 'position', id: positionId }}
        subtitle="Identidades de la Posición"
      />
    </MemoryRouter>,
  );

  expect(screen.getByRole('tab', { name: 'Vigentes' }).getAttribute('aria-selected')).toBe('true');
  fireEvent.change(screen.getByPlaceholderText('Buscar por nombre, email o legajo'), {
    target: { value: 'Ana' },
  });
  fireEvent.click(screen.getByRole('tab', { name: 'Programados' }));
  expect(screen.getByRole('tab', { name: 'Programados' }).getAttribute('aria-selected')).toBe('true');
  fireEvent.click(screen.getByRole('tab', { name: 'Historial' }));

  expect(screen.getByRole('tab', { name: 'Historial' }).getAttribute('aria-selected')).toBe('true');
  expect(screen.getByPlaceholderText('Buscar por nombre, email o legajo')).toHaveProperty('value', 'Ana');
  expect(vi.mocked(useRelatedIdentitiesInfiniteQuery)).toHaveBeenCalledWith(
    { kind: 'position', id: positionId },
    'Ana',
    'assigned',
    20,
    false,
  );
  expect(vi.mocked(useRelatedIdentitiesInfiniteQuery)).toHaveBeenCalledWith(
    { kind: 'position', id: positionId },
    'Ana',
    'scheduled',
    20,
    false,
  );
  expect(vi.mocked(useRelatedIdentitiesInfiniteQuery)).toHaveBeenCalledWith(
    { kind: 'position', id: positionId },
    'Ana',
    'history',
    20,
    true,
  );
});
