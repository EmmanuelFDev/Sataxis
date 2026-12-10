import { useEffect, useState, type FormEvent } from 'react';
import { useCampaignsContext } from '../context/CampaignsContext';

export function CampaignExecutionRangeFilter() {
  const { executionRange, loading, applyExecutionRange, displayTimeZone } = useCampaignsContext();
  const [from, setFrom] = useState(executionRange.from);
  const [to, setTo] = useState(executionRange.to);

  useEffect(() => {
    setFrom(executionRange.from);
    setTo(executionRange.to);
  }, [executionRange]);

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    void applyExecutionRange(from, to);
  }

  return <form className="campaignExecutionRangeFilter" onSubmit={submit}>
    <div>
      <strong>Rango de ejecuciones</strong>
      <span>Filtra por la fecha en que comenzó cada ejecución, en {displayTimeZone}.</span>
    </div>
    <label><span>Desde</span><input type="date" value={from} onChange={event => setFrom(event.target.value)} /></label>
    <label><span>Hasta</span><input type="date" value={to} onChange={event => setTo(event.target.value)} /></label>
    <button type="submit" className="secondaryButton compactButton" disabled={loading}>{loading ? 'Consultando…' : 'Aplicar'}</button>
  </form>;
}
