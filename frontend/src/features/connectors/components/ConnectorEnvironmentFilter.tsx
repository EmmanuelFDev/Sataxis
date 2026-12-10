export type ConnectorEnvironment = 'All' | 'QA' | 'Production';

interface ConnectorEnvironmentFilterProps {
  value: ConnectorEnvironment;
  onChange: (value: ConnectorEnvironment) => void;
}

const options: Array<{ value: ConnectorEnvironment; label: string }> = [
  { value: 'All', label: 'Todos' },
  { value: 'QA', label: 'Validación / QA' },
  { value: 'Production', label: 'Producción' },
];

export function ConnectorEnvironmentFilter({ value, onChange }: ConnectorEnvironmentFilterProps) {
  return (
    <div className="connectorEnvironmentFilter" role="group" aria-label="Filtrar conectores por ambiente">
      {options.map(option => (
        <button
          key={option.value}
          type="button"
          className={`connectorFilterButton ${value === option.value ? 'active' : ''}`}
          onClick={() => onChange(option.value)}
        >
          {option.label}
        </button>
      ))}
    </div>
  );
}
