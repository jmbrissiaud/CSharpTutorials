using System;
using System.IO;
using System.Linq;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Mis.CommonHosting.EntityFramework.Model;

namespace Mis.CommonHosting.EntityFramework;

public static class EntityFrameworkExtensions
{
        public static IHostApplicationBuilder AddEntityFrameworkInternal(this IHostApplicationBuilder builder)
    {
        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") 
                       ?? "Data Source=app.db";

        builder.Services.AddDbContext<AppDbContext>(options =>
            options.UseSqlite(connectionString));

        // Register the native password hashing service
        builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();

        return builder;
    }

    public static IServiceProvider EnsureDbIsCorrect(this IServiceProvider provider)
    {
        using (var scope = provider.CreateScope())
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<AppDbContext>();
            var passwordHasher = services.GetRequiredService<IPasswordHasher<User>>();

            // Create the SQLite database file if it does not exist
            var builder = new SqliteConnectionStringBuilder(db.Database.GetDbConnection().ConnectionString);
            string? dbPath = builder.DataSource;
            if (!string.IsNullOrEmpty(dbPath) && dbPath != ":memory:")
            {
                string? directoryPath = Path.GetDirectoryName(dbPath);
                if (!string.IsNullOrEmpty(directoryPath))
                {
                    Directory.CreateDirectory(directoryPath);
                }
            }
            db.Database.EnsureCreated();

            bool needToSaveChanges = false;
            // Check whether the users already exist; otherwise create them with default password (same as username for simplicity; in a real application, use a strong password)
            if (!db.Users.Any(u => u.Username == "Admin"))
            {
                var user = new User
                {
                    Username = "Admin",
                    BirthDate = DateTime.Now.AddYears(-30),
                    Roles = AuthorizationRoles.Admin
                };

                // Secure hashing of the password
                user.PasswordHash = passwordHasher.HashPassword(user, user.Username);

                db.Users.Add(user);
                needToSaveChanges = true;
            }
            if (!db.Users.Any(u => u.Username == "User"))
            {
                var user = new User
                {
                    Username = "User",
                    BirthDate = DateTime.Now.AddYears(-20),
                    Roles = AuthorizationRoles.User
                };

                // Secure hashing of the password
                user.PasswordHash = passwordHasher.HashPassword(user, user.Username);

                db.Users.Add(user);
                needToSaveChanges = true;
            }
            if (!db.Users.Any(u => u.Username == "OldUser"))
            {
                var user = new User
                {
                    Username = "OldUser",
                    BirthDate = DateTime.Now.AddYears(-50),
                    Roles = AuthorizationRoles.User
                };

                // Secure hashing of the password
                user.PasswordHash = passwordHasher.HashPassword(user, user.Username);

                db.Users.Add(user);
                needToSaveChanges = true;
            }
            if (!db.Users.Any(u => u.Username == "Manager"))
            {
                var user = new User
                {
                    Username = "Manager",
                    BirthDate = DateTime.Now.AddYears(-40),
                    Roles = AuthorizationRoles.Manager
                };

                // Secure hashing of the password
                user.PasswordHash = passwordHasher.HashPassword(user, user.Username);

                db.Users.Add(user);
                needToSaveChanges = true;
            }
            if (!db.Users.Any(u => u.Username == "SuperUser"))
            {
                var user = new User
                {
                    Username = "SuperUser",
                    BirthDate = DateTime.Now.AddYears(-30),
                    Roles = $"{AuthorizationRoles.Manager},{AuthorizationRoles.User}"
                };

                // Secure hashing of the password
                user.PasswordHash = passwordHasher.HashPassword(user, user.Username);

                db.Users.Add(user);
                needToSaveChanges = true;
            }

            if (needToSaveChanges)
            {
                db.SaveChanges();
            }
        }

        return provider;
    }
}