// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import type { NotificationDetail } from './notificationTypes';
import { NotificationResultSection } from './NotificationResultSection';
import { NotificationProcessDetails } from './NotificationProcessDetails';
function ResultAndDetails({detail}:{detail:NotificationDetail}) {
  return <><NotificationResultSection detail={detail} /><NotificationProcessDetails detail={detail} /></>;
}
vi.mock('@/services/api', () => ({ api: { raw: vi.fn().mockResolvedValue({ ianaId: 'America/Buenos_Aires' }) } }));
afterEach(cleanup);
function wrapper({children}:{children:ReactNode}) {
  return <QueryClientProvider client={new QueryClient({defaultOptions:{queries:{retry:false}}})}>{children}</QueryClientProvider>;
}
const detail: NotificationDetail = {
  notification: { id:'final',kind:'ProcessResult',title:'Identidad «Ana Martínez» activada: revisión de accesos finalizada',
    summary:'Texto técnico anterior.',processSummary:'Ana Martínez quedó activa y la revisión de sus accesos finalizó.',
    severity:'Success',occurredAt:'2026-11-24T14:34:52Z',receivedAt:'2026-11-24T14:34:52Z',
    isRead:true,readAt:null,isArchived:false,reference:'Ana Martínez',sourceType:'Catalog',sourceId:'root',
    resourceType:'Person',resourceId:'ana',rowVersion:'AQ==',resourceDeleted:false,canApprove:false,canReject:false,
    requiresAction:false,approvalWorkflowId:null,approvalLevel:null,
    event:{operation:'Activar Identidad',resource:'Ana Martínez',facts:[],primaryResource:null,outcome:''},
    state:{code:'Completed',label:'Finalizada',severity:'Success',description:'',decidedAt:null,decidedBy:null} },
  currentStatus:'Completed',businessReference:'',approvalSteps:[],
  resultMetrics:[
    {label:'Trabajos derivados',total:45,completed:45,failed:0,warnings:null,rejected:0,cancelled:0,pending:null},
    {label:'Cuentas del alcance',total:2,completed:null,failed:null,warnings:null,rejected:null,cancelled:null,pending:null},
    {label:'Tareas de acceso',total:19,completed:18,failed:0,warnings:0,rejected:0,cancelled:1,pending:0}],
  resultResolutions:[{taskId:'old',description:'Se dejó sin efecto una revocación anterior porque el acceso volvió a ser necesario.'}],
};
it('deja el resumen como información principal y las cifras reales dentro del detalle cerrado', () => {
  const { container,rerender }=render(<ResultAndDetails detail={detail} />, {wrapper});
  const resultSummary = screen.getByLabelText('resultado de la operación');
  expect(resultSummary.textContent).toBe(detail.notification.processSummary);
  expect(within(resultSummary).getByText('Ana Martínez').tagName).toBe('STRONG');
  expect(screen.queryByText('Texto técnico anterior.')).toBeNull();
  expect(screen.queryByText('Con cancelaciones')).toBeNull();
  const disclosure=screen.getByText('Detalle del proceso').closest('details')!;
  expect(disclosure.open).toBe(false);
  expect(screen.getByRole('table').closest('details')).toBe(disclosure);
  fireEvent.click(screen.getByText('Detalle del proceso'));
  expect(disclosure.open).toBe(true);
  expect(screen.getByRole('table').textContent).toContain('45');
  expect(screen.getByRole('table').textContent).toContain('19');
  expect(screen.getByRole('table').textContent).toContain('18');
  expect(disclosure.textContent).toContain('Cuentas del alcance: 2');
  expect(disclosure.textContent).toContain('revocación anterior');
  expect(container.textContent).not.toContain('Las clases pueden compartir');
  rerender(<ResultAndDetails detail={{...detail,notification:{...detail.notification,id:'inicio',kind:'ProcessStarted'}}} />);
  expect(screen.getByText('Detalle del proceso').closest('details')!.open).toBe(false);
});
it('mantiene el error de las consecuencias aunque el trabajo principal haya terminado', () => {
  render(<ResultAndDetails detail={{...detail,notification:{...detail.notification,
    processSummary:'Ana Martínez quedó inactiva y la revisión de sus accesos finalizó con errores.',
    state:{code:'Failed',label:'Error',severity:'Error',description:'',decidedAt:null,decidedBy:null}}}} />, {wrapper});
  expect(screen.getByText('Error')).toBeTruthy();
  expect(screen.getByText(/quedó inactiva/)).toBeTruthy();
  expect(screen.getByText('Detalle del proceso').closest('details')!.open).toBe(false);
});
