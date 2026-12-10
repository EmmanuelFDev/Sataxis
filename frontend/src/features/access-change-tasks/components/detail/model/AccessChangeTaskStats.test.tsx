// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import { systemTimeZoneQueryKey } from '@/services/systemTimeZone';
import { mapAccessChangeTask } from '../../../domain/accessChangeTask.mapper';
import { AccessChangeTaskStats } from './AccessChangeTaskStats';
import { AccessChangeTaskSummaryTab } from './AccessChangeTaskSummaryTab';

afterEach(cleanup);

it('muestra los votos, el motivo y el tipo de una solicitud local', () => {
  const task = mapAccessChangeTask({
    id: 'ficha-local',
    jobType: 'ModelChangeRequest',
    applicationStatus: 'PendingApproval',
    executor: 'Api',
    resultJson: '{}',
    approvalRequirements: [{
      workflowId: 'flujo', operationType: 'UpdateAttributes', operationLabel: 'Modificar', policyId: null, policyName: 'Política',
      status: 'Pending', requiredApprovalCount: 1, approvalCount: 0,
      currentLevel: 1, canApprove: true, canReject: true,
    }],
    changeContext: {
      operation: 'Modificar', resource: 'Proceso de negocio', requestedBy: 'Solicitante',
      requestReason: 'Motivo de la solicitud local', observations: '', changes: [],
    },
  });

  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  client.setQueryData(systemTimeZoneQueryKey, { ianaId: 'UTC' });
  render(
    <QueryClientProvider client={client}>
      <AccessChangeTaskStats task={task} />
      <AccessChangeTaskSummaryTab task={task} />
    </QueryClientProvider>
  );

  expect(screen.queryByText('No requerida')).toBeNull();
  expect(screen.getByText('de 1 requeridas')).toBeTruthy();
  expect(screen.getByText('Motivo de la solicitud local')).toBeTruthy();
  expect(screen.getByText('Solicitud de cambio de modelo')).toBeTruthy();
});
