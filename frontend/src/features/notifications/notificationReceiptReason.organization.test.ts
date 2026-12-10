import { describe, expect, it } from 'vitest';
import { notificationReceiptReasonText } from './notificationReceiptReason';

describe('motivos de recepción organizativos', () => {
  it('conserva las cuatro responsabilidades cuando coinciden en un destinatario', () => {
    const reasons = ['Responsable de Unidad de origen: Córdoba', 'Responsable de Posición de origen: Cajero',
      'Responsable de Unidad de destino: Centro', 'Responsable de Posición de destino: Supervisor'];
    const text = notificationReceiptReasonText(reasons.join('; '));
    for (const reason of reasons) expect(text).toContain(reason);
    expect(text).not.toContain('seleccionado');
  });
  it('explica participación y solicitud sin convertirlas en responsabilidad', () => {
    expect(notificationReceiptReasonText('Solicitante; Persona afectada')).toContain('Solicitante; Persona afectada');
    expect(notificationReceiptReasonText('Solicitante de la programación cancelada; Persona afectada'))
      .toContain('Solicitante de la programación cancelada; Persona afectada');
  });
  it('conserva el motivo del solicitante de cada catálogo breve', () => {
    for (const label of ['Tipo de Unidad Organizativa', 'Centro de Costo', 'Proceso de Negocio', 'Empresa', 'Política de Cambio',
      'Grupo de acceso del Sistema', 'Rol de acceso del Sistema', 'Usuario del Sistema']) {
      const reason = `Solicitante del cambio de ${label}`;
      expect(notificationReceiptReasonText(reason)).toContain(reason);
    }
  });
  it('acumula las responsabilidades de los destinos técnicos junto al solicitante', () => {
    const reasons = 'Solicitante del cambio; Responsable técnico de Aplicación: Ventas; Responsable funcional de Aplicación: Ventas; Responsable técnico de Conector: SQL; Responsable de seguridad de Plataforma: AD';
    expect(notificationReceiptReasonText(reasons)).toContain(reasons);
  });
  it('explica la responsabilidad anterior y la nueva en los relevos formales', () => {
    for (const label of ['Unidad Organizativa', 'Posición Laboral']) {
      for (const role of ['Responsable anterior', 'Nuevo responsable']) {
        const reason = `${role} de ${label}`;
        expect(notificationReceiptReasonText(`Solicitante del cambio; ${reason}`))
          .toContain(`Solicitante del cambio; ${reason}`);
      }
    }
  });
  it('conserva la explicación genérica para motivos desconocidos', () => {
    expect(notificationReceiptReasonText('Solicitante del cambio de entidad desconocida'))
      .toBe('Recibió esta notificación porque fue seleccionado como destinatario.');
  });

  it.each(['técnico de Aplicación', 'funcional de Aplicación', 'técnico de Conector',
    'técnico de Plataforma', 'funcional de Plataforma', 'de seguridad de Plataforma',
    'Tribe Owner', 'Producto de Squad', 'técnico de Squad', 'funcional de Squad',
    'Chapter Lead', 'Community Lead', 'de Campaña de Certificación', 'de Matriz de Seguridad'])
  ('explica los relevos y la responsabilidad vigente: %s', functionName => {
    for (const prefix of ['Responsable anterior', 'Nuevo responsable', 'Responsable']) {
      const reason = `${prefix} ${functionName}: Catálogo de prueba`;
      expect(notificationReceiptReasonText(`Solicitante del cambio; ${reason}`))
        .toBe(`Recibió esta notificación por estas funciones: Solicitante del cambio; ${reason}.`);
    }
  });

  it.each(['Tribe Owner', 'Producto de Squad', 'Chapter Lead', 'Community Lead'])
  ('conserva la estructura y el Rol Agile para %s', functionName => {
    for (const prefix of ['Responsable anterior', 'Nuevo responsable', 'Responsable']) {
      const reason = `${prefix} ${functionName} en Ventas: Norte: Analistas: Sénior`;
      expect(notificationReceiptReasonText(`Solicitante del cambio; ${reason}`)).toContain(reason);
    }
  });

  it('separa la función sin modificar nombres históricos con dos puntos', () => {
    const reason = 'Nuevo responsable técnico de Plataforma: AD: Norte: Política: Cobranza';
    expect(notificationReceiptReasonText(`Solicitante del cambio; ${reason}`)).toBe(
      'Recibió esta notificación por estas funciones: Solicitante del cambio; Nuevo responsable técnico de Plataforma — AD: Norte: Política: Cobranza.');
    expect(reason).toBe('Nuevo responsable técnico de Plataforma: AD: Norte: Política: Cobranza');
  });

  it.each(['Persona de la asignación Agile', 'Solicitante del lote de Excepciones',
    'Solicitante del proceso del Conector', 'Solicitante de la revisión del Desvío',
    'Solicitante del proceso', 'Responsable de gestionar el acceso',
    'Responsable anterior del Desvío', 'Responsable del Desvío',
    'Responsable de resolver el Requisito de Cuenta', 'Responsable de la ejecución de Certificación',
    'Solicitante de la importación de Matriz', 'Solicitante del reporte',
    'Solicitante de la operación de Certificación', 'Aprobador del nivel activo',
    'Responsable técnico del Conector', 'Responsable técnico del Conector y de su Plataforma',
    'Responsable técnico de la Plataforma del Conector', 'Responsable técnico general: derivación porque no hay responsable notificable'])
  ('explica también el motivo equivalente de otro productor: %s', reason => {
    expect(notificationReceiptReasonText(`Solicitante del cambio; ${reason}`))
      .toContain(`Solicitante del cambio; ${reason}`);
  });

  it('no presenta una responsabilidad desconocida como función canónica', () => {
    expect(notificationReceiptReasonText('Solicitante del cambio; Nuevo responsable de entidad desconocida: Norte'))
      .toBe('Recibió esta notificación porque fue seleccionado como destinatario.');
    expect(notificationReceiptReasonText('   ')).toBe('');
  });

  it('mantiene la explicación específica de la derivación al responsable general', () => {
    expect(notificationReceiptReasonText('Responsable técnico general: derivación porque no hay responsable notificable'))
      .toBe('Recibió esta notificación porque es el responsable técnico general y no había otro responsable disponible.');
  });

  it.each(['Solicitante del proceso', 'Responsable técnico de Conector: SQL'])
  ('conserva las funciones completas cuando el último motivo fue abreviado: %s', firstReason => {
    const reason = `${firstReason}; Responsable funcional de Aplicación: Ventas; Responsable técnico de Plat…`;
    expect(notificationReceiptReasonText(reason)).toBe(
      `Recibió esta notificación por estas funciones: ${firstReason}; Responsable funcional de Aplicación: Ventas. Detalle adicional abreviado: Responsable técnico de Plat…`);
    expect(reason).toBe(`${firstReason}; Responsable funcional de Aplicación: Ventas; Responsable técnico de Plat…`);
  });

  it.each(['Responsable desconocido; Responsable técnico de Plat…', 'Solicitante del proceso; Función desconocida; Responsable técnico de Plat…', 'Responsable técnico de Plat…'])
  ('no atribuye funciones desconocidas aunque el detalle esté abreviado: %s', reason => {
    expect(notificationReceiptReasonText(reason)).toBe('Recibió esta notificación porque fue seleccionado como destinatario.');
  });
});
