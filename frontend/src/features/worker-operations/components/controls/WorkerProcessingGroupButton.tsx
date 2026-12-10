import React from 'react';
import { GroupButton, type GroupButtonOption } from '@/shared/ui/GroupButton';
import { cn } from '@/lib/utils';

export interface WorkerProcessingGroupButtonProps {
  isPaused: boolean;
  isLoading?: boolean;
  onToggle: (nextStatePaused: boolean) => void;
  className?: string;
  variant?: 'primary' | 'blue' | 'outline' | 'ghost';
  size?: 'xs' | 'sm' | 'md' | 'lg';
}

export const WorkerProcessingGroupButton: React.FC<WorkerProcessingGroupButtonProps> = ({
  isPaused,
  isLoading = false,
  onToggle,
  className = '',
  variant = 'ghost',
  size = 'xs',
}) => {
  const currentTitle = isPaused ? 'Inactivo' : 'Activo';

  const options: GroupButtonOption<'pause' | 'resume'>[] = isPaused
    ? [
      {
        value: 'resume',
        label: 'Reanudar',
      },
    ]
    : [
      {
        value: 'pause',
        label: 'Pausar',
      },
    ];

  const handleSelect = (value: 'pause' | 'resume') => {
    if (isLoading) return;
    if (value === 'pause') {
      onToggle(true);
    } else if (value === 'resume') {
      onToggle(false);
    }
  };

  return (
    <div className={cn('inline-flex items-center h-full max-h-full', className)}>
      <GroupButton<'pause' | 'resume'>
        title={currentTitle}
        options={options}
        onSelect={handleSelect}
        variant={variant}
        size={size}
        disabled={isLoading}
        loading={isLoading}
      />
    </div>
  );
};

export default WorkerProcessingGroupButton;
