import { useState, type Dispatch, type FormEvent, type SetStateAction } from "react";
import { Eye, EyeOff } from "lucide-react";
import { Input } from "@/components/ui/input";
import { SecondaryButton } from "@/shared/ui/Buttons";
import { FormGrid } from "@/shared/ui/FormLayout/FormLayout";
import { SettingsColumn, SettingsColumns, SettingsField, SettingsNumberInput, SettingsPanel, SettingsSwitch } from "./SystemSettingsControls";
import { useMailTestValidation } from "../hooks/useMailTestValidation";

export interface SystemSettingsMailSectionProps {
  value: (key: string) => string;
  hasStoredValue: (key: string) => boolean;
  setValue: (key: string, value: string) => void;
  setBoolean: (key: string, value: boolean) => void;
  mailRecipient: string;
  setMailRecipient: Dispatch<SetStateAction<string>>;
  busyAction: string | null;
  onTestMail: (event: FormEvent) => void;
}

function boolValue(value: string | undefined, fallback = false) {
  if (value == null || value === "") return fallback;
  return value.toLowerCase() === "true";
}

function boundedNumber(raw: string, minimum: number, maximum: number) {
  const parsed = Number.parseInt(raw, 10);
  if (Number.isNaN(parsed)) return minimum;
  return Math.min(maximum, Math.max(minimum, parsed));
}

