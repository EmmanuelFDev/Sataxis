import Button from '@/components/ui/AxisButton/Button';
import { ApprovalCard, approval } from '@/shared/ui/ApprovalCard';
import { LabCard } from '../../ui/LabCard';
import { LabSection } from '../../ui/LabSection';

export function LabApprovalCardTab() {
  return (
    <LabSection
      title="Test Harness de ApprovalCard"
      description="Flujo de aprobación human-in-the-loop paso a paso con paginador, selección múltiple/única, respuestas personalizadas y soporte de posicionamiento en esquina flotante (z-index máximo)."
    >
      <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
        <LabCard title="1. Modo Inline (Embebido en Contenedor/Formulario)" badge="<ApprovalCard />">
          <ApprovalCard
            title="Excepción de Acceso"
            description="Decisión requerida para habilitación de módulo de Tesorería."
            questions={[
              {
                id: 'exception_decision',
                q: '¿Desea autorizar la excepción temporal de acceso para María López?',
                type: 'radio',
                options: [
                  { label: 'Aprobar por 15 días corridos', value: 'approve_15d' },
                  { label: 'Aprobar solo por 48 horas', value: 'approve_48h' },
                  { label: 'Rechazar solicitud', value: 'reject' },
                ],
                allowCustomInput: true,
                customInputPlaceholder: 'Otra condición personalizada...',
              },
              {
                id: 'required_evidence',
                q: '¿Qué nivel de evidencia requiere esta excepción?',
                type: 'check',
                options: [
                  { label: 'Ticket firmado por Gerente de Sucursal', value: 'manager_ticket' },
                  { label: 'Autorización formal de CISO', value: 'ciso_auth' },
                  { label: 'Registro automático en log de auditoría', value: 'audit_log' },
                ],
              },
            ]}
            successMessage="Decisión guardada con éxito"
            onAnswersSubmit={(payload) => alert(`Respuestas recibidas:\n${JSON.stringify(payload.values, null, 2)}`)}
          />
        </LabCard>

        <LabCard title="2. Disparador Global Flotante (Toast-like Provider)" badge="approval.request(...)">
          <Button
            type="button"
            variant="outline"
            onClick={() => {
              approval.request({
                title: 'Provisión de Cuentas (Lote N° 1042)',
                description: '4 identidades preparadas para sincronizar en Active Directory.',
                position: 'bottom-right',
                questions: [
                  {
                    id: 'provision_mode',
                    q: '¿Cómo desea proceder con la provisión de cuentas?',
                    type: 'radio',
                    options: [
                      { label: 'Aprobar y ejecutar inmediatamente', value: 'execute_now' },
                      { label: 'Programar para horario no laboral (22:00)', value: 'schedule_2200' },
                      { label: 'Rechazar provisión', value: 'reject' },
                    ],
                    allowCustomInput: true,
                  },
                  {
                    id: 'notify_supervisors',
                    q: '¿Notificar a los supervisores de área por correo?',
                    type: 'radio',
                    options: [
                      { label: 'Sí, enviar reporte detallado', value: true },
                      { label: 'No, solo registrar auditoría', value: false },
                    ],
                  },
                ],
                successMessage: 'Provisión procesada correctamente',
              }).then((res) => {
                alert(`Valores json:\n${JSON.stringify(res.values, null, 2)}`);
              }).catch((err) => {
                console.log('Aprobación cancelada:', err);
              });
            }}
          >
            <span> Disparar Approval Card Flotante (Toast-like)</span>
          </Button>
        </LabCard>
      </div>
    </LabSection>
  );
}
