import type { ReportKpiPresentation } from '../reportKpiPresentation';

/** Presentación visual única para conteos y porcentajes de todas las vistas de reportes. */
export function ReportKpiValue({ presentation }: { presentation: ReportKpiPresentation }) {
  return <>
    <span className={presentation.emphasizeMain === false
      ? 'font-normal text-secondary-color'
      : 'font-semibold text-primary-color'}>
      {presentation.main}
    </span>
    {presentation.context && <span className="text-sm font-normal text-secondary-color">
      {presentation.context}
    </span>}
  </>;
}

export default ReportKpiValue;
