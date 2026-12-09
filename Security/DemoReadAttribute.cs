namespace LibraryApi.Security;

/// <summary>Explicitly reviewed controller reads permitted on the public synthetic demo.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DemoReadAttribute : Attribute;
