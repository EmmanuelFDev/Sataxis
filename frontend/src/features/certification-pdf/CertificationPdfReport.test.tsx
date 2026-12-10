// @vitest-environment jsdom
import { cleanup, render, screen, within } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import type { CertificationAccessSourceDto, CertificationEvaluationDto } from '@/features/certification-process/domain/certificationExecution.types';
import { eventView } from '@/features/campaigns/domain/campaignPresentation';
import type { CertificationPdfDocument } from './certificationPdf.types';
import { CertificationPdfReport } from './CertificationPdfReport';

afterEach(cleanup);

const identifier='11111111-1111-4111-8111-111111111111';
function documentFor(source: Partial<CertificationAccessSourceDto> = {}): CertificationPdfDocument {
  const access: CertificationEvaluationDto = {
    canonicalKey:'permiso-1', personId:1, accountId:1, technicalPlatformId:1, businessApplicationId:1,
    businessApplicationPublicId:identifier, accessKind:'TechnicalPermission', accessId:1, accessCode:'Required_ACCESS',
    accessDisplayName:'Acceso de prueba', accessComparisonResult:'Compliant', expected:true, observed:true,
    criticality:'Low', recommendation:'', evaluationExplanation:'Coincide con lo esperado.',
    expectedSources:[{sourceType:'FormalPositionRole',sourceId:1,sourceCode:'FormalPositionRole',sourceName:'Cajero',reason:'Requerido por el puesto.',expectedState:'Required',...source}],
    observedSources:[{sourceType:'PlatformConnector',connectorId:1,connectorRunId:1,externalReference:'AD_Required',sourceName:'Conector de prueba',observedAt:null,rawReference:'evidencia-1'}],
    evidenceAvailable:true, personName:'Persona histórica', employeeNumber:'QA-1', accountName:'cuenta_Required',
    technicalPlatformName:'Plataforma de prueba', applicationName:'Aplicación de prueba', organizationUnitName:'Unidad histórica',
    certificationItemId:identifier,fulfillmentTarget:null,effectiveCapabilities:[],technicalRoleResolutions:[],evaluationReasonCode:'',recipientResolution:null,
  };
  return {
    sections:{summary:false,results:false,deviations:false,externalAccounts:false,timeline:true,evidence:false,personDetails:true},
    templateVersion:'certification-run-pdf-v1',preparedAt:'2026-11-04T12:00:00Z',timeZoneId:'UTC',ianaTimeZone:'UTC',requestedBy:'admin',
    data:{
      detail:{
        run:{id:identifier,campaignId:identifier,campaignName:'Campaña histórica',code:'QA',runNumber:'CRT-QA',
          executionQueueItemId:null,status:'Completed',startedAt:'2026-11-03T12:00:00Z',finishedAt:'2026-11-03T12:01:00Z',
          totalItems:1,accessCount:1,incidentCount:0,compliantAccessCount:1,compliantCount:1,missingCount:0,excessCount:0,
          orphanCount:0,forbiddenCount:0,remediationCount:0,evaluationVersion:'certification-evaluation-v2',message:'Ejecución histórica',
          evaluatedCount:1,notEvaluableCount:0,evidenceStatus:'Complete',availableEvidenceSourceCount:1,unavailableEvidenceSourceCount:0,
          retryOfRunId:null,deviationCount:0,systemTimeZoneId:'UTC',verifiedAt:null,verificationComment:'',canVerify:true,rowVersion:'AQ=='},
        evaluations:[access],accessDeviations:[],remediations:[],events:[],evidenceSources:[],certificationEvidencePackage:null,
        campaignScope:null,personResults:[],eventDetails:[{occurredAt:'2026-11-03T12:01:00Z',stage:'EvaluationCompleted',message:'Mensaje histórico sin cambios.'}],
      },
      people:[{runId:identifier,personResult:{
        person:{personPublicId:identifier,personName:'Persona histórica',employeeNumber:'QA-1',capturedAt:'2026-11-03T12:00:00Z',
          formalAssignments:[],laborRoles:[],agileRoles:[]},
        metrics:{status:'CertifiedWithoutFindings',totalItems:1,evaluatedCount:1,compliantCount:1,findingCount:0,notEvaluableCount:0,evidenceComplete:true,withoutApplicableAccess:false},
        historicalContextAvailable:true},accesses:[access],incidents:[]}],
      hierarchy:[],unclassifiedAccesses:[],discovery:[],includesDiscovery:false,
    },
  };
}

