import { AccessModelHeader } from "../components/AccessModelHeader";
import { AccessModelKpis } from "../components/AccessModelKpis";
import { AccessModelTable } from "../components/AccessModelTable";
import { AccessModelToolbar } from "../components/AccessModelToolbar";
import { useAccessModelPage } from "../hooks/useAccessModelPage";

// LEGACY: esta pantalla no tiene una ruta activa. Se conserva aislada hasta decidir su eliminación definitiva.
export function AccessModelPage() {
  const accessModel = useAccessModelPage();

  return (
    <div className="accessModelPage adminScreenEnterprise">
      <AccessModelHeader onRefresh={accessModel.refresh} />
      <AccessModelKpis values={accessModel.kpis} />
      <section className="card enterpriseTableCard accessModelTableCard">
        <AccessModelToolbar
          search={accessModel.search}
          onSearchChange={accessModel.setSearch}
        />
        <AccessModelTable
          loading={accessModel.isLoading}
          rows={accessModel.rows}
        />
      </section>
    </div>
  );
}
