import type { ComponentProps, ReactNode } from 'react';
import { NotificationResourcesSection } from '@/features/notifications/NotificationResourcesSection';
import { ApprovalRequestReview } from './ApprovalRequestReview';

/** Mismo contenido y orden para la decisión desde una entidad o un evento. */
export function ApprovalReviewContent({ resources, onNavigate, children, ...review }: ComponentProps<typeof ApprovalRequestReview>
  & ComponentProps<typeof NotificationResourcesSection> & { children?: ReactNode }) {
  return <div className="flex min-w-0 flex-col gap-0">
    <ApprovalRequestReview {...review} onNavigate={onNavigate}
      beforeApproval={<NotificationResourcesSection resources={resources} onNavigate={onNavigate} />} />
    {children}
  </div>;
}
