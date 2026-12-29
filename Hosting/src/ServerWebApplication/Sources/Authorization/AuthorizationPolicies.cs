namespace Mis.ServerWebApplication.Authorization;

public static class AuthorizationPolicies
{
    public const string AdminOnly = "AdminOnly";
    public const string User = "User";
    public const string Manager = "Manager";
    public const string AtLeast40 = "AtLeast40";
    public const string AtMost25 = "AtMost25";
    public const string ApiRead = "ApiRead";
}
