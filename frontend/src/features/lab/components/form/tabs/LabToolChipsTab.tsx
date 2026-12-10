import { ToolChips } from '@/shared/ui/ToolChips';
import { LabCard } from '../../ui/LabCard';
import { LabSection } from '../../ui/LabSection';

export function LabToolChipsTab() {
  return (
    <LabSection
      title="Test Harness de ToolChips"
      description="Ejecución compacta de llamadas a herramientas con chips integrados, expansión de detalles y chips de diffs (data-driven)."
    >
      <div className="grid grid-cols-1 md:grid-cols-3 gap-5">
        <LabCard title="1. Provisión de Identidades" badge="<ToolChips />">
          <ToolChips
            title="4 llamadas a herramientas, 2 mensajes"
            rows={[
              {
                icon: 'think',
                label: 'Planificación',
                chip: 'Verificando esquema de cuentas...',
                mono: false,
                detail: [
                  { text: 'Se analiza el lote de provisión para 4 colaboradores.' },
                  { text: 'Se programan ventanas de replicación para Active Directory.' },
                ],
              },
              {
                icon: 'write',
                label: 'Escribir cuentas',
                chip: 'AdProvisionBatch.ps1',
                mono: true,
                detailMono: true,
                detail: [
                  { text: "+ New-ADUser -SamAccountName 'mlopez' -Enabled $true", tone: 'add' },
                  { text: "+ Set-ADUser -Identity 'mlopez' -Department 'Cajas'", tone: 'add' },
                ],
              },
              {
                icon: 'run',
                label: 'Ejecución y test',
                chip: 'npm run sync:ad',
                mono: true,
                detailMono: true,
                detail: [{ text: '✓ 4 cuentas sincronizadas en 1.2s' }, { text: '✓ Validación de conectores OK' }],
              },
            ]}
            files={[
              { file: 'ad_users.json' },
              { file: 'AuditLog.json' },
              { file: 'ConnectorConfig.xml' },
            ]}
          />
        </LabCard>

        <LabCard title="2. SATAxis Sync Run" badge="Custom Sync Trace">
          <ToolChips
            title="4 acciones de sincronización, 1 regla SoD"
            rows={[
              {
                icon: 'think',
                label: 'Auditoría SoD',
                chip: 'Analizando conflictos de cajero vs tesorería...',
                detailMono: false,
                detail: [
                  { text: '✓ Sin conflicto SoD en la posición asignada.' },
                  { text: '✓ Requiere rol técnico AD_CAJEROS_SUC01.' },
                ],
              },
              {
                icon: 'read',
                label: 'Leer cuenta AD',
                chip: 'samAccount: mlopez',
                mono: true,
                detail: [
                  { text: 'DN: CN=Maria Lopez,OU=Cajas,DC=sat,DC=ar' },
                  { text: 'Estado: Activa · Último login hace 2h' },
                ],
              },
              {
                icon: 'write',
                label: 'Asignar Grupo AD',
                chip: 'AD_CAJEROS_SUC01',
                mono: true,
                detailMono: true,
                detail: [
                  { text: '+ Add-ADGroupMember -Identity AD_CAJEROS_SUC01 -Members mlopez', tone: 'add' },
                  { text: '✓ Asignación gobernada registrada en auditoría' },
                ],
              },
              {
                icon: 'run',
                label: 'Sincronizar Conector',
                chip: 'sat-worker sync --ad',
                mono: true,
                detailMono: true,
                detail: [
                  { text: '✓ Sincronizado en 420ms' },
                  { text: '✓ 1 entitlement agregado al plano real' },
                ],
              },
            ]}
            files={[
              { file: 'AD_GroupMembership.json', add: 1 },
              { file: 'AccountEntitlement.sql', add: 4, del: 1 },
              { file: 'AuditLog.json', add: 1 },
            ]}
          />
        </LabCard>

        <LabCard title="3. Certificación de Campaña" badge="Custom Campaign">
          <ToolChips
            title="3 herramientas de revisión, 14 decisiones"
            rows={[
              {
                icon: 'read',
                label: 'Cargar Campaña',
                chip: 'Campaign_Q3_Sucursales.json',
                mono: true,
                detail: [
                  { text: 'Alcance: Sucursal 01 - Centro' },
                  { text: 'Total asignaciones a certificar: 45' },
                ],
              },
              {
                icon: 'think',
                label: 'Auto-evaluación',
                chip: 'Match 100% modelo esperado',
                detail: [
                  { text: '✓ 42 asignaciones coinciden con el perfil de puesto' },
                  { text: '⚠ 3 asignaciones fuera de modelo requieren decisión manual', tone: 'warn' },
                ],
              },
              {
                icon: 'write',
                label: 'Emitir Revocaciones',
                chip: 'RevokeDirectGrants.sql',
                mono: true,
                detailMono: true,
                detail: [
                  { text: '+ REVOKE SELECT ON dbo.Cuentas FROM usr_cajero_04', tone: 'add' },
                  { text: '✓ Tarea de revocación enviada a cola de ejecución' },
                ],
              },
            ]}
            files={[
              { file: 'CertificationSummary.json', add: 45 },
              { file: 'RevocationsPending.sql', add: 3, del: 1 },
            ]}
          />
        </LabCard>
      </div>
    </LabSection>
  );
}
