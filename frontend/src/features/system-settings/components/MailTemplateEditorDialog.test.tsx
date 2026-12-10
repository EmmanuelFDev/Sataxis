// @vitest-environment jsdom

import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { templateDefinitions } from '../domain/mailTemplateRichText';
import { MailTemplateEditorDialog } from './MailTemplateEditorDialog';

afterEach(() => {
  cleanup();
});

describe('MailTemplateEditorDialog', () => {
  it('hidrata y formatea asunto, cuerpo HTML con variables y pie dentro del modal portalizado', () => {
    const notificationTemplate = templateDefinitions.find((item) => item.id === 'notification')!;
    const onAccept = vi.fn();
    const onClose = vi.fn();

    render(
      <MailTemplateEditorDialog
        template={notificationTemplate}
        initialSubject="Notificación operativa SATAxis {jobType}"
        initialBody="<p>{message}</p><p><strong>Proceso:</strong> {jobType}<br/><strong>Cola:</strong> {queueName}</p>"
        initialFooter="SATAxis"
        onAccept={onAccept}
        onClose={onClose}
      />,
    );

    const subjectBox = screen.getByRole('textbox', { name: 'Asunto del correo' });
    const bodyBox = screen.getByRole('textbox', { name: 'Contenido del correo' });
    const footerBox = screen.getByRole('textbox', { name: 'Pie institucional' });

    expect(subjectBox.textContent).toContain('Notificación operativa SATAxis');
    expect(subjectBox.querySelector('[data-template-var="{jobType}"]')?.textContent).toBe('Tipo de Proceso');

    expect(bodyBox.querySelector('[data-template-var="{message}"]')?.textContent).toBe('Mensaje');
    expect(bodyBox.querySelector('strong')?.textContent).toBe('Proceso:');
    expect(bodyBox.querySelector('[data-template-var="{jobType}"]')?.textContent).toBe('Tipo de Proceso');
    expect(bodyBox.querySelector('[data-template-var="{queueName}"]')?.textContent).toBe('Nombre de Cola');

    expect(footerBox.textContent).toBe('SATAxis');

    fireEvent.click(screen.getByRole('button', { name: 'Aceptar' }));
    expect(onAccept).toHaveBeenCalledWith({
      subject: 'Notificación operativa SATAxis {jobType}',
      body: '<p>{message}</p><p><strong>Proceso:</strong> {jobType}<br/><strong>Cola:</strong> {queueName}</p>',
      footer: 'SATAxis',
    });
    expect(onClose).toHaveBeenCalledTimes(1);
  });
});
