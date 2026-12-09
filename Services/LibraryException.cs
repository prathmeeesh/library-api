namespace LibraryApi.Services;
public sealed class LibraryException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}
