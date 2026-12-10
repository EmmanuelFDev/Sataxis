import { useCampaignsContext } from '../context/CampaignsContext';

export function CampaignKpis() {
  const { kpis, executionRange } = useCampaignsContext();
  const withoutCurrentResult = kpis.campaignsWithoutCurrentResult > 0
    ? ` · ${kpis.campaignsWithoutCurrentResult} ${kpis.campaignsWithoutCurrentResult === 1 ? 'campaña' : 'campañas'} sin resultado vigente`
    : '';
  const deviationDetail = `Última ejecución utilizable de cada campaña, sin filtro de fechas${withoutCurrentResult}`;
  const executionPeriodDetail = `${dateLabel(executionRange.from)} a ${dateLabel(executionRange.to)} · por fecha de inicio`;
  return <section className="campaign103Kpis">
    <Kpi label="Configuradas" value={kpis.configured} detail="Estado actual" />
    <Kpi label="Ejecuciones del período" value={kpis.executed} detail={executionPeriodDetail} />
    <Kpi label="En ejecución" value={kpis.running} detail="Estado actual, sin filtro de fechas" />
    <Kpi label="Desvíos vigentes" value={kpis.accessDeviations} detail={deviationDetail} />
  </section>;
}

function dateLabel(value: string) {
  const [year, month, day] = value.split('-');
  return year && month && day ? `${day}/${month}/${year}` : '-';
}

function Kpi({ label, value, detail }: { label: string; value: number | string; detail: string }) {
  return <article><span>{label}</span><strong>{String(value)}</strong><small>{detail}</small></article>;
}
