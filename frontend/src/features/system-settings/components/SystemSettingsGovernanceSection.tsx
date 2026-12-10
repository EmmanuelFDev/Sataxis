import { CustomSelect } from "@/components/ui/selects/CustomSelect";
import { RECIPIENT_RETENTION_PARAMETER } from '@/features/accounts/domain/recipientRetentionPolicy';
import { LogicalAccountRecipientUserSelect } from "@/features/access-deviations/components/LogicalAccountRecipientUserSelect";
import { ACCESS_CHANGE_TASK_TAB_LABELS } from "@/features/access-change-tasks/domain/accessChangeTasksNavigation";
import { FormGrid, FormSection } from "@/shared/ui/FormLayout/FormLayout";
import { useAgileExpirationPolicies } from "../hooks/useAgileExpirationPolicies";
import { boolValue } from "../systemSettingsModel";
import { AgileExpirationPolicyPanel } from "./AgileExpirationPolicyPanel";
import { SystemSettingsAccountDiscoverySection } from "./SystemSettingsAccountDiscoverySection";
import { useResourcePermission } from '@/features/auth/AuthContext';
import { SettingsColumn, SettingsColumns, SettingsField, SettingsPanel, SettingsStatusPill, SettingsSwitch } from "./SystemSettingsControls";

interface SystemSettingsGovernanceSectionProps {
  value: (key: string) => string;
  setValue: (key: string, value: string) => void;
}

const MANUAL = "Manual";
const AUTOMATIC = "AutomaticAfterApproval";
const ALLOW_REQUESTER_SELF_APPROVAL = "GovernanceAllowRequesterSelfApproval";
const ALLOW_ACCOUNT_REUSE_ON_REPLICATION = "AccountCreation.AllowAccountReuseOnReplication";
const ALLOW_MULTIPLE_PERSON_FUNCTIONS = "AllowMultipleSimultaneousPersonFunctions";
const LOGICAL_ACCOUNT_PRIMARY_RECIPIENT = "LogicalAccountResolution.PrimaryRecipient";
const LOGICAL_ACCOUNT_UNATTENDED_ACTION = "LogicalAccountResolution.UnattendedAction";
const LOGICAL_ACCOUNT_EXISTING_LINK = "LogicalAccountResolution.ExistingAccountLinkMode";
const LOGICAL_ACCOUNT_FALLBACK_RECIPIENT = "LogicalAccountResolution.FallbackRecipient";
const logicalAccountRecipientSources = [
  { value: "ApplicationTechnicalOwner", label: "Responsable técnico de la Aplicación" },
  { value: "ApplicationFunctionalOwner", label: "Responsable funcional de la Aplicación" },
  { value: "PlatformTechnicalOwner", label: "Responsable técnico de la Plataforma" },
  { value: "PlatformFunctionalOwner", label: "Responsable funcional de la Plataforma" },
  { value: "PlatformSecurityOwner", label: "Responsable de seguridad de la Plataforma" },
  { value: "ConnectorTechnicalOwner", label: "Responsable técnico del Conector" },
  { value: "User", label: "Usuario específico" },
];

function LogicalAccountRecipientSetting({ label, parameter, defaultSource, description, value, setValue }: {
  label: string; parameter: string; defaultSource: string; description: string;
} & SystemSettingsGovernanceSectionProps) {
  const source = value(parameter) || defaultSource;
  const explicitUser = source.startsWith("User:");
  return <SettingsField label={label} description={description} layout="stacked">
    <CustomSelect name={parameter} ariaLabel={label} value={explicitUser ? "User" : source}
      onChange={event => setValue(parameter, event.target.value === "User" ? "User:" : event.target.value)}
      options={logicalAccountRecipientSources} />
    {explicitUser && <LogicalAccountRecipientUserSelect label={`${label} (Usuario)`}
      value={source.slice(5)} onChange={id => setValue(parameter, `User:${id}`)} />}
  </SettingsField>;
}

