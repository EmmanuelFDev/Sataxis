import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { getAgileRoleAssignedPeople, getStructureAssignedPeople, validateAgilePersonAssignmentAvailability } from './agilePersonAssignmentsRepository';

afterEach(() => vi.restoreAllMocks());
const id = '11111111-1111-4111-8111-111111111111';
const page = { items: [], total: 5001, page: 3, pageSize: 100,
  counts: { current: 5001, scheduled: 0, history: 0, total: 5001 }, nextValidityBoundary: null };

it.each(['structure', 'role'])('pide una sola página sin recorrer el total (%s)', async scope => {
  const read = vi.spyOn(api, 'raw').mockResolvedValue(page);
  const signal = new AbortController().signal;
  const request = { page: 3, pageSize: 100, search: '  Ana  ', bucket: 'current' as const, sortBy: 'person', sortDir: 'desc' as const };
  const result = scope === 'structure' ? await getStructureAssignedPeople('Guild', id, request, signal)
    : await getAgileRoleAssignedPeople(id, request, signal);
  expect(result).toBe(page); expect(read).toHaveBeenCalledOnce();
  const [path, options] = read.mock.calls[0];
  const url = new URL(path, 'http://localhost');
  expect(url.pathname).toBe('/api/agile/personroleassignments/table');
  expect(Object.fromEntries(url.searchParams)).toEqual({ page: '3', pageSize: '100', bucket: 'current',
    search: 'Ana', sortBy: 'person', sortDir: 'desc', ...(scope === 'structure' ? { structureType: 'Guild', structureId: id } : { agileRoleId: id }) });
  expect(options?.signal).toBe(signal);
});

it('consulta disponibilidad con la vigencia completa sin descargar asignaciones', async () => {
  const read = vi.spyOn(api, 'raw').mockResolvedValue(undefined);
  const payload = { personId: id, structureType: 'Guild' as const, structureId: id, agileRoleId: id,
    assignmentMode: 'Temporal', validFrom: '2030-01-01T10:00:00.000Z', validTo: '2030-02-01T10:00:00.000Z' };
  await validateAgilePersonAssignmentAvailability(payload);
  expect(read).toHaveBeenCalledExactlyOnceWith('/api/agile/personroleassignments/availability',
    { method: 'POST', body: JSON.stringify(payload), query: true, signal: undefined });
});
