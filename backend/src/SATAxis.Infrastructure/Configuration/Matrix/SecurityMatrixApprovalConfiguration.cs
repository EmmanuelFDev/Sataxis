using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Matrix;

public sealed class SecurityMatrixApprovalConfiguration : IEntityTypeConfiguration<SecurityMatrixApproval>
{
    public void Configure(
        EntityTypeBuilder<SecurityMatrixApproval> builder
    )
    {
        builder.HasOne(x => x.SecurityMatrix)
            .WithMany(x => x.Approvals)
            .HasForeignKey(x => x.SecurityMatrixId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixApproval_SecurityMatrix_SecurityMatrixId");
        builder.HasOne(x => x.SecurityMatrixVersion)
            .WithMany(x => x.Approvals)
            .HasForeignKey(x => new { x.SecurityMatrixVersionId, x.SecurityMatrixId })
            .HasPrincipalKey(x => new { x.Id, x.SecurityMatrixId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixApproval_SecurityMatrixVersion_SecurityMatrixVersionId_SecurityMatrixId");
        builder.HasOne(x => x.ApproverSysUser)
            .WithMany()
            .HasForeignKey(x => x.ApproverSysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixApproval_SysUser_ApproverSysUserId");
    }
}