export function SystemSettingsGovernanceSection({ value, setValue }: SystemSettingsGovernanceSectionProps) {
  const canManageGovernance = useResourcePermission('Configuration.ManageGovernance');
  const expiration = useAgileExpirationPolicies();
  const technicalAccessMode = value("WorkerDispatch.TechnicalAccessChange") || MANUAL;
  const accessModelMode = value("WorkerDispatch.AccessModelChange") || MANUAL;
  const unattendedAction = value(LOGICAL_ACCOUNT_UNATTENDED_ACTION) || "AssignIncident";

  return (
    <section className="settingsSection">
      <fieldset disabled={!canManageGovernance} className="contents">
      <SettingsColumns>
      <SettingsColumn>
      <SettingsPanel id="setting-panel-gov-reason" title="Ingreso de Motivo"
        description="Regla general para las operaciones incorporadas. La aprobación exige Motivo.">
        <SettingsField label="Modo general" description="El cambio de este modo se valida con la regla vigente antes de guardar.">
          <CustomSelect name="governance-operation-reason-mode" value={value('GovernanceOperationReasonMode') || 'Optional'}
            onChange={event => setValue('GovernanceOperationReasonMode', event.target.value)} options={[
              { value: 'Hidden', label: 'Oculto' },
              { value: 'Optional', label: 'Opcional' },
              { value: 'Required', label: 'Obligatorio' },
            ]} />
        </SettingsField>
      </SettingsPanel>
      <SettingsPanel id="setting-panel-gov-separation" title="Separación entre solicitud y aprobación" description="Aplica al gobierno de cambios y de accesos.">
        <SettingsSwitch
          checked={boolValue(value(ALLOW_REQUESTER_SELF_APPROVAL))}
          onChange={(checked) => setValue(ALLOW_REQUESTER_SELF_APPROVAL, checked ? "true" : "false")}
          label="Permitir que la persona solicitante apruebe su propia solicitud"
          description="Permite que quien solicita también apruebe la misma solicitud."
        />
      </SettingsPanel>
      <SettingsPanel id="setting-panel-gov-dispatch" title="Despacho de tareas gobernadas al Worker" description="Define el despacho después de completar las aprobaciones.">
        <FormGrid cols={1} className="settingsFieldList">
          <SettingsField label={ACCESS_CHANGE_TASK_TAB_LABELS.access} description="El modo manual conserva la acción Enviar al Worker.">
            <CustomSelect name="technical-access-dispatch" value={technicalAccessMode} onChange={(event) => setValue("WorkerDispatch.TechnicalAccessChange", event.target.value)} options={[{ value: MANUAL, label: "Manual" }, { value: AUTOMATIC, label: "Automático después de aprobar" }]} />
          </SettingsField>
          <SettingsField label={ACCESS_CHANGE_TASK_TAB_LABELS.model} description="El modo manual conserva Aplicar ahora y Programar.">
            <CustomSelect name="access-model-dispatch" value={accessModelMode} onChange={(event) => setValue("WorkerDispatch.AccessModelChange", event.target.value)} options={[{ value: MANUAL, label: "Manual" }, { value: AUTOMATIC, label: "Automático después de aprobar" }]} />
          </SettingsField>
        </FormGrid>
      </SettingsPanel>
      </SettingsColumn>
      <SettingsColumn>
      <SettingsPanel id="setting-panel-gov-functions" title="Funciones simultáneas de Identidades" description="Controla la acumulación de funciones compatibles.">
        <SettingsSwitch
          checked={boolValue(value(ALLOW_MULTIPLE_PERSON_FUNCTIONS))}
          onChange={(checked) => setValue(ALLOW_MULTIPLE_PERSON_FUNCTIONS, checked ? "true" : "false")}
          label="Permitir funciones simultáneas de una Identidad"
          description="Permite combinar responsabilidades y Roles Agile compatibles, sin duplicar un mismo Rol en vigencias superpuestas."
        />
      </SettingsPanel>
      <SettingsPanel id="setting-panel-gov-accounts" title="Creación de Cuentas" description="Controla la reutilización de Cuentas durante una réplica.">
        <SettingsSwitch
          checked={boolValue(value(ALLOW_ACCOUNT_REUSE_ON_REPLICATION))}
          onChange={(checked) => setValue(ALLOW_ACCOUNT_REUSE_ON_REPLICATION, checked ? "true" : "false")}
          label="Permitir reutilizar Cuentas al replicar"
          description="Permite usar una Cuenta existente o la Cuenta seleccionada en la primera fila."
        />
      </SettingsPanel>
      </SettingsColumn>
      </SettingsColumns>
      <SettingsPanel id="setting-panel-gov-missing-accounts" title="Resolución de Cuentas receptoras">
        <FormGrid cols={2} className="gap-6">
          <FormSection title="Cuentas existentes" description="Vinculación con la Aplicación de destino.">
            <SettingsField label="Vinculación de una Cuenta existente" layout="stacked"
              description="La candidata debe pertenecer al Conector y Conexión Técnica exactos. La vinculación conserva sus aprobaciones.">
              <CustomSelect name="logical-account-existing-link" ariaLabel="Vinculación de una Cuenta existente"
                value={value(LOGICAL_ACCOUNT_EXISTING_LINK) || "Explicit"}
                onChange={event => setValue(LOGICAL_ACCOUNT_EXISTING_LINK, event.target.value)} options={[
                  { value: "Explicit", label: "Requiere resolución explícita" },
                  { value: "Automatic", label: "Automática cuando existe una única candidata compatible" },
                ]} />
            </SettingsField>
          </FormSection>
          <FormSection title="Cuentas lógicas nuevas" description="Preparación cuando no existe una candidata.">
            <SettingsField label="Cuando falta una Cuenta y no hay usuario" layout="stacked"
              description="Prepara la Cuenta lógica y su receptor para el Conector de destino. No crea la Cuenta física en la plataforma externa.">
              <CustomSelect name="logical-account-unattended-action" ariaLabel="Cuando falta una Cuenta y no hay usuario"
                value={unattendedAction} onChange={event => setValue(LOGICAL_ACCOUNT_UNATTENDED_ACTION, event.target.value)}
                options={[
                  { value: "AssignIncident", label: "Derivar a una incidencia" },
                  { value: "AttemptAutomatic", label: "Preparar Cuenta lógica automáticamente" },
                ]} />
            </SettingsField>
          </FormSection>
        </FormGrid>
        <FormSection title="Fin de la necesidad de acceso" className="mt-2 border-t border-soft pt-5">
          <SettingsField label="Cuando termina la necesidad de acceso" layout="stacked"
            description="Se aplica cuando no queda acceso esperado, se verificó la ausencia de los accesos registrados y no quedan tareas ni una necesidad futura. Cada Conector puede elegir otra opción.">
            <CustomSelect name="recipient-retention-mode" ariaLabel="Cuando termina la necesidad de acceso"
              value={value(RECIPIENT_RETENTION_PARAMETER)}
              onChange={event => setValue(RECIPIENT_RETENTION_PARAMETER, event.target.value)} options={[
                { value: 'Retire', label: 'Retirar el vínculo con la Aplicación' },
                { value: 'Keep', label: 'Conservar el vínculo con la Aplicación' },
              ]} />
          </SettingsField>
          <p className="text-xs text-secondary-color">La Cuenta y su identidad externa se conservan. Esta opción no cambia la revocación de accesos.</p>
        </FormSection>
        <FormSection title="Responsables de las incidencias" className="mt-2 border-t border-soft pt-5"
          description={unattendedAction === 'AttemptAutomatic'
            ? 'Si la preparación automática no puede resolver la Cuenta lógica, la incidencia se deriva a estos destinatarios. También reciben las vinculaciones que requieren resolución explícita.'
            : 'Reciben las incidencias pendientes de Cuenta. Si ninguna fuente identifica a un Usuario habilitado, quedan sin asignar.'}>
          <FormGrid cols={2} className="gap-6">
            <LogicalAccountRecipientSetting label="Destinatario principal" parameter={LOGICAL_ACCOUNT_PRIMARY_RECIPIENT}
              defaultSource="ApplicationTechnicalOwner" description="Primera fuente para asignar la incidencia a un Usuario habilitado."
              value={value} setValue={setValue} />
            <LogicalAccountRecipientSetting label="Destinatario de respaldo" parameter={LOGICAL_ACCOUNT_FALLBACK_RECIPIENT}
              defaultSource="PlatformTechnicalOwner" description="Se usa si el principal no identifica a un Usuario habilitado."
              value={value} setValue={setValue} />
          </FormGrid>
        </FormSection>
      </SettingsPanel>
      </fieldset>
      <SystemSettingsAccountDiscoverySection value={value} setValue={setValue} />
      {expiration.busy && <div className="flex justify-end"><SettingsStatusPill tone="info">Actualizando políticas de vencimiento Agile…</SettingsStatusPill></div>}
      {expiration.canRead && <AgileExpirationPolicyPanel policies={expiration.policies} busy={expiration.busy}
        canManage={expiration.canManage} onSave={expiration.save} onRemove={expiration.remove} />}
    </section>
  );
}
