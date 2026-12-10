import { StatusIndicatorPill } from '@/components/PriorityPill';
import { AgileReadOnlyField, AgileReadOnlyGrid } from '@/features/agile-governance/shared/components/AgileReadOnlyDetails';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { GuildDetail } from '../domain/guild.types';

export function GuildDetails({ detail, showStatus = true }: { detail: GuildDetail; showStatus?: boolean }) {
  return (
    <FormLayout>
      <FormLayout.Section title="Identificación">
        <AgileReadOnlyGrid cols={2}>
          <AgileReadOnlyField label="Código" value={detail.code} />
          <AgileReadOnlyField label="Nombre" value={detail.name} />
        </AgileReadOnlyGrid>
      </FormLayout.Section>
      <FormLayout.Section title="Gobierno">
        <AgileReadOnlyGrid cols={showStatus ? 2 : 1}>
          <AgileReadOnlyField label="Responsable" value={detail.ownerPersonDisplayName} />
          {showStatus && (
            <AgileReadOnlyField label="Estado">
              <StatusIndicatorPill value={detail.status} minimal={false} />
            </AgileReadOnlyField>
          )}
        </AgileReadOnlyGrid>
      </FormLayout.Section>
      <FormLayout.Section title="Propósito">
        <AgileReadOnlyGrid cols={1}>
          <AgileReadOnlyField label="Descripción" value={detail.description} multiline />
        </AgileReadOnlyGrid>
      </FormLayout.Section>
    </FormLayout>
  );
}
