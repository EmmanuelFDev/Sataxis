interface BusinessApplicationsToolbarProps {
  value: string;
  resultCount: number;
  onChange: (value: string) => void;
}

export function BusinessApplicationsToolbar({ value, resultCount, onChange }: BusinessApplicationsToolbarProps) {
  return <section className="premiumSearchPanel"><input value={value} onChange={event => onChange(event.target.value)} placeholder="Buscar por código, nombre, Plataforma Técnica o descripción…" /><span>{resultCount} aplicaciones</span></section>;
}
