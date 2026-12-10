import Button from "@/components/ui/AxisButton/Button";
import { ActionModalLayout } from "@/shared/ui/Modal/ActionModalLayout";
import type { SystemSettingsController } from "../hooks/useSystemSettings";

function SettingsConfirmationDialog({
  open,
  title,
  description,
  confirmLabel,
  busy,
  onCancel,
  onConfirm,
}: {
  open: boolean;
  title: string;
  description: string;
  confirmLabel: string;
  busy: boolean;
  onCancel: () => void;
  onConfirm: () => void;
}) {
  return (
    <ActionModalLayout
      open={open}
      onClose={onCancel}
      title={title}
      subtitle={description}
      modalWidth="small"
      modalHeight="auto"
      isSubmitting={busy}
      footer={(
        <>
          <Button type="button" variant="ghost" size="md" onClick={onCancel} disabled={busy}>Cancelar</Button>
          <Button type="button" variant="error" size="md" onClick={onConfirm} disabled={busy} loading={busy}>{confirmLabel}</Button>
        </>
      )}
    >
      {null}
    </ActionModalLayout>
  );
}

export function SystemSettingsDialogs({ controller: settings }: { controller: SystemSettingsController }) {
  return (
    <>
      <SettingsConfirmationDialog
        open={settings.dialog === "remove-demo"}
        title={`Retirar set «${settings.removeTestDataSet?.name ?? settings.demo.setName}»`}
        description="Se retirarán los registros purgables del set seleccionado y se conservará la historia no purgable. La operación no revoca por sí sola accesos en plataformas externas."
        confirmLabel="Retirar datos de prueba"
        busy={settings.busyAction === "demo-remove"}
        onCancel={settings.closeDialog}
        onConfirm={() => void settings.runDemoAction("remove")}
      />

      <SettingsConfirmationDialog
        open={settings.dialog === "reset-database"}
        title="Vaciar base de datos de desarrollo"
        description="Se eliminarán todas las entidades de negocio, relaciones, cuentas, tareas, cola del Worker, auditoría y notificaciones. Se conservan tu usuario administrador actual, los parámetros del sistema y la empresa base. No modifica AD, SAP ni servidores externos."
        confirmLabel="Vaciar base de datos"
        busy={settings.busyAction === "demo-reset-database"}
        onCancel={settings.closeDialog}
        onConfirm={() => void settings.resetDevelopmentDatabase()}
      />
    </>
  );
}
