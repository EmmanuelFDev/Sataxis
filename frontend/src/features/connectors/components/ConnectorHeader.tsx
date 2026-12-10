interface ConnectorHeaderProps {
  loading: boolean;
  onRefresh: () => void;
  onCreate: () => void;
}

export function ConnectorHeader({ loading, onRefresh, onCreate }: ConnectorHeaderProps) {
  return (
    <section className="connectorTopbar">
      <div>
        <span className="connectorEyebrow">Plataformas Técnicas y aplicaciones</span>
        <h1>Conectores</h1>
        <p>Un click selecciona. Doble click abre la configuración. Cada tipo de conector muestra únicamente sus parámetros.</p>
      </div>
      <div className="connectorTopActions">
        <button className="secondaryButton" onClick={onRefresh} disabled={loading}>Actualizar listado</button>
        <button className="primaryButton" onClick={onCreate}>Nuevo conector</button>
      </div>
    </section>
  );
}
