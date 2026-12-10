import { UserRound } from 'lucide-react';
import { Pill } from '@/shared/ui/Pill/Pill';
import { CERTIFICATION_ACCESS_COMPARISON_LABELS, CERTIFICATION_PERSON_STATUS_LABELS, CERTIFICATION_PERSON_STATUS_DESCRIPTIONS,
  personStatusGlow, accessComparisonGlow, accessApplicationLabel, accessConnectorLabel } from '@/features/campaigns/domain/certificationPersonResultsPresentation';
import { certificationExpectedSourceLabel, certificationExplanation } from '@/features/campaigns/domain/certificationAccessPresentation';
import { t } from '@/utils/display';
import type { CertificationPdfDocument } from './certificationPdf.types';
import { pdfAgileContext, pdfDate, pdfFormalContext, pdfLaborContext, pdfPersonAnchor } from './certificationPdfPresentation';
import { PrintTable } from './PrintTable';

export function CertificationPdfPeople({ document }: { document: CertificationPdfDocument }) {
  return <>{document.data.people.map(({ personResult: result, accesses, incidents }, personIndex) => {
    const person = result.person;
    const observations = document.data.unclassifiedAccesses.filter(row => row.personPublicId === person.personPublicId);
    return <section data-pdf-person key={person.personPublicId} id={pdfPersonAnchor(person.personPublicId)} className={`pdf-person${personIndex === 0 ? ' pdf-person-first' : ''}`}>
      <div className="pdf-person-header"><h2><UserRound />{person.personName}</h2><p className="pdf-meta">Legajo: {person.employeeNumber || 'No informado'} · Captura: {pdfDate(person.capturedAt, document.ianaTimeZone)} · <a href={document.sections.results ? '#resultados' : '#identidades'}>{document.sections.results ? 'Volver a Resultados' : 'Volver al inicio del anexo'}</a></p>
      <Pill variant="slate" glowColor={personStatusGlow(result.metrics.status)} showIcon>{CERTIFICATION_PERSON_STATUS_LABELS[result.metrics.status]}</Pill>
      <p className="pdf-note">{CERTIFICATION_PERSON_STATUS_DESCRIPTIONS[result.metrics.status]}</p>
      </div>
      <div className="pdf-properties"><div><strong>Estructura formal / Posición</strong><span>{pdfFormalContext(person)}</span></div>
        <div><strong>Roles laborales</strong><span>{pdfLaborContext(person)}</span></div><div><strong>Organización Agile</strong><span>{pdfAgileContext(person)}</span></div>
        <div><strong>Accesos registrados</strong>{result.metrics.evaluatedCount} evaluados · {result.metrics.compliantCount} conformes · {result.metrics.findingCount} desvíos de accesos · {result.metrics.accountFindingCount ?? 0} desvíos de Cuentas · {result.metrics.notEvaluableCount} no evaluables · {observations.length} no catalogados</div></div>
      {!result.historicalContextAvailable && <p className="pdf-note">Contexto histórico de la Identidad no disponible en esta Ejecución.</p>}
      <h3>Incidencias</h3><PrintTable label={`Incidencias de ${person.personName}`} headers={['Incidencia', 'Cuenta / Conector', 'Impacto', 'Causa / Siguiente paso']}
        rows={(incidents ?? []).map(incident => [<span id={`${pdfPersonAnchor(person.personPublicId)}-incidencia-${incident.id}`}>{incident.title}</span>,
          `${incident.accountName}\n${incident.connectorName}`, `${incident.affectsResult ? 'Afecta el resultado' : 'Informativa'}\n${incident.affectedAccessCount > 0 ? `${incident.affectedAccessCount} accesos conocidos afectados` : 'Sin accesos afectados identificados. El impacto total puede no estar determinado.'}`, `${incident.message}\n${incident.applications.join(', ')}`])} />
      {accesses.length === 0 && <p className="pdf-empty">Sin accesos registrados dentro del alcance. El resultado de la Identidad también considera las Cuentas y la cobertura de evidencia.</p>}
      {accesses.length > 0 && <table className="pdf-person-accesses" aria-label={`Accesos de ${person.personName}`}>
        <thead><tr><th>Accesos de {person.personName} · {person.employeeNumber} · {accesses.length} registros</th></tr></thead><tbody>
      {accesses.map((access, index) => <tr key={`${access.canonicalKey}-${index}`} data-pdf-access><td><div className="pdf-access-detail">
        <h3>{access.accessDisplayName || access.accessCode} <Pill variant="slate" glowColor={accessComparisonGlow(access.accessComparisonResult)} showIcon>{CERTIFICATION_ACCESS_COMPARISON_LABELS[access.accessComparisonResult] ?? t(access.accessComparisonResult)}</Pill></h3>
        <div className="pdf-properties"><div><strong>Aplicación / Conector</strong>{accessApplicationLabel(access)} · {accessConnectorLabel(access)}</div>
          <div><strong>Acceso / Cuenta / Criticidad</strong>{access.accessCode} · {t(access.accessKind)} · {access.accountName || 'Sin Cuenta identificada'} · {t(access.criticality)}</div>
          <div><strong>Capacidades efectivas</strong>{access.effectiveCapabilities?.map(capability => `${capability.name} (${capability.code}) · ${t(capability.criticality)}`).join('\n') || 'Sin capacidades derivadas'}</div>
          <div><strong>Comparación</strong>Esperado: {access.expected ? 'Sí' : 'No'} · Observado: {access.observed ? 'Sí' : 'No'} · Evidencia: {access.evidenceAvailable ? 'Disponible' : 'No disponible'}</div></div>
        <p>{certificationExplanation(access.evaluationExplanation)}</p>{access.recommendation && <p><strong>Recomendación:</strong> {access.recommendation}</p>}
        {access.incidentId && <p><a href={`#${pdfPersonAnchor(person.personPublicId)}-incidencia-${access.incidentId}`}>Ver incidencia relacionada</a></p>}
        <div className="pdf-access-sources"><div><strong>Orígenes esperados</strong>{access.expectedSources.map((source, sourceIndex) => <p key={sourceIndex}>{certificationExpectedSourceLabel(source)}<br />{source.reason}</p>)}</div>
          <div><strong>Orígenes observados</strong>{access.observedSources.map((source, sourceIndex) => <p key={sourceIndex}>{t(source.sourceType)} · {source.sourceName}<br />{source.externalReference} · {pdfDate(source.observedAt, document.ianaTimeZone)}<br />Referencia: {source.rawReference}</p>)}</div></div>
        {access.technicalRoleResolutions?.map((role, roleIndex) => <div key={roleIndex}>
          <p><strong>Resolución de Rol Técnico:</strong> {role.rootRoleName} ({role.rootRoleCode}) · {t(role.operationType)}</p>
          <p className="pdf-meta">Huella: {role.resolutionFingerprint} · Destino: {t(role.targetKind)}</p>
          {role.roleOperations.map((operation, operationIndex) => <p key={operationIndex}>{operation.name} ({operation.code}) · {t(operation.materializationMode)} · {operation.effectiveTargetScope}<br />
            {operation.queryOperation.connectorName} · {t(operation.queryOperation.operationType)} · {t(operation.queryOperation.executionMode)}</p>)}
          {role.warnings.map((warning, warningIndex) => <p key={warningIndex} className="pdf-note">{warning}</p>)}
        </div>)}
      </div></td></tr>)}
      </tbody></table>}
      {observations.length > 0 && <><h3>No catalogados · {observations.length}</h3><PrintTable label={`No catalogados de ${person.personName}`} headers={['Cuenta', 'Conector', 'Acceso', 'Referencia externa', 'Clasificación']}
        rows={observations.map(row => [row.accountName, row.connectorName, row.accessCode, row.externalReference, t(row.classification)])} /></>}
    </section>;
  })}</>;
}
