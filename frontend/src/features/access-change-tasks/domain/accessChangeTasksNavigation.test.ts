import { expect, it } from 'vitest';
import { readConflictTask } from './accessChangeTasksNavigation';

const id = '3fceb4ce-c758-4a2d-a6ee-254b37c51945';
it('abre la ficha autorizada en su pestaña de modelo o de acceso', () => {
  expect(readConflictTask('?blockingTask=' + id + '&kind=model')).toEqual({ tab: 'model', modelTaskId: id, mode: 'view' });
  expect(readConflictTask('?blockingTask=' + id + '&kind=access')).toEqual({ tab: 'access', taskId: id, mode: 'view' });
  expect(readConflictTask('?blockingTask=42&kind=model')).toBeNull();
  expect(readConflictTask('?blockingTask=' + id + '&kind=unknown')).toBeNull();
});
