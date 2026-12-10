import Button from '@/components/ui/AxisButton/Button';
import { SelectionActions } from '@/shared/ui/SelectionActions';
import { LabCard } from '../../ui/LabCard';
import { LabSection } from '../../ui/LabSection';

export function LabSelectionActionsTab() {
  return (
    <LabSection
      title="Test Harness de SelectionActions (Barra de Acciones Flotante Agnóstica)"
      description="Componente agnóstico que se activa mediante cualquier elemento disparador (botón, tarjeta, selección o badge) y despliega un popover contextual con opciones configurables y entrada de comando."
    >
      <div className="grid grid-cols-1 lg:grid-cols-3 gap-6">
        <LabCard title="1. Barra con Input y Acciones" badge="allowPromptInput">
          <p className="text-xs text-slate-600">
            Input transparente sin bordes, botones redondeados transparentes al hover y expandible con chevron:
          </p>

          <div className="pt-3 pb-16 min-h-[160px] flex items-center justify-center">
            <SelectionActions
              defaultOpen={true}
              allowPromptInput={true}
              promptPlaceholder="Describe edits..."
              trigger={
                <Button
                  variant="outline"
                  type="button"
                >
                  <span>4 Cuentas Seleccionadas</span>
                </Button>
              }
              actions={[
                { id: 'explain', label: 'Explain', onClick: () => alert('Acción: Explain') },
                { id: 'improve', label: 'Improve', onClick: () => alert('Acción: Improve') },
              ]}
              moreActions={[
                { id: 'shorten', label: 'Shorten', onClick: () => alert('Acción: Shorten') },
                { id: 'tone', label: 'Tone', onClick: () => alert('Acción: Tone') },
                { id: 'grammar', label: 'Grammar', onClick: () => alert('Acción: Grammar') },
              ]}
              onSubmitPrompt={(p) => alert(`Instrucción: ${p}`)}
            />
          </div>
        </LabCard>

        <LabCard title="2. Solo Acciones y Confirmación (Sin Input)" badge="Pure Action Buttons">
          <p className="text-xs text-slate-600">
            Sin input cuando no se configura; al pulsar una acción con confirmación pasa al estado Keep / Discard:
          </p>

          <div className="pt-3 pb-16 min-h-[160px] flex items-center justify-center">
            <SelectionActions
              defaultOpen={true}
              allowPromptInput={false}
              trigger={
                <div className="flex items-center gap-3 rounded-xl border border-slate-200 bg-slate-50 p-2.5 hover:bg-muted/80 transition-colors">
                  <span className="size-8 rounded-full bg-blue-100 text-blue-700 flex items-center justify-center font-bold text-xs">
                    ML
                  </span>
                  <div className="text-left">
                    <span className="text-xs font-semibold text-slate-800 block">María López</span>
                    <span className="text-xs text-slate-500">Cajero · Desvío SoD</span>
                  </div>
                  <span className="ml-2 text-xs text-blue-600 font-semibold hover:underline" />
                </div>
              }
              actions={[
                {
                  id: 'revoke_sod',
                  label: 'Revocar Rol SoD',
                  requiresConfirmation: true,
                  confirmLabel: 'Keep',
                  discardLabel: 'Discard',
                  onConfirm: () => alert('Confirmación aceptada: Rol SoD revocado.'),
                  onDiscard: () => alert('Acción descartada.'),
                  onRetry: () => alert('Reintentando análisis...'),
                },
                {
                  id: 'exemption',
                  label: 'Autorizar Excepción',
                  requiresConfirmation: true,
                  confirmLabel: 'Aprobar',
                  discardLabel: 'Cancelar',
                  onConfirm: () => alert('Excepción autorizada.'),
                },
              ]}
            />
          </div>
        </LabCard>

        <LabCard title="3. Acciones en Centro Inferior" badge='floatingPosition="bottom-center"'>
          <p className="text-xs text-slate-600">
            Usa el sistema <code>FloatingContainer</code> (el mismo de <code>ApprovalCard</code>) para posicionar la barra de acciones fijada en el centro inferior de la pantalla sin input:
          </p>

          <div className="pt-3 pb-8 min-h-[160px] flex items-center justify-center">
            <SelectionActions
              defaultOpen={false}
              allowPromptInput={false}
              floatingPosition="bottom-center"
              offset={28}
              trigger={
                <Button variant="outline" size="md" type="button">
                  <span> Abrir Barra en Centro Inferior</span>
                </Button>
              }
              actions={[
                {
                  id: 'approve_all',
                  label: 'Aprobar Lote',
                  isPrimary: false,
                  requiresConfirmation: true,
                  confirmLabel: 'Aprobar',
                  discardLabel: 'Cancelar',
                  onConfirm: () => alert('Lote de identidades aprobado exitosamente.'),
                  onDiscard: () => alert('Aprobación cancelada.'),
                },
                {
                  id: 'sync',
                  label: 'Sincronizar AD',
                  onClick: () => alert('Sincronización disparada'),
                },
              ]}
              moreActions={[
                { id: 'export', label: 'Exportar CSV', onClick: () => alert('Exportando CSV...') },
                { id: 'notify', label: 'Notificar CISO', onClick: () => alert('Notificación enviada') },
              ]}
            />
          </div>
        </LabCard>
      </div>
    </LabSection>
  );
}
