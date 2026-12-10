import { Link } from 'react-router-dom';
import { useCampaignsContext } from '../context/CampaignsContext';
import { certificationCampaignCreateNavigation } from '@/features/certification-process/domain/certificationCampaignsNavigation';

export function CampaignsHeader() {
  const { loadAll, loading } = useCampaignsContext();
  return (
    <section className="pageHeader cleanHeader campaign103Header">
      <div>
        <span className="eyebrow subtleEyebrow">Certificación de accesos</span>
        <h1>Campañas</h1>
        <p>Listado operativo de campañas y ejecuciones reales. Las campañas se crean desde datos cargados en SATAxis y se ejecutan contra las plataformas configuradas.</p>
      </div>
      <div className="heroActions">
        <Link className="enterpriseAction" {...certificationCampaignCreateNavigation()}>
          Crear campaña
        </Link>
        <Link className="enterpriseAction" to="/scheduled-jobs">
          Ir a cola
        </Link>
        <button type="button" className="enterpriseAction" onClick={() => void loadAll()} disabled={loading}>
          {loading ? 'Actualizando...' : 'Actualizar'}
        </button>
      </div>
    </section>
  );
}
