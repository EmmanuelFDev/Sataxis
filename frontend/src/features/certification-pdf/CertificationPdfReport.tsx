import type { ReactNode } from 'react';
import { BarChart3, CircleDot, Database, FileText, List, ShieldAlert, Users } from 'lucide-react';
// import { LayoutGrid } from 'lucide-react';
import { Pill } from '@/shared/ui/Pill/Pill';
import { ReportUserCell } from '@/shared/ui/ReportUserCell/ReportUserCell';
import { KpiStrip, MiniCircularGauge } from '@/shared/ui/KpiStrip';
import { CampaignRunScopeSelection } from '@/features/campaigns/components/CampaignRunScopeSelection';
import { CertificationRunOverviewIndicators } from '@/features/campaigns/components/CertificationRunOverviewIndicators';
import { certificationPercentage } from '@/features/campaigns/domain/certificationRunOverview.types';
// import { certificationHierarchyLevelLabel } from '@/features/campaigns/domain/certificationHierarchyPresentation';
import { buildCertificationFindings, FINDING_CATEGORY_LABELS, FINDING_CATEGORY_ORDER } from '@/features/campaigns/domain/certificationFindings';
import { CERTIFICATION_PERSON_STATUS_LABELS, personStatusGlow } from '@/features/campaigns/domain/certificationPersonResultsPresentation';
import { t } from '@/utils/display';
import { certificationEventStageLabel } from '@/features/campaigns/domain/campaignPresentation';
import { accountDiscoveryStatus, accountPolicySource } from '@/features/account-discovery/accountDiscoveryPresentation';
import { externalAccountIdTypeLabel } from '@/features/accounts/domain/accountConnectionModel';
import type { CertificationRunCoverageRow } from '@/features/campaigns/domain/certificationRunCoverage.types';
import type { CertificationPdfDocument } from './certificationPdf.types';
import { pdfAgileContext, pdfDate, pdfFormalContext, pdfLaborContext, pdfNumber, pdfPersonAnchor, pdfLines } from './certificationPdfPresentation';
import { PrintTable } from './PrintTable';
import { CertificationPdfPeople } from './CertificationPdfPeople';

