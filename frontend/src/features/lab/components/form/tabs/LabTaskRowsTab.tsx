import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import { TaskRows } from '@/shared/ui/TaskRows';
import { LabCard } from '../../ui/LabCard';
import { LabSection } from '../../ui/LabSection';

export function LabTaskRowsTab() {
  return (
    <LabSection
      title="Test Harness de TaskRows"
      description="Filas de tareas con estados, animaciones de entrada, spinner ring y desplegables de detalle (variantes Capsules y List)."
    >
      <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
        <LabCard title="1. Variante Capsules" badge="variant='Capsules'">
          <TaskRows
            variant="Capsules"
            rows={[
              {
                key: 'ldap_sync',
                status: 'done',
                label: 'Sincronizar cuentas de Active Directory',
                amount: '1,420 cuentas',
                pill: (
                  <span className="inline-flex h-5.5 items-center rounded-full bg-emerald-50 border border-emerald-200/60 px-2 text-xs font-medium text-emerald-600">
                    Completado
                  </span>
                ),
                details: [
                  { label: 'Cuentas coincidentes con identidades', meta: '1,398' },
                  ...(SHOW_ORPHAN_REFERENCES ? [{ label: 'Cuentas huérfanas detectadas', meta: '22' }] : []),
                ],
              },
              {
                key: 'sod_eval',
                status: 'loading',
                label: 'Procesando reglas SoD en tiempo real',
                amount: '48 puestos',
                pill: (
                  <span className="inline-flex h-5.5 items-center rounded-full bg-blue-50 border border-blue-200/60 px-2 text-xs font-medium text-blue-600">
                    Cargando...
                  </span>
                ),
                details: [
                  { label: 'Reglas de incompatibilidad activas', meta: '14' },
                  { label: 'Conflictos encontrados', meta: '0' },
                ],
              },
              {
                key: 'audit_report',
                status: 'pending',
                label: 'Generar dictamen de cumplimiento SoD',
                amount: 'PDF / Excel',
                details: [
                  { label: 'Firma digital de oficial de seguridad', meta: 'Pendiente' },
                ],
              },
            ]}
          />
        </LabCard>

        <LabCard title="2. Variante List (Contenedor Unificado)" badge="variant='List'">
          <TaskRows
            variant="List"
            rows={[
              {
                key: 'worker_sync',
                status: 'done',
                label: 'Worker Sync: Bantotal Core',
                amount: '12 módulos',
                details: [
                  { label: 'Tiempo de respuesta', meta: '180ms' },
                  { label: 'Esquema de datos', meta: 'Actualizado' },
                ],
              },
              {
                key: 'cert_campaign',
                status: 'running',
                label: 'Campaña de Certificación Q3',
                amount: '150 ítems',
                details: [
                  { label: 'Decisiones aprobadas', meta: '112' },
                  { label: 'Decisiones pendientes', meta: '38' },
                ],
              },
              {
                key: 'revoke_queue',
                status: 'pending',
                label: 'Cola de revocación diferida',
                amount: '3 revocaciones',
                details: [
                  { label: 'Ejecución programada', meta: 'Hoy 22:00 hs' },
                ],
              },
            ]}
          />
        </LabCard>
      </div>
    </LabSection>
  );
}
