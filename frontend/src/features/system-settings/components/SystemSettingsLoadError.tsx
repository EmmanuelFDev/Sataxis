import { AlertTriangle } from "lucide-react";
import { PageContainer } from "@/shared/ui/PageContainer/PageContainer";
import { PageHeader } from "@/shared/ui/PageHeader/PageHeader";
import { SecondaryButton } from "@/shared/ui/Buttons";

export function SystemSettingsLoadError({ error, onRetry }: { error: unknown; onRetry: () => void }) {
  return (
    <PageContainer>
      <PageHeader
        eyebrow="Configuración"
        title="No se pudo abrir Configuración"
        description={error instanceof Error ? error.message : "Error inesperado."}
        icon={<AlertTriangle className="size-5 text-primary-color" aria-hidden="true" />}
        actions={<SecondaryButton onClick={onRetry}>Reintentar</SecondaryButton>}
      />
    </PageContainer>
  );
}
