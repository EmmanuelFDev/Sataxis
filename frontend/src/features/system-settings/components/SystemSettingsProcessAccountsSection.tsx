import { SettingsPanel, SettingsPropertyList, SettingsPropertyRow, SettingsStatusPill } from "./SystemSettingsControls";
import type { EnterpriseConfigurationSnapshot } from "../../configuration/configurationTypes";
import { formatUtcInSystemTimeZone } from "../../../services/systemTimeZone";
import { useDisplayTimeZone } from "../../../services/displayTimeZone";
import { SecondaryButton } from "@/shared/ui/Buttons";

export interface SystemSettingsProcessAccountsSectionProps {
  processIdentities: EnterpriseConfigurationSnapshot["processIdentities"];
  onCopyCommand: () => Promise<void>;
}

function formatDate(value: string | null | undefined, ianaId: string) {
  if (!value) return "Sin registro";
  return formatUtcInSystemTimeZone(value, ianaId);
}

export function SystemSettingsProcessAccountsSection({ processIdentities, onCopyCommand }: SystemSettingsProcessAccountsSectionProps) {
  const displayTimeZone = useDisplayTimeZone();
  return (
    <section className="settingsSection" data-testid="process-accounts-section">
      <SettingsPanel
        id="setting-panel-process-identities"
        title="Protección de credenciales"
        description="Las credenciales se administran fuera de la aplicación y nunca se muestran en el navegador."
      >
        <SettingsPropertyList>
          <SettingsPropertyRow label="Acceso desde la aplicación" value="Solo lectura" />
          <SettingsPropertyRow label="Permisos de ejecución" value="Mínimos necesarios" />
          <SettingsPropertyRow label="Mantenimiento del esquema" value={processIdentities.schemaAuthority} />
        </SettingsPropertyList>
      </SettingsPanel>

      <SettingsPanel
        title="Base de datos de ejecución"
        description="Identidad utilizada por la API y el Worker."
      >
        <SettingsPropertyList>
          <SettingsPropertyRow
            label="Permisos DDL"
            value={
              <SettingsStatusPill tone={processIdentities.runtimeDdlAllowed ? "warning" : "success"}>
                {processIdentities.runtimeDdlAllowed ? "DDL habilitado" : "Sin DDL"}
              </SettingsStatusPill>
            }
          />
          <SettingsPropertyRow label="Autenticación" value={processIdentities.sqlAuthMode || "No registrada"} />
          <SettingsPropertyRow label="Principal" value={processIdentities.sqlUser || "Cuenta Windows de proceso"} />
          <SettingsPropertyRow label="Origen de la credencial" value={processIdentities.sqlCredentialSource || "No registrado"} />
          <SettingsPropertyRow label="Referencia protegida" value={processIdentities.sqlCredentialReference || "Protección local DPAPI"} />
        </SettingsPropertyList>
      </SettingsPanel>

      <SettingsPanel title="API SATAxis" description="Identidad del proceso alojado en IIS.">
        <SettingsPropertyList>
          <SettingsPropertyRow label="Modo" value={processIdentities.apiIdentityMode || "No registrado"} />
          <SettingsPropertyRow label="Principal" value={processIdentities.apiUser || "No registrado"} />
          <SettingsPropertyRow label="Credencial" value="Administrada fuera de la aplicación" />
        </SettingsPropertyList>
      </SettingsPanel>

      <SettingsPanel title="SATAxisWorker" description="Identidad del servicio de procesamiento.">
        <SettingsPropertyList>
          <SettingsPropertyRow label="Modo" value={processIdentities.workerIdentityMode || "No registrado"} />
          <SettingsPropertyRow label="Principal" value={processIdentities.workerUser || "No registrado"} />
          <SettingsPropertyRow label="Credencial" value="Administrada fuera de la aplicación" />
        </SettingsPropertyList>
      </SettingsPanel>

      <SettingsPanel
        title="Proveedor corporativo de credenciales"
        description="Integración externa utilizada para resolver credenciales de proceso."
      >
        <SettingsPropertyList>
          <SettingsPropertyRow
            label="Estado"
            value={
              <SettingsStatusPill tone={processIdentities.credentialProviderEnabled ? "info" : "neutral"}>
                {processIdentities.credentialProviderEnabled ? "Configurado" : "No utilizado"}
              </SettingsStatusPill>
            }
          />
          <SettingsPropertyRow label="Proveedor" value={processIdentities.credentialProvider || "Ninguno"} />
          <SettingsPropertyRow label="Endpoint" value={processIdentities.credentialProviderEndpoint || "No configurado"} />
          <SettingsPropertyRow label="Vault" value={processIdentities.credentialProviderVault || "No configurado"} />
          <SettingsPropertyRow label="Adaptador" value={processIdentities.credentialProviderAdapterPath || "No configurado"} />
          <SettingsPropertyRow label="Protección" value={processIdentities.credentialProviderStorageMode || "No registrada"} />
        </SettingsPropertyList>
      </SettingsPanel>

      <SettingsPanel title="Mantenimiento de cuentas de proceso" description="Actualiza las identidades de SQL, API y Worker de forma coordinada." actions={
        <SecondaryButton onClick={() => void onCopyCommand()}>
            Copiar comando
        </SecondaryButton>
      }>
        <SettingsPropertyList>
          <SettingsPropertyRow label="Herramienta" value={<code className="break-all text-xs">{processIdentities.maintenanceToolPath}</code>} />
          <SettingsPropertyRow label="Último cambio" value={`${formatDate(processIdentities.lastChangedAt, displayTimeZone)} (${displayTimeZone})`} />
          <SettingsPropertyRow label="Permisos esperados" value="SELECT · INSERT · UPDATE · DELETE · EXECUTE" />
          <SettingsPropertyRow label="Comprobante local" value={processIdentities.receiptPath || "No registrado"} />
        </SettingsPropertyList>
        <p className="mt-3 text-xs text-secondary-color">Ejecutá el comando desde Windows PowerShell como administrador del servidor. Esta pantalla es de solo lectura.</p>
      </SettingsPanel>
    </section>
  );
}
