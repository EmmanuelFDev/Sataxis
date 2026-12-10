import { useState, type Dispatch, type SetStateAction } from "react";
import { templateDefinitions } from "../domain/mailTemplateRichText";
import {
  SettingsGrid,
  SettingsMutedButton,
  SettingsPanel,
} from "./SystemSettingsControls";
import { MailTemplateEditorDialog } from "./MailTemplateEditorDialog";

export { templateDefinitions };

export interface SystemSettingsTemplatesSectionProps {
  value: (key: string) => string;
  setValue: (key: string, value: string) => void;
  selectedTemplate: string;
  setSelectedTemplate: Dispatch<SetStateAction<string>>;
}

export function SystemSettingsTemplatesSection({
  value,
  setValue,
  setSelectedTemplate,
}: SystemSettingsTemplatesSectionProps) {
  const [editingTemplateId, setEditingTemplateId] = useState<string | null>(
    null,
  );

  const editingTemplate = editingTemplateId
    ? templateDefinitions.find((item) => item.id === editingTemplateId) ?? null
    : null;

  const openTemplate = (templateId: string) => {
    setSelectedTemplate(templateId);
    setEditingTemplateId(templateId);
  };

  return (
    <section className="settingsSection">
      <SettingsGrid>
        <SettingsPanel
          id="setting-panel-mail-templates"
          className="settingsPanelWide"
          title="Plantillas de correo"
          description="Configurá el asunto y el contenido de cada tipo de correo enviado por SATAxis."
          surface={false}
        >
          <div className="settingsQueueList">
            {templateDefinitions.map((template) => (
              <div key={template.id} className="settingsQueueRow">
                <div className="min-w-0 flex-1">
                  <p className="text-sm font-semibold text-primary-color">
                    {template.label}
                  </p>
                  <p className="mt-0.5 text-xs text-subtitle-color">
                    {template.description}
                  </p>
                </div>
                <SettingsMutedButton onClick={() => openTemplate(template.id)}>
                  Configurar
                </SettingsMutedButton>
              </div>
            ))}
          </div>
        </SettingsPanel>
      </SettingsGrid>

      {editingTemplate && (
        <MailTemplateEditorDialog
          key={editingTemplate.id}
          template={editingTemplate}
          initialSubject={value(editingTemplate.subjectKey) || ""}
          initialBody={value(editingTemplate.bodyKey) || ""}
          initialFooter={value("MailTemplateFooter") || ""}
          publicBaseUrl={value("ApplicationPublicBaseUrl") || "https://sataxis.example"}
          onClose={() => setEditingTemplateId(null)}
          onAccept={({ subject, body, footer }) => {
            setValue(editingTemplate.subjectKey, subject);
            setValue(editingTemplate.bodyKey, body);
            setValue("MailTemplateFooter", footer);
          }}
        />
      )}
    </section>
  );
}
