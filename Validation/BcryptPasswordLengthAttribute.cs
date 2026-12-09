using System.ComponentModel.DataAnnotations;
using System.Text;

namespace LibraryApi.Validation;

public sealed class BcryptPasswordLengthAttribute : ValidationAttribute
{
    public BcryptPasswordLengthAttribute()
    {
        ErrorMessage = "Passwords must not exceed 72 UTF-8 bytes.";
    }

    public override bool IsValid(object? value) =>
        value is null || value is string password && Encoding.UTF8.GetByteCount(password) <= 72;
}
