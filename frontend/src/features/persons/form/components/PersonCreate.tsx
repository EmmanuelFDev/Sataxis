import { useResourcePermission } from '@/features/auth/AuthContext';
import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { usePersonCreateForm } from '../hooks/usePersonCreateForm';
import { PersonForm } from './PersonForm';
import { useFormalLogicalAccountReview } from '../../organization/hooks/useFormalLogicalAccountReview';
import { FormalLogicalAccountReview, LogicalAccountReviewButton } from '../../organization/components/FormalLogicalAccountReview';

export interface PersonCreateProps {
  onCancel: () => void;
  onCreated?: () => void;
  showFooter?: boolean;
}

export function PersonCreate({
  onCancel,
  onCreated,
  showFooter = true,
}: PersonCreateProps) {
  const canChangeCostCenter = useResourcePermission('CostCenter.UpdateMembership');
  const review = useFormalLogicalAccountReview();
  const form = usePersonCreateForm(review.review, () => { review.clear(); onCreated?.(); }, review.hasChanges);

  return (<>
    <CreateDetailPanel
      savePermissionDenied={!canChangeCostCenter && Boolean(form.formData.costCenterId)}
      onSave={form.handleSave}
      onCancel={onCancel}
      isSaving={form.isSaving}
      saveLabel="Crear"
      showFooter={showFooter}
    >
      <LogicalAccountReviewButton visible={review.hasReviewedAccounts} disabled={form.isSaving} onReview={review.reconsider} />
      <PersonForm
        isCreate={true}
        isEditing={true}
        formData={form.formData}
        setFormData={form.setFormData}
        errors={form.fieldErrors}
        onSave={form.handleSave}
        onCancel={onCancel}
        isSaving={form.isSaving}
        saveLabel="Crear"
        cancelLabel="Cancelar"
        showFooter={false}
      />
    </CreateDetailPanel>
    {review.rows && <FormalLogicalAccountReview rows={review.rows} previous={review.previous} complete={review.complete} />}
  </>);
}

export default PersonCreate;
