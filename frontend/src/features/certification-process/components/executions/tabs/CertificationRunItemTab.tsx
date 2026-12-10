import type { CertificationEvaluationDto } from '../../../domain/certificationExecution.types';
import { certificationAccessLabel } from '@/features/campaigns/domain/certificationAccessPresentation';

/** Consulta del ítem exacto dentro de la ejecución autorizada. No reconstruye catálogos actuales. */
export function CertificationRunItemTab({ item }: { item: CertificationEvaluationDto | null }) {
  if (!item) return <p role="status" className="text-sm text-secondary-color">El ítem ya no está disponible en esta ejecución.</p>;
  const fields = [
    ['Identidad', item.personName], ['Cuenta', item.accountName], ['Aplicación', item.applicationName],
    ['Conector', item.connectorName], ['Acceso', certificationAccessLabel(item.accessDisplayName, item.accessCode)],
    ['Acceso esperado', item.expected ? 'Sí' : 'No'], ['Acceso observado', item.observed ? 'Sí' : item.evidenceAvailable ? 'No' : 'Sin evidencia disponible'],
    ['Evaluación', item.evaluationExplanation], ['Recomendación', item.recommendation],
  ];
  return <section aria-label="Ítem de Certificación" className="flex flex-col gap-4">
    <h3 className="m-0 text-base font-semibold text-primary-color">Ítem de Certificación</h3>
    <dl className="m-0 grid grid-cols-1 gap-4 md:grid-cols-2">
      {fields.filter(([, value]) => value).map(([label, value]) => <div key={label} className="min-w-0">
        <dt className="text-sm text-secondary-color">{label}</dt>
        <dd className="m-0 whitespace-pre-wrap break-words text-sm text-primary-color">{value}</dd>
      </div>)}
    </dl>
  </section>;
}
