import { cn } from '@/lib/utils';
import { CodeBlock } from '@/shared/ui/CodeBlock';
import { FileUploadDropzone } from '@/shared/ui/FileUpload';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { Pill } from '@/shared/ui/Pill/Pill';
import { Wizard, WizardStep, type StepItem } from '@/shared/ui/Stepper';
import { Switch } from '@/shared/ui/Switch';
import {
  CheckCircle2,
  Database,
  FileUp,
  Lock,
  Shield,
  Sparkles,
  Terminal,
  User
} from 'lucide-react';
import { useState } from 'react';

const MULTI_SELECT_SAMPLE_OPTIONS: MultiSelectOption[] = [
  { value: 'admin_security', label: 'Administrador de Seguridad', description: 'Acceso total a políticas IAM y logs', badge: 'IAM' },
  { value: 'operator_core', label: 'Operador de Sucursales', description: 'Operaciones diarias de caja y cuentas', badge: 'Core' },
  { value: 'audit_reviewer', label: 'Auditor de Cumplimiento', description: 'Solo lectura de eventos y reportes', badge: 'Auditoría' },
  { value: 'dev_lead', label: 'Líder Técnico de Plataforma', description: 'Despliegue y configuración de conectores', badge: 'DevOps' },
  { value: 'bi_analyst', label: 'Analista de Inteligencia de Negocios', description: 'Extracción de métricas y data warehouse', badge: 'Analytics' },
];

const SAMPLE_AUDIT_JSON = {
  eventId: "EVT-2026-9042",
  timestamp: "2026-09-01T12:30:00.000Z",
  action: "IDENTITY_GOVERNANCE_ASSIGN_ROLE",
  status: "SUCCESS",
  executionTimeMs: 142,
  initiator: {
    sysUser: "admin@sataxis.local",
    ipAddress: "192.168.1.100",
    userAgent: "SATAxis-Client/v2.4"
  },
  targetEntity: {
    type: "Person",
    id: 1042,
    code: "PER-ARG-8921",
    fullName: "Emmanuel Dimare",
    assignedRoles: [
      { id: 12, name: "Líder de Seguridad", critical: true },
      { id: 45, name: "Operador de Plataforma", critical: false }
    ]
  },
  complianceCheck: {
    sodViolations: 0,
    requiresDualApproval: false,
    policyVersion: "v2026.3.1"
  }
};

export const TIMELINE_STEPS_INDEX: StepItem[] = [
  { id: 'identity', title: '1. Datos de Identidad', description: 'Legajo y colaborador', targetId: 'wizard-step-identity' },
  { id: 'roles', title: '2. Roles y Accesos', description: 'Perfiles corporativos', targetId: 'wizard-step-roles' },
  { id: 'governance', title: '3. Políticas de Seguridad', description: 'Reglas SoD y MFA', targetId: 'wizard-step-governance' },
  { id: 'confirm', title: '4. Confirmación y Firma', description: 'Revisión final', targetId: 'wizard-step-confirm' },
];

