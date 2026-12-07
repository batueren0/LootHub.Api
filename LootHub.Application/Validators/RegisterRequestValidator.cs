using FluentValidation;
using LootHub.Application.DTOs.Auth;

namespace LootHub.Application.Validators;

public class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.FirstName)
            .MaximumLength(50)
            .NotEmpty();
        RuleFor(x => x.LastName)
            .MaximumLength(50)
            .NotEmpty();
        RuleFor(x => x.Email)
            .Cascade(CascadeMode.Stop)
            .MaximumLength(256)
            .NotEmpty()
            .EmailAddress();
        RuleFor(x => x.Password)
            .MinimumLength(8)
            .NotEmpty();
        RuleFor(x => x.PhoneNumber)
            .Matches(@"^5\d{9}$")
            .WithMessage("Telefon numarası 5 ile başlayan 10 haneli olmalı (ör. 5321234567).");
    }
}
