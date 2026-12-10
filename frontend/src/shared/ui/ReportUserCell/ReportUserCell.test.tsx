// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { ReportUserCell, reportUserColumnKeys } from './ReportUserCell';

afterEach(cleanup);

describe('Usuarios en todos los reportes', () => {
  it('reutiliza la presentación en usuario, solicitante, decisor y designado', () => {
    expect([...reportUserColumnKeys]).toEqual([
      'usuario',
      'solicitante',
      'solicitado_por',
      'autor_motivo',
      'decisor',
      'designado',
    ]);
    render(<ReportUserCell value={'aperez\nAna Pérez'} />);
    expect(screen.getByText('aperez').getAttribute('title')).toBe('aperez');
    expect(screen.getByText('Ana Pérez').getAttribute('title')).toBe('Ana Pérez');
  });

  it('conserva cada pareja de usuario y Persona cuando intervienen varios', () => {
    const { container } = render(<ReportUserCell value={'aperez\nAna Pérez\n\nblopez\nBeatriz López\n\nservicio'} />);
    expect(container.textContent).toBe('aperezAna PérezblopezBeatriz Lópezservicio');
    expect(screen.getByText('Ana Pérez').parentElement?.textContent).toBe('aperezAna Pérez');
    expect(screen.getByText('Beatriz López').parentElement?.textContent).toBe('blopezBeatriz López');
  });

  it('presenta sin segunda línea a usuarios sin Persona, grupos y estados vacíos', () => {
    const { container } = render(<ReportUserCell value={'servicio\n\nGrupo auditores\n\nSin decisión'} />);
    expect(container.querySelectorAll('[title]').length).toBe(3);
  });
});
