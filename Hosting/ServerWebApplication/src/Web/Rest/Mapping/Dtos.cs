namespace Mis.ServerWebApplication.Web.Rest.Mapping;

public record LoginDto(string Username, string Password);
public record UpdateRolesDto(string Roles);
public record UserDto(int Id, string Username, int age, string Roles);
