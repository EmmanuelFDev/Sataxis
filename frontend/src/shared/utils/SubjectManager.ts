/**
 * SubjectManager genérico compatible con el patrón Observable / Subject de RxJS.
 * Provee pub/sub reactivo desacoplado para emitir señales y sincronizar modales
 * o componentes desde cualquier lugar de la aplicación sin dependencias externas.
 */
export class SubjectManager<T> {
  private listeners = new Set<(value: T) => void>();

  get getSubject() {
    return {
      subscribe: (callback: (value: T) => void) => {
        this.listeners.add(callback);
        return {
          unsubscribe: () => this.listeners.delete(callback),
        };
      },
    };
  }

  set setSubject(value: T) {
    this.listeners.forEach((cb) => {
      try {
        cb(value);
      } catch (err) {
        console.error('Error in SubjectManager subscriber:', err);
      }
    });
  }

  /**
   * Método alternativo estilo RxJS subject.next(val)
   */
  next(value: T) {
    this.setSubject = value;
  }
}

export default SubjectManager;
