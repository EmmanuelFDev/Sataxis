export function DataLineagePanel() {
  return (
    <section className="enterpriseCard dataLineagePanel">
      <div className="cardTitle enterpriseTitle">
        <div>
          <span className="eyebrow">Linaje de datos</span>
          <h2>Qué se guarda en cada etapa</h2>
        </div>
      </div>
      <div className="lineageSteps">
        <div><strong>HR / Organización</strong><span>Identidades, legajo, unidad organizativa, posición, manager y estado laboral.</span></div>
        <div><strong>Snapshot</strong><span>Copia cruda de lo leído en la plataforma, con hash y fecha.</span></div>
        <div><strong>Normalización</strong><span>Identidades detectadas, cuentas, grupos y permisos convertidos al contrato SATAxis.</span></div>
        <div><strong>Conciliación</strong><span>Comparación entre esperado y real.</span></div>
        <div><strong>Campaña</strong><span>Ítems para certificar, decisiones, desvíos y evidencia.</span></div>
      </div>
    </section>
  );
}
