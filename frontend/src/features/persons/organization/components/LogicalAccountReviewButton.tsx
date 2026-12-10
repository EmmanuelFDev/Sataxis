import Button from '@/components/ui/AxisButton/Button';
import { UserRoundCheck } from 'lucide-react';

interface LogicalAccountReviewButtonProps {
  visible: boolean;
  disabled?: boolean;
  onReview: () => void;
}

export function LogicalAccountReviewButton({ visible, disabled, onReview }: LogicalAccountReviewButtonProps) {
  return visible ? <Button type="button" variant="ghost" size="sm" disabled={disabled} onClick={() => { void onReview(); }}>
    <UserRoundCheck size={16} aria-hidden="true" />
    Revisar Cuentas receptoras
  </Button> : null;
}