export function SystemSettingsMailSection({
  value,
  hasStoredValue,
  setValue,
  setBoolean,
  mailRecipient,
  setMailRecipient,
  busyAction,
  onTestMail,
}: SystemSettingsMailSectionProps) {
  const [showSmtpPassword, setShowSmtpPassword] = useState(false);
  const [editingSmtpPassword, setEditingSmtpPassword] = useState(false);
  const testMail = onTestMail;
  const smtpPasswordConfigured = hasStoredValue("MailSmtpPassword");
  const smtpPassword = value("MailSmtpPassword");
  const showStoredPasswordMask = smtpPasswordConfigured && !smtpPassword && !editingSmtpPassword;
  const validation = useMailTestValidation({ host: value("MailSmtpHost"), fromAddress: value("MailFromAddress"), recipient: mailRecipient });
  return (
    <section className="settingsSection">
      <SettingsPanel id="setting-panel-mail-settings" title="Canal de correo electrónico" description="Controla la entrega por SMTP; los avisos internos permanecen activos."><SettingsSwitch checked={boolValue(value("MailEnabled"))} onChange={(enabled) => setBoolean("MailEnabled", enabled)} label="Enviar notificaciones por correo" description="Utiliza el servidor SMTP configurado." /></SettingsPanel>
      <SettingsColumns>
      <SettingsColumn>
      <SettingsPanel title="Servidor de salida" description="Conexión, credenciales y transporte utilizados para entregar correo.">
        <FormGrid cols={1} className="settingsFieldList">
          <SettingsField htmlFor="configuration-mail-smtp-host" label="Servidor SMTP" required error={validation.errors.host} description="DNS o IP del servidor."><Input id="configuration-mail-smtp-host" error={validation.errors.host} value={value("MailSmtpHost")} onChange={(event) => { validation.clearError("host"); setValue("MailSmtpHost", event.target.value); }} placeholder="smtp.empresa.com" /></SettingsField>
          <SettingsField htmlFor="configuration-mail-smtp-port" label="Puerto SMTP" description="Habitualmente 587, 465 o 25."><SettingsNumberInput id="configuration-mail-smtp-port" min="1" max="65535" value={value("MailSmtpPort") || "587"} onChange={(event) => setValue("MailSmtpPort", String(boundedNumber(event.target.value, 1, 65535)))} /></SettingsField>
          <SettingsField htmlFor="configuration-mail-smtp-user" label="Usuario SMTP" description="Opcional si el relay no requiere autenticación."><Input id="configuration-mail-smtp-user" value={value("MailSmtpUser")} onChange={(event) => setValue("MailSmtpUser", event.target.value)} autoComplete="off" /></SettingsField>
          <SettingsField htmlFor="configuration-mail-smtp-password" label="Contraseña SMTP" badge={smtpPasswordConfigured ? "Configurada" : undefined}>
            <div className="relative flex w-full items-center">
              <Input
                id="configuration-mail-smtp-password"
                type={showSmtpPassword ? "text" : "password"}
                value={showStoredPasswordMask ? "********" : smtpPassword}
                readOnly={showStoredPasswordMask}
                onFocus={() => setEditingSmtpPassword(true)}
                onBlur={() => {
                  if (!smtpPassword) setEditingSmtpPassword(false);
                }}
                onChange={(event) => setValue("MailSmtpPassword", event.target.value)}
                placeholder={smtpPasswordConfigured ? "Ingresar nueva contraseña" : "Ingresar contraseña"}
                autoComplete="new-password"
                className="!pr-10"
              />
              <button
                type="button"
                onClick={() => setShowSmtpPassword(current => !current)}
                tabIndex={-1}
                className="absolute right-2 flex items-center justify-center rounded-md p-1 text-placeholder-color outline-none transition-colors hover:text-primary-color"
                title={showSmtpPassword ? "Ocultar contraseña" : "Ver contraseña"}
                aria-label={showSmtpPassword ? "Ocultar contraseña" : "Ver contraseña"}
              >
                {showSmtpPassword ? <EyeOff className="size-4" aria-hidden="true" /> : <Eye className="size-4" aria-hidden="true" />}
              </button>
            </div>
          </SettingsField>
        </FormGrid>
        <SettingsSwitch checked={boolValue(value("MailSmtpUseSsl"), true)} onChange={(enabled) => setBoolean("MailSmtpUseSsl", enabled)} label="Usar SSL/TLS" description="Cifra la autenticación y el contenido." />
      </SettingsPanel>
      </SettingsColumn>
      <SettingsColumn>
      <SettingsPanel title="Presentación y destinatarios" description="Identidad del remitente y enlaces del canal de correo.">
        <div className="settingsFieldList settingsMailSenderFields">
          <SettingsField htmlFor="configuration-mail-from-name" label="Nombre del remitente" description="Nombre que acompaña a la dirección de correo."><Input id="configuration-mail-from-name" value={value("MailFromName") || "SATAxis"} onChange={(event) => setValue("MailFromName", event.target.value)} /></SettingsField>
          <SettingsField htmlFor="configuration-mail-from-address" label="Correo electrónico del remitente" description="Dirección visible desde la que se envían los mensajes." required error={validation.errors.fromAddress}><Input id="configuration-mail-from-address" error={validation.errors.fromAddress} type="email" value={value("MailFromAddress")} onChange={(event) => { validation.clearError("fromAddress"); setValue("MailFromAddress", event.target.value); }} placeholder="sataxis@empresa.com" /></SettingsField>
          <SettingsField htmlFor="configuration-public-base-url" label="URL pública de SATAxis" required description="Dirección absoluta HTTP(S) que los destinatarios usan para abrir SATAxis."><Input id="configuration-public-base-url" type="url" value={value("ApplicationPublicBaseUrl")} onChange={(event) => setValue("ApplicationPublicBaseUrl", event.target.value)} placeholder="https://sataxis.empresa.com" /></SettingsField>
          <SettingsField htmlFor="configuration-mail-default-recipients" label="Destinatarios por defecto" description="Separá múltiples direcciones con punto y coma. Sólo avisos generales heredados; los correos de negocio usan sus propios destinatarios." wide><Input id="configuration-mail-default-recipients" value={value("MailDefaultRecipients")} onChange={(event) => setValue("MailDefaultRecipients", event.target.value)} placeholder="seguridad@empresa.com; operaciones@empresa.com" /></SettingsField>
        </div>
      </SettingsPanel>
      </SettingsColumn>
      </SettingsColumns>
      <SettingsPanel title="Prueba de correo" description="Valida la entrega con la configuración guardada.">
        <form onSubmit={(event) => { if (!validation.validate()) { event.preventDefault(); return; } void testMail(event); }} noValidate>
          <SettingsField htmlFor="configuration-mail-test-recipient" label="Correo electrónico de destino" required error={validation.errors.recipient} description="La dirección sólo se utiliza para esta prueba.">
            <div className="flex w-full items-center gap-2">
              <Input className="min-w-0 flex-1" id="configuration-mail-test-recipient" error={validation.errors.recipient} type="email" value={mailRecipient} onChange={(event) => { validation.clearError("recipient"); setMailRecipient(event.target.value); }} placeholder="destinatario@empresa.com" />
              <SecondaryButton type="submit" disabled={busyAction !== null} loading={busyAction === "mail-test"}>Enviar</SecondaryButton>
            </div>
          </SettingsField>
        </form>
      </SettingsPanel>
    </section>
  );
}
