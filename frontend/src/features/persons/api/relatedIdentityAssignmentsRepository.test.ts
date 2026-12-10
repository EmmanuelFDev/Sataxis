import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import { listRelatedIdentityAssignments } from './relatedIdentityAssignmentsRepository';

const positionId = '11111111-1111-4111-8111-111111111111' as EntityId;
const organizationUnitId = '22222222-2222-4222-8222-222222222222' as EntityId;
const instant = '2026-11-16T14:00:00.000Z';

afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
});

function mockEmptySearchResponse() {
  return vi.spyOn(api, 'post').mockResolvedValue({
    records: [],
    paginationInfo: { page: 1, size: 20, pageCount: 0, recordCount: 0 },
  });
}

it('pide el contrato visible sin expandir entidades completas ni sus referencias ajenas', async () => {
  const post = mockEmptySearchResponse();
  await listRelatedIdentityAssignments({ kind: 'organizationUnit', id: organizationUnitId }, 'assigned');
  const request = post.mock.calls[0][1] as { fields: string[]; expand?: string[] };
  expect(request.expand).toBeUndefined();
  expect(request.fields).not.toContain('*');
  expect(request.fields).toEqual(expect.arrayContaining([
    'PersonId', 'Person.EmployeeNumber', 'Person.FirstName', 'Person.LastName', 'Person.Email',
    'OrganizationUnitPosition.Position.Name', 'OrganizationUnitPosition.OrganizationUnit.Name',
    'IsPrimary', 'ValidFrom', 'ValidTo', 'AssignmentSource',
  ]));
});

it('envía la búsqueda de Persona dentro de la misma consulta paginada de asignaciones', async () => {
  const post = mockEmptySearchResponse();
  await listRelatedIdentityAssignments({ kind: 'position', id: positionId }, 'history', 3, 100, 'Ana María Rojas');
  expect(post).toHaveBeenCalledTimes(1);
  expect(post).toHaveBeenCalledWith('/api/personorganizationalassignments/search', expect.objectContaining({
    pagination: { page: 3, size: 100 },
    filter: expect.objectContaining({
      groups: [{ operator: 'OR', filters: [
        { field: 'Person.EmployeeNumber', operator: 'CONTAINS', value: 'Ana María Rojas' },
        { field: 'Person.FirstName', operator: 'CONTAINS', value: 'Ana María Rojas' },
        { field: 'Person.LastName', operator: 'CONTAINS', value: 'Ana María Rojas' },
        { field: 'Person.Email', operator: 'CONTAINS', value: 'Ana María Rojas' },
      ], groups: expect.arrayContaining([
        { operator: 'AND', filters: [
          { field: 'Person.FirstName', operator: 'CONTAINS', value: 'Ana María' },
          { field: 'Person.LastName', operator: 'CONTAINS', value: 'Rojas' },
        ], groups: [] },
        { operator: 'AND', filters: [
          { field: 'Person.LastName', operator: 'CONTAINS', value: 'Ana María' },
          { field: 'Person.FirstName', operator: 'CONTAINS', value: 'Rojas' },
        ], groups: [] },
      ]) }],
    }),
  }), { query: true, signal: undefined });
});

it('consulta sólo las asignaciones vigentes en la vista Vigentes', async () => {
  vi.useFakeTimers();
  vi.setSystemTime(new Date(instant));
  const post = mockEmptySearchResponse();

  await listRelatedIdentityAssignments({ kind: 'position', id: positionId }, 'assigned');

  expect(post).toHaveBeenCalledWith('/api/personorganizationalassignments/search', expect.objectContaining({
    filter: {
      operator: 'AND',
      filters: [
        { field: 'OrganizationUnitPosition.PositionId', operator: 'EQUAL', value: positionId },
        { field: 'ValidFrom', operator: 'LESSEQ', value: instant },
      ],
      groups: [{
        operator: 'OR',
        filters: [
          { field: 'ValidTo', operator: 'EQUAL', value: null },
          { field: 'ValidTo', operator: 'GREATER', value: instant },
        ],
        groups: [],
      }],
    },
    order: [
      { field: 'Person.LastName', direction: 'ASC' },
      { field: 'Person.FirstName', direction: 'ASC' },
    ],
  }), { query: true, signal: undefined });
});

it('consulta sólo los períodos cerrados en la vista Historial', async () => {
  vi.useFakeTimers();
  vi.setSystemTime(new Date(instant));
  const post = mockEmptySearchResponse();

  await listRelatedIdentityAssignments({ kind: 'organizationUnit', id: organizationUnitId }, 'history');

  expect(post).toHaveBeenCalledWith('/api/personorganizationalassignments/search', expect.objectContaining({
    filter: {
      operator: 'AND',
      filters: [
        { field: 'OrganizationUnitPosition.OrganizationUnitId', operator: 'EQUAL', value: organizationUnitId },
        { field: 'ValidTo', operator: 'LESSEQ', value: instant },
      ],
      groups: [],
    },
    order: [
      { field: 'ValidTo', direction: 'DESC' },
      { field: 'Person.LastName', direction: 'ASC' },
      { field: 'Person.FirstName', direction: 'ASC' },
    ],
  }), { query: true, signal: undefined });
});

it('consulta sólo los períodos futuros en la vista Programados', async () => {
  vi.useFakeTimers();
  vi.setSystemTime(new Date(instant));
  const post = mockEmptySearchResponse();

  await listRelatedIdentityAssignments({ kind: 'position', id: positionId }, 'scheduled');

  expect(post).toHaveBeenCalledWith('/api/personorganizationalassignments/search', expect.objectContaining({
    filter: {
      operator: 'AND',
      filters: [
        { field: 'OrganizationUnitPosition.PositionId', operator: 'EQUAL', value: positionId },
        { field: 'ValidFrom', operator: 'GREATER', value: instant },
      ],
      groups: [{
        operator: 'OR',
        filters: [
          { field: 'ValidTo', operator: 'EQUAL', value: null },
          { field: 'ValidTo', operator: 'GREATER', value: instant },
        ],
        groups: [],
      }],
    },
    order: [
      { field: 'ValidFrom', direction: 'ASC' },
      { field: 'Person.LastName', direction: 'ASC' },
      { field: 'Person.FirstName', direction: 'ASC' },
    ],
  }), { query: true, signal: undefined });
});
