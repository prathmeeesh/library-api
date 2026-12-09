namespace LibraryApi.DTOs
{
    using System.ComponentModel.DataAnnotations;
    using LibraryApi.Validation;

    public class RegisterDto
    {
        [Required, EmailAddress, MaxLength(320)]
        public string Email { get; set; } = "";

        [Required, MinLength(12), BcryptPasswordLength]
        public string Password { get; set; } = "";
    }
}
