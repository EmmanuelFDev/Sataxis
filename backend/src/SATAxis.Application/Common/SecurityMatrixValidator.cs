using FluentValidation;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Common;

public sealed class SecurityMatrixValidator : AbstractValidator<SecurityMatrix>
{
    public SecurityMatrixValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty()
            .MaximumLength(80);

        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(200);

        RuleFor(x => x.MatrixType)
            .NotEmpty()
            .MaximumLength(80);

        RuleFor(x => x.Description)
            .MaximumLength(4_000);
    }
}
