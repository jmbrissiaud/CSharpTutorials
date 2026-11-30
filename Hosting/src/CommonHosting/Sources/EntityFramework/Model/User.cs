
using System;

namespace Mis.CommonHosting.EntityFramework.Model;

public class User
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public DateTime BirthDate { get; set; } = DateTime.MinValue;
    public string PasswordHash { get; set; } = string.Empty; 
    public string Roles { get; set; } = AuthorizationRoles.User; // By default, every new user is AuthorizationRoles.User

    public int Age => CalculateAge(BirthDate, DateTime.Today);
    public int GetAge(DateTime today) => CalculateAge(BirthDate, today);

    private static int CalculateAge(DateTime birthDate, DateTime today)
    {
        var age = today.Year - birthDate.Year;
        if (birthDate.Date > today.Date.AddYears(-age))
        {
            age--;
        }

        return age;
    }
}