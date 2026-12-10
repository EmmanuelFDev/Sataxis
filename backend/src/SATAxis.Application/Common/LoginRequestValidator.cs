using FluentValidation;
using SATAxis.Application.Auth;

namespace SATAxis.Application.Common;

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty()
            .WithMessage("Ingrese usuario o correo.")
            .MaximumLength(320)
            .WithMessage("El usuario o correo no puede superar 320 caracteres.");

        RuleFor(x => x.Password)
            .NotEmpty()
            .WithMessage("Ingrese la contraseña.")
            .MinimumLength(SystemPasswordPolicy.MinimumLength)
            .WithMessage($"La contraseña debe contener al menos {SystemPasswordPolicy.MinimumLength} caracteres.")
            .MaximumLength(SystemPasswordPolicy.MaximumLength)
            .WithMessage("La contraseña supera la longitud admitida.");
    }
}
