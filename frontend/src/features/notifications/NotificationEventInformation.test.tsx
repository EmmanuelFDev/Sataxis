// @vitest-environment jsdom

import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { NotificationEventInformation } from './NotificationEventInformation';
import type { NotificationEventSummary } from './notificationTypes';

afterEach(cleanup);

describe('NotificationEventInformation — omisión de relaciones en cero y fraseo natural', () => {
  it('omite los conteos en 0 del mensaje natural cuando no hay relaciones cargadas', () => {
    const event: NotificationEventSummary = {
      operation: 'Crear Persona',
      resource: 'prueba de creacion apellido',
      facts: [
        { label: 'Asignaciones organizativas', value: '0', valueType: 'Text' },
        { label: 'Asignaciones Agile', value: '0', valueType: 'Text' },
        { label: 'Roles adicionales', value: '0', valueType: 'Text' },
      ],
      outcome: 'Pendiente de aprobación',
      primaryResource: null,
    };

    render(
      <NotificationEventInformation
        event={event}
        title="Solicitud de aprobación"
        natural
        subjectPrefix="Solicitud para"
        showOutcome={false}
      />,
    );

    const paragraph = screen.getByLabelText('Datos del evento');
    expect(paragraph.textContent).toBe(
      'Solicitud para Crear Persona en el recurso prueba de creacion apellido.',
    );
  });

  it('incluye sólo las relaciones con valor mayor a cero en singular/plural natural sin repetir "con"', () => {
    const event: NotificationEventSummary = {
      operation: 'Crear Persona',
      resource: 'Ana Pérez',
      facts: [
        { label: 'Asignaciones organizativas', value: '1', valueType: 'Text' },
        { label: 'Asignaciones Agile', value: '0', valueType: 'Text' },
        { label: 'Roles adicionales', value: '2', valueType: 'Text' },
      ],
      outcome: 'Pendiente de aprobación',
      primaryResource: null,
    };

    render(
      <NotificationEventInformation
        event={event}
        title="Solicitud de aprobación"
        natural
        subjectPrefix="Solicitud para"
        showOutcome={false}
      />,
    );

    const paragraph = screen.getByLabelText('Datos del evento');
    expect(paragraph.textContent).toBe(
      'Solicitud para Crear Persona en el recurso Ana Pérez con 1 asignación organizativa y 2 roles adicionales.',
    );
  });

  it('omite también los facts en 0 en modo estructurado y no renderiza bloque vacío', () => {
    const event: NotificationEventSummary = {
      operation: 'Crear Persona',
      resource: 'Ana Pérez',
      facts: [
        { label: 'Asignaciones organizativas', value: '0', valueType: 'Text' },
        { label: 'Cuentas', value: '0', valueType: 'Text' },
      ],
      outcome: '',
      primaryResource: null,
    };

    const { container } = render(
      <NotificationEventInformation
        event={event}
        showOperation={false}
        showResource={false}
        showOutcome={false}
        stacked
      />,
    );

    expect(container.firstChild).toBeNull();
  });
});
