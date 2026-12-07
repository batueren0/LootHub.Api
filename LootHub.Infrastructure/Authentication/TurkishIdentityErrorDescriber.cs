using Microsoft.AspNetCore.Identity;

namespace LootHub.Infrastructure.Authentication;

public sealed class TurkishIdentityErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError DefaultError() => Error(nameof(DefaultError), "Beklenmeyen bir hata oluştu.");
    public override IdentityError DuplicateEmail(string email) => Error(nameof(DuplicateEmail), $"{email} adresi zaten kullanılıyor.");
    public override IdentityError DuplicateUserName(string userName) => Error(nameof(DuplicateUserName), $"{userName} zaten kullanılıyor.");
    public override IdentityError InvalidEmail(string? email) => Error(nameof(InvalidEmail), $"{email} geçerli bir e-posta adresi değil.");
    public override IdentityError InvalidUserName(string? userName) => Error(nameof(InvalidUserName), $"{userName} geçerli bir kullanıcı adı değil.");
    public override IdentityError PasswordTooShort(int length) => Error(nameof(PasswordTooShort), $"Şifre en az {length} karakter olmalı.");
    public override IdentityError PasswordRequiresDigit() => Error(nameof(PasswordRequiresDigit), "Şifre en az bir rakam içermeli.");
    public override IdentityError PasswordRequiresLower() => Error(nameof(PasswordRequiresLower), "Şifre en az bir küçük harf içermeli.");
    public override IdentityError PasswordRequiresUpper() => Error(nameof(PasswordRequiresUpper), "Şifre en az bir büyük harf içermeli.");
    public override IdentityError PasswordRequiresNonAlphanumeric() => Error(nameof(PasswordRequiresNonAlphanumeric), "Şifre en az bir özel karakter (ör. ! ? *) içermeli.");
    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) => Error(nameof(PasswordRequiresUniqueChars), $"Şifre en az {uniqueChars} farklı karakter içermeli.");

    private static IdentityError Error(string code, string description) => new() { Code = code, Description = description };
}