export function LabEnterpriseComponentsTab() {
  // Estado Switch
  const [switchChecked1, setSwitchChecked1] = useState(true);
  const [switchChecked2, setSwitchChecked2] = useState(false);
  const [switchLoading, setSwitchLoading] = useState(false);

  // Estado MultiSelect
  const [selectedRoles, setSelectedRoles] = useState<(string | number)[]>(['admin_security', 'audit_reviewer']);

  // Estado Wizard (Timeline Vertical continuo vs Horizontal clásico)
  const [wizardOrientation, setWizardOrientation] = useState<'timeline' | 'horizontal'>('timeline');
  const [wizardStep, setWizardStep] = useState(0);

  return (
    <div className="flex flex-col gap-6 py-2 w-full">

      {/* ─────────────────────────────────────────────────────────────
          1. Wizard & Stepper (Timeline Vertical Continuo & Horizontal)
          ───────────────────────────────────────────────────────────── */}
      <section className="flex flex-col gap-3 p-5 rounded-xl border border-soft bg-white  shadow-sm">
        <div className="flex items-center justify-between border-b border-soft pb-2">
          <div className="flex items-center gap-2">
            <Sparkles className="size-4 text-primary-color" />
            <div>
              <h3 className="text-xs font-bold text-primary-color uppercase tracking-wider">
                1. Pasos Guiados & Stepper (Linear Style)
              </h3>
              <p className="text-[11px] text-secondary-color mt-0.5">
                {wizardOrientation === 'timeline'
                  ? 'Pasos continuos conectados por la línea vertical a la izquierda con su contenido al lado.'
                  : 'Navegación secuencial paso a paso con barra superior y botones.'}
              </p>
            </div>
          </div>
          <div className="flex items-center gap-1">
            {(['timeline', 'horizontal'] as const).map((mode) => (
              <button
                key={mode}
                type="button"
                onClick={() => setWizardOrientation(mode)}
                className={cn(
                  'px-2.5 py-1 text-xs font-semibold rounded-md border transition-colors cursor-pointer select-none',
                  wizardOrientation === mode
                    ? 'bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900 border-zinc-900 dark:border-zinc-100 shadow-sm'
                    : 'border-soft hover:bg-[var(--background-muted)] text-secondary-color'
                )}
              >
                {mode === 'timeline' ? 'Timeline Vertical' : 'Horizontal'}
              </button>
            ))}
          </div>
        </div>

        <div className="flex flex-col lg:flex-row gap-5 items-start py-2">
          {/* Timeline / Wizard Principal */}
          <div className="flex-1 w-full min-w-0">
            <Wizard
              activeStep={wizardStep}
              onStepChange={setWizardStep}
              orientation={wizardOrientation}
              onComplete={() => alert('¡Proceso completado exitosamente!')}
            >
              <WizardStep
                id="identity"
                title="Datos de Identidad"
                description="Definición de legajo y identidad"
                icon={<User className="size-3.5" />}
              >
                <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
                  <div>
                    <label className="block text-xs font-semibold text-secondary-color mb-1">Nombre Completo</label>
                    <input
                      type="text"
                      defaultValue="Emmanuel Dimare"
                      className="w-full px-3 py-1.5 text-xs rounded-lg border border-soft bg-white  text-primary-color"
                    />
                  </div>
                  <div>
                    <label className="block text-xs font-semibold text-secondary-color mb-1">Legajo / Identificador</label>
                    <input
                      type="text"
                      defaultValue="LEG-2026-9042"
                      className="w-full px-3 py-1.5 text-xs rounded-lg border border-soft bg-white  text-primary-color"
                    />
                  </div>
                </div>
              </WizardStep>

              <WizardStep
                id="roles"
                title="Roles y Accesos"
                description="Asignación de perfiles corporativos"
                icon={<Lock className="size-3.5" />}
              >
                <div className="flex flex-col gap-2">
                  <label className="block text-xs font-semibold text-secondary-color">Selecciona los roles laborales correspondientes</label>
                  <MultiSelectCombobox
                    options={MULTI_SELECT_SAMPLE_OPTIONS}
                    value={selectedRoles}
                    onChange={setSelectedRoles}
                    placeholder="Seleccionar roles..."
                    searchPlaceholder="Buscar roles..."
                  />
                </div>
              </WizardStep>

              <WizardStep
                id="governance"
                title="Políticas de Seguridad"
                description="Reglas SoD y controles MFA"
                icon={<Shield className="size-3.5" />}
              >
                <div className="flex flex-col gap-2 p-3 rounded-lg border border-soft bg-zinc-50/50 /30">
                  <Switch
                    size="md"
                    checked={true}
                    label="Validación de Segregación de Funciones (SoD)"
                    description="Bloquea combinaciones incompatibles de roles laborales"
                  />
                  <Switch
                    size="md"
                    checked={switchChecked2}
                    onCheckedChange={setSwitchChecked2}
                    label="Requerir Aprobación Dual"
                    description="Envía solicitud a los dos superiores jerárquicos"
                  />
                </div>
              </WizardStep>

              <WizardStep
                id="confirm"
                title="Confirmación y Firma"
                description="Revisión final de la transacción"
                icon={<CheckCircle2 className="size-3.5" />}
              >
                <div className="p-3 rounded-lg border border-emerald-200 dark:border-emerald-900 bg-emerald-50/40 dark:bg-emerald-950/20 flex items-center justify-between gap-3">
                  <div className="flex items-center gap-3">
                    <CheckCircle2 className="size-5 text-emerald-600  shrink-0" />
                    <span className="text-xs font-bold text-emerald-800 dark:text-emerald-300">
                      Todos los datos están listos para aplicarse.
                    </span>
                  </div>
                </div>
              </WizardStep>
            </Wizard>
          </div>

          {/* Índice Lateral de Navegación: Visible en Timeline Vertical para saltar rápidamente */}
          {/*    {wizardOrientation === 'timeline' && (
            <div className="w-full lg:w-48 shrink-0 p-3 rounded-xl border border-soft bg-zinc-50/40 /40 flex flex-col gap-2 sticky top-2">


              <Stepper
                steps={TIMELINE_STEPS_INDEX}
                activeStep={wizardStep}
                variant="index"
                scrollToTarget={true}
                onStepClick={(idx) => setWizardStep(idx)}
              />
            </div>
          )} */}
        </div>
      </section>

      {/* ─────────────────────────────────────────────────────────────
          2. Switch Toggles (iOS / Enterprise)
          ───────────────────────────────────────────────────────────── */}
      <section className="flex flex-col gap-3 p-5 rounded-xl border border-soft bg-white  shadow-sm">
        <div className="flex items-center gap-2 border-b border-soft pb-2">
          <Shield className="size-4 text-primary-color" />
          <h3 className="text-xs font-bold text-primary-color uppercase tracking-wider">
            2. Switch Toggles (iOS / Enterprise)
          </h3>
        </div>

        <div className="grid grid-cols-1 md:grid-cols-3 gap-4 pt-1">
          <div className="p-3 rounded-lg border border-soft bg-zinc-50/50 /30 flex flex-col gap-3">
            <span className="text-[10px] font-bold text-secondary-color uppercase tracking-wider">Tamaños y Estados</span>
            <div className="flex items-center gap-4">
              <Switch size="sm" checked={switchChecked1} onCheckedChange={setSwitchChecked1} />
              <Switch size="md" checked={switchChecked1} onCheckedChange={setSwitchChecked1} />
              <Switch size="lg" checked={switchChecked1} onCheckedChange={setSwitchChecked1} />
            </div>
            <span className="text-[11px] text-secondary-color">Estado actual: {switchChecked1 ? 'Activo' : 'Inactivo'}</span>
          </div>

          <div className="p-3 rounded-lg border border-soft bg-zinc-50/50 /30 flex flex-col justify-between">
            <Switch
              size="md"
              checked={switchChecked2}
              onCheckedChange={setSwitchChecked2}
              label="Autenticación MFA Obligatoria"
              description="Exigir pase de seguridad a todos los operadores"
            />
          </div>

          <div className="p-3 rounded-lg border border-soft bg-zinc-50/50 /30 flex flex-col justify-between gap-2">
            <Switch
              size="md"
              checked={true}
              loading={switchLoading}
              onCheckedChange={() => {
                setSwitchLoading(true);
                setTimeout(() => setSwitchLoading(false), 1500);
              }}
              label="Sincronización Automática"
              description="Haz clic para probar spinner de carga asíncrona"
            />
          </div>
        </div>
      </section>

      {/* ─────────────────────────────────────────────────────────────
          3. MultiSelectCombobox
          ───────────────────────────────────────────────────────────── */}
      <section className="flex flex-col gap-3 p-5 rounded-xl border border-soft bg-white  shadow-sm">
        <div className="flex items-center justify-between border-b border-soft pb-2">
          <div className="flex items-center gap-2">
            <Database className="size-4 text-primary-color" />
            <h3 className="text-xs font-bold text-primary-color uppercase tracking-wider">
              3. MultiSelectCombobox (Tags & Búsqueda)
            </h3>
          </div>
          <Pill size="xs" variant="default">{selectedRoles.length} seleccionados</Pill>
        </div>

        <div className="max-w-xl">
          <label className="block text-xs font-semibold text-primary-color mb-1.5">Roles Laborales Asignados</label>
          <MultiSelectCombobox
            options={MULTI_SELECT_SAMPLE_OPTIONS}
            value={selectedRoles}
            onChange={setSelectedRoles}
            placeholder="Seleccionar roles de la organización..."
            searchPlaceholder="Buscar por nombre, código o área..."
            maxVisibleTags={2}
          />
        </div>
      </section>

      {/* ─────────────────────────────────────────────────────────────
          4. CodeBlock (Shadcn / Vercel JSON Viewer en Light Mode)
          ───────────────────────────────────────────────────────────── */}
      <section className="flex flex-col gap-3 p-5 rounded-xl border border-soft bg-white  shadow-sm">
        <div className="flex items-center gap-2 border-b border-soft pb-2">
          <Terminal className="size-4 text-primary-color" />
          <h3 className="text-xs font-bold text-primary-color uppercase tracking-wider">
            4. CodeBlock (Light Mode & Log Viewer)
          </h3>
        </div>

        <CodeBlock
          code={SAMPLE_AUDIT_JSON}
          language="json"
          filename="audit_log_payload.json"
          showLineNumbers={true}
          copyable={true}
          maxHeight="max-h-64"
        />
      </section>

      {/* ─────────────────────────────────────────────────────────────
          5. FileUploadDropzone
          ───────────────────────────────────────────────────────────── */}
      <section className="flex flex-col gap-3 p-5 rounded-xl border border-soft bg-white  shadow-sm">
        <div className="flex items-center gap-2 border-b border-soft pb-2">
          <FileUp className="size-4 text-primary-color" />
          <h3 className="text-xs font-bold text-primary-color uppercase tracking-wider">
            5. FileUploadDropzone (Drag & Drop)
          </h3>
        </div>

        <FileUploadDropzone
          title="Carga de Matriz de Accesos y Estructura"
          description="Arrastrá archivos .json, .csv o .xlsx para importación masiva"
          accept=".json,.csv,.xlsx,.pdf"
          maxSizeBytes={5 * 1024 * 1024}
        />
      </section>
    </div>
  );
}
