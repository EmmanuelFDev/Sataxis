import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
interface AccessDeviationsHeaderProps {
  onRefresh: () => void;
}

export function AccessDeviationsHeader({ onRefresh }: AccessDeviationsHeaderProps) {
  return (
    <section className="pageHeader heroHeader compactHero">
      <div>
        <span className="eyebrow">Resultados de conciliación</span>
        <h1>Desvíos de acceso</h1>
        <p>
          Acá se ven accesos de más, accesos faltantes,{SHOW_ORPHAN_REFERENCES && ' cuentas huérfanas,'}{' '}
          usuarios dados de baja con acceso y permisos externos sin mapear.
        </p>
      </div>
      <button onClick={onRefresh}>Actualizar</button>
    </section>
  );
}
