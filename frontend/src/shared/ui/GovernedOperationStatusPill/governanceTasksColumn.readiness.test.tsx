// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import type { GridRenderCellParams } from '@mui/x-data-grid';
import { MemoryRouter } from 'react-router-dom';
import { createGovernanceTasksColumn } from './governanceTasksColumn';
import {
  governedOperationSummarySchema,
  type GovernedOperationSummary,
} from '@/shared/governed-operations/governedOperationSchema';

afterEach(cleanup);
type Row = { id: string; operations: GovernedOperationSummary[] };

it.each(['loading', 'error'] as const)(
  'no reemplaza las tareas reales con feedback de estado %s', (readiness) => {
    const operations = [governedOperationSummarySchema.parse({
      taskId: '11111111-1111-4111-8111-111111111111',
      entityType: 'Person',
      operationType: 'Activate',
      operationLabel: 'Activación anterior',
      jobType: 'AgilePersonLifecycle',
      status: 'Paused',
      presentationState: 'PendingApproval',
      summary: '',
      requestedAt: '2026-11-12T12:00:00Z',
      availableAt: '2026-11-12T12:00:00Z',
      isPending: true,
      isTerminal: false,
      applied: false,
      effectiveState: 'Pending',
      childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 },
    })] satisfies GovernedOperationSummary[];
    const column = createGovernanceTasksColumn<Row>({ readiness, getOperations: row => row.operations });
    render(<MemoryRouter>{column.renderCell?.({ row: { id: 'recurso', operations } } as GridRenderCellParams<Row>)}</MemoryRouter>);
    expect(screen.getByText('Activación por aprobar')).toBeTruthy();
    expect(screen.queryByText('Consultando tareas…')).toBeNull();
    expect(screen.queryByText('Sin verificar')).toBeNull();
    expect(screen.queryByText('Sin tareas pendientes')).toBeNull();
    expect(operations).toHaveLength(1);
  },
);
