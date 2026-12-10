import { StreamingText } from '@/shared/ui/StreamingText';
import { LabCard } from '../../ui/LabCard';
import { LabSection } from '../../ui/LabSection';

export function LabStreamingTextTab() {
  return (
    <LabSection
      title="Test Harness de StreamingText"
      description="Efecto de texto IA con desenfoque progresivo, citas integradas, toolbar de acciones, drawer de fuentes y follow-ups interactivos."
    >
      <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
        <LabCard title="1. Streaming Demo" badge="Demo Text">
          <StreamingText
            text="El motor de gobierno IGA ha evaluado 48 asignaciones de roles. Se validó la ausencia de conflictos de segregación de funciones (SoD) para todos los perfiles bancarios analizados."
            followUps={[
              'Ver matriz de compatibilidad de roles',
              'Descargar certificado de auditoría',
            ]}
          />
        </LabCard>

        <LabCard title="2. SATAxis Identity Copilot" badge="Custom IGA Analysis">
          <StreamingText
            tokens={[
              ...'El usuario María López tiene asignados 4 roles técnicos en Active Directory y 2 en SQL Server.'
                .split(' ')
                .map((w) => ({ text: w })),
              { text: '', cite: true, citeIndex: 0 },
              ..."Se detectó una discrepancia con el puesto 'Cajero - Sucursal 01', ya que conserva privilegios del área de Tesorería."
                .split(' ')
                .map((w) => ({ text: w })),
              { text: '', cite: true, citeIndex: 1 },
              ...'Se recomienda emitir la orden de revocación para mantener cumplimiento SoD.'
                .split(' ')
                .map((w) => ({ text: w })),
            ]}
            sources={[
              {
                name: 'Directorio Activo',
                domain: 'ad.novasys.ar',
                href: '#',
              },
              {
                name: 'Matriz SoD',
                domain: 'compliance.sataxis.com',
                href: '#',
              },
            ]}
            followUps={[
              'Revocar permisos de Tesorería inmediatamente',
              'Solicitar excepción temporal aprobada por CISO',
              'Ver histórico de accesos de María López',
            ]}
          />
        </LabCard>
      </div>
    </LabSection>
  );
}
