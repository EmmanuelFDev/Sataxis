using FluentValidation;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Common;

public sealed class MatrixTemplateFieldValidator : AbstractValidator<MatrixTemplateField>
{
    public MatrixTemplateFieldValidator()
    {
        RuleFor(x => x.MatrixTemplateId)
            .NotEmpty();

        RuleFor(x => x.InternalName)
            .NotEmpty()
            .MaximumLength(100)
            .Matches("^[a-zA-Z][a-zA-Z0-9_]*$");

        RuleFor(x => x.DisplayName)
            .NotEmpty()
            .MaximumLength(200);

        RuleFor(x => x.FieldType)
            .NotEmpty()
            .MaximumLength(80);
    }
}
