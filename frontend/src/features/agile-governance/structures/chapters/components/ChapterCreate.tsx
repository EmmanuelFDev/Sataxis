import { AgileStructureCreatePanel } from '../../shared/components/AgileStructureCreatePanel';
import { useChapterCreate } from '../hooks/useChapterForm';
import type { ChapterDetail } from '../domain/chapter.types';
import { ChapterForm } from './ChapterForm';

interface ChapterCreateProps {
  onCreated: (item: ChapterDetail) => void;
  onCancel: () => void;
}

export function ChapterCreate({ onCreated, onCancel }: ChapterCreateProps) {
  const form = useChapterCreate(onCreated);
  return <AgileStructureCreatePanel form={form} Form={ChapterForm} onCancel={onCancel} />;
}
