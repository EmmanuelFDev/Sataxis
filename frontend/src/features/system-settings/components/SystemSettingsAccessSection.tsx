import { useResourcePermission } from '@/features/auth/AuthContext';
import { Input } from "@/components/ui/input";
import { CustomSelect } from "@/components/ui/selects/CustomSelect";
import { FormGrid } from "@/shared/ui/FormLayout/FormLayout";
import { SettingsField, SettingsGrid, SettingsNumberInput, SettingsPanel, SettingsSwitch } from "./SystemSettingsControls";

export interface SystemSettingsAccessSectionProps {
  value: (key: string) => string;
  setValue: (key: string, value: string) => void;
  setBoolean: (key: string, value: boolean) => void;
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

export function SystemSettingsAccessSection({ value, setValue, setBoolean }: SystemSettingsAccessSectionProps) {
  const canManageDirectory = useResourcePermission('Configuration.ManageDirectory');
  const canUpdateGeneral = useResourcePermission('Configuration.UpdateGeneral');
  return (
    <section className="settingsSection">
      <SettingsGrid>
        <SettingsPanel id="setting-panel-access-auth" title="Autenticación permitida" description="Al menos una modalidad debe permanecer activa.">
          <div className="settingsSwitchList">
            <SettingsSwitch disabled={!canManageDirectory} checked={boolValue(value("AllowInternalUsers"), true)} onChange={(enabled) => setBoolean("AllowInternalUsers", enabled)} label="Usuarios internos" description="Acceso con credenciales administradas por SATAxis." />
            <SettingsSwitch disabled={!canManageDirectory} checked={boolValue(value("AllowExternalUsers"), true)} onChange={(enabled) => setBoolean("AllowExternalUsers", enabled)} label="Usuarios de Active Directory" description="Acceso validado por el directorio corporativo." />
          </div>
        </SettingsPanel>
        <SettingsPanel id="setting-panel-access-session" title="Sesión de usuario" description="Valores predeterminados para nuevas sesiones.">
          <FormGrid cols={1} className="settingsFieldList">
            <SettingsField label="Idioma predeterminado" description="Idioma inicial de la interfaz.">
              <CustomSelect disabled={!canUpdateGeneral} name="default-language" value={value("DefaultLanguage") || "es"} onChange={(event) => setValue("DefaultLanguage", event.target.value)} options={[{ value: "es", label: "Español" }, { value: "en", label: "Inglés" }, { value: "pt", label: "Portugués" }]} />
            </SettingsField>
            <SettingsField label="Zona horaria general" description="Se utiliza en fechas, agendas y ejecuciones.">
              <Input value={value("SystemTimeZoneId")} readOnly aria-readonly="true" />
            </SettingsField>
            <SettingsField label="Duración de sesión" description="Entre 5 minutos y 7 días.">
              <SettingsNumberInput disabled={!canManageDirectory} min="5" max="10080" unit="minutos" value={value("SessionTimeoutMinutes") || "480"} onChange={(event) => setValue("SessionTimeoutMinutes", String(boundedNumber(event.target.value, 5, 10080)))} />
            </SettingsField>
          </FormGrid>
        </SettingsPanel>
      </SettingsGrid>
    </section>
  );
}
