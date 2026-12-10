import { ThinkingState } from '@/shared/ui/ThinkingState';
import { LabCard } from '../../ui/LabCard';
import { LabSection } from '../../ui/LabSection';

export function LabThinkingTraceTab() {
  return (
    <LabSection
      title="Test Harness de ThinkingState"
      description="Prueba interactiva de los 4 estados/variantes de razonamiento del agente"
    >
      <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
        <LabCard title="1. Steps (Auditoría de Identidades)" badge="custom rows & labels">
          <ThinkingState
            variant="Steps"
            activeLabel="Auditando matriz de identidades y accesos..."
            doneLabel="Auditoría completada · 4 fuentes analizadas"
            rows={[
              { primary: 'Conectando con Active Directory LDAP', secondary: '1,420 cuentas' },
              { primary: 'Descubriendo roles en base SQL Server', secondary: '38 roles' },
              { primary: 'Evaluando matriz SoD contra puesto Cajero', secondary: '0 conflictos' },
              { primary: 'Generando reporte de desvíos detectados', secondary: '2 alertas' },
            ]}
          />
        </LabCard>

        <LabCard title="2. Reasoning (Evaluación de Riesgo SoD)" badge="custom prose trace">
          <ThinkingState
            variant="Reasoning"
            activeLabel="Evaluando impacto de cambio de posición..."
            doneLabel="Evaluación de riesgo SoD completada"
            rows={[
              { primary: "La posición 'Cajero - Sucursal 01' requiere acceso a 'Operador Bantotal' pero no a 'Aprobador de Crédito'." },
              { primary: "Se detectó que el usuario mantiene permisos de 'Tesorería'. Se recomienda revocación automática de 3 entitlements." },
            ]}
          />
        </LabCard>

        <LabCard title="3. Search (Búsqueda de Políticas IGA)" badge="custom query & links">
          <ThinkingState
            variant="Search"
            activeLabel="Buscando normativas de segregación de funciones..."
            doneLabel="3 normativas de seguridad encontradas"
            query="politica segregacion funciones cajero sucursal"
            rows={[
              { primary: 'POL-SEC-012: Incompatibilidad Caja y Aprobación', secondary: 'compliance.novasys.ar', href: 'https://example.com/pol-012' },
              { primary: 'POL-SEC-045: Restricción cruzada SAP / Bantotal', secondary: 'security.sataxis.com', href: 'https://example.com/pol-045' },
              { primary: 'Manual de Gobernanza IGA - Capítulo 4', secondary: 'docs.sataxis.com', href: 'https://example.com/manual-iga' },
            ]}
          />
        </LabCard>

        <LabCard title="4. Coding (Provisión de Entitlements)" badge="custom tools & diffs">
          <ThinkingState
            variant="Coding"
            activeLabel="Aplicando cambios en conectores de plataforma..."
            doneLabel="3 operaciones ejecutadas exitosamente"
            rows={[
              { primary: 'Read', secondary: 'ad_connectors.config.json', mono: true },
              { primary: 'Execute', secondary: 'sp_RevokeLegacyRoles.sql', mono: true, add: 14, del: 3 },
              { primary: 'Sync', secondary: 'sat-worker --sync-immediate', mono: true },
            ]}
          />
        </LabCard>
      </div>
    </LabSection>
  );
}
