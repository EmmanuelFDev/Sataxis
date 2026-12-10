// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import { NotificationOutcomeState } from './NotificationOutcomeState';
import type { UserNotification } from './notificationTypes';

afterEach(cleanup);
const notice: UserNotification = { id:'notice',kind:'ProcessResult',title:'Final con errores',summary:'Error original',severity:'Error',
  occurredAt:'2026-11-24T10:00:00Z',receivedAt:'2026-11-24T10:00:00Z',isRead:true,readAt:null,isArchived:false,reference:'',
  sourceType:'Catalog',sourceId:'task',resourceType:'Person',resourceId:'person',rowVersion:'AQ==',resourceDeleted:false,
  canApprove:false,canReject:false,requiresAction:false,approvalWorkflowId:null,approvalLevel:null,
  state:{code:'CompletedAfterRetry',label:'Completado tras reintento',severity:'Success',description:'Se conserva el fallo original.',
    decidedAt:null,decidedBy:null,changedAt:'2026-11-24T11:00:00Z'} };

it('conserva el error del intento y presenta el seguimiento posterior como otro dato', () => {
  render(<NotificationOutcomeState notice={notice} />);
  expect(screen.getByText('Finalizado con errores')).toBeTruthy();
  expect(screen.getByText('Seguimiento actual')).toBeTruthy();
  expect(screen.getByText('Completado tras reintento')).toBeTruthy();
});

it('un inicio histórico no afirma que la operación siga en ejecución', () => {
  render(<NotificationOutcomeState notice={{...notice,kind:'ProcessStarted',severity:'Information',state:null}} />);
  expect(screen.getByText('Inicio registrado')).toBeTruthy();
  expect(screen.queryByText('En ejecución')).toBeNull();
});
