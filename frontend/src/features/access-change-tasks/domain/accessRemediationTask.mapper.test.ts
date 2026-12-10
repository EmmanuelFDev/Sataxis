import { describe, expect, it } from 'vitest';
import { mapAccessRemediationEvent } from './accessRemediationTask.mapper';

describe('historial de Motivo de una tarea de acceso', () => {
  it('presenta la asignación de responsable y otros eventos con el catálogo español compartido', () => {
    expect(mapAccessRemediationEvent({ action: 'RemediationResponsibleAssigned' }).action).toBe('asignó el responsable');
    expect(mapAccessRemediationEvent({ action: 'RemediationRejected' }).action).toBe('Remediación rechazada');
    expect(mapAccessRemediationEvent({ action: 'RemediationAccessIntentChanged' }).action).toBe('Intención de acceso de remediación actualizada');
  });
  it('conserva el texto, el autor y el iniciador como datos separados', () => {
    const event = mapAccessRemediationEvent({
      id: 1,
      action: 'RemediationReasonProvided',
      actor: 'operador',
      actorPersonName: 'Juan García',
      actorAccountDisplayName: 'Operador de prueba',
      operationReason: 'La función ya no necesita el acceso',
      operationReasonOrigin: 'HumanCaptured',
      operationReasonAuthor: 'operador',
      operationReasonAuthorPersonName: 'Juan García',
      operationReasonInitiator: 'solicitante',
      operationReasonInitiatorPersonName: 'Ana Acosta',
    });
    expect(event.action).toBe('registró el Motivo');
    expect(event.operationReason).toBe('La función ya no necesita el acceso');
    expect(event.operationReasonOrigin).toBe('HumanCaptured');
    expect(event.operationReasonAuthor).toBe('operador');
    expect(event.operationReasonInitiator).toBe('solicitante');
    expect(event.actorPersonName).toBe('Juan García');
    expect(event.actorAccountDisplayName).toBe('Operador de prueba');
    expect(event.operationReasonAuthorPersonName).toBe('Juan García');
    expect(event.operationReasonInitiatorPersonName).toBe('Ana Acosta');
  });
});