it.each([
  ['EvaluationStarted','Evaluación iniciada'], ['ScopeResolved','Alcance resuelto'],
  ['EvidenceCaptured','Evidencia capturada'], ['EvaluationCompleted','Evaluación completada'],
  ['PerformanceMeasured','Métricas de ejecución registradas'], ['FaseFutura','Evento de certificación'],
])('el PDF y la pantalla presentan la fase %s con la misma etiqueta', (stage,label)=>{
  const document=documentFor();
  document.data.detail.eventDetails=[{occurredAt:'2026-11-03T12:01:00Z',stage,message:'Mensaje histórico sin cambios.'}];
  render(<CertificationPdfReport document={document} />);
  const timeline=screen.getByRole('table',{name:'Línea de tiempo'});
  expect(within(timeline).getByRole('cell',{name:label})).toBeTruthy();
  expect(eventView(document.data.detail.eventDetails[0],0).stage).toBe(label);
  expect(within(timeline).getByText('Mensaje histórico sin cambios.')).toBeTruthy();
});

it.each([['Required','Requerido'],['Allowed','Permitido'],['Forbidden','Prohibido'],['EstadoFuturo','Estado no informado']])(
  'el anexo presenta el estado esperado %s en español sin cambiar la evidencia', (expectedState,label)=>{
    const document=documentFor({expectedState});
    const original=JSON.stringify(document);
    render(<CertificationPdfReport document={document} />);
    expect(screen.getByText(`posición y rol laboral · Cajero · ${label}`,{exact:false})).toBeTruthy();
    expect(screen.queryByText(/\(FormalPositionRole\)/)).toBeNull();
    expect(screen.getByRole('table',{name:'Accesos de Persona histórica'})).toBeTruthy();
    expect(JSON.stringify(document)).toBe(original);
  });

it('el anexo conserva los códigos reales, referencias y nombres aunque contengan palabras técnicas',()=>{
  render(<CertificationPdfReport document={documentFor({sourceCode:'RLAB_Required'})} />);
  expect(screen.getByText('posición y rol laboral · Cajero (RLAB_Required) · Requerido',{exact:false})).toBeTruthy();
  expect(screen.getByText(/Required_ACCESS/)).toBeTruthy();
  expect(screen.getByText(/AD_Required/)).toBeTruthy();
});

it('el anexo identifica un origen desconocido en español y conserva su código funcional',()=>{
  render(<CertificationPdfReport document={documentFor({sourceType:'OrigenFuturo',sourceCode:'ROL_HISTORICO'})} />);
  expect(screen.getByText('origen registrado · Cajero (ROL_HISTORICO) · Requerido',{exact:false})).toBeTruthy();
});

it('conserva mensajes y títulos históricos sin traducir códigos contenidos en ellos',()=>{
  const document=documentFor();
  document.data.detail.eventDetails=null;
  document.data.detail.events=['Mensaje histórico con referencia Required_ACCESS.'];
  render(<CertificationPdfReport document={document} />);
  const timeline=screen.getByRole('table',{name:'Línea de tiempo'});
  expect(within(timeline).getByRole('cell',{name:'Evento histórico'})).toBeTruthy();
  expect(within(timeline).getByText('Mensaje histórico con referencia Required_ACCESS.')).toBeTruthy();
  expect(eventView({stage:'EvaluationCompleted',title:'Título histórico',message:'Mensaje original'},0))
    .toMatchObject({stage:'Título histórico',message:'Mensaje original'});
});
