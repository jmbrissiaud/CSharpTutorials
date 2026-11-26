namespace Mis.CommonHosting.Web.Rest.Mapping;

public sealed record LoginDto(string Username, string Password, string scope);
public sealed record AuthTokenResponseDto(
    string AccessToken,
    string TokenType,
    int ExpiresIn);

public sealed record UpdateRolesDto(string Roles);

public sealed record UserDto(int Id, string Username, int age, string Roles);
