// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import type { AgileRoleConfigurationSummary } from '../domain/agileRoleConfiguration.types';
import type { AgileStructureKind } from '../../shared/domain/agileStructureKind';
import { AgileRoleConfigurationsTab } from '../../roles/components/AgileRoleConfigurationsTab';
import { AgileStructureRoleConfigurationsTab } from './AgileStructureRoleConfigurationsTab';

vi.mock('@/services/displayTimeZone', () => ({ useDisplayTimeZone: () => 'America/Argentina/Buenos_Aires' }));

const id = '11111111-1111-4111-8111-111111111111' as EntityId;
const roleId = '22222222-2222-4222-8222-222222222222' as EntityId;
const structureId = '33333333-3333-4333-8333-333333333333' as EntityId;
const own = governedOperationSummarySchema.parse({
  taskId: '44444444-4444-4444-8444-444444444444', entityType: 'AgileStructureRoleConfiguration',
  operationType: 'Deactivate', actionLabel: 'Desactivación', status: 'Paused',
  presentationState: 'PendingApproval', jobType: 'AgileStructureRoleConfigurationApplication',
  requestedAt: '2026-11-06T00:00:00Z', availableAt: '2026-11-06T00:00:00Z',
  summary: 'Configuración pendiente de aprobación.',
  childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 },
  isPending: true, isTerminal: false, applied: false, effectiveState: 'Pending',
});
const personal = governedOperationSummarySchema.parse({
  ...own, taskId: '55555555-5555-4555-8555-555555555555', entityType: 'PersonAgileRoleAssignment',
  operationType: 'AssignRelation', actionLabel: 'Asignación', elementTypeLabel: 'Asignación Agile',
});
const contexts = ['Tribe', 'Squad', 'Chapter', 'Guild', 'Rol Agile'] as const;

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function show(context: typeof contexts[number], includeOwn: boolean) {
  const structureType: AgileStructureKind = context === 'Rol Agile' ? 'Chapter' : context;
  const item: AgileRoleConfigurationSummary = {
    id, rowVersion: 'AAAAAAAAAAE=', agileRoleId: roleId, agileRoleCode: 'QA_ROLE',
    agileRoleName: 'Rol QA', structureType, structureId, structureName: 'Estructura QA',
    validFrom: null, validTo: null, status: 'Activo', technicalRoleCount: 0, technicalPermissionCount: 0,
    assignedPeople: 1, governedOperations: includeOwn ? [own] : [],
    pendingOperations: includeOwn ? [personal, own] : [personal],
  };
  vi.spyOn(api, 'raw').mockResolvedValue({ items: [item], total: 1, page: 1, pageSize: 10 });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<MemoryRouter><QueryClientProvider client={client}>
    {context === 'Rol Agile'
      ? <AgileRoleConfigurationsTab role={{ id: roleId, code: 'QA_ROLE', name: 'Rol QA' }} canManage={false} />
      : <AgileStructureRoleConfigurationsTab structure={{ id: structureId, code: 'QA', name: 'Estructura QA', structureType }} canManage={false} />}
  </QueryClientProvider></MemoryRouter>);
}

it.each(contexts)('%s: conserva la tarea propia y excluye la personal del indicador', async context => {
  show(context, true);
  const trigger = await screen.findByRole('link', { name: /Desactivación.*aprobación/i });
  expect(trigger.getAttribute('data-operation-trigger')).toBe(own.taskId);
  expect(screen.queryByRole('link', { name: /Asignación Agile/ })).toBeNull();
  expect(screen.queryByRole('button', { name: '+1 tarea' })).toBeNull();
});

it.each(contexts)('%s: una tarea personal no sustituye ni oculta la configuración', async context => {
  show(context, false);
  await screen.findByText(context === 'Rol Agile' ? 'Estructura QA' : 'Rol QA');
  expect(screen.queryByRole('link', { name: /Asignación Agile/ })).toBeNull();
});
