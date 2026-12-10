import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { externalOperationErrorSummary, type ExternalOperationDiagnostic } from './externalOperationDiagnostic';

export function ExternalOperationDiagnosticSummary({ diagnostic }: { diagnostic: ExternalOperationDiagnostic }) {
  const summary = externalOperationErrorSummary(diagnostic);
  return <section aria-label="Resumen del error externo" className="flex flex-col gap-2 text-sm">
    <p className="m-0 text-primary-color">{summary.message}</p>
    <p className="m-0 text-secondary-color">{summary.recommendation}</p>
  </section>;
}

export function ExternalOperationDiagnosticDetails({ diagnostic }: { diagnostic: ExternalOperationDiagnostic }) {
  const isSap = Boolean(diagnostic.context.rfcName) || diagnostic.context.provider === 'SapRoles' || diagnostic.context.provider === 'SapHana';
  return <div className="flex flex-col gap-4">
    <ExternalOperationDiagnosticSummary diagnostic={diagnostic} />
    <LabelAccordion title="Detalle técnico del error" defaultOpen={false}>
    <LinearPropertyRow label="Operación">{diagnostic.context.operation}</LinearPropertyRow>
    <LinearPropertyRow label="Fase">{diagnostic.context.phase}</LinearPropertyRow>
    {isSap && <LinearPropertyRow label="RFC">{diagnostic.context.rfcName || 'El proveedor no informó el RFC que falló.'}</LinearPropertyRow>}
    {diagnostic.context.tableName && <LinearPropertyRow label="Tabla">{diagnostic.context.tableName}</LinearPropertyRow>}
    {diagnostic.causes.map((cause, index) => <div key={index} className="space-y-2 border-t border-soft pt-2">
      <LinearPropertyRow label="Código">{cause.nativeCode || 'El proveedor no informó un código.'}</LinearPropertyRow>
      <LinearPropertyRow label="Mensaje" alignTop><span className="whitespace-pre-wrap break-words">{cause.message}</span></LinearPropertyRow>
      <LinearPropertyRow label="Tipo técnico">{cause.type}</LinearPropertyRow>
    </div>)}
    <LinearPropertyRow label="Correlación técnica">{diagnostic.correlationId}</LinearPropertyRow>
    </LabelAccordion>
  </div>;
}