const chapters = [
  { id: 'resumen', key: 'summary', title: 'Resumen', icon: BarChart3 },
  { id: 'resultados', key: 'results', title: 'Resultados', icon: CircleDot },
  { id: 'desvios', key: 'deviations', title: 'Desvíos', icon: ShieldAlert },
  // Jerarquía omitida temporalmente del PDF por decisión de Mauro (08/10/2026).
  // { id: 'jerarquia', title: 'Jerarquía', icon: LayoutGrid },
  { id: 'cuentas', key: 'externalAccounts', title: 'Cuentas y accesos externos', icon: Users },
  { id: 'tiempo', key: 'timeline', title: 'Línea de tiempo', icon: List },
  { id: 'evidencia', key: 'evidence', title: 'Evidencia', icon: Database },
  { id: 'personas', key: 'personDetails', title: 'Anexo por Identidad', icon: FileText },
] as const;
type PdfChapter = typeof chapters[number];
function Chapter({ id, selected, children, newPage = true }: { id: PdfChapter['id']; selected: readonly PdfChapter[]; children: ReactNode; newPage?: boolean }) {
  const chapter = chapters.find(value => value.id === id)!;
  return <section id={id} className={`pdf-chapter pdf-chapter-${id}${newPage ? '' : ' pdf-chapter-compact'}`}><h2><chapter.icon />{selected.indexOf(chapter) + 1}. {chapter.title}</h2>{children}</section>;
}
function Coverage({ title, rows }: { title: string; rows: CertificationRunCoverageRow[] }) {
  return <><h3>{title}</h3><PrintTable label={title} headers={['Grupo', 'Identidades', 'Evaluación completa', 'Cobertura incompleta', 'Accesos evaluados / aplicables', 'Conformes', 'Desvíos de accesos / cuentas']}
    rows={rows.map(row => [row.label, pdfNumber(row.people), pdfNumber(row.completelyEvaluatedPeople), pdfNumber(row.coverageIncompletePeople),
      `${pdfNumber(row.evaluatedAccesses)} / ${pdfNumber(row.applicableAccesses)}\n${certificationPercentage(row.evaluatedAccesses, row.applicableAccesses)}`,
      pdfNumber(row.compliantAccesses), `${row.accessFindings} / ${row.accountFindings}`])} />
    <p className="pdf-meta">Una Identidad puede participar en varios grupos; sus cantidades no se suman para obtener la población.</p></>;
}
export function CertificationPdfReport({ document }: { document: CertificationPdfDocument }) {
  const { sections } = document;
  const selectedChapters = chapters.filter(chapter => sections[chapter.key]);
  const { detail, people, unclassifiedAccesses, discovery, includesDiscovery } = document.data;
  // const { hierarchy } = document.data;
  const { run, overview, coverage } = detail;
  const date = (value: string | null | undefined) => pdfDate(value, document.ianaTimeZone);
  const applicable = overview ? overview.totalAccesses - overview.notApplicableAccesses : 0;
  const findings = buildCertificationFindings(detail.accessDeviations, detail.evaluations);
  return <main>
    <section className="pdf-cover">
      <div className="pdf-brand">SATAxis · Certificación multidimensional de accesos</div>
      <h1>{run.campaignName}</h1><p className="pdf-meta">{run.runNumber} · <Pill variant="slate" glowColor={run.status === 'Failed' ? 'danger' : 'info'} showIcon>{t(run.status)}</Pill></p>
      <div className="pdf-properties"><div><strong>Iniciada</strong>{date(run.startedAt)}</div><div><strong>Finalizada</strong>{date(run.finishedAt)}</div>
        <div><strong>Documento preparado</strong>{date(document.preparedAt)}</div><div><strong>Solicitado por</strong><ReportUserCell value={document.requestedBy} /></div>
        <div><strong>Zona horaria</strong>{document.ianaTimeZone}</div><div><strong>Contrato de evaluación</strong>{run.evaluationVersion}</div></div>
      {sections.summary && <CertificationRunOverviewIndicators overview={overview ?? null}
        incidentCount={overview?.incidentGroups.reduce((count, group) => count + group.incidentCount, 0) ?? 0} />}
      <p className="pdf-note">Documento de esta Ejecución con las secciones seleccionadas, sin la sección Jerarquía. Incluye todos los registros autorizados de las secciones presentes, sin los filtros o la paginación de pantalla.
        La evaluación y la evidencia corresponden a la Ejecución. Los estados de desvíos, remediaciones y resoluciones se conservan al momento de preparar este documento.</p>
      <nav aria-label="Índice del documento">{selectedChapters.map(chapter => <a key={chapter.id} href={`#${chapter.id}`}><chapter.icon />{chapter.title}</a>)}</nav>
    </section>
    {sections.summary && <Chapter id="resumen" selected={selectedChapters}>
      <CampaignRunScopeSelection summary={detail.scopeSelectionSummary} />
      {overview && <>
        <h3>Resultado de Identidades</h3><PrintTable label="Resultado de Identidades" headers={['Resultado', 'Identidades', 'Porcentaje de la población']}
          rows={[
            ['Conformes', pdfNumber(overview.certifiedPeople), certificationPercentage(overview.certifiedPeople, overview.totalPeople)],
            ['Con desvíos', pdfNumber(overview.completelyEvaluatedPeople - overview.certifiedPeople), certificationPercentage(overview.completelyEvaluatedPeople - overview.certifiedPeople, overview.totalPeople)],
            ['Con cobertura incompleta', pdfNumber(overview.coverageIncompletePeople), certificationPercentage(overview.coverageIncompletePeople, overview.totalPeople)],
          ]} />
        <p className="pdf-meta">Conformes incluye Identidades evaluadas completamente y sin desvíos, también quienes no necesitan accesos dentro del alcance. Con desvíos incluye Identidades con evaluación completa. La cobertura incompleta puede contener desvíos conocidos.</p>
        <h3>Distribución de accesos</h3><PrintTable label="Distribución de accesos" headers={['Conformes', 'Faltantes', 'Excedentes', 'No evaluables', 'No aplicables', 'Total de accesos registrados']}
          rows={[[overview.compliantAccesses, overview.missingAccesses, overview.excessAccesses, overview.notEvaluableAccesses, overview.notApplicableAccesses, overview.totalAccesses].map(pdfNumber)]} />
        <KpiStrip items={[
          { label: 'PERSONAS CON EVALUACIÓN COMPLETA', value: `${pdfNumber(overview.completelyEvaluatedPeople)} de ${pdfNumber(overview.totalPeople)}` },
          { label: 'ACCESOS EVALUADOS', leading: <MiniCircularGauge value={applicable > 0 ? overview.evaluatedAccesses / applicable * 100 : 0} colorClass="stroke-blue-500" />,
            value: `${certificationPercentage(overview.evaluatedAccesses, applicable)} · ${pdfNumber(overview.evaluatedAccesses)} de ${pdfNumber(applicable)}` },
        ]} />
        <p className="pdf-note">La cobertura mide accesos aplicables registrados. Una captura incompleta puede no haber descubierto todos los accesos externos. Un acceso conforme no acredita por sí solo la conformidad de la Identidad.</p>
        <h3>Problemas que requieren atención</h3><PrintTable label="Incidencias agrupadas" headers={['Incidencia', 'Conector', 'Incidencias', 'Identidades afectadas', 'Accesos conocidos afectados', 'Siguiente paso']}
          rows={overview.incidentGroups.map(group => [group.title, group.connectorName, pdfNumber(group.incidentCount), pdfNumber(group.affectedPeople), group.knownAffectedAccesses > 0 ? pdfNumber(group.knownAffectedAccesses) : 'Sin accesos identificados; impacto total no determinado.', group.nextStep])} />
      </>}
      {coverage && <><Coverage title="Cobertura por Plataforma" rows={coverage.platforms} /><Coverage title="Cobertura por unidad organizativa" rows={coverage.organizationUnits} /></>}
      <h3>Propiedades de la Ejecución</h3><div className="pdf-properties">
        <div><strong>Resultado operativo</strong>{run.message || 'Sin mensaje adicional'}</div><div><strong>Evidencia</strong>{t(run.evidenceStatus)}</div>
        <div><strong>Verificada</strong>{date(run.verifiedAt)}<p>{run.verificationComment}</p></div><div><strong>Remediaciones registradas</strong>{pdfNumber(detail.remediations.length)}</div>
      </div>
    </Chapter>}
    {sections.results && <Chapter id="resultados" selected={selectedChapters} newPage={people.length > 5}><p className="pdf-meta">{pdfNumber(people.length)} Identidades.{sections.personDetails ? ' El nombre enlaza al anexo completo.' : ' El anexo por Identidad no está incluido en esta exportación.'}</p>
      <PrintTable label="Resultados por Identidad" headers={['Identidad', 'Estructura formal y Posición', 'Roles laborales', 'Organización Agile', 'Accesos', 'Resultado', 'Captura']}
        rows={people.map(({ personResult: result }) => [
          sections.personDetails
            ? <a className="pdf-row-link" href={`#${pdfPersonAnchor(result.person.personPublicId)}`}>{result.person.personName}<p className="pdf-meta">{result.person.employeeNumber}</p></a>
            : <><strong>{result.person.personName}</strong><p className="pdf-meta">{result.person.employeeNumber}</p></>,
          pdfFormalContext(result.person), pdfLaborContext(result.person), pdfAgileContext(result.person),
          `${result.metrics.evaluatedCount} evaluados\n${result.metrics.compliantCount} conformes\n${result.metrics.findingCount} desvíos de accesos\n${result.metrics.accountFindingCount ?? 0} desvíos de cuentas\n${result.metrics.notEvaluableCount} no evaluables`,
          <Pill variant="slate" glowColor={personStatusGlow(result.metrics.status)} showIcon>{CERTIFICATION_PERSON_STATUS_LABELS[result.metrics.status]}</Pill>, date(result.person.capturedAt),
        ])} />
    </Chapter>}
    {sections.deviations && <Chapter id="desvios" selected={selectedChapters} newPage={findings.length + detail.remediations.length > 5}><p className="pdf-note">Cada fila representa un desvío de acceso o de Cuenta. Las incidencias que impiden evaluar se presentan en las secciones Resumen y Anexo por Identidad cuando están incluidas.</p>
      {findings.length + detail.remediations.length === 0 ? <p className="pdf-empty">Sin desvíos detectados ni remediaciones registradas en esta Ejecución.</p> : <>
      {FINDING_CATEGORY_ORDER.map(kind => {
        const rows = findings.filter(row => row.category === kind);
        if (kind === 'unresolved' && rows.length === 0) return null;
        return <section key={kind}><h3>{FINDING_CATEGORY_LABELS[kind]} · {pdfNumber(rows.length)}</h3>
          <PrintTable label={`Desvíos ${kind}`} headers={['Desvío', 'Identidad / Cuenta', 'Aplicación', 'Acceso / Tipo', 'Criticidad', 'Estado al preparar', 'Descripción / Recomendación']}
            rows={rows.map(row => [row.deviationNumber, `${row.personDisplayName}\n${row.employeeNumber}\n${row.accountName}`, row.applicationName,
              row.resultTitle, row.criticalityLabel, row.statusLabel, pdfLines(row.explanation, row.recommendationLabel, row.justification)])} /></section>;
      })}
      <h3>Remediaciones al preparar el documento</h3><PrintTable label="Remediaciones" headers={['Tarea', 'Identidad / Cuenta', 'Aplicación / Acceso', 'Estado', 'Fechas', 'Resultado / Observaciones']}
        rows={detail.remediations.map(row => [row.taskNumber, pdfLines(row.personDisplayName, row.accountName), pdfLines(row.applicationName, row.roleName, row.permissionName), t(row.status),
          `Creada: ${date(row.createdAt)}\nEjecutada: ${date(row.executedAt)}\nVerificada: ${date(row.verifiedAt)}`, pdfLines(row.result, row.comment, row.error)])} />
      </>}
    </Chapter>}
    {/* Jerarquía omitida temporalmente del PDF por decisión de Mauro (08/10/2026).
    <Chapter id="jerarquia" newPage={hierarchy.length > 10}><p className="pdf-note">Jerarquía completa según el contexto de la Ejecución. Una Identidad puede aparecer en varias ramas; los subtotales de ramas no se suman.</p>
      <PrintTable label="Jerarquía completa" widths={[40, 10, 10, 10, 10, 10, 10]} headers={['Nivel / Ruta', 'Identidades', 'Conformes', 'Con desvíos', 'Cobertura incompleta', 'Accesos evaluados / total', 'Desvíos']}
        rows={hierarchy.map(({ node, path }) => [<><strong>{certificationHierarchyLevelLabel(node)}</strong><p>{node.person ? <a href={`#${pdfPersonAnchor(node.person.id)}`}>{path}</a> : path}</p></>,
          pdfNumber(node.statistics.people), pdfNumber(node.statistics.ok), pdfNumber(node.statistics.deviation), pdfNumber(node.statistics.coverageIncomplete),
          `${node.statistics.evaluatedAccesses} / ${node.statistics.accesses}`, pdfNumber(node.statistics.findings)])} />
    </Chapter>
    */}
    {sections.externalAccounts && <Chapter id="cuentas" selected={selectedChapters} newPage={unclassifiedAccesses.length + discovery.reduce((sum, source) => sum + source.observations.length + source.execution.coverage.length, 0) > 5}><h3>Accesos No catalogados · {pdfNumber(unclassifiedAccesses.length)}</h3>
      <p className="pdf-note">Observaciones externas de la captura, sin correspondencia con Roles o Permisos del catálogo. No se suman automáticamente como desvíos ni como accesos evaluados. Los nombres de Cuentas, Plataformas y Conectores de este inventario se consultaron al preparar el documento.</p>
      <PrintTable label="No catalogados" headers={['Identidad', 'Cuenta', 'Plataforma / Conector', 'Acceso observado', 'Referencia externa', 'Clasificación']}
        rows={unclassifiedAccesses.map(row => [row.personName, row.accountName, `${row.technicalPlatformName}\n${row.connectorName}`, row.accessCode, row.externalReference, t(row.classification)])} />
      {includesDiscovery ? discovery.map(({ execution, observations }) => <section key={execution.id}>
        <h3>Descubrimiento de Cuentas · {execution.connectorName}</h3><p>{accountDiscoveryStatus(execution.status)} · Enumeración {execution.enumerationComplete ? 'completa' : 'incompleta'} · {pdfNumber(execution.enumeratedCount)} enumeradas · {pdfNumber(execution.comparedCount)} comparadas</p>
        <p>Política utilizada: {accountPolicySource(execution.policy.source)} · {execution.policy.coverageMessage} · {execution.batchCount} lotes · {(execution.elapsedMilliseconds / 1000).toLocaleString('es-AR')} s</p>
        <p className="pdf-meta">Inicio: {date(execution.startedAt)} · Fin: {date(execution.finishedAt)} · Alcance externo: {execution.externalScope} · {externalAccountIdTypeLabel(execution.externalAccountIdType)}</p>
        {execution.error && <p className="pdf-note">{execution.error}</p>}
        <PrintTable label={`Cobertura de descubrimiento ${execution.id}`} headers={['Identidad', 'Estado', 'Cuentas coincidentes / incluidas', 'Origen de política', 'Explicación']}
          rows={execution.coverage.map(row => [row.personName, accountDiscoveryStatus(row.status), `${row.matchingAccounts} / ${row.includedAccounts}`, accountPolicySource(row.policySource), row.message])} />
        <PrintTable label={`Observaciones de Cuentas ${execution.id}`} headers={['Cuenta externa', 'Estado', 'Candidatos · nombres al preparar', 'Explicación', 'Resoluciones al preparar']}
          rows={observations.map(row => [`${row.accountName}\n${row.externalAccountId}`, accountDiscoveryStatus(row.status), row.candidates.map(candidate => candidate.currentPersonName).join('\n'), row.message,
            row.resolutions.map(resolution => `${date(resolution.decidedAt)} · ${resolution.decidedByUsername}\n${resolution.reason}\nPersona: ${resolution.currentPersonName || 'Persona no disponible'}`).join('\n')])} />
      </section>) : <p className="pdf-meta">El detalle de descubrimiento de Cuentas requiere permisos de administración y no está incluido en esta exportación.</p>}
    </Chapter>}
    {sections.timeline && <Chapter id="tiempo" selected={selectedChapters} newPage={(detail.eventDetails?.length || detail.events.length) > 5}><PrintTable label="Línea de tiempo" headers={['Fecha', 'Fase', 'Mensaje']}
      rows={detail.eventDetails?.length ? detail.eventDetails.map(row => [date(row.occurredAt), certificationEventStageLabel(row.stage), row.message]) : detail.events.map(event => ['—', 'Evento histórico', event])} /></Chapter>}
    {sections.evidence && <Chapter id="evidencia" selected={selectedChapters} newPage={(detail.evidenceSources?.length ?? 0) > 5}><h3>Fuentes de evidencia</h3>
      <PrintTable label="Fuentes" headers={['Conector', 'Estado / Origen', 'Captura', 'Leídos / Normalizados', 'Identidades / Cuentas / Accesos', 'Errores / Advertencias', 'Explicación']}
        rows={(detail.evidenceSources ?? []).map(row => [row.connectorName, `${t(row.status)}\n${row.inherited ? 'Heredada' : 'Capturada'}`, date(row.capturedAt), `${row.recordsRead} / ${row.recordsNormalized}`,
          `${row.identityCount} / ${row.accountCount} / ${row.technicalAccessCount}`, `${row.errorCount} / ${row.warningCount}`, row.message])} />
      {detail.certificationEvidencePackage ? <><h3>Paquete de evidencia</h3><div className="pdf-properties">
        <div><strong>Paquete</strong>{detail.certificationEvidencePackage.packageNumber} · {detail.certificationEvidencePackage.name}</div>
        <div><strong>Estado / Generación</strong>{t(detail.certificationEvidencePackage.status)} · {date(detail.certificationEvidencePackage.generatedAt)}</div>
        <div><strong>Integridad</strong>{detail.certificationEvidencePackage.integrityHash || 'No informada'}</div>
        <div><strong>Referencia de almacenamiento</strong>{detail.certificationEvidencePackage.storageReference || 'No informada'}</div></div></>
        : <p className="pdf-meta">Sin paquete de evidencia registrado.</p>}
      <p className="pdf-note">Este documento presenta la evidencia y las referencias disponibles. No contiene credenciales, adjuntos binarios ni una descarga de la evidencia cruda del Conector.</p>
    </Chapter>}
    {sections.personDetails && <>
      <Chapter id="personas" selected={selectedChapters}><p>Detalle completo de las {pdfNumber(people.length)} Identidades, con accesos, incidencias y observaciones No catalogadas.</p></Chapter>
      <CertificationPdfPeople document={document} />
    </>}
  </main>;
}
