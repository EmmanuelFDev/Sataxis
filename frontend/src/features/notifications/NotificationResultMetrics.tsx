import type { NotificationMetricGroup } from './notificationTypes';

export function NotificationResultMetrics({ groups }: { groups: readonly NotificationMetricGroup[] }) {
  if (groups.length === 0) return null;
  const totals = groups.filter(group => [group.completed, group.failed, group.warnings, group.rejected, group.cancelled, group.pending].every(value => value === null));
  const outcomes = groups.filter(group => !totals.includes(group));
  const rows = [
    ['Total', (group: NotificationMetricGroup) => group.total],
    ['Completados / verificados', (group: NotificationMetricGroup) => group.completed],
    ['Con errores', (group: NotificationMetricGroup) => group.failed],
    ['Cancelados', (group: NotificationMetricGroup) => group.cancelled],
    ['Rechazados', (group: NotificationMetricGroup) => group.rejected],
    ['Advertencias o cierre administrativo', (group: NotificationMetricGroup) => group.warnings],
    ['Pendientes', (group: NotificationMetricGroup) => group.pending],
  ] as const;
  return <section className="min-w-0 text-sm" aria-label="Cifras registradas al finalizar">
    {totals.map(group => <p key={group.label} className="m-0 py-1 text-primary-color">{group.label}: {group.total}</p>)}
    {outcomes.length > 0 && <div className="max-w-full overflow-x-auto">
      <table className="w-full text-left text-sm"><thead><tr className="border-b border-soft text-secondary-color">
        <th className="py-2 pr-3 font-medium">Resultado</th>{outcomes.map(group => <th key={group.label} className="p-2 font-medium text-right">{group.label}</th>)}
      </tr></thead><tbody>{rows.map(([label, value]) => <tr key={label} className="border-b border-soft text-primary-color">
        <th className="py-2 pr-3 font-normal">{label}</th>{outcomes.map(group => <td key={group.label} className="p-2 text-right tabular-nums">{value(group) ?? '—'}</td>)}
      </tr>)}</tbody></table>
    </div>}
  </section>;
}
