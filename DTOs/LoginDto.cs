namespace LibraryApi.DTOs
{
    using System.ComponentModel.DataAnnotations;
    using LibraryApi.Validation;

    public class LoginDto
    {
        [Required, EmailAddress, MaxLength(320)]
        public string Email { get; set; } = "";

        [Required, BcryptPasswordLength]
        public string Password { get; set; } = "";
    }
}
